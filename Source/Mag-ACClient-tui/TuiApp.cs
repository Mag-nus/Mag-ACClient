using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Tui.Drawing;
using Mag_ACClient.Tui.Layout;
using Mag_ACClient.Tui.Terminal;
using Mag_ACClient.Tui.Views;

namespace Mag_ACClient.Tui
{
    /// <summary>
    /// The terminal client: one account, one character, and a screen.
    /// Keys, the server's messages, a timer and the client's log all arrive as things to do, which one loop does in turn.
    /// Each changes the model, and a frame is drawn from the model when something has changed.
    /// Nothing else touches the model, and nothing in the loop waits on the network: what takes time runs beside it and comes back as one more
    /// thing to do.
    /// </summary>
    internal sealed class TuiApp
    {
        private static readonly TimeSpan tickLength = TimeSpan.FromMilliseconds(100);
        private static readonly TimeSpan appraisalPatience = TimeSpan.FromSeconds(10);

        // The world is read from the client, and the traffic counted, every so many ticks.
        private const int TicksPerRefresh = 3;
        private const int TrafficHistory = 32;
        private const int PageRows = 10;
        private const string ScriptCommand = "/script";

        private readonly TuiOptions options;
        private readonly TuiSettings settings;
        private readonly ITerminal terminal;
        private readonly ILogger logger;
        private readonly ILogger scriptLogger;
        private readonly TimeProvider timeProvider;
        // The name is given in full: ACE has a Channel of its own, for chat.
        private readonly Channel<Action> posted = System.Threading.Channels.Channel.CreateUnbounded<Action>();
        private readonly UiModel model = new UiModel();

        private GameClient client;
        private string characterName;

        // The script the character runs when it is in the world, and the one that is running or last ran there.
        // One that was started at the character list belongs there, and no character starts it.
        private readonly ScriptTeam team = new ScriptTeam();
        private string scriptPath;
        private Script script;
        private bool scriptIsForList;

        // Whether a character is in the world, as far as the screens have followed.
        private bool isInWorld;

        // The command line's character is entered as once, at the first login.
        private bool useNamedCharacter = true;

        // Whether the session has got as far as the character list, so that losing the connection is news.
        private bool established;

        // Whether the session is being ended on purpose.
        private bool leaving;

        private bool finished;
        private int exitCode;
        private bool dirty = true;
        private int ticks;
        private int drawnWidth;
        private int drawnHeight;
        private long datagramsIn;
        private long datagramsOut;
        private FocusedPane focusBeforeInput = FocusedPane.Dashboard;

        /// <param name="logger">The logger the session and its connection write to.</param>
        /// <param name="scriptLogger">Where a script prints, or null for the session's own log.</param>
        public TuiApp(TuiOptions options, TuiSettings settings, ITerminal terminal, ILogger logger = null, TimeProvider timeProvider = null, ILogger scriptLogger = null)
        {
            this.options = options;
            this.settings = settings;
            this.terminal = terminal;
            this.logger = logger;
            this.scriptLogger = scriptLogger ?? logger;
            this.timeProvider = timeProvider ?? TimeProvider.System;
            scriptPath = options.Script;

            model.Account = options.Account;
        }

        /// <summary>
        /// What the screen shows.
        /// Only the loop may change it.
        /// </summary>
        internal UiModel Model => model;

        /// <summary>
        /// Gives the loop something to do. It can be called from any thread.
        /// </summary>
        public void Post(Action action)
        {
            posted.Writer.TryWrite(action);
        }

        public void PostKey(ConsoleKeyInfo key)
        {
            Post(() => OnKey(key));
        }

        /// <summary>
        /// Adds a line of the client's log to the chat window.
        /// </summary>
        public void PostLog(LogLevel level, string name, string message)
        {
            Post(() =>
            {
                model.AddLine(new ChatLine($"[{name}] {message}", LogColor(level), ChatLineKind.Log));
                dirty = true;
            });
        }

