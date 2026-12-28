using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

using Lua;
using Lua.Standard;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core.Scripting
{
    /// <summary>
    /// One Lua script, run for the character that is in the world.
    /// One that is started at the character list is run for the account: it may have one character after another enter the world.
    /// The script's code runs in order, from the top.
    /// A call that has to wait, such as sleep, pauses the script and holds no thread while it does.
    /// What the script asked to be told of, with on, reaches it while it waits and after it has reached its end.
    /// Only one piece of the script's code ever runs at a time.
    /// </summary>
    public sealed class Script : IAsyncDisposable
    {
        public const string AllegianceEvent = "allegiance";
        public const string AppearEvent = "appear";
        public const string AppraiseEvent = "appraise";
        public const string AvoidEvent = "avoid";
        public const string ChangeEvent = "change";
        public const string ChatEvent = "chat";
        public const string CloseEvent = "close";
        public const string ConfirmationEvent = "confirmation";
        public const string DeathEvent = "death";
        public const string FellowshipEvent = "fellowship";
        public const string FriendEvent = "friend";
        public const string HitEvent = "hit";
        public const string HurtEvent = "hurt";
        public const string KillEvent = "kill";
        public const string LeaveEvent = "leave";
        public const string LoginEvent = "login";
        public const string LogoutEvent = "logout";
        public const string MissEvent = "miss";
        public const string MoveEvent = "move";
        public const string OpenEvent = "open";
        public const string PortalEvent = "portal";
        public const string PropertyEvent = "property";
        public const string SelectEvent = "select";
        public const string TeamEvent = "team";
        public const string TeleportEvent = "teleport";
        public const string TitleEvent = "title";
        public const string TradeEvent = "trade";
        public const string UpdateEvent = "update";

        internal static readonly string[] EventNames =
        {
            AllegianceEvent, AppearEvent, AppraiseEvent, AvoidEvent, ChangeEvent, ChatEvent, CloseEvent, ConfirmationEvent, DeathEvent, FellowshipEvent,
            FriendEvent, HitEvent, HurtEvent, KillEvent, LeaveEvent, LoginEvent, LogoutEvent, MissEvent, MoveEvent, OpenEvent, PortalEvent, PropertyEvent,
            SelectEvent, TeamEvent, TeleportEvent, TitleEvent, TradeEvent, UpdateEvent,
        };

        // Events the script hasn't got to yet. Past this many the oldest is dropped: a script that never waits can't keep up with the server.
        private const int MaxPendingEvents = 1000;

        // Messages from the team that the script hasn't listened for yet. Past this many the oldest is dropped.
        private const int MaxUnheard = 100;

        // What a timer's turn is called among the events. It isn't an event a script can ask for by name.
        private const string TimerEvent = "timer";

        /// <summary>
        /// The least time between two things a script sends the server, until the script sets its own.
        /// </summary>
        public static readonly TimeSpan DefaultCommandDelay = TimeSpan.FromSeconds(0.1);

        // How long a script that begins at the character list waits to hear what the server is called. It comes right after the list.
        private static readonly TimeSpan serverNameTimeout = TimeSpan.FromSeconds(5);

        private const string LibraryPrefix = "Lua-CSharp: ";

        private readonly GameClient client;
        private readonly ILogger logger;
        private readonly TimeProvider timeProvider;
        private readonly ScriptTeam team;
        private readonly string savedFolder;
        private readonly string filesFolder;
        private readonly ScriptLimits limits;
        private readonly ScriptGuard guard;
        private readonly CancellationTokenSource stop = new CancellationTokenSource();

        // Held by whichever piece of the script's code is running, and let go while that code waits.
        private readonly SemaphoreSlim turn = new SemaphoreSlim(1, 1);

        private readonly Channel<PendingEvent> events;
        private readonly Lock sync = new Lock();
        private readonly List<Handler> handlers = new List<Handler>();
        private readonly List<Waiter> waiters = new List<Waiter>();

        // A message from the team waits here until the script listens, so that an answer can't come too early to be heard.
        private readonly Queue<PendingEvent> unheard = new Queue<PendingEvent>();

        private readonly long startTimestamp;

        private LuaState state;
        private Task running = Task.CompletedTask;
        private ScriptStatus status;
        private string error;
        private bool mainReturned;
        private bool hasLoggedOut;
        private int dropped;

        // The functions of the script's timers, and the states its handlers run in, of which more than one may be in the middle of a wait.
        private readonly List<LuaFunction> timers = new List<LuaFunction>();
        private readonly List<LuaState> threads = new List<LuaState>();

        // For a script that began at the character list: whether a character is in the world, the last that was, and what ends with its stay.
        private bool isInWorld;
        private CharacterIdentity current;
        private CancellationTokenSource stay;

        private string characterName = string.Empty;

        // Changed only by the script's own code, which runs one piece at a time.
        private TimeSpan commandDelay = DefaultCommandDelay;
        private TimeSpan? lastCommand;

        /// <param name="client">The client of the character the script is for.</param>
        /// <param name="path">The script's file. It is read when the script is started.</param>
        /// <param name="logger">Where what the script prints goes, and word of how it ended.</param>
        /// <param name="team">The other scripts that the program runs, for what they share, or null when there are none.</param>
        /// <param name="savedFolder">Where the values that scripts save are kept, or null for "saved" in the program's own folder.</param>
        /// <param name="filesFolder">Where the files are that scripts read and write, or null for "files" in the program's own folder.</param>
        /// <param name="limits">How much the script may use, or null for <see cref="ScriptLimits.Default"/>.</param>
        public Script(GameClient client, string path, ILogger logger = null, TimeProvider timeProvider = null, ScriptTeam team = null, string savedFolder = null,
            string filesFolder = null, ScriptLimits limits = null)
        {
            this.client = client;
            this.logger = logger ?? NullLogger.Instance;
            this.timeProvider = timeProvider ?? TimeProvider.System;
            this.team = team ?? new ScriptTeam();
            this.savedFolder = savedFolder ?? System.IO.Path.Combine(AppContext.BaseDirectory, "saved");
            this.filesFolder = filesFolder ?? System.IO.Path.Combine(AppContext.BaseDirectory, "files");
            this.limits = limits ?? ScriptLimits.Default;
            guard = new ScriptGuard(this.limits, GetRoots, why => End(ScriptStatus.Failed, why), stop.Token);
            startTimestamp = this.timeProvider.GetTimestamp();
            Path = path;

            events = Channel.CreateBounded<PendingEvent>(new BoundedChannelOptions(MaxPendingEvents)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
            }, OnDropped);
        }

        public string Path { get; }

        /// <summary>
        /// The file's name without its folder, which is how the script's errors name it.
        /// </summary>
        public string Name => System.IO.Path.GetFileName(Path);

        /// <summary>
        /// Whether the script began at the character list: it is for the account, and its characters may change.
        /// </summary>
        public bool IsForAccount { get; private set; }

        /// <summary>
        /// The name of the character the script is for, as its account's list has it.
        /// For a script that began at the character list it is the one in the world, or nothing while none is.
        /// </summary>
        internal string CharacterName
        {
            get
            {
                if (!IsForAccount)
                    return characterName;

                lock (sync)
                    return isInWorld ? current.Name.TrimStart('+') : string.Empty;
            }
        }

        /// <summary>
        /// The name of the server the character is on.
        /// </summary>
        internal string ServerName { get; private set; } = string.Empty;

        /// <summary>
        /// The client of the character the script is for.
        /// </summary>
        internal GameClient Client => client;

        public ScriptStatus Status
        {
            get
            {
                lock (sync)
                    return status;
            }
        }

        /// <summary>
        /// Why the script failed, with the line it failed on if it got as far as running, or null.
        /// </summary>
        public string Error
        {
            get
            {
                lock (sync)
                    return error;
            }
        }

        /// <summary>
        /// Whether the script ended by asking to log out.
        /// Whoever runs the script does the leaving.
        /// </summary>
        public bool HasLoggedOut
        {
            get
            {
                lock (sync)
                    return hasLoggedOut;
            }
        }

        /// <summary>
        /// Done when the script is over, however it ended. It never fails.
        /// </summary>
        public Task Completion => running;

        /// <summary>
        /// Given each of the server's questions that the script took and then left unanswered, by its handler returning nothing.
        /// Whoever runs the script sets it, to do what it does with a question when no script takes it.
        /// It may be called on any thread.
        /// Until it is set, such a question is answered no.
        /// </summary>
        public Action<GameEventCharacterConfirmationRequest> QuestionLeft { get; set; }

        /// <summary>
        /// Reads the file and starts running it.
        /// </summary>
        public void Start()
        {
            lock (sync)
            {
                if (status != ScriptStatus.NotStarted)
                    throw new InvalidOperationException("A script is started once.");

                status = ScriptStatus.Running;
            }

            var characterId = client.Session.CharacterId;
            ServerName = client.Session.Server?.Name ?? string.Empty;
            IsForAccount = client.Session.State == ClientSessionState.CharacterSelect;

            foreach (var one in client.Session.Characters?.Characters ?? Array.Empty<CharacterIdentity>())
            {
                if (one.Id == characterId)
                    characterName = one.Name.TrimStart('+');
            }

            Follow();

            // The server says its name after it has listed the characters.
            if (!IsForAccount)
                team.Join(this);

            running = Task.Run(RunAsync);
        }

        private void Follow()
        {
            client.Objects.Changed += OnObjectChanged;
            client.Character.Changed += OnCharacterChanged;
            client.Fellowship.Changed += OnFellowshipChanged;
            client.Allegiance.Changed += OnAllegianceChanged;
            client.Friends.Changed += OnFriendChanged;
            client.Titles.Changed += OnTitleChanged;
            client.Session.TeleportStarted += OnTeleportStarted;
            client.Travel.Arrived += OnArrived;
            client.Appraised += OnAppraised;
            client.Container.Opened += OnOpened;
            client.Container.Closed += OnClosed;
            client.Shop.Opened += OnOpened;
            client.Shop.Closed += OnClosed;
            client.Combat.SelectionChanged += OnSelectionChanged;

            if (IsForAccount)
                client.StateChanged += OnClientStateChanged;
        }

        private void Unfollow()
        {
            client.Objects.Changed -= OnObjectChanged;
            client.Character.Changed -= OnCharacterChanged;
            client.Fellowship.Changed -= OnFellowshipChanged;
            client.Allegiance.Changed -= OnAllegianceChanged;
            client.Friends.Changed -= OnFriendChanged;
            client.Titles.Changed -= OnTitleChanged;
            client.Session.TeleportStarted -= OnTeleportStarted;
            client.Travel.Arrived -= OnArrived;
            client.Appraised -= OnAppraised;
            client.Container.Opened -= OnOpened;
            client.Container.Closed -= OnClosed;
            client.Shop.Opened -= OnOpened;
            client.Shop.Closed -= OnClosed;
            client.Combat.SelectionChanged -= OnSelectionChanged;
            client.StateChanged -= OnClientStateChanged;
        }

        /// <summary>
        /// Stops the script wherever it is. <see cref="Completion"/> says when it has stopped.
        /// </summary>
        public void Stop()
        {
            lock (sync)
            {
                if (status == ScriptStatus.NotStarted)
                    status = ScriptStatus.Stopped;
            }

            End(ScriptStatus.Stopped, null);
        }

        public async ValueTask DisposeAsync()
        {
            Stop();
            await running.ConfigureAwait(false);
        }

        /// <summary>
        /// Gives the script one of the server's messages, for the events it has asked to be told of.
        /// Returns whether the message is a question from the server that the script has taken, so that nobody else should answer it.
        /// A question the script takes and then leaves goes to <see cref="QuestionLeft"/>.
        /// </summary>
        public bool OnMessage(ArrivedMessage message)
        {
            if (Hears(TradeEvent) && TradeUpdate.TryRead(message, out var trade))
            {
                Raise(TradeEvent, ScriptValues.FromTrade(trade, client.Objects));

                // That one went through is said by one of the server's numbered errors, which are chat too.
                if (trade.Kind != TradeUpdateKind.Completed)
                    return false;
            }

            // What the server says of a spell in a fight is chat too.
            if (Hears(HurtEvent) && HitTaken.TryRead(message, out var taken))
                Raise(HurtEvent, ScriptValues.FromHit(taken, client.Character));

            if (Hears(HitEvent) && HitDealt.TryRead(message, out var dealt))
                Raise(HitEvent, ScriptValues.FromHit(dealt, client));

            if ((Hears(MissEvent) || Hears(AvoidEvent)) && AttackAvoided.TryRead(message, out var avoided))
            {
                var name = avoided.IsOwn ? MissEvent : AvoidEvent;

                if (Hears(name))
                    Raise(name, ScriptValues.FromAvoided(avoided, client));
            }

            if (Hears(ChatEvent) && ChatMessage.TryRead(message, out var chat))
            {
                if (client.Chat.TryMatchRoom(chat) && !client.Squelches.Hides(chat))
                    Raise(ChatEvent, ScriptValues.FromChat(chat));

                return false;
            }

            if (Hears(DeathEvent) && message.TryReadEvent(out GameEventVictimNotification death))
            {
                Raise(DeathEvent, ScriptValues.FromDeath(death));
                return false;
            }

            if (Hears(KillEvent) && message.TryReadEvent(out GameEventKillerNotification kill))
            {
                Raise(KillEvent, ScriptValues.FromKill(kill, client));
                return false;
            }

            if (!Hears(ConfirmationEvent) || !message.TryReadEvent(out GameEventCharacterConfirmationRequest request))
                return false;

            bool answers;

            lock (sync)
                answers = HasHandler(ConfirmationEvent);

            Raise(ConfirmationEvent, ScriptValues.FromConfirmation(request), answers ? results => Answer(request, results) : null);
            return answers;
        }

        /// <summary>
        /// Whether the script wants to be told of an event now.
        /// One that began at the character list hears of the world only while a character is in it.
        /// </summary>
        private bool Hears(string eventName)
        {
            lock (sync)
                return status == ScriptStatus.Running && (!IsForAccount || isInWorld || eventName == LoginEvent || eventName == LogoutEvent) && Listens(eventName);
        }

        private void Raise(string eventName, LuaTable arguments, Action<LuaValue[]> answered = null)
        {
            events.Writer.TryWrite(new PendingEvent(eventName, arguments, null, answered, default));
        }

        /// <summary>
        /// Tells the script of something that has come, gone, moved or changed, or of a change to what its character carries.
        /// </summary>
        private void OnObjectChanged(ObjectChange change)
        {
            var eventName = change.Kind switch
            {
                ObjectChangeKind.Appeared => AppearEvent,
                ObjectChangeKind.Left => LeaveEvent,
                ObjectChangeKind.Moved => MoveEvent,
                ObjectChangeKind.Updated => UpdateEvent,
                _ => ChangeEvent,
            };

            if (!Hears(eventName))
                return;

            switch (change.Kind)
            {
                case ObjectChangeKind.CarriedChanged:
                    Raise(eventName, ScriptValues.FromCarriedChange(change));
                    break;

                case ObjectChangeKind.Moved:
                    var moved = ScriptValues.FromObject(change.Object, client.Objects.GetDistance(change.Object));
                    moved["position"] = ScriptValues.FromPosition(change.Object.Position);
                    Raise(eventName, moved);
                    break;

                // How far off a thing is that has gone means nothing: the character may have been taken to the other end of the world since it saw
                // it.
                case ObjectChangeKind.Left:
                    Raise(eventName, ScriptValues.FromObject(change.Object, null));
                    break;

                default:
                    Raise(eventName, ScriptValues.FromObject(change.Object, change.Object.IsInWorld ? client.Objects.GetDistance(change.Object) : null));
                    break;
            }
        }

        private void OnCharacterChanged(CharacterChange change)
        {
            var eventName = change.Kind == CharacterChangeKind.Property ? PropertyEvent : ChangeEvent;

            if (Hears(eventName))
                Raise(eventName, ScriptValues.FromCharacterChange(change, client));
        }

        private void OnAllegianceChanged(AllegianceChange change)
        {
            if (Hears(AllegianceEvent))
                Raise(AllegianceEvent, ScriptValues.FromAllegianceChange(change));
        }

        private void OnFriendChanged(FriendChange change)
        {
            if (Hears(FriendEvent))
                Raise(FriendEvent, ScriptValues.FromFriendChange(change));
        }

        private void OnTitleChanged(TitleChange change)
        {
            if (Hears(TitleEvent))
                Raise(TitleEvent, ScriptValues.FromTitleChange(change));
        }

        private void OnFellowshipChanged(FellowshipChange change)
        {
            if (Hears(FellowshipEvent))
                Raise(FellowshipEvent, ScriptValues.FromFellowshipChange(change));
        }

        private void OnTeleportStarted()
        {
            if (Hears(PortalEvent))
                Raise(PortalEvent, ScriptValues.FromArrival(client.Objects.Player));
        }

        private void OnArrived()
        {
            if (Hears(TeleportEvent))
                Raise(TeleportEvent, ScriptValues.FromArrival(client.Objects.Player));
        }

        private void OnAppraised(GameEventIdentifyObjectResponse appraisal)
        {
            if (!Hears(AppraiseEvent))
                return;

            // Whoever asked knows what it asked about. A handler may not.
            var table = ScriptValues.FromAppraisal(appraisal);

            if (client.Objects.TryGet(appraisal.ObjectId, out var known))
                table["name"] = known.Weenie.Name ?? string.Empty;

            Raise(AppraiseEvent, table);
        }

        private void OnOpened(uint objectId)
        {
            if (Hears(OpenEvent))
                Raise(OpenEvent, ScriptValues.FromObject(objectId, client.Objects));
        }

        private void OnClosed(uint objectId)
        {
            if (Hears(CloseEvent))
                Raise(CloseEvent, ScriptValues.FromObject(objectId, client.Objects));
        }

        private void OnSelectionChanged(uint objectId)
        {
            if (Hears(SelectEvent))
                Raise(SelectEvent, objectId == 0 ? null : ScriptValues.FromObject(objectId, client.Objects));
        }

        /// <summary>
        /// Follows the characters that come and go while a script goes on that began at the character list.
        /// What the script waits for in the world is over when its character begins to leave.
        /// </summary>
        private void OnClientStateChanged(ClientSessionState clientState)
        {
            CharacterIdentity who;
            CancellationTokenSource over = null;
            string eventName = null;

            lock (sync)
            {
                switch (clientState)
                {
                    case ClientSessionState.InWorld:
                        eventName = isInWorld ? null : LoginEvent;
                        isInWorld = true;
                        current = client.CurrentCharacter.GetValueOrDefault();
                        stay ??= CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                        break;

                    case ClientSessionState.LeavingWorld:
                        over = stay;
                        stay = null;
                        break;

                    case ClientSessionState.CharacterSelect:
                        eventName = isInWorld ? LogoutEvent : null;
                        isInWorld = false;
                        over = stay;
                        stay = null;
                        break;
                }

                who = current;
            }

            over?.Cancel();

            if (eventName != null && Hears(eventName))
                Raise(eventName, ScriptValues.FromCharacter(who));
        }

        /// <summary>
        /// Gives the script a message from another of the team. It hears it once it listens. Returns whether the script is still going.
        /// </summary>
        /// <param name="isToAll">Whether the message is to the whole team, and not to this script alone.</param>
        internal bool OnTeamMessage(Script sender, JsonElement message, bool isToAll)
        {
            return Status == ScriptStatus.Running && events.Writer.TryWrite(new PendingEvent(TeamEvent, ScriptValues.FromTeamMessage(sender, message, isToAll), null, null, default));
        }

        // ---------------------------------------------------------------- for the script's functions

        internal CancellationToken StopToken => stop.Token;

        internal ScriptLimits Limits => limits;

        /// <summary>
        /// Whether a character is in the world for the script to act with.
        /// </summary>
        internal bool HasCharacter
        {
            get
            {
                lock (sync)
                    return !IsForAccount || stay != null;
            }
        }

        /// <summary>
        /// Whether what the script waits for in the world is over whatever comes of it: it was stopped, or its character is leaving or has left.
        /// </summary>
        internal bool IsCutShort => stop.IsCancellationRequested || !HasCharacter;

        /// <summary>
        /// How long the script has been going.
        /// </summary>
        internal TimeSpan Elapsed => timeProvider.GetElapsedTime(startTimestamp);

        /// <summary>
        /// The least time between two things the script sends the server.
        /// </summary>
        internal TimeSpan CommandDelay
        {
            get => commandDelay;
            set => commandDelay = value;
        }

        /// <summary>
        /// Waits until the script may send the server its next command: no sooner than the command delay after the last one.
        /// Each caller takes the next turn, so two pieces of the script that send at once still go out a delay apart.
        /// </summary>
        internal async ValueTask PaceAsync()
        {
            var now = Elapsed;
            var turnAt = lastCommand is TimeSpan last && last + commandDelay > now ? last + commandDelay : now;
            lastCommand = turnAt;

            if (turnAt > now)
            {
                await WaitOutOfTurnAsync(async token =>
                {
                    await Task.Delay(turnAt - now, timeProvider, token).ConfigureAwait(false);
                    return true;
                }).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Calls a function of the script's again and again, each time the period after its last call ended, and returns what stops that.
        /// The calls take their turn with the script's event handlers.
        /// </summary>
        internal Action StartTimer(TimeSpan period, LuaFunction function)
        {
            var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);

            lock (sync)
                timers.Add(function);

            _ = RunTimerAsync(period, function, cancel);

            return () =>
            {
                try
                {
                    cancel.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // It had already stopped.
                }
            };
        }

        /// <summary>
        /// Waits for something in the world on the script's behalf, letting other pieces of the script run meanwhile.
        /// It is cut short when the character leaves the world.
        /// </summary>
        internal ValueTask<T> WaitOutOfTurnAsync<T>(Func<CancellationToken, Task<T>> wait)
        {
            CancellationToken token;

            lock (sync)
                token = IsForAccount ? stay?.Token ?? new CancellationToken(true) : stop.Token;

            return WaitOutOfTurnAsync(wait, token);
        }

        /// <summary>
        /// The same for something that has nothing to do with the world, and goes on when the character leaves it.
        /// </summary>
        internal ValueTask<T> WaitAnywhereAsync<T>(Func<CancellationToken, Task<T>> wait)
        {
            return WaitOutOfTurnAsync(wait, stop.Token);
        }

        private async ValueTask<T> WaitOutOfTurnAsync<T>(Func<CancellationToken, Task<T>> wait, CancellationToken token)
        {
            EndTurn();

            try
            {
                return await wait(token).ConfigureAwait(false);
            }
            finally
            {
                // Whatever came of the wait, the script's code goes on, if only to unwind, and it does that in its turn.
                await turn.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                guard.BeginTurn();
            }
        }

        private void EndTurn()
        {
            try
            {
                guard.EndTurn();
            }
            finally
            {
                turn.Release();
            }
        }

        /// <summary>
        /// What everything the script holds can be got at from.
        /// </summary>
        private IEnumerable<object> GetRoots()
        {
            var roots = new List<object> { state };

            lock (sync)
            {
                roots.AddRange(threads);
                roots.AddRange(timers);

                foreach (var handler in handlers)
                    roots.Add(handler.Function);
            }

            return roots;
        }

        /// <summary>
        /// Adds a function for an event to those the script has for it, and returns what takes it away again.
        /// </summary>
        internal Action AddHandler(string eventName, LuaFunction function)
        {
            var handler = new Handler(eventName, function);

            lock (sync)
                handlers.Add(handler);

            HearTheUnheard(eventName);

            return () =>
            {
                lock (sync)
                    handlers.Remove(handler);
            };
        }

        /// <summary>
        /// Takes away every function the script has for an event.
        /// </summary>
        internal void RemoveHandlers(string eventName)
        {
            lock (sync)
                handlers.RemoveAll(handler => handler.EventName == eventName);
        }

        /// <summary>
        /// Waits for the next event of a kind, and returns what it carries, or null when the time is up first.
        /// </summary>
        internal async ValueTask<LuaTable> WaitForEventAsync(string eventName, TimeSpan? timeout)
        {
            var waiter = new Waiter(eventName);

            lock (sync)
                waiters.Add(waiter);

            HearTheUnheard(eventName);

            try
            {
                return await WaitAnywhereAsync(token => timeout is TimeSpan limit
                    ? waiter.Arrived.Task.WaitAsync(limit, timeProvider, token)
                    : waiter.Arrived.Task.WaitAsync(token)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // It may have come at the last moment.
                lock (sync)
                    return waiter.Arrived.Task.IsCompletedSuccessfully ? waiter.Arrived.Task.Result : null;
            }
            finally
            {
                lock (sync)
                    waiters.Remove(waiter);
            }
        }

        /// <summary>
        /// Ends the script because it asked to log out. It doesn't return.
        /// </summary>
        internal void LogOut()
        {
            lock (sync)
                hasLoggedOut = status == ScriptStatus.Running;

            End(ScriptStatus.Finished, null);
            throw new OperationCanceledException(stop.Token);
        }

        // ---------------------------------------------------------------- running

        private async Task RunAsync()
        {
            var dispatching = Task.CompletedTask;

            try
            {
                var source = await File.ReadAllTextAsync(Path, stop.Token).ConfigureAwait(false);

                if (IsForAccount)
                {
                    await client.Session.WaitForServerNameAsync(serverNameTimeout, stop.Token).ConfigureAwait(false);
                    ServerName = client.Session.Server?.Name ?? string.Empty;
                    team.Join(this);
                }

                state = LuaState.Create();
                state.OpenBasicLibrary();
                state.OpenStringLibrary();
                state.OpenTableLibrary();
                state.OpenMathLibrary();
                state.OpenBitwiseLibrary();
                state.OpenCoroutineLibrary();
                await guard.WatchAsync(state).ConfigureAwait(false);

                var saved = IsForAccount
                    ? SavedValues.ForAccount(savedFolder, ServerName, client.Session.AccountName)
                    : SavedValues.ForCharacter(savedFolder, ServerName, CharacterName, client.Session.CharacterId);

                new ScriptLibrary(this, client, team, saved, new ScriptFiles(filesFolder), logger, timeProvider).Register(state);

                logger.LogInformation("Script {Script} started", Name);
                dispatching = DispatchAsync();

                await turn.WaitAsync(stop.Token).ConfigureAwait(false);
                guard.BeginTurn();

                try
                {
                    await state.DoStringAsync(source, "@" + Name, stop.Token).ConfigureAwait(false);
                }
                finally
                {
                    EndTurn();
                }

                lock (sync)
                    mainReturned = true;

                EndIfIdle();

                // What is left is the events it asked to be told of, until it is stopped.
                await Task.Delay(Timeout.InfiniteTimeSpan, stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                End(ScriptStatus.Failed, Describe(e));
            }

            // However the running ended, by now something has said how; if nothing has, it was stopped.
            End(ScriptStatus.Stopped, null);
            team.Leave(this);
            Unfollow();
            await dispatching.ConfigureAwait(false);
            state?.Dispose();

            // Whoever ran the script may keep it to say how it went. What it held isn't kept with it.
            lock (sync)
            {
                handlers.Clear();
                unheard.Clear();
                state = null;
            }

            switch (Status)
            {
                case ScriptStatus.Failed:
                    logger.LogError("Script {Script} failed: {Error}", Name, Error);
                    break;

                case ScriptStatus.Finished:
                    logger.LogInformation("Script {Script} finished", Name);
                    break;

                default:
                    logger.LogInformation("Script {Script} stopped", Name);
                    break;
            }
        }

        /// <summary>
        /// Hands each event to whoever in the script is waiting for it, and then to each of the script's handlers for it in the order they were
        /// added. It is one event at a time, one handler at a time.
        /// </summary>
        private async Task DispatchAsync()
        {
            try
            {
                await foreach (var pending in events.Reader.ReadAllAsync(stop.Token).ConfigureAwait(false))
                {
                    if (pending.Name != TeamEvent)
                    {
                        await HandAsync(pending).ConfigureAwait(false);
                    }
                    else
                    {
                        KeepUnheard(pending);

                        while (TryTakeUnheard(out var message))
                            await HandAsync(message).ConfigureAwait(false);
                    }

                    EndIfIdle();
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                End(ScriptStatus.Failed, Describe(e));
            }
        }

        private async Task HandAsync(PendingEvent pending)
        {
            var isAnswered = false;

            if (pending.Function != null)
            {
                if (!pending.Withdrawn.IsCancellationRequested)
                    await CallAsync(pending.Function, pending.Arguments).ConfigureAwait(false);
            }
            else
            {
                foreach (var handler in TellWaiters(pending))
                {
                    // One that ran before it may have taken it away.
                    if (!IsSet(handler))
                        continue;

                    var results = await CallAsync(handler.Function, pending.Arguments).ConfigureAwait(false);

                    // The first that returns something has answered for the script. The rest still hear of the event.
                    if (!isAnswered && results.Length > 0 && results[0].Type != LuaValueType.Nil)
                    {
                        isAnswered = true;
                        pending.Answered?.Invoke(results);
                    }
                }
            }

            if (!isAnswered)
                pending.Answered?.Invoke(null);
        }

        private void KeepUnheard(in PendingEvent message)
        {
            // One without anything in it only says that the script listens now.
            if (message.Arguments == null)
                return;

            lock (sync)
            {
                unheard.Enqueue(message);

                if (unheard.Count > MaxUnheard)
                    unheard.Dequeue();
            }
        }

        private bool TryTakeUnheard(out PendingEvent message)
        {
            message = default;

            lock (sync)
                return Listens(TeamEvent) && unheard.TryDequeue(out message);
        }

        /// <summary>
        /// Has the team's messages that came before the script listened handed out, now that it does.
        /// </summary>
        private void HearTheUnheard(string eventName)
        {
            if (eventName != TeamEvent)
                return;

            lock (sync)
            {
                if (unheard.Count == 0)
                    return;
            }

            events.Writer.TryWrite(new PendingEvent(TeamEvent, null, null, null, default));
        }

        /// <summary>
        /// Gives an event to the calls that wait for one of its kind, and returns the handlers the script has for it by now.
        /// </summary>
        private List<Handler> TellWaiters(in PendingEvent pending)
        {
            var eventName = pending.Name;

            lock (sync)
            {
                foreach (var waiter in waiters)
                {
                    if (waiter.EventName == eventName)
                        waiter.Arrived.TrySetResult(pending.Arguments);
                }

                return handlers.FindAll(handler => handler.EventName == eventName);
            }
        }

        /// <summary>
        /// Calls a function of the script's in its turn, and returns what it returned.
        /// </summary>
        private async Task<LuaValue[]> CallAsync(LuaFunction function, LuaTable argument)
        {
            await turn.WaitAsync(stop.Token).ConfigureAwait(false);
            guard.BeginTurn();

            try
            {
                var arguments = argument == null ? Array.Empty<LuaValue>() : new LuaValue[] { argument };

                // It has a thread of its own, since the script's main part may be in the middle of a wait.
                using (var thread = state.CreateThread())
                {
                    lock (sync)
                        threads.Add(thread);

                    try
                    {
                        return await thread.CallAsync(function, arguments, stop.Token).ConfigureAwait(false);
                    }
                    finally
                    {
                        lock (sync)
                            threads.Remove(thread);
                    }
                }
            }
            finally
            {
                EndTurn();
            }
        }

        private async Task RunTimerAsync(TimeSpan period, LuaFunction function, CancellationTokenSource cancel)
        {
            try
            {
                while (true)
                {
                    await Task.Delay(period, timeProvider, cancel.Token).ConfigureAwait(false);

                    // The next wait starts when this call is over, so a slow function's calls don't pile up behind it.
                    var called = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    events.Writer.TryWrite(new PendingEvent(TimerEvent, null, function, _ => called.TrySetResult(), cancel.Token));
                    await called.Task.WaitAsync(cancel.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                lock (sync)
                    timers.Remove(function);

                cancel.Dispose();
                EndIfIdle();
            }
        }

        /// <summary>
        /// Sends the script's answer to one of the server's questions: yes if a handler returned something true, and no if something false.
        /// When none returned anything, or none was called, the question is left to whoever runs the script.
        /// </summary>
        /// <param name="results">What the first handler to answer returned, or null when none did.</param>
        private void Answer(GameEventCharacterConfirmationRequest request, LuaValue[] results)
        {
            var left = results == null;

            if (left && QuestionLeft is Action<GameEventCharacterConfirmationRequest> hand)
            {
                hand(request);
                return;
            }

            var accepted = !left && results[0].ToBoolean();

            if (client.Session.State != ClientSessionState.InWorld)
                return;

            _ = client.Crafting.AnswerAsync(request.Type, request.ContextId, accepted);
            logger.LogInformation("Script {Script} answered {Answer} to the server's question ({Type}): {Text}", Name, accepted ? "yes" : "no", request.Type, request.Text);
        }

        private void OnDropped(PendingEvent pending)
        {
            pending.Answered?.Invoke(null);

            if (Interlocked.Increment(ref dropped) == 1)
                logger.LogWarning("Script {Script} isn't keeping up with its events, and the oldest are being dropped", Name);
        }

        private bool Listens(string eventName)
        {
            return HasHandler(eventName) || waiters.Exists(waiter => waiter.EventName == eventName && !waiter.Arrived.Task.IsCompleted);
        }

        private bool HasHandler(string eventName)
        {
            return handlers.Exists(handler => handler.EventName == eventName);
        }

        private bool IsSet(Handler handler)
        {
            lock (sync)
                return handlers.Contains(handler);
        }

        /// <summary>
        /// Ends the script if its main part has returned and it left nothing to wait for.
        /// </summary>
        private void EndIfIdle()
        {
            bool idle;

            lock (sync)
                idle = mainReturned && handlers.Count == 0 && timers.Count == 0;

            if (idle)
                End(ScriptStatus.Finished, null);
        }

        /// <summary>
        /// Says how the script ended, unless something already has, and stops whatever of it is still going.
        /// </summary>
        private void End(ScriptStatus ended, string why)
        {
            lock (sync)
            {
                if (status != ScriptStatus.Running)
                    return;

                status = ended;
                error = why;
            }

            stop.Cancel();
        }

        private string Describe(Exception e)
        {
            switch (e)
            {
                case LuaRuntimeException:
                case LuaCompileException:
                    return e.Message.StartsWith(LibraryPrefix, StringComparison.Ordinal) ? e.Message.Substring(LibraryPrefix.Length) : e.Message;

                case IOException:
                case UnauthorizedAccessException:
                    return $"The file couldn't be read: {e.Message}";

                default:
                    return $"{e.GetType().Name}: {e.Message}";
            }
        }

        /// <param name="Arguments">What the event carries.</param>
        /// <param name="Function">What to call, for a timer's turn, or null for an event: the script's handlers for it are called.</param>
        /// <param name="Answered">Told what the first handler to return something returned, or null once all are done and none has.</param>
        /// <param name="Withdrawn">Cancelled when the call is no longer wanted.</param>
        private readonly record struct PendingEvent(string Name, LuaTable Arguments, LuaFunction Function, Action<LuaValue[]> Answered, CancellationToken Withdrawn);

        /// <summary>
        /// A function the script has set for an event. The same function may be set twice, and each is taken away on its own.
        /// </summary>
        private sealed class Handler
        {
            public Handler(string eventName, LuaFunction function)
            {
                EventName = eventName;
                Function = function;
            }

            public string EventName { get; }

            public LuaFunction Function { get; }
        }

        private sealed class Waiter
        {
            public Waiter(string eventName)
            {
                EventName = eventName;
            }

            public string EventName { get; }

            public TaskCompletionSource<LuaTable> Arrived { get; } = new TaskCompletionSource<LuaTable>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
}
