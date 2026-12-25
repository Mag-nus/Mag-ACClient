using System;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using ACE.Networking.Client;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;

using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Scripting;

namespace Mag_ACClient.Cli
{
    /// <summary>
    /// One session, from its first login until it ends.
    /// It logs in, enters the world as its character and stays there, running its script if it has one.
    /// Without a character its script runs at the character list, and may have one character after another enter the world.
    /// When it loses its connection, or can't get in for a reason that may pass, it waits its turn and logs in again.
    /// It ends when it is asked to, or when the server refuses it outright.
    /// </summary>
    internal sealed class SessionRunner
    {
        private readonly Func<SessionSettings, GameClientOptions> createOptions;
        private readonly LoginGate gate;
        private readonly ILogger logger;
        private readonly ILogger scriptLogger;
        private readonly TimeProvider timeProvider;
        private readonly ScriptTeam team;
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly CancellationTokenSource noMoreLogins = new CancellationTokenSource();

        // One script is stopped or started at a time, whether a login, a drop or /script asks for it.
        private readonly SemaphoreSlim scriptChange = new SemaphoreSlim(1, 1);
        private readonly Lock scriptGate = new Lock();

        // The client that a script can run in, and what ends the session when a script logs it out.
        private GameClient active;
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
        /// <param name="team">What the scripts of all sessions share, or null for a session on its own.</param>
        public SessionRunner(SessionSettings settings, Func<SessionSettings, GameClientOptions> createOptions, LoginGate gate, ILogger logger,
            TimeProvider timeProvider = null, ILogger scriptLogger = null, ScriptTeam team = null)
        {
            Settings = settings;
            this.createOptions = createOptions;
            this.gate = gate;
            this.logger = logger;
            this.scriptLogger = scriptLogger ?? logger;
            this.timeProvider = timeProvider ?? TimeProvider.System;
            this.team = team;
        }

        public SessionSettings Settings { get; }

        /// <summary>
        /// The character's name, once the server's list has said which one it is.
        /// For a session that began at the character list it is the one in the world now, or null.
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
        /// Changes the session's script: the one that is running is stopped, and this one starts from its top, now if the session is where its script
        /// starts and otherwise when it next is.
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

            GameClient client = null;
            client = new GameClient(options, timeProvider, logger, message => OnMessage(client, message));

            try
            {
                var characters = await client.LogInAsync(stop.Token).ConfigureAwait(false);

                // In: a later drop starts the waits over.
                failuresInARow = 0;

                if (Settings.BeginsAtCharacterList)
                {
                    status = (int)SessionStatus.AtCharacterList;
                    client.StateChanged += state => FollowCharacters(client, state);
                }
                else
                {
                    if (!CharacterChoice.TryFind(characters.Characters, Settings.Character, Settings.CharacterIndex, out var character, out var problem))
                    {
                        logger.LogError("{Problem}", problem);
                        status = (int)SessionStatus.Failed;
                        return false;
                    }

                    characterName = character.Name;
                    await client.EnterWorldAsync(character.Id, stop.Token).ConfigureAwait(false);

                    status = (int)SessionStatus.InWorld;
                }

                var left = await StartScriptAsync(client, options.ObjectTracking == ObjectTracking.All).ConfigureAwait(false);

                // The connection says why it closed, in the session's log.
                var closed = client.Session.Connection.Completion;
                if (await Task.WhenAny(closed, left).WaitAsync(stop.Token).ConfigureAwait(false) == closed)
                    return true;

                logger.LogInformation(Script?.HasLoggedOut == true ? "Its script logged the character out" : "Its script is over, and no character is in the world");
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
            catch (LoginRejectedException e) when (!e.MayPass)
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
        /// Notes which character is in the world, for a session whose script decides that.
        /// </summary>
        private void FollowCharacters(GameClient client, ClientSessionState state)
        {
            switch (state)
            {
                case ClientSessionState.InWorld:
                    characterName = client.CurrentCharacter?.Name;
                    status = (int)SessionStatus.InWorld;
                    break;

                case ClientSessionState.CharacterSelect:
                    characterName = null;
                    status = (int)SessionStatus.AtCharacterList;
                    break;
            }
        }

        /// <summary>
        /// Takes each of the server's messages: it goes to the script, and a question that the script doesn't answer is answered no.
        /// </summary>
        private void OnMessage(GameClient client, ArrivedMessage message)
        {
            var current = Script;
            if (current != null && current.OnMessage(message))
                return;

            if (message.TryReadEvent(out GameEventCharacterConfirmationRequest request))
                AnswerNo(client, request);
        }

        /// <summary>
        /// Answers no to a question from the server that no script answered.
        /// Nobody is here to ask, and a question left open keeps the server waiting.
        /// </summary>
        private void AnswerNo(GameClient client, in GameEventCharacterConfirmationRequest request)
        {
            if (client.Session.State != ClientSessionState.InWorld)
                return;

            client.Session.SendAction(new GameActionConfirmationResponse(request.Type, request.ContextId, Accepted: false));
            logger.LogInformation("Answered no to the server's question ({Type}): {Text}", request.Type, request.Text);
        }

        /// <summary>
        /// Notes that the client is where the session's script runs, in the world or at the character list, and starts the script, if it has one.
        /// Returns what is done when a script logs the session out.
        /// </summary>
        private async Task<Task> StartScriptAsync(GameClient client, bool tracksEverything)
        {
            await scriptChange.WaitAsync().ConfigureAwait(false);

            try
            {
                TaskCompletionSource left;

                lock (scriptGate)
                {
                    active = client;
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
        /// Stops the script, if one is running, because the session is over or its character has to leave.
        /// </summary>
        private async Task StopScriptAsync()
        {
            await scriptChange.WaitAsync().ConfigureAwait(false);

            try
            {
                Script current;

                lock (scriptGate)
                {
                    active = null;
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
                    client = active;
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
            var started = new Script(client, path, scriptLogger, timeProvider, team);
            started.QuestionLeft = request => AnswerNo(client, request);

            lock (scriptGate)
                script = started;

            started.Start();

            _ = started.Completion.ContinueWith(_ =>
            {
                // At the character list there is nothing left to do once the script is over. In the world its character stays.
                if (started.HasLoggedOut || started.IsForAccount && started.Status != ScriptStatus.Stopped && client.Session.State == ClientSessionState.CharacterSelect)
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
    }
}
