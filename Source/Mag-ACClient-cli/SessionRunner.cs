using System;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using Mag_ACClient.Core;

namespace Mag_ACClient.Cli
{
    /// <summary>
    /// One session, from its first login until it ends.
    /// It logs in, enters the world as its character and stays there.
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
        private readonly TimeProvider timeProvider;
        private readonly CancellationTokenSource stop = new CancellationTokenSource();

        private volatile string characterName;
        private volatile int status;

        /// <param name="createOptions">Makes the options of the session's client, each time it logs in.</param>
        /// <param name="gate">Where it waits its turn to log in again. Its first login is whenever it is started.</param>
        /// <param name="logger">The session's own logger.</param>
        public SessionRunner(SessionSettings settings, Func<SessionSettings, GameClientOptions> createOptions, LoginGate gate, ILogger logger,
            TimeProvider timeProvider = null)
        {
            Settings = settings;
            this.createOptions = createOptions;
            this.gate = gate;
            this.logger = logger;
            this.timeProvider = timeProvider ?? TimeProvider.System;
        }

        public SessionSettings Settings { get; }

        /// <summary>
        /// The character's name, once the server's list has said which one it is.
        /// </summary>
        public string CharacterName => characterName;

        public SessionStatus Status => (SessionStatus)status;

        /// <summary>
        /// Asks the session to end: it leaves the world as the retail client does and closes its connection.
        /// One that hasn't started never does.
        /// </summary>
        public void LogOut()
        {
            stop.Cancel();
        }

        /// <summary>
        /// Runs the session to its end, and returns how it ended: logged out, or failed.
        /// </summary>
        public async Task<SessionStatus> RunAsync()
        {
            try
            {
                while (!stop.IsCancellationRequested && await RunOnceAsync().ConfigureAwait(false))
                {
                    status = (int)SessionStatus.WaitingToLogIn;

                    var wait = gate.TakeTurn(afterAFailure: true);
                    logger.LogInformation("Logging in again in {Seconds:0.#} s", wait.TotalSeconds);

                    try
                    {
                        await Task.Delay(wait, timeProvider, stop.Token).ConfigureAwait(false);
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

            var client = new GameClient(createOptions(Settings), timeProvider, logger);
            _ = DropMessagesAsync(client.Messages);

            try
            {
                var characters = await client.LogInAsync(stop.Token).ConfigureAwait(false);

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

                // The connection says why it closed, in the session's log.
                await client.Session.Connection.Completion.WaitAsync(stop.Token).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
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
                await client.DisposeAsync().ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Reads the server's messages and drops them.
        /// The client keeps each one for whoever reads them, and until scripts do, nobody does: unread, they pile up for as long as the session lasts.
        /// </summary>
        private static async Task DropMessagesAsync(ChannelReader<InboundMessage> messages)
        {
            await foreach (var message in messages.ReadAllAsync().ConfigureAwait(false))
            {
            }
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
