using System;
using System.Buffers.Binary;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Scripting;

namespace Mag_ACClient.Cli
{
    /// <summary>
    /// One session, from its first login until it ends.
    /// It logs in, enters the world as its character and stays there, running its script if it has one.
    /// When it loses its connection, or can't get in for a reason that may pass, it waits its turn and logs in again.
    /// It ends when it is asked to, or when the server refuses it outright.
    /// </summary>
    internal sealed class SessionRunner
    {
        // The server's character errors after which trying again makes sense: the server is busy, or still has the character from before.
        // The numbers are the retail client's, by ACE's names for them.
        private const uint AccountInUse = 0x01;
        private const uint ServerCrash1 = 0x04;
        private const uint ServerCrash2 = 0x08;
        private const uint CharacterInWorld = 0x0D;
        private const uint CharacterInWorldServer = 0x10;
        private const uint StartServerDown = 0x13;
        private const uint ServerFull = 0x15;

        private readonly Func<SessionSettings, GameClientOptions> createOptions;
        private readonly LoginGate gate;
        private readonly ILogger logger;
        private readonly ILogger scriptLogger;
        private readonly TimeProvider timeProvider;
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly CancellationTokenSource noMoreLogins = new CancellationTokenSource();

        // One script is stopped or started at a time, whether a login, a drop or /script asks for it.
        private readonly SemaphoreSlim scriptChange = new SemaphoreSlim(1, 1);
        private readonly Lock scriptGate = new Lock();

        // The client that is in the world, and what ends its stay there when a script asks for the character to leave.
        private GameClient inWorld;
        private TaskCompletionSource scriptLeft;
        private bool tracksTheWorld;
        private Script script;

        private volatile string characterName;
        private volatile int status;

        // How many times in a row the session has lost its connection or failed to get in. Only the running session's own loop uses it.
        private int failuresInARow;

        /// <param name="createOptions">Makes the options of the session's client, each time it logs in.</param>
        /// <param name="gate">Where it waits its turn to log in again. Its first login is whenever it is started.</param>
        /// <param name="logger">The session's own logger.</param>
        /// <param name="scriptLogger">Where its script prints, or null for the session's own.</param>
        public SessionRunner(SessionSettings settings, Func<SessionSettings, GameClientOptions> createOptions, LoginGate gate, ILogger logger,
            TimeProvider timeProvider = null, ILogger scriptLogger = null)
        {
            Settings = settings;
            this.createOptions = createOptions;
            this.gate = gate;
            this.logger = logger;
            this.scriptLogger = scriptLogger ?? logger;
            this.timeProvider = timeProvider ?? TimeProvider.System;
        }

        public SessionSettings Settings { get; }

        /// <summary>
        /// The character's name, once the server's list has said which one it is.
        /// </summary>
        public string CharacterName => characterName;

        public SessionStatus Status => (SessionStatus)status;

        /// <summary>
        /// The script the session is running or last ran, or null if it has had none since it was last told to run none.
        /// </summary>
        public Script Script
        {
            get
            {
                lock (scriptGate)
                    return script;
            }
        }

        /// <summary>
        /// Changes the session's script: the one that is running is stopped, and this one starts from its top, now if the character is in the world
        /// and otherwise when it next is.
        /// The file is read again each time, so the same file starts afresh.
        /// </summary>
        /// <param name="path">The script's file, or null for none.</param>
        public void SetScript(string path)
        {
            Settings.Script = path;
            _ = ChangeScriptAsync();
        }

        /// <summary>
        /// Asks the session to end: it leaves the world as the retail client does and closes its connection.
        /// One that hasn't started never does.
        /// </summary>
        public void LogOut()
        {
            noMoreLogins.Cancel();
            stop.Cancel();
        }

        /// <summary>
        /// Lets the session log in no more: one that is waiting to log in again ends, and one that is connected stays until it is logged out or
        /// loses its connection.
        /// </summary>
        public void StopLoggingIn()
        {
            noMoreLogins.Cancel();
        }

