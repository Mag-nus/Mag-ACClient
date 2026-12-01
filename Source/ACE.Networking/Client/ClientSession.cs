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

        /// <summary>
        /// The argument of an allegiance request that asks for updates to be sent.
        /// </summary>
        private static ReadOnlySpan<byte> AllegianceUpdatesOn => new byte[] { 1, 0, 0, 0 };

        private readonly ClientSessionOptions options;
        private readonly TimeProvider timeProvider;
        private readonly ILogger logger;
        private readonly string account;

        private readonly Channel<InboundMessage> messages = Channel.CreateUnbounded<InboundMessage>(new UnboundedChannelOptions { SingleWriter = true });
        private readonly TaskCompletionSource<CharacterList> characterList = new TaskCompletionSource<CharacterList>(Async);
        private readonly TaskCompletionSource<bool> serverReady = new TaskCompletionSource<bool>(Async);
        private readonly TaskCompletionSource<bool> playerDescription = new TaskCompletionSource<bool>(Async);

        private readonly PhysicsMessageGate physics = new PhysicsMessageGate();
        private readonly GameEventOrderer events = new GameEventOrderer();
        private readonly CarriedObjectTracker carried = new CarriedObjectTracker();
        private readonly long startTimestamp;

        // What the client has sent of its own accord in this world session.
        private volatile bool movementStateSent;
        private volatile bool worldQueriesSent;

        // Whether handling the messages that just arrived has queued something to send.
        private bool sendsQueued;

        // Where the server last put the character, and the sequences the client's own reports carry back.
        private readonly Lock ownGate = new Lock();
        private WorldPosition ownPosition;
        private ObjectSequences ownSequences;

        // Counts world sessions, so that a report scheduled in one isn't sent in the next.
        private int worldSession;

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
        /// Messages about objects held back because the server hasn't yet said which object is the player's.
        /// </summary>
        public int HeldPhysicsMessages => physics.HeldCount;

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

            // The pump runs from the start, so that the session's messages end with the connection even if it never connects.
            pump = PumpAsync();
            await Connection.ConnectAsync(cancellationToken).ConfigureAwait(false);

            Characters = await characterList.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            State = ClientSessionState.CharacterSelect;

            SessionLog.LoggedIn(logger, account, Characters.Characters.Count);
            return Characters;
        }

        /// <summary>
        /// Enters the world as one of the account's characters, and returns once the client has told the server it is in.
        /// retail order: enter-world request, the server's go-ahead, enter world, the character's description, login complete.
        /// Login complete waits for <see cref="ClientSessionOptions.LoginCompleteDelay"/>, and then for everything the character carries to arrive.
        /// <para />
        /// On the way the client sends what the retail client sends of its own accord: an allegiance request after enter world, its movement state
        /// when the character's object arrives, a house query and a second allegiance request when the description does, and its position
        /// <see cref="ClientSessionOptions.PositionReportDelay"/> after the movement state.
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
                    physics.Reset();
                    events.Reset(characterId);
                    carried.Start(characterId);
                    movementStateSent = false;
                    worldQueriesSent = false;
                    Interlocked.Increment(ref worldSession);

                    Span<byte> message = stackalloc byte[LoginMessages.MaxLength];
                    var length = LoginMessages.WriteEnterWorld(message, characterId, Characters.AccountName);
                    Connection.Send(message.Slice(0, length), GameMessageGroup.LoginQueue);

                    // retail: the allegiance panel asks as soon as the game's interface is up, 0.4 to 2.4 s after enter world in captures.
                    // It is the first action of the world session (gmAllegianceUI::PostInit).
                    SendGameAction(GameActionType.AllegianceUpdateRequest, AllegianceUpdatesOn);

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

            // A session that was never started has no pump to end its messages.
            messages.Writer.TryComplete();
        }

        /// <summary>
        /// Reads the connection's messages until it closes, acting on the ones that belong to the login.
        /// </summary>
        private async Task PumpAsync()
        {
            var released = new List<InboundMessage>();
            var ready = new List<InboundMessage>();

            await foreach (var arrived in Connection.Messages.ReadAllAsync().ConfigureAwait(false))
            {
                // Messages about objects wait for the player to be named, and then game events wait for their turn.
                released.Clear();
                physics.Process(arrived, released);

                var now = timeProvider.GetElapsedTime(startTimestamp).TotalSeconds;

                foreach (var passed in released)
                {
                    ready.Clear();
                    events.Process(passed, now, ready);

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

                // What handling these messages queued goes out together, as what the retail client queues in one frame does.
                if (sendsQueued)
                {
                    sendsQueued = false;
                    Connection.Flush();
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

                case GameMessageOpcode.ObjectCreate:
                    if (!movementStateSent && data.Length >= 8 && BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4)) == CharacterId)
                        SendMovementState(data);
                    break;

                case GameMessageOpcode.UpdatePosition:
                    if (data.Length >= 8 && BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4)) == CharacterId)
                        FollowOwnPosition(data);
                    break;

                case GameMessageOpcode.GameEvent:
                    // The opcode, the character, the event's number, then which event it is.
                    if (data.Length >= 16 && BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12)) == (uint)GameEventType.PlayerDescription)
                    {
                        playerDescription.TrySetResult(true);
                        SendWorldQueries();
                    }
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

        /// <summary>
        /// Reports the character's movement state once its own object has arrived: standing still, where the server put it.
        /// retail: CommandInterpreter::SendMovementEvent
        /// </summary>
        private void SendMovementState(ReadOnlySpan<byte> objectCreate)
        {
            if (!ObjectCreate.TryParse(objectCreate, out var self) || (self.Physics.Flags & ACE.Entity.Enum.PhysicsDescriptionFlag.Position) == 0)
                return;

            movementStateSent = true;

            Span<byte> message = stackalloc byte[MovementMessages.MoveToStateLength];
            var sequence = Interlocked.Increment(ref gameActionSequence);
            var length = MovementMessages.WriteStandingStill(message, sequence, self.Physics.Position, self.Physics.Sequences, isGrounded: false);

            Connection.Queue(message.Slice(0, length), GameMessageGroup.WeenieQueue);
            sendsQueued = true;

            lock (ownGate)
            {
                ownPosition = self.Physics.Position;
                ownSequences = self.Physics.Sequences;
            }

            _ = ReportPositionLaterAsync(worldSession);
        }

        /// <summary>
        /// Takes a move of the character by the server, so that the client's own reports say where the server put it.
        /// </summary>
        private void FollowOwnPosition(ReadOnlySpan<byte> positionUpdate)
        {
            if (!PositionUpdate.TryParse(positionUpdate, out var update))
                return;

            lock (ownGate)
            {
                // retail: SmartBox::UnpackPositionEvent, SmartBox::HandleReceivedPosition
                if (update.InstanceSequence != ownSequences.Instance || !ObjectSequences.IsNewer(ownSequences.Position, update.PositionSequence))
                    return;

                if (ObjectSequences.IsNewer(update.TeleportSequence, ownSequences.Teleport))
                    return;

                ownPosition = update.Position;
                ownSequences = ownSequences with
                {
                    Position = update.PositionSequence,
                    Teleport = update.TeleportSequence,
                    ForcePosition = update.ForcePositionSequence,
                };
            }
        }

        /// <summary>
        /// Reports the character's position, standing on the ground, some time after its movement state.
        /// It stands in for the moment the retail client's physics first finds ground under the character.
        /// The character doesn't move after that, so, like a retail client standing still, the client sends no more reports.
        /// retail: CommandInterpreter::ShouldSendPositionEvent, CommandInterpreter::SendPositionEvent
        /// </summary>
        private async Task ReportPositionLaterAsync(int session)
        {
            await Task.Delay(options.PositionReportDelay, timeProvider).ConfigureAwait(false);

            if (session != worldSession)
                return;

            try
            {
                SendPositionReport();
            }
            catch (InvalidOperationException)
            {
                // The connection closed while the report was waiting.
            }
        }

        private void SendPositionReport()
        {
            WorldPosition position;
            ObjectSequences sequences;

            lock (ownGate)
            {
                position = ownPosition;
                sequences = ownSequences;
            }

            Span<byte> message = stackalloc byte[MovementMessages.PositionReportLength];
            var sequence = Interlocked.Increment(ref gameActionSequence);
            var length = MovementMessages.WritePositionReport(message, sequence, position, sequences, isGrounded: true);

            Connection.Send(message.Slice(0, length), GameMessageGroup.WeenieQueue);
        }

        /// <summary>
        /// Asks about the character's house and allegiance once its description has arrived, as the retail client's interface does.
        /// retail: CPlayerSystem::InitializePlayer, gmAllegianceUI::RecvNotice_PlayerDescReceived
        /// </summary>
        private void SendWorldQueries()
        {
            if (worldQueriesSent)
                return;

            worldQueriesSent = true;
            QueueGameAction(GameActionType.HouseQuery, default);
            QueueGameAction(GameActionType.AllegianceUpdateRequest, AllegianceUpdatesOn);
        }

        private void QueueGameAction(GameActionType action, ReadOnlySpan<byte> arguments)
        {
            Span<byte> buffer = stackalloc byte[32];
            var length = LoginMessages.WriteGameAction(buffer, Interlocked.Increment(ref gameActionSequence), action, arguments);

            Connection.Queue(buffer.Slice(0, length), GameMessageGroup.WeenieQueue);
            sendsQueued = true;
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
