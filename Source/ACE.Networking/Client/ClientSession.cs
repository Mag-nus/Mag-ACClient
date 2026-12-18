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

        private readonly Channel<InboundMessage> messages = Channel.CreateUnbounded<InboundMessage>(new UnboundedChannelOptions { SingleWriter = true });
        private readonly TaskCompletionSource<CharacterList> characterList = new TaskCompletionSource<CharacterList>(Async);

        // What the request in hand is waiting for from the server, each made anew for each request.
        private volatile TaskCompletionSource<bool> serverReady = new TaskCompletionSource<bool>(Async);
        private volatile TaskCompletionSource<bool> playerDescription = new TaskCompletionSource<bool>(Async);
        private volatile TaskCompletionSource<bool> loggedOff;
        private volatile TaskCompletionSource<CharacterList> nextCharacterList;
        private volatile TaskCompletionSource<CharacterCreateResponse> characterCreated;
        private volatile TaskCompletionSource<bool> characterDeleted;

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
        private WorldPosition forcedPosition;
        private ObjectSequences ownSequences;

        // Where the client last told the server the character is, and whether it has yet said the character stands on the ground.
        private WorldPosition reportedPosition;
        private bool isGrounded;

        // Whether login complete has gone out in this world session, and whether the server is moving the character somewhere else.
        private volatile bool inWorld;
        private volatile bool teleporting;
        private volatile TaskCompletionSource<bool> teleportArrived;

        // Counts world sessions, so that a report scheduled in one isn't sent in the next.
        private int worldSession;

        private Task pump = Task.CompletedTask;
        private int started;
        private int enteringWorld;
        private int leavingWorld;
        private int characterRequest;
        private uint gameActionSequence;

        /// <param name="logger">
        /// Where to log.
        /// The messages don't name the account, so each session wants a logger of its own.
        /// By default, one named after the account, from ACE's process-wide <see cref="LogManager"/>.
        /// </param>
        public ClientSession(ClientSessionOptions options, TimeProvider timeProvider = null, ILogger logger = null)
        {
            this.options = options ?? throw new ArgumentNullException(nameof(options));
            this.timeProvider = timeProvider ?? TimeProvider.System;

            if (options.Connection == null)
                throw new ArgumentException("Connection options are required.", nameof(options));

            this.logger = logger ?? LogManager.GetLogger(options.Connection.Account);
            startTimestamp = this.timeProvider.GetTimestamp();
            Connection = new ClientConnection(options.Connection, this.timeProvider, this.logger);
        }

        /// <summary>
        /// Where the session and its connection log.
        /// </summary>
        public ILogger Logger => logger;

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
        /// Whether the server is teleporting the character, and the client hasn't yet reported that it has arrived.
        /// The retail client shows its portal animation meanwhile.
        /// </summary>
        public bool IsTeleporting => teleporting;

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
                throw new InvalidOperationException("Entering the world needs a session that is at character selection.");

            State = ClientSessionState.EnteringWorld;
            SessionLog.EnteringWorld(logger, NameOf(characterId), characterId);

            var ready = serverReady = new TaskCompletionSource<bool>(Async);
            var described = playerDescription = new TaskCompletionSource<bool>(Async);

            using (var timeout = new CancellationTokenSource(options.EnterWorldTimeout, timeProvider))
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token))
            {
                try
                {
                    SendOpcode(GameMessageOpcode.CharacterEnterWorldRequest, GameMessageGroup.LoginQueue);
                    await ready.Task.WaitAsync(linked.Token).ConfigureAwait(false);

                    // retail: actions are numbered from 1 again in each world session (Proto_UI::SetEventCounter)
                    gameActionSequence = 0;
                    CharacterId = characterId;

                    // The server numbers the character's events from 1 again too, and they wait for the character's object.
                    physics.Reset();
                    events.Reset(characterId);
                    carried.Start(characterId);
                    movementStateSent = false;
                    worldQueriesSent = false;
                    isGrounded = false;
                    Interlocked.Increment(ref worldSession);

                    Span<byte> message = stackalloc byte[LoginMessages.MaxLength];
                    var length = LoginMessages.WriteEnterWorld(message, characterId, Characters.AccountName);
                    Connection.Send(message.Slice(0, length), GameMessageGroup.LoginQueue);

                    // retail: the allegiance panel asks as soon as the game's interface is up, 0.4 to 2.4 s after enter world in captures.
                    // It is the first action of the world session (gmAllegianceUI::PostInit).
                    SendGameAction(GameActionType.AllegianceUpdateRequest, AllegianceUpdatesOn);

                    await described.Task.WaitAsync(linked.Token).ConfigureAwait(false);
                    await Task.Delay(options.LoginCompleteDelay, timeProvider, linked.Token).ConfigureAwait(false);

                    // retail: when its portal animation ends the client reports in if the character and all it carries have arrived.
                    // Otherwise it reports in as soon as they have (CPlayerSystem::SendLoginCompleteNotification).
                    var arrived = carried.WhenAllArrivedAsync();
                    if (!arrived.IsCompleted)
                        SessionLog.WaitingForCarriedObjects(logger, carried.CountMissing());

                    await arrived.WaitAsync(linked.Token).ConfigureAwait(false);

                    SendGameAction(GameActionType.LoginComplete);
                    inWorld = true;
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    var missing = carried.CountMissing();
                    var detail = described.Task.IsCompletedSuccessfully && missing > 0 ? $" {missing} of the objects the character carries never arrived." : "";

                    BackToCharacterSelect();
                    throw new TimeoutException($"Entering the world took longer than {options.EnterWorldTimeout.TotalSeconds:F0} seconds.{detail}");
                }
                catch
                {
                    // The server said no, or the caller gave up: the session can try again, with this character or another.
                    BackToCharacterSelect();
                    throw;
                }
                finally
                {
                    // The lists and the objects seen are only needed up to here.
                    carried.Stop();
                }
            }

            State = ClientSessionState.InWorld;
            SessionLog.InWorld(logger, NameOf(characterId), characterId);
        }

        /// <summary>
        /// Takes the character out of the world and returns the account's characters, as the server lists them afterwards.
        /// The connection stays up, and the session can enter the world again.
        /// retail order: the log-off request, the server's word that the character is out, the character list.
        /// retail: CPlayerSystem::RequestLogOff, CPlayerSystem::ExecuteLogOff
        /// </summary>
        /// <exception cref="TimeoutException">It took longer than <see cref="ClientSessionOptions.LeaveWorldTimeout"/>.</exception>
        public async Task<CharacterList> LeaveWorldAsync(CancellationToken cancellationToken = default)
        {
            if (State != ClientSessionState.InWorld || Interlocked.Exchange(ref leavingWorld, 1) != 0)
                throw new InvalidOperationException("Leaving the world needs a session that is in the world.");

            State = ClientSessionState.LeavingWorld;
            SessionLog.LeavingWorld(logger);

            var answered = loggedOff = new TaskCompletionSource<bool>(Async);
            var listed = nextCharacterList = new TaskCompletionSource<CharacterList>(Async);

            try
            {
                using (var timeout = new CancellationTokenSource(options.LeaveWorldTimeout, timeProvider))
                using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token))
                {
                    try
                    {
                        Span<byte> message = stackalloc byte[8];
                        var length = LoginMessages.WriteLogOff(message, CharacterId);
                        Connection.Send(message.Slice(0, length), GameMessageGroup.LoginQueue);

                        await answered.Task.WaitAsync(linked.Token).ConfigureAwait(false);
                        await listed.Task.WaitAsync(linked.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                    {
                        throw new TimeoutException($"Leaving the world took longer than {options.LeaveWorldTimeout.TotalSeconds:F0} seconds.");
                    }
                }
            }
            catch
            {
                // The character is still in the world as far as the client knows.
                if (State == ClientSessionState.LeavingWorld)
                    State = ClientSessionState.InWorld;

                throw;
            }
            finally
            {
                Volatile.Write(ref leavingWorld, 0);
            }

            return Characters;
        }

        /// <summary>
        /// Creates a character on the account and returns it.
        /// It is then the last in <see cref="Characters"/>, as it is in the retail client's set of characters, though the list it shows is by name.
        /// retail: Proto_UI::SendCharGenResult, CPlayerSystem::Handle_CharGenVerificationResponse
        /// </summary>
        /// <exception cref="LoginRejectedException">The server refused, for example because the name is taken.</exception>
        /// <exception cref="TimeoutException">It took longer than <see cref="ClientSessionOptions.CharacterRequestTimeout"/>.</exception>
        public async Task<CharacterIdentity> CreateCharacterAsync(CharacterCreation creation, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(creation);

            if (State != ClientSessionState.CharacterSelect || Interlocked.Exchange(ref characterRequest, 1) != 0)
                throw new InvalidOperationException("Creating a character needs a session that is at character selection, with no other request under way.");

            try
            {
                var answered = characterCreated = new TaskCompletionSource<CharacterCreateResponse>(Async);
                Connection.Send(creation.Write(Characters.AccountName), GameMessageGroup.LoginQueue);

                var response = await WaitForCharacterRequestAsync(answered.Task, cancellationToken).ConfigureAwait(false);
                if (!response.IsCreated)
                    throw new LoginRejectedException($"The server didn't create the character: it answered {response.Code}.", response.Code);

                SessionLog.CharacterCreated(logger, response.Character.Id);
                return response.Character;
            }
            finally
            {
                Volatile.Write(ref characterRequest, 0);
            }
        }

        /// <summary>
        /// Marks one of the account's characters for deletion, and returns the account's characters as the server lists them afterwards.
        /// The server keeps the character for a while, in which it can be restored.
        /// retail: Proto_UI::SendDeleteCharacter, CPlayerSystem::Handle_CharacterDelete
        /// </summary>
        /// <exception cref="LoginRejectedException">The server refused.</exception>
        /// <exception cref="TimeoutException">It took longer than <see cref="ClientSessionOptions.CharacterRequestTimeout"/>.</exception>
        public async Task<CharacterList> DeleteCharacterAsync(uint characterId, CancellationToken cancellationToken = default)
        {
            if (State != ClientSessionState.CharacterSelect || Interlocked.Exchange(ref characterRequest, 1) != 0)
                throw new InvalidOperationException("Deleting a character needs a session that is at character selection, with no other request under way.");

            try
            {
                // The request names the character by its place in the list the server sent.
                var slot = -1;
                for (var i = 0; i < Characters.Characters.Count; i++)
                {
                    if (Characters.Characters[i].Id == characterId)
                        slot = i;
                }

                if (slot < 0)
                    throw new ArgumentException($"The account has no character {characterId:X8}.", nameof(characterId));

                var answered = characterDeleted = new TaskCompletionSource<bool>(Async);
                var listed = nextCharacterList = new TaskCompletionSource<CharacterList>(Async);

                Span<byte> message = stackalloc byte[LoginMessages.MaxLength];
                var length = LoginMessages.WriteDeleteCharacter(message, Characters.AccountName, (uint)slot);
                Connection.Send(message.Slice(0, length), GameMessageGroup.LoginQueue);

                await WaitForCharacterRequestAsync(answered.Task, cancellationToken).ConfigureAwait(false);
                var list = await WaitForCharacterRequestAsync(listed.Task, cancellationToken).ConfigureAwait(false);

                SessionLog.CharacterDeleted(logger, characterId);
                return list;
            }
            finally
            {
                Volatile.Write(ref characterRequest, 0);
            }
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
                            SessionLog.CarriedListNotRead(logger);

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
                        nextCharacterList?.TrySetResult(list);
                    }
                    break;

                // retail: CPlayerSystem::ExecuteLogOff
                case GameMessageOpcode.CharacterLogOff:
                    LeaveWorld();
                    loggedOff?.TrySetResult(true);
                    break;

                case GameMessageOpcode.CharacterCreateResponse:
                    if (CharacterCreateResponse.TryParse(data, out var response))
                    {
                        if (response.IsCreated && Characters != null)
                            Characters = Characters.With(response.Character);

                        characterCreated?.TrySetResult(response);
                    }
                    break;

                case GameMessageOpcode.CharacterDelete:
                    characterDeleted?.TrySetResult(true);
                    break;

                case GameMessageOpcode.PlayerTeleport:
                    if (inWorld)
                        BeginTeleport();
                    break;

                case GameMessageOpcode.Motion:
                    if (data.Length >= 14 && BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4)) == CharacterId)
                        FollowOwnMotion(data);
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
                    SessionLog.PatchOffered(logger);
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
        /// Takes a position update for the client's own character, which moves it only if the server forces a position or teleports it.
        /// </summary>
        private void FollowOwnPosition(ReadOnlySpan<byte> positionUpdate)
        {
            if (!PositionUpdate.TryParse(positionUpdate, out var update))
                return;

            OwnPositionChange change;

            lock (ownGate)
            {
                // retail: SmartBox::UnpackPositionEvent
                if (update.InstanceSequence != ownSequences.Instance)
                    return;

                change = OwnPositionRules.Apply(ref ownPosition, ref ownSequences, update);
                if (change == OwnPositionChange.Forced)
                    forcedPosition = ownPosition;
            }

            if (!inWorld)
                return;

            if (change == OwnPositionChange.Teleported)
                OnTeleported();
            else if (change == OwnPositionChange.Forced)
                OnPositionForced();
        }

        /// <summary>
        /// The server has put the character somewhere without a teleport.
        /// The client says where the character now is, as it does whenever that isn't where it last said.
        /// retail: SmartBox::BlipPlayer, CommandInterpreter::ShouldSendPositionEvent
        /// </summary>
        private void OnPositionForced()
        {
            WorldPosition position;
            ObjectSequences sequences;

            lock (ownGate)
            {
                if (ownPosition == reportedPosition)
                    return;

                position = ownPosition;
                sequences = ownSequences;
                reportedPosition = position;
            }

            Span<byte> message = stackalloc byte[MovementMessages.PositionReportLength];
            var length = MovementMessages.WritePositionReport(message, Interlocked.Increment(ref gameActionSequence), position, sequences, isGrounded);

            Connection.Queue(message.Slice(0, length), GameMessageGroup.WeenieQueue);
            sendsQueued = true;
        }

        /// <summary>
        /// Takes the sequences of a motion the server gives the character, which the client's own reports carry back.
        /// The motion itself isn't read.
        /// retail: CPhysics::SetObjectMovement
        /// </summary>
        private void FollowOwnMotion(ReadOnlySpan<byte> motion)
        {
            // The opcode, the object, then which creation of it, the motion's number, and the number of the server's last move of it.
            var instance = BinaryPrimitives.ReadUInt16LittleEndian(motion.Slice(8));
            var movement = BinaryPrimitives.ReadUInt16LittleEndian(motion.Slice(10));
            var serverControl = BinaryPrimitives.ReadUInt16LittleEndian(motion.Slice(12));

            lock (ownGate)
            {
                if (instance != ownSequences.Instance || !ObjectSequences.IsNewer(ownSequences.Movement, movement))
                    return;

                ownSequences = ownSequences with { Movement = movement };

                if (!ObjectSequences.IsNewer(serverControl, ownSequences.ServerControlledMove))
                    ownSequences = ownSequences with { ServerControlledMove = serverControl };
            }
        }

        /// <summary>
        /// The server has said it is about to move the character somewhere else.
        /// The retail client shows its portal animation from here, and reports in when it ends.
        /// retail: SmartBox::HandlePlayerTeleport, gmSmartBoxUI::UseTime
        /// </summary>
        private void BeginTeleport()
        {
            if (teleporting)
                return;

            teleporting = true;
            SessionLog.TeleportStarted(logger);

            var arrived = teleportArrived = new TaskCompletionSource<bool>(Async);
            _ = CompleteTeleportAsync(worldSession, arrived.Task);
        }

        /// <summary>
        /// The server has put the character somewhere else: a position with a newer teleport number.
        /// The retail client at once sends its movement state, and its position since that has changed.
        /// retail: SmartBox::TeleportPlayer, CommandInterpreter::PlayerTeleported, CommandInterpreter::ShouldSendPositionEvent
        /// </summary>
        private void OnTeleported()
        {
            // A server may move the character without saying so first.
            BeginTeleport();

            WorldPosition position;
            ObjectSequences sequences;
            bool report;

            lock (ownGate)
            {
                position = ownPosition;
                sequences = ownSequences;
                report = position != reportedPosition;
                reportedPosition = position;
            }

            Span<byte> message = stackalloc byte[MovementMessages.MoveToStateLength];
            var length = MovementMessages.WriteStandingStill(message, Interlocked.Increment(ref gameActionSequence), position, sequences, isGrounded);
            Connection.Queue(message.Slice(0, length), GameMessageGroup.WeenieQueue);

            if (report)
            {
                length = MovementMessages.WritePositionReport(message, Interlocked.Increment(ref gameActionSequence), position, sequences, isGrounded);
                Connection.Queue(message.Slice(0, length), GameMessageGroup.WeenieQueue);
            }

            sendsQueued = true;
            teleportArrived?.TrySetResult(true);
        }

        /// <summary>
        /// Reports that the character has arrived, <see cref="ClientSessionOptions.TeleportCompleteDelay"/> after the teleport began.
        /// If the new position comes later than that, the client reports as soon as it has it, where retail waits for its animation to come round.
        /// retail: gmSmartBoxUI::UseTime, CPlayerSystem::SendLoginCompleteNotification
        /// </summary>
        private async Task CompleteTeleportAsync(int session, Task arrived)
        {
            var began = timeProvider.GetTimestamp();

            try
            {
                await Task.Delay(options.TeleportCompleteDelay, timeProvider).ConfigureAwait(false);
                await arrived.ConfigureAwait(false);

                if (session != worldSession || !inWorld)
                    return;

                SendGameAction(GameActionType.LoginComplete);
                SessionLog.TeleportCompleted(logger, timeProvider.GetElapsedTime(began).TotalSeconds);
            }
            catch (OperationCanceledException)
            {
                // The character left the world first.
            }
            catch (InvalidOperationException)
            {
                // The connection closed first.
            }
            finally
            {
                if (session == worldSession)
                    teleporting = false;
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
                reportedPosition = position;
                isGrounded = true;
            }

            Span<byte> message = stackalloc byte[MovementMessages.PositionReportLength];
            var sequence = Interlocked.Increment(ref gameActionSequence);
            var length = MovementMessages.WritePositionReport(message, sequence, position, sequences, isGrounded: true);

            Connection.Send(message.Slice(0, length), GameMessageGroup.WeenieQueue);
        }

        /// <summary>
        /// Sends a MoveToState (0xF61C) game action from the graphical client's physics controller.
        /// </summary>
        public void SendMoveToState(
            ACE.Entity.Enum.HoldKey holdKey,
            ACE.Entity.Enum.MotionStance stance,
            ACE.Entity.Enum.MotionCommand forwardCommand,
            float forwardSpeed,
            ACE.Entity.Enum.MotionCommand sidestepCommand,
            float sidestepSpeed,
            ACE.Entity.Enum.MotionCommand turnCommand,
            float turnSpeed,
            WorldPosition position,
            bool grounded,
            bool isLongJump = false)
        {
            ObjectSequences sequences;
            lock (ownGate)
            {
                ownPosition = position;
                reportedPosition = position;
                isGrounded = grounded;
                sequences = ownSequences;
            }

            Span<byte> message = stackalloc byte[MovementMessages.MaxMoveToStateLength];
            var sequence = Interlocked.Increment(ref gameActionSequence);
            var length = MovementMessages.WriteMoveToState(
                message,
                sequence,
                holdKey,
                stance,
                forwardCommand,
                forwardSpeed,
                sidestepCommand,
                sidestepSpeed,
                turnCommand,
                turnSpeed,
                position,
                sequences,
                grounded,
                isLongJump);
            Connection.Send(message.Slice(0, length), GameMessageGroup.WeenieQueue);
        }

        /// <summary>
        /// Sends an AutonomousPosition (0xF753) game action from the graphical client's physics controller.
        /// </summary>
        public void SendAutonomousPosition(WorldPosition position, bool grounded)
        {
            ObjectSequences sequences;
            lock (ownGate)
            {
                ownPosition = position;
                reportedPosition = position;
                isGrounded = grounded;
                sequences = ownSequences;
            }

            Span<byte> message = stackalloc byte[MovementMessages.PositionReportLength];
            var sequence = Interlocked.Increment(ref gameActionSequence);
            var length = MovementMessages.WritePositionReport(message, sequence, position, sequences, grounded);
            Connection.Send(message.Slice(0, length), GameMessageGroup.WeenieQueue);
        }

        /// <summary>
        /// Sends a Jump (0xF61B) game action from the graphical client's physics controller.
        /// </summary>
        public void SendJump(float extent, System.Numerics.Vector3 velocity, WorldPosition position)
        {
            ObjectSequences sequences;
            lock (ownGate)
            {
                ownPosition = position;
                reportedPosition = position;
                isGrounded = false;
                sequences = ownSequences;
            }

            Span<byte> message = stackalloc byte[MovementMessages.JumpLength];
            var sequence = Interlocked.Increment(ref gameActionSequence);
            var length = MovementMessages.WriteJump(message, sequence, extent, velocity, position, sequences);
            Connection.Send(message.Slice(0, length), GameMessageGroup.WeenieQueue);
        }

        /// <summary>
        /// Reads the session's current authoritative own-character position, latest server forced position, and teleport/force sequences.
        /// </summary>
        public (WorldPosition Position, WorldPosition ForcedPosition, ushort TeleportSequence, ushort ForcePositionSequence) GetOwnPositionState()
        {
            lock (ownGate)
                return (ownPosition, forcedPosition, ownSequences.Teleport, ownSequences.ForcePosition);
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
            SessionLog.DatCheckAnswered(logger);
        }

        private void SendOpcode(GameMessageOpcode opcode, GameMessageGroup queue)
        {
            Span<byte> message = stackalloc byte[4];
            LoginMessages.WriteOpcode(message, opcode);
            Connection.Send(message, queue);
        }

        private void Reject(LoginRejectedException exception)
        {
            SessionLog.Rejected(logger, exception.Message);
            Fail(exception);
        }

        /// <summary>
        /// Waits for the server's answer to a request made at character selection.
        /// </summary>
        private async Task<T> WaitForCharacterRequestAsync<T>(Task<T> answer, CancellationToken cancellationToken)
        {
            using (var timeout = new CancellationTokenSource(options.CharacterRequestTimeout, timeProvider))
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token))
            {
                try
                {
                    return await answer.WaitAsync(linked.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    throw new TimeoutException($"The server didn't answer within {options.CharacterRequestTimeout.TotalSeconds:F0} seconds.");
                }
            }
        }

        /// <summary>
        /// The server has taken the character out of the world, asked to or not.
        /// retail: CPlayerSystem::ExecuteLogOff
        /// </summary>
        private void LeaveWorld()
        {
            if (State != ClientSessionState.InWorld && State != ClientSessionState.LeavingWorld)
                return;

            var asked = State == ClientSessionState.LeavingWorld;

            inWorld = false;
            teleporting = false;
            Interlocked.Increment(ref worldSession);
            teleportArrived?.TrySetCanceled();
            carried.Stop();

            CharacterId = 0;
            Volatile.Write(ref enteringWorld, 0);
            State = ClientSessionState.CharacterSelect;

            // A leave that was asked for returns the list that follows it, for the caller to log.
            if (!asked)
                SessionLog.TakenOutOfWorld(logger);
        }

        /// <summary>
        /// The name of one of the account's characters, for the log.
        /// </summary>
        private string NameOf(uint characterId)
        {
            foreach (var character in Characters.Characters)
            {
                if (character.Id == characterId)
                    return character.Name;
            }

            return "a character not on the account's list";
        }

        /// <summary>
        /// After a failed try at entering the world, lets the session try again if it is still connected.
        /// </summary>
        private void BackToCharacterSelect()
        {
            if (State != ClientSessionState.EnteringWorld)
                return;

            inWorld = false;
            State = ClientSessionState.CharacterSelect;
            Volatile.Write(ref enteringWorld, 0);
        }

        /// <summary>
        /// Ends whichever step of the login is still waiting.
        /// A step that already finished is not affected.
        /// </summary>
        private void Fail(Exception exception)
        {
            characterList.TrySetException(exception);
            carried.Fail(exception);

            // Nobody may be waiting on these, and an unobserved failure would be reported as an error later.
            _ = characterList.Task.Exception;

            FailRequest(serverReady, exception);
            FailRequest(playerDescription, exception);
            FailRequest(loggedOff, exception);
            FailRequest(nextCharacterList, exception);
            FailRequest(characterCreated, exception);
            FailRequest(characterDeleted, exception);
            teleportArrived?.TrySetCanceled();
        }

        private static void FailRequest<T>(TaskCompletionSource<T> request, Exception exception)
        {
            if (request == null)
                return;

            request.TrySetException(exception);
            _ = request.Task.Exception;
        }
    }
}