        /// <summary>
        /// Runs the session to its end, and returns how it ended: logged out, or failed.
        /// </summary>
        public async Task<SessionStatus> RunAsync()
        {
            try
            {
                while (!noMoreLogins.IsCancellationRequested && await RunOnceAsync().ConfigureAwait(false) && !noMoreLogins.IsCancellationRequested)
                {
                    status = (int)SessionStatus.WaitingToLogIn;

                    var wait = gate.TakeTurnAfterFailures(++failuresInARow);
                    logger.LogInformation("Logging in again in {Seconds:0.#} s", wait.TotalSeconds);

                    try
                    {
                        await Task.Delay(wait, timeProvider, noMoreLogins.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }
            }
            catch (Exception e)
            {
                logger.LogError(e, "The session ended on an error it didn't expect");
                status = (int)SessionStatus.Failed;
            }

            if (Status != SessionStatus.Failed)
                status = (int)SessionStatus.LoggedOut;

            logger.LogInformation("Session ended: {Status}", Status == SessionStatus.Failed ? "failed" : "logged out");
            return Status;
        }

        /// <summary>
        /// One login, and the stay in the world that follows it.
        /// Returns whether to log in again.
        /// </summary>
        private async Task<bool> RunOnceAsync()
        {
            status = (int)SessionStatus.LoggingIn;

            var options = createOptions(Settings);
            var client = new GameClient(options, timeProvider, logger);
            _ = ReadMessagesAsync(client);

            try
            {
                var characters = await client.LogInAsync(stop.Token).ConfigureAwait(false);

                // In: a later drop starts the waits over.
                failuresInARow = 0;

                // The retail client leaves from character selection by telling the server and closing the connection, which disposing the
                // client does.
                if (Settings.LoginOnly)
                {
                    logger.LogInformation("At character selection, which is as far as this session goes");
                    return false;
                }

                if (!TryChoose(characters, out var character, out var problem))
                {
                    logger.LogError("{Problem}", problem);
                    status = (int)SessionStatus.Failed;
                    return false;
                }

                characterName = character.Name;
                await client.EnterWorldAsync(character.Id, stop.Token).ConfigureAwait(false);

                status = (int)SessionStatus.InWorld;
                logger.LogInformation("In the world as {Character}", character.Name);

                var left = await StartScriptAsync(client, options.ObjectTracking == ObjectTracking.All).ConfigureAwait(false);

                // The connection says why it closed, in the session's log.
                var closed = client.Session.Connection.Completion;
                if (await Task.WhenAny(closed, left).WaitAsync(stop.Token).ConfigureAwait(false) == closed)
                    return true;

                logger.LogInformation("Its script logged the character out");
                await StopScriptAsync().ConfigureAwait(false);
                await LeaveWorldAsync(client).ConfigureAwait(false);
                return false;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                await StopScriptAsync().ConfigureAwait(false);
                await LeaveWorldAsync(client).ConfigureAwait(false);
                return false;
            }
            catch (LoginRejectedException e) when (!MayPass(e))
            {
                logger.LogError("The server refused: {Reason}", e.Message);
                status = (int)SessionStatus.Failed;
                return false;
            }
            catch (Exception e) when (e is LoginRejectedException || e is ClientConnectionException || e is TimeoutException || e is SocketException)
            {
                logger.LogWarning("Couldn't get into the world: {Reason}", e.Message);
                return true;
            }
            finally
            {
                await StopScriptAsync().ConfigureAwait(false);
                await client.DisposeAsync().ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Reads the server's messages: each goes to the script, and a question that the script doesn't answer is answered no.
        /// The client keeps each message for whoever reads them: unread, they pile up for as long as the session lasts.
        /// </summary>
        private async Task ReadMessagesAsync(GameClient client)
        {
            await foreach (var message in client.Messages.ReadAllAsync().ConfigureAwait(false))
            {
                var current = Script;
                if (current != null && current.OnMessage(message))
                    continue;

                // The opcode, the character, the event's number, then which event it is.
                var data = message.Data.Span;
                if (message.Opcode != (uint)GameMessageOpcode.GameEvent || data.Length < 16 ||
                    (GameEventType)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12)) != GameEventType.CharacterConfirmationRequest ||
                    !ConfirmationRequest.TryParse(data, out var request) || client.Session.State != ClientSessionState.InWorld)
                    continue;

                // Nobody is here to ask, and a question left open keeps the server waiting.
                client.Session.SendGameAction(GameActionType.ConfirmationResponse, ConfirmationMessages.Response(request.Type, request.ContextId, false));
                logger.LogInformation("Answered no to the server's question ({Type}): {Text}", request.Type, request.Text);
            }
        }

        /// <summary>
        /// Notes that the character is in the world and starts the session's script, if it has one.
        /// Returns what is done when a script asks for the character to leave the world.
        /// </summary>
        private async Task<Task> StartScriptAsync(GameClient client, bool tracksEverything)
        {
            await scriptChange.WaitAsync().ConfigureAwait(false);

            try
            {
                TaskCompletionSource left;

                lock (scriptGate)
                {
                    inWorld = client;
                    tracksTheWorld = tracksEverything;
                    left = scriptLeft = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                }

                if (Settings.Script != null)
                    Start(client, Settings.Script, left);

                return left.Task;
            }
            finally
            {
                scriptChange.Release();
            }
        }

        /// <summary>
        /// Stops the script, if one is running, because the character's stay in the world is over.
        /// </summary>
        private async Task StopScriptAsync()
        {
            await scriptChange.WaitAsync().ConfigureAwait(false);

            try
            {
                Script current;

                lock (scriptGate)
                {
                    inWorld = null;
                    current = script;
                }

                if (current != null)
                    await current.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                scriptChange.Release();
            }
        }

        /// <summary>
        /// Carries out a change of script.
        /// </summary>
        private async Task ChangeScriptAsync()
        {
            await scriptChange.WaitAsync().ConfigureAwait(false);

            try
            {
                Script current;
                GameClient client;
                TaskCompletionSource left;
                bool tracksEverything;

                lock (scriptGate)
                {
                    current = script;
                    client = inWorld;
                    left = scriptLeft;
                    tracksEverything = tracksTheWorld;
                }

                if (current != null)
                    await current.DisposeAsync().ConfigureAwait(false);

                var path = Settings.Script;

                if (path == null)
                {
                    lock (scriptGate)
                        script = null;
                }
                else if (client != null)
                {
                    if (!tracksEverything)
                        logger.LogWarning("The session logged in with no script, so it knows of nothing but its own character. Its script will see the rest when it next logs in.");

                    Start(client, path, left);
                }
            }
            catch (Exception e)
            {
                logger.LogError(e, "The script couldn't be changed");
            }
            finally
            {
                scriptChange.Release();
            }
        }

        private void Start(GameClient client, string path, TaskCompletionSource left)
        {
            var started = new Script(client, path, scriptLogger, timeProvider);

            lock (scriptGate)
                script = started;

            started.Start();

            _ = started.Completion.ContinueWith(_ =>
            {
                if (started.HasLoggedOut)
                    left.TrySetResult();
            }, TaskScheduler.Default);
        }

        /// <summary>
        /// Takes the character out of the world as the retail client does when its player quits, and waits for the server's answer.
        /// </summary>
        private async Task LeaveWorldAsync(GameClient client)
        {
            if (client.Session.State != ClientSessionState.InWorld)
                return;

            try
            {
                await client.LeaveWorldAsync().ConfigureAwait(false);
            }
            catch (Exception e) when (e is TimeoutException || e is ClientConnectionException || e is LoginRejectedException || e is InvalidOperationException)
            {
                logger.LogWarning("The server didn't see the character out: {Reason}", e.Message);
            }
        }

        private bool TryChoose(CharacterList characters, out CharacterIdentity character, out string problem)
        {
            character = default;
            problem = null;

            var list = characters.Characters;

            if (Settings.CharacterIndex is int index)
            {
                if (index < list.Count)
                {
                    character = list[index];
                    return true;
                }

                problem = $"The account has {list.Count} characters, so none is at place {index}.";
                return false;
            }

            foreach (var candidate in list)
            {
                // The server puts a plus sign before the name of an admin's character.
                if (string.Equals(candidate.Name, Settings.Character, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(candidate.Name.TrimStart('+'), Settings.Character, StringComparison.OrdinalIgnoreCase))
                {
                    character = candidate;
                    return true;
                }
            }

            problem = $"The account has no character named '{Settings.Character}'.";
            return false;
        }

        private static bool MayPass(LoginRejectedException refusal)
        {
            switch (refusal.ErrorCode)
            {
                case AccountInUse:
                case ServerCrash1:
                case ServerCrash2:
                case CharacterInWorld:
                case CharacterInWorldServer:
                case StartServerDown:
                case ServerFull:
                    return true;

                default:
                    return false;
            }
        }
    }
}