        /// <summary>
        /// Runs the client until its player leaves, and returns the process's exit code.
        /// </summary>
        public async Task<int> RunAsync()
        {
            using (timeProvider.CreateTimer(_ => Post(OnTick), null, tickLength, tickLength))
            {
                Post(Connect);

                while (!finished)
                {
                    var action = await posted.Reader.ReadAsync().ConfigureAwait(false);

                    do
                    {
                        action();
                    }
                    while (!finished && posted.Reader.TryRead(out action));

                    Draw();
                }
            }

            if (script != null)
                await script.DisposeAsync().ConfigureAwait(false);

            if (client != null)
                await client.DisposeAsync().ConfigureAwait(false);

            return exitCode;
        }

        private void Draw()
        {
            var width = terminal.Width;
            var height = terminal.Height;

            if (!dirty && width == drawnWidth && height == drawnHeight)
                return;

            var frame = new ScreenBuffer(width, height);
            var cursor = GameView.Draw(frame, model, settings);
            terminal.Present(frame, cursor);

            drawnWidth = width;
            drawnHeight = height;
            dirty = false;
        }

        // ---------------------------------------------------------------- the session

        private void Connect()
        {
            leaving = false;
            established = false;
            isInWorld = false;
            dirty = true;

            model.Screen = AppScreen.Waiting;
            model.SessionSymbol = 'C';
            model.Banner = $"Logging in to {options.Host} as {options.Account}...";

            var current = client = new GameClient(options.CreateClientOptions(), timeProvider, logger);

            current.StateChanged += state =>
            {
                var character = current.CurrentCharacter;
                Post(() => Deliver(current, () => OnStateChanged(state, character)));
            };

            _ = ReadMessagesAsync(current);
            _ = WatchConnectionAsync(current);

            Run(current, () => current.LogInAsync(), OnLoggedIn, e => OnCouldntConnect("Couldn't log in", e));
        }

        private void OnLoggedIn(GameMessageCharacterList list)
        {
            established = true;
            ShowCharacters(list.Characters);
            model.ServerName = client.Session.Server?.Name;
            model.SessionSymbol = 'S';
            model.Screen = AppScreen.Selection;

            if (scriptIsForList)
            {
                StartScript();
                return;
            }

            if (!useNamedCharacter || (options.Character == null && options.CharacterIndex == null))
                return;

            useNamedCharacter = false;

            if (CharacterChoice.TryFind(list.Characters, options.Character, options.CharacterIndex, out var character, out var problem))
                EnterWorld(character);
            else
                model.Show(new Dialog { Title = " Character ", Text = problem });
        }

        /// <summary>
        /// Lists the characters as the retail client does, with the cursor on the one it had before, or else where the retail client starts it.
        /// </summary>
        private void ShowCharacters(IReadOnlyList<CharacterIdentity> listed)
        {
            var before = model.Characters.Count > 0 ? model.Characters[Math.Clamp(model.CharacterCursor, 0, model.Characters.Count - 1)].Id : 0;
            var shown = CharacterChoice.InRetailOrder(listed);

            var cursor = shown.FindIndex(character => character.Id == before);
            if (cursor < 0)
            {
                var first = CharacterChoice.FirstSelected(listed);
                cursor = Math.Max(0, shown.FindIndex(character => character.Id == first));
            }

            model.Characters = shown;
            model.CharacterCursor = cursor;
        }

        /// <summary>
        /// Shows what the session does now, whether the player or a script asked for it.
        /// </summary>
        private void OnStateChanged(ClientSessionState state, CharacterIdentity? character)
        {
            if (leaving)
                return;

            switch (state)
            {
                case ClientSessionState.EnteringWorld:
                    ShowEntering(character.GetValueOrDefault());
                    break;

                case ClientSessionState.InWorld when !isInWorld:
                    OnEnteredWorld();
                    break;

                // It couldn't leave.
                case ClientSessionState.InWorld:
                    model.Screen = AppScreen.Game;
                    break;

                case ClientSessionState.LeavingWorld:
                    model.Screen = AppScreen.Waiting;
                    model.Banner = "Leaving the world...";
                    break;

                case ClientSessionState.CharacterSelect:
                    OnBackAtList();
                    break;
            }
        }

        private void ShowEntering(CharacterIdentity character)
        {
            characterName = character.Name;
            model.Screen = AppScreen.Waiting;
            model.SessionSymbol = 'E';
            model.Banner = $"Entering the world as {character.Name}...";
        }

