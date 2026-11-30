using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client
{
    /// <summary>
    /// A login to a server, on top of a <see cref="ClientConnection"/>.
    /// It takes a client from connecting, through the character list, into the world, sending what the retail client sends at each step.<para />
    /// Every message from the server still reaches <see cref="Messages"/>, including the ones the session acts on itself.
    /// </summary>
    public sealed class ClientSession : IAsyncDisposable
    {
        private const TaskCreationOptions Async = TaskCreationOptions.RunContinuationsAsynchronously;

        private readonly ClientSessionOptions options;
        private readonly TimeProvider timeProvider;
        private readonly ILogger logger;
        private readonly string account;

        private readonly Channel<InboundMessage> messages = Channel.CreateUnbounded<InboundMessage>(new UnboundedChannelOptions { SingleWriter = true });
        private readonly TaskCompletionSource<CharacterList> characterList = new TaskCompletionSource<CharacterList>(Async);
        private readonly TaskCompletionSource<bool> serverReady = new TaskCompletionSource<bool>(Async);
        private readonly TaskCompletionSource<bool> playerDescription = new TaskCompletionSource<bool>(Async);

        private readonly GameEventOrderer events = new GameEventOrderer();
        private readonly CarriedObjectTracker carried = new CarriedObjectTracker();
        private readonly long startTimestamp;

        private Task pump = Task.CompletedTask;
        private int started;
        private int enteringWorld;
        private uint gameActionSequence;

        /// <param name="logger">
        /// Where to log.
        /// By default, ACE's process-wide <see cref="LogManager"/>.
        /// </param>
        public ClientSession(ClientSessionOptions options, TimeProvider timeProvider = null, ILogger logger = null)
        {
            this.options = options ?? throw new ArgumentNullException(nameof(options));
            this.timeProvider = timeProvider ?? TimeProvider.System;
            this.logger = logger ?? LogManager.GetLogger(typeof(ClientSession));

            if (options.Connection == null)
                throw new ArgumentException("Connection options are required.", nameof(options));

            account = options.Connection.Account;
            startTimestamp = this.timeProvider.GetTimestamp();
            Connection = new ClientConnection(options.Connection, this.timeProvider, this.logger);
        }

        public ClientConnection Connection { get; }

        public ClientSessionState State { get; private set; }

        /// <summary>
        /// The account's characters, once logged in.
        /// </summary>
        public CharacterList Characters { get; private set; }

        /// <summary>
        /// The server's name and connection counts, once it has sent them.
        /// </summary>
        public ServerInfo? Server { get; private set; }

        /// <summary>
        /// The character this session entered the world as, or 0.
        /// </summary>
        public uint CharacterId { get; private set; }

        /// <summary>
        /// Every message from the server.
        /// Game events come in the order the server numbered them, as the retail client handles them, even when the network delivered them out of
        /// order.
        /// Everything else comes in the order it was completed.
        /// It ends when the connection closes.
        /// Nothing limits how many can wait here, so keep reading.
        /// </summary>
        public ChannelReader<InboundMessage> Messages => messages.Reader;

        /// <summary>
        /// Game events held back because an earlier one, or the character's own object, hasn't arrived yet.
        /// </summary>
        public int HeldGameEvents => events.HeldCount;

        /// <summary>
        /// Game events dropped because a later one had already been delivered.
        /// </summary>
        public long DroppedGameEvents => events.DroppedCount;

        /// <summary>
        /// Connects, answers the server's dat check, and returns the account's characters.
        /// </summary>
        /// <exception cref="LoginRejectedException">The server refused the login, for example over a wrong password.</exception>
        /// <exception cref="ClientConnectionException">The server didn't answer, or the connection closed.</exception>
        public async Task<CharacterList> LogInAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref started, 1) != 0)
                throw new InvalidOperationException("The session has already been started.");

            State = ClientSessionState.LoggingIn;

            await Connection.ConnectAsync(cancellationToken).ConfigureAwait(false);
            pump = PumpAsync();

            Characters = await characterList.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            State = ClientSessionState.CharacterSelect;

            SessionLog.LoggedIn(logger, account, Characters.Characters.Count);
            return Characters;
        }

        /// <summary>
        /// Enters the world as one of the account's characters, and returns once the client has told the server it is in.
        /// retail order: enter-world request, the server's go-ahead, enter world, the character's description, login complete.
        /// Login complete waits for <see cref="ClientSessionOptions.LoginCompleteDelay"/>, and then for everything the character carries to arrive.
        /// </summary>
        /// <exception cref="LoginRejectedException">The server refused, for example because the character is already in the world.</exception>
        /// <exception cref="TimeoutException">It took longer than <see cref="ClientSessionOptions.EnterWorldTimeout"/>.</exception>
        public async Task EnterWorldAsync(uint characterId, CancellationToken cancellationToken = default)
        {
            if (State != ClientSessionState.CharacterSelect || Interlocked.Exchange(ref enteringWorld, 1) != 0)
                throw new InvalidOperationException("Entering the world needs a session that has logged in and hasn't entered yet.");

            State = ClientSessionState.EnteringWorld;
            SessionLog.EnteringWorld(logger, account, characterId);

            using (var timeout = new CancellationTokenSource(options.EnterWorldTimeout, timeProvider))
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token))
            {
                try
                {
                    SendOpcode(GameMessageOpcode.CharacterEnterWorldRequest, GameMessageGroup.LoginQueue);
                    await serverReady.Task.WaitAsync(linked.Token).ConfigureAwait(false);

                    // retail: actions are numbered from 1 again in each world session (Proto_UI::SetEventCounter)
                    gameActionSequence = 0;
                    CharacterId = characterId;

                    // The server numbers the character's events from 1 again too, and they wait for the character's object.
                    events.Reset(characterId);
                    carried.Start(characterId);

                    Span<byte> message = stackalloc byte[LoginMessages.MaxLength];
                    var length = LoginMessages.WriteEnterWorld(message, characterId, Characters.AccountName);
                    Connection.Send(message.Slice(0, length), GameMessageGroup.LoginQueue);

                    await playerDescription.Task.WaitAsync(linked.Token).ConfigureAwait(false);
                    await Task.Delay(options.LoginCompleteDelay, timeProvider, linked.Token).ConfigureAwait(false);

                    // retail: when its portal animation ends the client reports in if the character and all it carries have arrived.
                    // Otherwise it reports in as soon as they have (CPlayerSystem::SendLoginCompleteNotification).
                    var arrived = carried.WhenAllArrivedAsync();
                    if (!arrived.IsCompleted)
                        SessionLog.WaitingForCarriedObjects(logger, account, carried.CountMissing());

                    await arrived.WaitAsync(linked.Token).ConfigureAwait(false);

                    SendGameAction(GameActionType.LoginComplete);
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    var missing = carried.CountMissing();
                    var detail = playerDescription.Task.IsCompletedSuccessfully && missing > 0 ? $" {missing} of the objects the character carries never arrived." : "";

                    throw new TimeoutException($"Entering the world took longer than {options.EnterWorldTimeout.TotalSeconds:F0} seconds.{detail}");
                }
                finally
                {
                    // The lists and the objects seen are only needed up to here.
                    carried.Stop();
                }
            }

            State = ClientSessionState.InWorld;
            SessionLog.InWorld(logger, account, characterId);
        }

        /// <summary>
        /// Sends a game action, numbered as the next one in this world session.
        /// </summary>
        public void SendGameAction(GameActionType action, ReadOnlySpan<byte> arguments = default)
        {
            Span<byte> buffer = arguments.Length <= 500 ? stackalloc byte[512] : new byte[12 + arguments.Length];
            var length = LoginMessages.WriteGameAction(buffer, Interlocked.Increment(ref gameActionSequence), action, arguments);

            // retail: Proto_UI::SendToWeenie sends actions on queue 3
            Connection.Send(buffer.Slice(0, length), GameMessageGroup.WeenieQueue);
        }

        /// <summary>
        /// Logs off and closes the connection.
        /// </summary>
        public async ValueTask DisposeAsync()
        {
            await Connection.DisposeAsync().ConfigureAwait(false);
            await pump.ConfigureAwait(false);
        }

        /// <summary>
        /// Reads the connection's messages until it closes, acting on the ones that belong to the login.
        /// </summary>
        private async Task PumpAsync()
        {
            var ready = new List<InboundMessage>();

            await foreach (var arrived in Connection.Messages.ReadAllAsync().ConfigureAwait(false))
            {
                ready.Clear();
                events.Process(arrived, timeProvider.GetElapsedTime(startTimestamp).TotalSeconds, ready);

                foreach (var message in ready)
                {
                    if (!carried.Process(message))
                        SessionLog.CarriedListNotRead(logger, account);

                    try
                    {
                        Handle(message);
                    }
                    catch (InvalidOperationException)
                    {
                        // The connection closed between this message arriving and the answer to it being sent.
                    }

                    messages.Writer.TryWrite(message);
                }
            }

            var closed = await Connection.Completion.ConfigureAwait(false);
            Fail(new ClientConnectionException(closed));

            State = ClientSessionState.Closed;
            messages.Writer.TryComplete();
        }

        private void Handle(InboundMessage message)
        {
            var data = message.Data.Span;

            switch ((GameMessageOpcode)message.Opcode)
            {
                case GameMessageOpcode.CharacterList:
                    if (CharacterList.TryParse(data, out var list))
                    {
                        Characters = list;
                        characterList.TrySetResult(list);
                    }
                    break;

                case GameMessageOpcode.ServerName:
                    if (ServerInfo.TryParse(data, out var info))
                        Server = info;
                    break;

                case GameMessageOpcode.DDD_Interrogation:
                    AnswerDatCheck();
                    break;

                // retail: the client repeats the server's end-of-check message back (CLCache::UseTime)
                case GameMessageOpcode.DDD_EndDDD:
                    SendOpcode(GameMessageOpcode.DDD_EndDDD, GameMessageGroup.DatabaseQueue);
                    break;

                case GameMessageOpcode.DDD_BeginDDD:
                    SessionLog.PatchOffered(logger, account);
                    break;

                case GameMessageOpcode.CharacterEnterWorldServerReady:
                    serverReady.TrySetResult(true);
                    break;

                case GameMessageOpcode.GameEvent:
                    // The opcode, the character, the event's number, then which event it is.
                    if (data.Length >= 16 && BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12)) == (uint)GameEventType.PlayerDescription)
                        playerDescription.TrySetResult(true);
                    break;

                case GameMessageOpcode.CharacterError:
                    var code = data.Length >= 8 ? BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4)) : 0;
                    Reject(new LoginRejectedException($"The server reported character error {code}.", code));
                    break;

                case GameMessageOpcode.AccountBoot:
                    var reader = new MessageReader(data.Slice(4));
                    reader.TryReadString16(out var reason);
                    Reject(new LoginRejectedException($"The server closed the session{reason}."));
                    break;

                case GameMessageOpcode.AccountBanned:
                    Reject(new LoginRejectedException("The account is banned."));
                    break;
            }
        }

        private void AnswerDatCheck()
        {
            Span<byte> message = stackalloc byte[LoginMessages.MaxLength];
            var length = LoginMessages.WriteInterrogationResponse(message, options.Dats);

            // retail: the dat messages use queue 5 (CLCache::SetNetQueue)
            Connection.Send(message.Slice(0, length), GameMessageGroup.DatabaseQueue);
            SessionLog.DatCheckAnswered(logger, account);
        }

        private void SendOpcode(GameMessageOpcode opcode, GameMessageGroup queue)
        {
            Span<byte> message = stackalloc byte[4];
            LoginMessages.WriteOpcode(message, opcode);
            Connection.Send(message, queue);
        }

        private void Reject(LoginRejectedException exception)
        {
            SessionLog.Rejected(logger, account, exception.Message);
            Fail(exception);
        }

        /// <summary>
        /// Ends whichever step of the login is still waiting.
        /// A step that already finished is not affected.
        /// </summary>
        private void Fail(Exception exception)
        {
            characterList.TrySetException(exception);
            serverReady.TrySetException(exception);
            playerDescription.TrySetException(exception);
            carried.Fail(exception);

            // Nobody may be waiting on these, and an unobserved failure would be reported as an error later.
            _ = characterList.Task.Exception;
            _ = serverReady.Task.Exception;
            _ = playerDescription.Task.Exception;
        }
    }
}