        private void EnterWorld(CharacterIdentity character)
        {
            ShowEntering(character);

            var current = client;
            Run(current, async () =>
            {
                await current.EnterWorldAsync(character.Id).ConfigureAwait(false);
                return true;
            }, _ => { }, e =>
            {
                // The session is still at character selection, unless the connection went too.
                model.Screen = AppScreen.Selection;
                model.SessionSymbol = 'S';
                model.Show(new Dialog { Title = " Couldn't enter the world ", Text = e.Message });
            });
        }

        private void OnEnteredWorld()
        {
            isInWorld = true;
            model.IsTyping = false;
            model.Screen = AppScreen.Game;
            model.SessionSymbol = 'W';
            model.Focus = FocusedPane.Dashboard;
            ForgetExamined();
            RefreshWorld();

            if (!scriptIsForList)
                StartScript();
        }

        /// <summary>
        /// The character has left the world, or never got into it.
        /// </summary>
        private void OnBackAtList()
        {
            // The server may have taken it out without being asked.
            if (!scriptIsForList)
                StopScript();

            isInWorld = false;
            ShowCharacters(client.Session.Characters.GetValueOrDefault().Characters);
            model.Screen = AppScreen.Selection;
            model.SessionSymbol = 'S';
            model.World = WorldSnapshot.Empty;
            ForgetExamined();
        }

        /// <summary>
        /// Takes the character out of the world, back to the list of characters, as the retail client does.
        /// A script that was started at the list goes on there.
        /// </summary>
        private void LeaveWorld()
        {
            if (!scriptIsForList)
                StopScript();

            model.Screen = AppScreen.Waiting;
            model.Banner = "Leaving the world...";

            var current = client;
            Run(current, () => current.LeaveWorldAsync(), _ => { }, e =>
            {
                model.Screen = AppScreen.Game;
                model.Show(new Dialog { Title = " Couldn't leave the world ", Text = e.Message });
            });
        }

        /// <summary>
        /// Ends the client: the character leaves the world first, if it is in it.
        /// </summary>
        private void Quit()
        {
            if (leaving)
                return;

            leaving = true;
            StopScript();
            model.Screen = AppScreen.Waiting;
            model.Banner = "Logging out...";

            var current = client;
            if (current == null || current.Session.State != ClientSessionState.InWorld)
            {
                Finish(0);
                return;
            }

            // Whether or not the server sees the character out, the client ends.
            Run(current, () => current.LeaveWorldAsync(), _ => Finish(0), _ => Finish(0));
        }

        private void Finish(int code)
        {
            exitCode = code;
            finished = true;
        }

        private void OnCouldntConnect(string what, Exception error)
        {
            model.SessionSymbol = 'X';
            model.Show(new Dialog
            {
                Title = $" {what} ",
                Text = error.Message,
                AcceptLabel = "Try again",
                DeclineLabel = "Quit",
                Answered = again => Reconnect(again),
            });
        }

        private void OnConnectionClosed(ConnectionClosed closed)
        {
            // Before the character list, the login's own failure says it; and a session that is being ended closes its connection itself.
            if (!established || leaving || finished)
                return;

            established = false;
            StopScript();
            model.SessionSymbol = 'X';
            model.Show(new Dialog
            {
                Title = " Connection lost ",
                Text = $"The connection to the server closed: {closed.Reason}.",
                AcceptLabel = "Log in again",
                DeclineLabel = "Quit",
                Answered = again => Reconnect(again),
            });
        }

        private void Reconnect(bool again)
        {
            if (!again)
            {
                Finish(1);
                return;
            }

            var old = client;
            if (old != null)
                _ = old.DisposeAsync().AsTask();

            Connect();
        }

        /// <summary>
        /// Runs something that takes time beside the loop, and gives its result back to the loop.
        /// A result for a session that has since been replaced is dropped.
        /// </summary>
        private void Run<T>(GameClient current, Func<Task<T>> operation, Action<T> succeeded, Action<Exception> failed)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    var result = await operation().ConfigureAwait(false);
                    Post(() => Deliver(current, () => succeeded(result)));
                }
                catch (Exception e)
                {
                    Post(() => Deliver(current, () => failed(e)));
                }
            });
        }

        private void Deliver(GameClient current, Action result)
        {
            if (!ReferenceEquals(current, client) || finished)
                return;

            result();
            dirty = true;
        }

        private async Task ReadMessagesAsync(GameClient current)
        {
            await foreach (var message in current.Messages.ReadAllAsync().ConfigureAwait(false))
                Post(() => Deliver(current, () => OnMessage(message)));
        }

        private async Task WatchConnectionAsync(GameClient current)
        {
            var closed = await current.Session.Connection.Completion.ConfigureAwait(false);
            Post(() => Deliver(current, () => OnConnectionClosed(closed)));
        }

        // ---------------------------------------------------------------- what the server sends

        private void OnMessage(InboundMessage message)
        {
            // A question that the script answers isn't put to the player as well.
            if (script != null && script.OnMessage(message))
                return;

            if (ChatMessage.TryRead(message, out var chat))
            {
                if (!client.Chat.TryMatchRoom(chat) || client.Squelches.Hides(chat))
                    return;

                model.AddLine(ChatText.From(chat, client.Session.CharacterId));

                if (chat.Kind == ChatKind.Popup)
                    model.Show(new Dialog { Title = " Message ", Text = chat.Text });

                return;
            }

            switch (message.EventType())
            {
                case GameEventType.CharacterConfirmationRequest:
                    if (message.TryReadEvent(out GameEventCharacterConfirmationRequest request))
                        AskForTheServer(request);
                    break;

                case GameEventType.CharacterConfirmationDone:
                    if (message.TryReadEvent(out GameEventCharacterConfirmationDone done))
                        Withdraw(done.ContextId);
                    break;
            }
        }

        /// <summary>
        /// Puts one of the server's yes-or-no questions to the player, and sends the answer.
        /// </summary>
        private void AskForTheServer(GameEventCharacterConfirmationRequest request)
        {
            var current = client;

            model.Show(new Dialog
            {
                Title = request.Type == ConfirmationType.CraftInteraction ? " Craft Confirmation " : " Confirmation ",
                Text = Word(request),
                AcceptLabel = "Accept",
                DeclineLabel = "Decline",
                ContextId = request.ContextId,
                Answered = accepted =>
                {
                    if (ReferenceEquals(current, client) && current.Session.State == ClientSessionState.InWorld)
                        current.Session.SendAction(new GameActionConfirmationResponse(request.Type, request.ContextId, accepted));
                },
            });
        }

        /// <summary>
        /// The question as the player reads it.
        /// For an invitation the server sends only who asks, and the wording here is this client's own.
        /// </summary>
        private static string Word(GameEventCharacterConfirmationRequest request)
        {
            switch (request.Type)
            {
                case ConfirmationType.Fellowship:
                    return $"{request.Text} invites you to join a fellowship.";

                case ConfirmationType.SwearAllegiance:
                    return $"{request.Text} wishes to swear allegiance to you.";

                default:
                    return request.Text;
            }
        }

        /// <summary>
        /// Takes down the box for a question the server no longer wants answered.
        /// </summary>
        private void Withdraw(uint contextId)
        {
            if (model.Dialog?.ContextId == contextId)
            {
                model.CloseDialog();
                return;
            }

            var waiting = model.WaitingDialogs.Count;
            for (var i = 0; i < waiting; i++)
            {
                var dialog = model.WaitingDialogs.Dequeue();
                if (dialog.ContextId != contextId)
                    model.WaitingDialogs.Enqueue(dialog);
            }
        }

        // ---------------------------------------------------------------- the timer

        private void OnTick()
        {
            ticks++;

            if (client == null || ticks % TicksPerRefresh != 0)
                return;

            var statistics = client.Session.Connection.GetStatistics();
            model.Traffic.Add(((int)Math.Max(0, statistics.DatagramsReceived - datagramsIn), (int)Math.Max(0, statistics.DatagramsSent - datagramsOut)));
            datagramsIn = statistics.DatagramsReceived;
            datagramsOut = statistics.DatagramsSent;

            if (model.Traffic.Count > TrafficHistory)
                model.Traffic.RemoveAt(0);

            if (model.Screen == AppScreen.Game)
                RefreshWorld();

            dirty = true;
        }

        /// <summary>
        /// Reads the world from the client again.
        /// The lists come back in a new order when things move, so each list's cursor goes to the row of the object it was on.
        /// </summary>
        private void RefreshWorld()
        {
            var before = model.World;
            var after = WorldSnapshot.From(client, characterName);

            foreach (var tab in new[] { DashboardTab.Near, DashboardTab.Inventory, DashboardTab.Equipment })
            {
                var cursor = model.Cursors[(int)tab];
                var rows = after.GetRows(tab);

                if (DashboardWindow.Selected(before.GetRows(tab), cursor) is ObjectRow row && row.Id != 0)
                {
                    for (var i = 0; i < rows.Count; i++)
                    {
                        if (rows[i].Id == row.Id)
                        {
                            cursor = i;
                            break;
                        }
                    }
                }

                model.Cursors[(int)tab] = Math.Clamp(cursor, 0, Math.Max(0, rows.Count - 1));
            }

            model.World = after;
        }

        // ---------------------------------------------------------------- keys

        private void OnKey(ConsoleKeyInfo key)
        {
            dirty = true;

            if (model.Dialog != null)
            {
                AnswerDialog(key);
                return;
            }

            // Ctrl+C comes as a key, since a terminal that is being drawn on can't be left the way an interrupt would leave it.
            if ((key.Modifiers & ConsoleModifiers.Control) != 0 && (key.Key == ConsoleKey.Q || key.Key == ConsoleKey.D || key.Key == ConsoleKey.C))
            {
                model.Show(new Dialog { Title = " Exit Mag-ACClient? ", Text = "Exit the client?", AcceptLabel = "Exit", DeclineLabel = "Cancel", Answered = exit => { if (exit) Quit(); } });
                return;
            }

            if (model.Screen == AppScreen.Selection)
                SelectionKey(key);
            else if (model.Screen == AppScreen.Game)
                GameKey(key);
        }

        private void AnswerDialog(ConsoleKeyInfo key)
        {
            var dialog = model.Dialog;
            bool accepted;

            if (key.Key == ConsoleKey.Enter)
                accepted = true;
            else if (key.Key == ConsoleKey.Escape)
                accepted = dialog.DeclineLabel == null;
            else
                return;

            model.CloseDialog();
            dialog.Answered?.Invoke(accepted);
        }

        private void SelectionKey(ConsoleKeyInfo key)
        {
            if (model.IsTyping)
            {
                CommandKey(key);
                return;
            }

            if (key.KeyChar == '/')
            {
                model.IsTyping = true;
                model.ShowsLines = true;
                model.Input.Clear();
                model.Input.Insert('/');
                return;
            }

            var count = model.Characters.Count;
            if (count == 0)
                return;

            switch (key.Key)
            {
                case ConsoleKey.UpArrow:
                case ConsoleKey.DownArrow:
                case ConsoleKey.PageUp:
                case ConsoleKey.PageDown:
                case ConsoleKey.Home:
                case ConsoleKey.End:
                    model.CharacterCursor = Move(model.CharacterCursor, key.Key, count, PageRows);
                    break;

                case ConsoleKey.Enter:
                    EnterWorld(model.Characters[Math.Clamp(model.CharacterCursor, 0, count - 1)]);
                    break;
            }
        }

        /// <summary>
        /// Takes a key for the command that is being typed under the list of characters.
        /// </summary>
        private void CommandKey(ConsoleKeyInfo key)
        {
            if (key.Key != ConsoleKey.Enter && key.Key != ConsoleKey.Escape)
            {
                InputKey(key);
                return;
            }

            model.IsTyping = false;

            if (key.Key == ConsoleKey.Escape || model.Input.Text.Trim().Length == 0)
            {
                model.Input.Clear();
                return;
            }

            var word = model.Input.Submit().Trim();

            if (IsQuit(word))
                Quit();
            else if (IsScript(word))
                ChangeScript(word.Substring(ScriptCommand.Length).Trim());
            else
                Say("With no character in the world there are only /script <file>, /script -stop and /quit.");
        }

        private void GameKey(ConsoleKeyInfo key)
        {
            if (key.Key == ConsoleKey.Tab)
            {
                var step = (key.Modifiers & ConsoleModifiers.Shift) != 0 ? 3 : 1;
                model.Focus = (FocusedPane)(((int)model.Focus + step) % 4);
                return;
            }

            if (model.Focus == FocusedPane.Input)
            {
                InputKey(key);
                return;
            }

            if (key.Key == ConsoleKey.Enter)
            {
                focusBeforeInput = model.Focus;
                model.Focus = FocusedPane.Input;
                return;
            }

            if (key.Key == ConsoleKey.Escape)
            {
                ForgetExamined();
                return;
            }

            switch (model.Focus)
            {
                case FocusedPane.Dashboard:
                    DashboardKey(key);
                    break;

                case FocusedPane.Chat:
                    ChatKey(key);
                    break;

                case FocusedPane.Context:
                    model.ContextScroll = Scroll(model.ContextScroll, key.Key, ContextWindow.GetLines(model, ContentOf(WindowNames.Context).Width).Count, ContentOf(WindowNames.Context).Height, false);
                    break;
            }
        }

        private void DashboardKey(ConsoleKeyInfo key)
        {
            if (key.Key >= ConsoleKey.D1 && key.Key <= ConsoleKey.D5)
            {
                model.Tab = (DashboardTab)(key.Key - ConsoleKey.D1);
                return;
            }

            var rows = model.World.GetRows(model.Tab);

            switch (key.Key)
            {
                case ConsoleKey.UpArrow:
                case ConsoleKey.DownArrow:
                case ConsoleKey.PageUp:
                case ConsoleKey.PageDown:
                case ConsoleKey.Home:
                case ConsoleKey.End:
                    model.Cursor = Move(model.Cursor, key.Key, rows.Count, PageRows);
                    return;
            }

            if (DashboardWindow.Selected(rows, model.Cursor) is not ObjectRow row || row.Id == 0)
                return;

            // The keys the footer offers for this row, and no others. They are those of the retail client's keymap, 0x14000000 in the portal dat, which
            // has none for dropping something.
            var verbs = DashboardWindow.GetVerbs(model.Tab, row);

            switch (char.ToUpperInvariant(key.KeyChar))
            {
                case 'E' when verbs.Contains("[E]"):
                    Examine(row);
                    break;

                case 'F' when verbs.Contains("[F]"):
                    MoveItem(row, "pick up", inventory => inventory.PickUpAsync(row.Id));
                    break;

                case 'D' when verbs.Contains("[D]"):
                    MoveItem(row, "drop", inventory => inventory.DropAsync(row.Id));
                    break;
            }
        }

        private void ChatKey(ConsoleKeyInfo key)
        {
            if (key.Key >= ConsoleKey.D1 && key.Key <= ConsoleKey.D3)
            {
                model.ChatView = (ChatView)(key.Key - ConsoleKey.D1);
                model.ChatScroll = 0;
                return;
            }

            var content = ContentOf(WindowNames.Chat);
            model.ChatScroll = Scroll(model.ChatScroll, key.Key, ChatWindow.CountLines(model, content.Width), content.Height, true);
        }

        private void InputKey(ConsoleKeyInfo key)
        {
            var input = model.Input;

            switch (key.Key)
            {
                case ConsoleKey.Enter:
                    if (input.Text.Trim().Length == 0)
                    {
                        input.Clear();
                        model.Focus = focusBeforeInput;
                    }
                    else
                    {
                        Submit(input.Submit());
                    }

                    break;

                case ConsoleKey.Escape:
                    model.Focus = focusBeforeInput;
                    break;

                case ConsoleKey.UpArrow:
                    input.RecallPrevious();
                    break;

                case ConsoleKey.DownArrow:
                    input.RecallNext();
                    break;

                case ConsoleKey.LeftArrow:
                    input.MoveLeft();
                    break;

                case ConsoleKey.RightArrow:
                    input.MoveRight();
                    break;

                case ConsoleKey.Home:
                    input.MoveToStart();
                    break;

                case ConsoleKey.End:
                    input.MoveToEnd();
                    break;

                case ConsoleKey.Backspace:
                    input.Backspace();
                    break;

                case ConsoleKey.Delete:
                    input.Delete();
                    break;

                default:
                    if (key.KeyChar != '\0' && (key.Modifiers & (ConsoleModifiers.Control | ConsoleModifiers.Alt)) == 0)
                        input.Insert(key.KeyChar);

                    break;
            }
        }

        /// <summary>
        /// Carries out a typed line: one of this client's two commands, or else whatever the retail client would make of it.
        /// </summary>
        private void Submit(string line)
        {
            var word = line.Trim();

            // Neither word is one of the retail client's, so neither hides one.
            if (IsQuit(word))
            {
                Quit();
                return;
            }

            if (word.Equals("/logout", StringComparison.OrdinalIgnoreCase) || word.Equals("@logout", StringComparison.OrdinalIgnoreCase))
            {
                LeaveWorld();
                return;
            }

            if (IsScript(word))
            {
                ChangeScript(word.Substring(ScriptCommand.Length).Trim());
                return;
            }

            var result = client.Chat.Submit(line);
            if (result.Message != null)
                model.AddLine(new ChatLine(result.Message, Color.LightYellow, ChatLineKind.Chat));
        }

        private static bool IsQuit(string word)
        {
            return word.Equals("/quit", StringComparison.OrdinalIgnoreCase) || word.Equals("@quit", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsScript(string word)
        {
            return word.Equals(ScriptCommand, StringComparison.OrdinalIgnoreCase) || word.StartsWith(ScriptCommand + " ", StringComparison.OrdinalIgnoreCase);
        }

        // ---------------------------------------------------------------- the script

        /// <summary>
        /// Carries out /script.
        /// With a file, that script takes the place of the one that is running; with -stop, none does; with nothing, it says how the script is doing.
        /// At the character list the script is started there, and may have one character after another enter the world.
        /// </summary>
        private void ChangeScript(string argument)
        {
            if (argument.Length == 0)
            {
                Say(DescribeScript());
                return;
            }

            if (argument.Equals("-stop", StringComparison.OrdinalIgnoreCase))
            {
                Say(script != null && script.Status == ScriptStatus.Running ? $"Stopping {script.Name}." : "No script is running.");
                StopScript();
                scriptPath = null;
                scriptIsForList = false;
                return;
            }

            // The whole of the rest is the file, so that a name with spaces needs no quotes, and may have them.
            var path = argument.Length >= 2 && argument[0] == '"' && argument[argument.Length - 1] == '"' ? argument.Substring(1, argument.Length - 2) : argument;

            if (!File.Exists(path))
            {
                Say($"There is no file '{path}'.");
                return;
            }

            // The file is read again each time, so the same file starts afresh.
            StopScript();
            scriptPath = path;
            scriptIsForList = !isInWorld;
            StartScript();
        }

        /// <summary>
        /// Starts the script from its top, if there is one, for the character in the world or at the character list.
        /// What it prints and how it ends are in the log.
        /// </summary>
        private void StartScript()
        {
            if (scriptPath == null || client == null || client.Session.State != (scriptIsForList ? ClientSessionState.CharacterSelect : ClientSessionState.InWorld))
                return;

            var current = client;
            var started = script = new Script(client, scriptPath, scriptLogger, timeProvider, team);

            // A question the script leaves is put to the player, as it would have been without the script.
            started.QuestionLeft = request => Post(() => Deliver(current, () => AskForTheServer(request)));
            started.Start();

            _ = started.Completion.ContinueWith(_ => Post(() =>
            {
                // A script that asks for its character to leave the world gets what /logout does.
                if (ReferenceEquals(started, script) && started.HasLoggedOut && model.Screen == AppScreen.Game)
                    LeaveWorld();

                dirty = true;
            }), TaskScheduler.Default);
        }

        private void StopScript()
        {
            // It ends at its next step; nothing here waits for that.
            script?.Stop();
        }

        private string DescribeScript()
        {
            if (script == null)
                return scriptPath == null ? "The character has no script." : $"{scriptPath} starts when the character is in the world.";

            switch (script.Status)
            {
                case ScriptStatus.Running:
                    return $"{script.Path} is running.";

                case ScriptStatus.Finished:
                    return $"{script.Path} has finished.";

                case ScriptStatus.Failed:
                    return $"{script.Path} failed: {script.Error}";

                default:
                    return $"{script.Path} was stopped.";
            }
        }

        private void Say(string text)
        {
            model.AddLine(new ChatLine(text, Color.LightYellow, ChatLineKind.Chat));
        }

        // ---------------------------------------------------------------- what the keys do

        /// <summary>
        /// Asks the server about an object, and shows what it says in the context window.
        /// </summary>
        private void Examine(ObjectRow row)
        {
            var id = row.Id;
            model.SelectedId = id;
            model.SelectedName = row.Text;
            model.Appraisal = null;
            model.AppraisalNote = "Awaiting appraisal details...";
            model.ContextScroll = 0;

            var current = client;
            Run(current, async () =>
            {
                using (var patience = new CancellationTokenSource(appraisalPatience))
                    return await current.AppraiseAsync(id, patience.Token).ConfigureAwait(false);
            }, appraisal =>
            {
                if (model.SelectedId != id)
                    return;

                model.Appraisal = appraisal;
                model.AppraisalNote = null;
            }, e =>
            {
                if (model.SelectedId == id)
                    model.AppraisalNote = e is OperationCanceledException ? "The server didn't answer." : e.Message;
            });
        }

        private void MoveItem(ObjectRow row, string what, Func<Inventory, Task<EquipResult>> move)
        {
            var current = client;
            Run(current, () => move(current.Inventory), result =>
            {
                // A move that worked shows in the lists.
                if (result.Outcome == InventoryOutcome.Busy)
                    model.AddLine(new ChatLine("You can only move or use one item at a time.", Color.LightYellow, ChatLineKind.Chat));
                else if (result.Outcome == InventoryOutcome.Declined)
                    model.AddLine(new ChatLine(result.Message, Color.LightYellow, ChatLineKind.Chat));
                else if (result.Outcome == InventoryOutcome.Refused)
                    model.AddLine(new ChatLine($"The server wouldn't {what} {row.Text}: {result.Error}.", Color.Red, ChatLineKind.Chat));
            }, e => model.AddLine(new ChatLine($"Couldn't {what} {row.Text}: {e.Message}", Color.Red, ChatLineKind.Chat)));
        }

        private void ForgetExamined()
        {
            model.SelectedId = 0;
            model.SelectedName = null;
            model.Appraisal = null;
            model.AppraisalNote = null;
            model.ContextScroll = 0;
        }

        /// <summary>
        /// The part of a window that it draws in, on the screen as it is now.
        /// </summary>
        private Rect ContentOf(string window)
        {
            return GameView.Arrange(settings, terminal.Width, terminal.Height).TryGetValue(window, out var area)
                ? GameView.GetFrame(settings, window).GetContentArea(area, true)
                : default;
        }

        /// <summary>
        /// Where a list's cursor goes for a key.
        /// </summary>
        private static int Move(int cursor, ConsoleKey key, int count, int page)
        {
            switch (key)
            {
                case ConsoleKey.UpArrow:
                    cursor--;
                    break;

                case ConsoleKey.DownArrow:
                    cursor++;
                    break;

                case ConsoleKey.PageUp:
                    cursor -= page;
                    break;

                case ConsoleKey.PageDown:
                    cursor += page;
                    break;

                case ConsoleKey.Home:
                    cursor = 0;
                    break;

                case ConsoleKey.End:
                    cursor = count - 1;
                    break;
            }

            return Math.Clamp(cursor, 0, Math.Max(0, count - 1));
        }

        /// <summary>
        /// How far a window of text is scrolled after a key.
        /// </summary>
        /// <param name="fromBottom">The scroll counts up from the newest line, as chat's does, and not down from the first.</param>
        private static int Scroll(int scroll, ConsoleKey key, int lines, int height, bool fromBottom)
        {
            var most = Math.Max(0, lines - height);
            var page = height / 2 + 1;
            var up = fromBottom ? 1 : -1;

            switch (key)
            {
                case ConsoleKey.UpArrow:
                    scroll += up;
                    break;

                case ConsoleKey.DownArrow:
                    scroll -= up;
                    break;

                case ConsoleKey.PageUp:
                    scroll += up * page;
                    break;

                case ConsoleKey.PageDown:
                    scroll -= up * page;
                    break;

                case ConsoleKey.Home:
                    scroll = fromBottom ? most : 0;
                    break;

                case ConsoleKey.End:
                    scroll = fromBottom ? 0 : most;
                    break;
            }

            return Math.Clamp(scroll, 0, most);
        }

        private static Color LogColor(LogLevel level)
        {
            switch (level)
            {
                case LogLevel.Warning:
                    return Color.Yellow;

                case LogLevel.Error:
                case LogLevel.Critical:
                    return Color.Red;

                case LogLevel.Information:
                    return Color.Gray;

                default:
                    return Color.DarkGray;
            }
        }
    }
}
