using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Movement;

namespace Mag_ACClient.Core.Networking
{
    /// <summary>
    /// A login to a server, on top of a <see cref="ClientConnection"/>.
    /// It takes a client from connecting, through the character list, into the world, sending what the retail client sends at each step.<para />
    /// Every message from the server also goes to the handler the session is given, including the ones the session acts on itself.<para />
    /// The messages are handled on the thread that receives them, with the connection locked.
    /// So everything the session sends goes through its <see cref="Outbox"/>, which says why.
    /// </summary>
    public sealed class ClientSession : IActionQueue, IAsyncDisposable
    {
        private const TaskCreationOptions Async = TaskCreationOptions.RunContinuationsAsynchronously;

        /// <summary>
        /// The client's language.
        /// retail: DBCache::GetLocalLanguage
        /// </summary>
        private const uint English = 1;

        private readonly ClientSessionOptions options;
        private readonly TimeProvider timeProvider;
        private readonly ILogger logger;

        private readonly ArrivedMessageHandler handler;
        private readonly Outbox outbox;
        private readonly TaskCompletionSource<GameMessageCharacterList> characterList = new TaskCompletionSource<GameMessageCharacterList>(Async);
        private readonly TaskCompletionSource<bool> serverNamed = new TaskCompletionSource<bool>(Async);

        // What the request in hand is waiting for from the server, each made anew for each request.
        private volatile TaskCompletionSource<bool> serverReady = new TaskCompletionSource<bool>(Async);
        private volatile TaskCompletionSource<bool> playerDescription = new TaskCompletionSource<bool>(Async);
        private volatile TaskCompletionSource<bool> loggedOff;
        private volatile TaskCompletionSource<GameMessageCharacterList> nextCharacterList;
        private volatile TaskCompletionSource<GameMessageCharacterCreateResponse> characterCreated;
        private volatile TaskCompletionSource<bool> characterDeleted;

        private readonly PhysicsMessageGate physics = new PhysicsMessageGate();
        private readonly GameEventOrderer events = new GameEventOrderer();
        private readonly CarriedObjectTracker carried = new CarriedObjectTracker();
        private readonly long startTimestamp;

        // The messages that go on after the one being handled: from the gate, and from the orderer. Only the handling of a message uses them.
        private readonly List<InboundMessage> released = new List<InboundMessage>();
        private readonly List<InboundMessage> ordered = new List<InboundMessage>();

        // How the character moves, and what the server is told of it.
        private readonly ICharacterMovement movement;

        // Whether the questions the retail client's interface asks on entering the world have been sent in this world session.
        private volatile bool worldQueriesSent;

        // Whether login complete has gone out in this world session, and whether the server is moving the character somewhere else.
        // only the thread that reads the server's messages has it
        private bool patchingDats;
        private volatile bool inWorld;
        private volatile bool teleporting;
        private volatile bool readyForLoginComplete;
        private volatile bool readyForTeleportComplete;
        private volatile TaskCompletionSource<bool> teleportArrived;
        private volatile TaskCompletionSource<bool> manualLoginComplete;
        private volatile TaskCompletionSource<bool> manualTeleportComplete;

        // Counts world sessions, so that a report scheduled in one isn't sent in the next.
        private int worldSession;

        private int started;
        private int enteringWorld;
        private int leavingWorld;
        private int characterRequest;

        /// <param name="handler">
        /// Given every message from the server, each after the session has acted on it.
        /// Game events come in the order the server numbered them, as the retail client handles them, even when the network delivered them out of
        /// order.
        /// Everything else comes in the order it was completed.
        /// </param>
        /// <param name="logger">
        /// Where to log.
        /// The messages don't name the account, so each session wants a logger of its own.
        /// By default, one named after the account, from ACE's process-wide <see cref="LogManager"/>.
        /// </param>
        public ClientSession(ClientSessionOptions options, ArrivedMessageHandler handler, TimeProvider timeProvider = null, ILogger logger = null)
            : this(options, handler, timeProvider, logger, createMovement: null)
        {
        }

        /// <param name="createMovement">
        /// Makes what moves the character.
        /// By default, the character stands where the server puts it.
        /// </param>
        internal ClientSession(ClientSessionOptions options, ArrivedMessageHandler handler, TimeProvider timeProvider, ILogger logger,
            Func<ClientSession, ICharacterMovement> createMovement)
        {
            this.options = options ?? throw new ArgumentNullException(nameof(options));
            this.handler = handler ?? throw new ArgumentNullException(nameof(handler));
            this.timeProvider = timeProvider ?? TimeProvider.System;

            if (options.Connection == null)
                throw new ArgumentException("Connection options are required.", nameof(options));

            this.logger = logger ?? LogManager.GetLogger(options.Connection.Account);
            startTimestamp = this.timeProvider.GetTimestamp();
            Connection = new ClientConnection(WithHandler(options.Connection, OnMessage), this.timeProvider, this.logger);
            outbox = new Outbox(Connection);
            movement = createMovement?.Invoke(this) ?? new StandingCharacter(this, this.timeProvider, options.PositionReportDelay);
            Completion = EndWithConnectionAsync();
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
        public GameMessageCharacterList? Characters { get; private set; }

        /// <summary>
        /// The server's name and connection counts, once it has sent them.
        /// </summary>
        public GameMessageServerName? Server { get; private set; }

        /// <summary>
        /// The character this session entered the world as, or 0.
        /// </summary>
        public uint CharacterId { get; private set; }

        /// <summary>
        /// The account's name as the server spells it, which the messages at character selection have to repeat exactly.
        /// </summary>
        internal string AccountName => Characters.GetValueOrDefault().AccountName;

        /// <summary>
        /// Completes when the session is over: the connection has closed, no more messages come, and whatever was waiting for the server has been told.
        /// </summary>
        public Task Completion { get; }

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

        // Whether the character has been sent into the world, which is when retail leaves character selection
        public bool HasSentEnterWorld => State == ClientSessionState.EnteringWorld && serverReady.Task.IsCompletedSuccessfully;

        public bool IsReadyForLoginComplete => readyForLoginComplete;

        public bool IsReadyForTeleportComplete => readyForTeleportComplete;

        /// <summary>
        /// Signals that the graphical portal tunnel / fade-in animation has completed and <c>GameActionLoginComplete</c>
        /// may now be sent (used when <see cref="ClientSessionOptions.ManualLoginCompleteNotification"/> is true).
        /// </summary>
        public void NotifyPortalAnimationComplete()
        {
            manualLoginComplete?.TrySetResult(true);
            manualTeleportComplete?.TrySetResult(true);
        }

        /// <summary>
        /// Raised when the server begins to teleport the character, while the message that says so is handled.
        /// </summary>
        internal event Action TeleportStarted;

        /// <summary>
        /// Raised when the client has reported that the character has arrived from a teleport.
        /// </summary>
        internal event Action TeleportCompleted;

        /// <summary>
        /// Connects, answers the server's dat check, and returns the account's characters.
        /// </summary>
        /// <exception cref="LoginRejectedException">The server refused the login, for example over a wrong password.</exception>
        /// <exception cref="ClientConnectionException">The server didn't answer, or the connection closed.</exception>
        public async Task<GameMessageCharacterList> LogInAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref started, 1) != 0)
                throw new InvalidOperationException("The session has already been started.");

            State = ClientSessionState.LoggingIn;

            await Connection.ConnectAsync(cancellationToken).ConfigureAwait(false);

            var characters = await characterList.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            State = ClientSessionState.CharacterSelect;
            return characters;
        }

        /// <summary>
        /// Enters the world as one of the account's characters, and returns once the client has told the server it is in.
        /// retail order: enter-world request, the server's go-ahead, enter world, the character's description, login complete.
        /// Login complete waits for <see cref="ClientSessionOptions.LoginCompleteDelay"/>, and then for everything the character carries to arrive.
        /// <para />
        /// On the way the client sends what the retail client sends of its own accord: an allegiance request after enter world, its movement state
        /// when the character's object arrives, a house query and a second allegiance request when the description does, and its position once the
        /// character stands on the ground.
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
                    ReturnToLogonServer();
                    Send(new GameMessageCharacterEnterWorldRequest());
                    await ready.Task.WaitAsync(linked.Token).ConfigureAwait(false);

                    CharacterId = characterId;

                    // The server numbers the character's events from 1 again too, and they wait for the character's object.
                    physics.Reset();
                    events.Reset(characterId);
                    carried.Start(characterId);
                    movement.EnterWorld(characterId);
                    worldQueriesSent = false;
                    readyForLoginComplete = false;
                    readyForTeleportComplete = false;
                    manualLoginComplete = options.ManualLoginCompleteNotification ? new TaskCompletionSource<bool>(Async) : null;
                    Interlocked.Increment(ref worldSession);

                    Send(new GameMessageCharacterEnterWorld(characterId, AccountName));
                    // retail: ClientNet::EnterWorld
                    Connection.EnterWorld();

                    // retail: the allegiance panel asks as soon as the game's interface is up, 0.4 to 2.4 s after enter world in captures.
                    // It is the first action of the world session (gmAllegianceUI::PostInit).
                    SendAction(new GameActionAllegianceUpdateRequest(PanelOpen: true));

                    await described.Task.WaitAsync(linked.Token).ConfigureAwait(false);
                    if (!options.ManualLoginCompleteNotification)
                        await Task.Delay(options.LoginCompleteDelay, timeProvider, linked.Token).ConfigureAwait(false);

                    // retail: when its portal animation ends the client reports in if the character and all it carries have arrived.
                    // Otherwise it reports in as soon as they have (CPlayerSystem::SendLoginCompleteNotification).
                    var arrived = carried.WhenAllArrivedAsync();
                    if (!arrived.IsCompleted)
                        SessionLog.WaitingForCarriedObjects(logger, carried.CountMissing());

                    await arrived.WaitAsync(linked.Token).ConfigureAwait(false);

                    readyForLoginComplete = true;
                    if (options.ManualLoginCompleteNotification && manualLoginComplete != null)
                        await manualLoginComplete.Task.WaitAsync(linked.Token).ConfigureAwait(false);

                    SendAction(new GameActionLoginComplete());
                    inWorld = true;
                    movement.CompleteEntry();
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
        public async Task<GameMessageCharacterList> LeaveWorldAsync(CancellationToken cancellationToken = default)
        {
            if (State != ClientSessionState.InWorld || Interlocked.Exchange(ref leavingWorld, 1) != 0)
                throw new InvalidOperationException("Leaving the world needs a session that is in the world.");

            State = ClientSessionState.LeavingWorld;
            SessionLog.LeavingWorld(logger);

            var answered = loggedOff = new TaskCompletionSource<bool>(Async);
            var listed = nextCharacterList = new TaskCompletionSource<GameMessageCharacterList>(Async);
            GameMessageCharacterList characters;

            try
            {
                using (var timeout = new CancellationTokenSource(options.LeaveWorldTimeout, timeProvider))
                using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token))
                {
                    try
                    {
                        Send(new GameMessageCharacterLogOffRequest(CharacterId));

                        await answered.Task.WaitAsync(linked.Token).ConfigureAwait(false);
                        characters = await listed.Task.WaitAsync(linked.Token).ConfigureAwait(false);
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

            return characters;
        }

        /// <summary>
        /// Creates a character on the account and returns it.
        /// It is then the last in <see cref="Characters"/>, as it is in the retail client's set of characters, though the list it shows is by name.
        /// retail: Proto_UI::SendCharGenResult, CPlayerSystem::Handle_CharGenVerificationResponse
        /// </summary>
        /// <exception cref="LoginRejectedException">The server refused, for example because the name is taken.</exception>
        /// <exception cref="TimeoutException">It took longer than <see cref="ClientSessionOptions.CharacterRequestTimeout"/>.</exception>
        public async Task<CharacterIdentity> CreateCharacterAsync(CharacterGenerationResult character, CancellationToken cancellationToken = default)
        {
            if (State != ClientSessionState.CharacterSelect || Interlocked.Exchange(ref characterRequest, 1) != 0)
                throw new InvalidOperationException("Creating a character needs a session that is at character selection, with no other request under way.");

            try
            {
                var answered = characterCreated = new TaskCompletionSource<GameMessageCharacterCreateResponse>(Async);
                Send(new GameMessageCharacterCreate(AccountName, character));

                var answer = await WaitForCharacterRequestAsync(answered.Task, cancellationToken).ConfigureAwait(false);
                if (answer.Character is not CharacterIdentity created)
                    throw new LoginRejectedException($"The server didn't create the character: it answered {answer.Response}.", (uint)answer.Response);

                SessionLog.CharacterCreated(logger, created.Id);
                return created;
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
        public async Task<GameMessageCharacterList> DeleteCharacterAsync(uint characterId, CancellationToken cancellationToken = default)
        {
            if (State != ClientSessionState.CharacterSelect || Interlocked.Exchange(ref characterRequest, 1) != 0)
                throw new InvalidOperationException("Deleting a character needs a session that is at character selection, with no other request under way.");

            try
            {
                // The request names the character by its place in the list the server sent.
                var characters = Characters.GetValueOrDefault().Characters;
                var slot = -1;

                for (var i = 0; i < characters.Count; i++)
                {
                    if (characters[i].Id == characterId)
                        slot = i;
                }

                if (slot < 0)
                    throw new ArgumentException($"The account has no character {characterId:X8}.", nameof(characterId));

                var answered = characterDeleted = new TaskCompletionSource<bool>(Async);
                var listed = nextCharacterList = new TaskCompletionSource<GameMessageCharacterList>(Async);

                Send(new GameMessageCharacterDeleteRequest(AccountName, (uint)slot));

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
        /// Optional zero-overhead observer invoked whenever a <c>GameAction</c> (0xF7B1) is queued for transmission.
        /// </summary>
        public Action<uint, ReadOnlySpan<byte>> OutboundActionObserver
        {
            get => outbox.OutboundActionObserver;
            set => outbox.OutboundActionObserver = value;
        }

        /// <summary>
        /// Optional observer of the messages: true with each one that is queued to go out, false with each one that is handled.
        /// </summary>
        public Action<bool, ReadOnlySpan<byte>> TrafficObserver
        {
            get => outbox.TrafficObserver;
            set => outbox.TrafficObserver = value;
        }

        /// <summary>
        /// Waits until the server has said its name, which it does right after it has first listed the characters, or until the time is up.
        /// </summary>
        internal async Task WaitForServerNameAsync(TimeSpan most, CancellationToken cancellationToken)
        {
            try
            {
                await serverNamed.Task.WaitAsync(most, timeProvider, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // It stays unnamed.
            }
        }

        /// <summary>
        /// Sends a game action, numbered as the next one in this world session.
        /// retail: Proto_UI::SendToWeenie
        /// </summary>
        public void SendAction<T>(in T action) where T : IGameAction<T>
        {
            outbox.AddAction(action);
            outbox.Flush();
        }

        /// <summary>
        /// Sends a message that isn't a game action, after what is already queued.
        /// </summary>
        public void Send<T>(in T message) where T : IGameMessage<T>
        {
            outbox.Send(message);
            outbox.Flush();
        }

        /// <summary>
        /// Queues a game action, to go out with the rest of what is queued at the next <see cref="FlushQueued"/>.
        /// What the retail client queues in one frame goes out together in the same way.
        /// </summary>
        internal void QueueAction<T>(in T action) where T : IGameAction<T>
        {
            outbox.AddAction(action);
        }

        /// <summary>
        /// Sends what has been queued, if anything has.
        /// </summary>
        internal void FlushQueued()
        {
            outbox.Flush();
        }

        void IActionQueue.QueueAction<T>(in T action)
        {
            QueueAction(action);
        }

        void IActionQueue.FlushQueued()
        {
            FlushQueued();
        }

        /// <summary>
        /// Logs off and closes the connection.
        /// </summary>
        public async ValueTask DisposeAsync()
        {
            await Connection.DisposeAsync().ConfigureAwait(false);
            await Completion.ConfigureAwait(false);
            movement.Dispose();
        }

        /// <summary>
        /// The caller's options, with where the messages go.
        /// </summary>
        internal static ClientConnectionOptions WithHandler(ClientConnectionOptions options, ClientMessageHandler messageHandler)
        {
            if (options.MessageHandler != null)
                throw new ArgumentException("The connection's messages go to the session, which hands them on.", nameof(options));

            return new ClientConnectionOptions
            {
                Host = options.Host,
                Port = options.Port,
                Account = options.Account,
                Password = options.Password,
                ClientVersion = options.ClientVersion,
                LocalPort = options.LocalPort,
                StepLocalPort = options.StepLocalPort,
                LocalAddress = options.LocalAddress,
                SimulatedPacketLoss = options.SimulatedPacketLoss,
                MessageHandler = messageHandler,
            };
        }

        /// <summary>
        /// Takes a message from the connection, which is locked until this returns, so it can't close meanwhile.
        /// Messages about objects wait for the player to be named, and then game events wait for their turn.
        /// </summary>
        private void OnMessage(GameMessageGroup queue, ReadOnlySpan<byte> data)
        {
            var message = new ArrivedMessage(queue, data);
            var now = timeProvider.GetElapsedTime(startTimestamp).TotalSeconds;

            released.Clear();

            if (physics.Process(message, released))
                PutInOrder(message, now);

            foreach (var held in released)
                PutInOrder(held, now);

            // What handling these messages queued goes out together, as what the retail client queues in one frame does.
            FlushQueued();
        }

        private void PutInOrder(ArrivedMessage message, double now)
        {
            ordered.Clear();

            if (events.Process(message, now, ordered))
                Take(message);

            foreach (var held in ordered)
                Take(held);
        }

        private void Take(ArrivedMessage message)
        {
            outbox.TrafficObserver?.Invoke(false, message.Data);

            if (!carried.Process(message))
                SessionLog.CarriedListNotRead(logger);

            Handle(message);

            // A server may move the character without saying so first.
            if (movement.Process(message) && inWorld)
            {
                BeginTeleport();
                teleportArrived?.TrySetResult(true);
            }

            handler(message);
        }

        /// <summary>
        /// Ends the session when the connection closes.
        /// No message is being handled by then, and none comes after.
        /// </summary>
        private async Task EndWithConnectionAsync()
        {
            var closed = await Connection.Completion.ConfigureAwait(false);

            if (closed.ErrorStringId != 0)
                SessionLog.ConnectionLostToAnError(logger, closed.Reason, closed.ErrorStringId, closed.ErrorTableId);
            else if (closed.Reason != DisconnectReason.LoggedOff)
                SessionLog.ConnectionLost(logger, closed.Reason);

            Fail(new ClientConnectionException(closed));
            movement.LeaveWorld();

            State = ClientSessionState.Closed;
        }

        private void Handle(ArrivedMessage message)
        {
            switch ((GameMessageOpcode)message.Opcode)
            {
                case GameMessageOpcode.CharacterList:
                    if (message.TryRead(out GameMessageCharacterList list))
                    {
                        Characters = list;
                        characterList.TrySetResult(list);
                        nextCharacterList?.TrySetResult(list);
                    }
                    break;

                // retail: CPlayerSystem::ExecuteLogOff
                case GameMessageOpcode.CharacterLogOff:
                    ReturnToLogonServer();
                    LeaveWorld();
                    loggedOff?.TrySetResult(true);
                    break;

                case GameMessageOpcode.CharacterCreateResponse:
                    if (message.TryRead(out GameMessageCharacterCreateResponse response))
                    {
                        // retail: 0xF643 is shared by CharacterCreateResponse and CharacterRestoreResponse.
                        // Replace in place if the character ID already exists (restore) instead of appending a duplicate.
                        if (response.Character is CharacterIdentity created && Characters is GameMessageCharacterList before)
                        {
                            var updated = new List<CharacterIdentity>(before.Characters);
                            var existingIndex = updated.FindIndex(c => c.Id == created.Id);
                            if (existingIndex >= 0)
                                updated[existingIndex] = created;
                            else
                                updated.Add(created);
                            Characters = before with { Characters = updated };
                        }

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

                case GameMessageOpcode.ServerName:
                    if (message.TryRead(out GameMessageServerName info))
                    {
                        Server = info;
                        serverNamed.TrySetResult(true);
                    }
                    break;

                case GameMessageOpcode.DDD_Interrogation:
                    patchingDats = false;
                    message.TryRead(out GameMessageDDDInterrogation interrogation);
                    AnswerDatCheck(interrogation.ProductId);
                    break;

                // retail: the client repeats the server's end-of-check message back only when no patch ran (CLCache::OnEndDDD);
                // after a patch it has sent its own already, and the server's is the answer
                case GameMessageOpcode.DDD_EndDDD:
                    if (!patchingDats)
                        Send(new GameMessageDDDEndDDD());
                    break;

                case GameMessageOpcode.DDD_BeginDDD:
                    patchingDats = options.PatchesDats;
                    if (options.PatchesDats)
                        SessionLog.DatPatchStarting(logger);
                    else
                        SessionLog.PatchOffered(logger);
                    break;

                case GameMessageOpcode.CharacterEnterWorldServerReady:
                    // retail: CPlayerSystem::Handle_Character__EnterGame_ServerReady, while it waits to log on
                    if (State == ClientSessionState.EnteringWorld)
                        ReturnToLogonServer();

                    serverReady.TrySetResult(true);
                    break;

                case GameMessageOpcode.GameEvent:
                    if (message.EventType() == GameEventType.PlayerDescription)
                    {
                        playerDescription.TrySetResult(true);
                        SendWorldQueries();
                    }
                    break;

                case GameMessageOpcode.CharacterError:
                    var code = message.FirstField();
                    Reject(new LoginRejectedException($"The server reported character error {code}.", code));
                    // retail: gmUIFlow::RecvNotice_CharacterError leaves for character selection, from the world too
                    LeaveWorld();
                    break;

                case GameMessageOpcode.AccountBoot:
                    message.TryRead(out GameMessageAccountBoot boot);
                    Reject(new LoginRejectedException($"The server closed the session{boot.Reason}."));
                    break;

                case GameMessageOpcode.AccountBanned:
                    Reject(new LoginRejectedException("The account is banned."));
                    break;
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
            readyForTeleportComplete = false;
            manualTeleportComplete = options.ManualLoginCompleteNotification ? new TaskCompletionSource<bool>(Async) : null;
            SessionLog.TeleportStarted(logger);

            var arrived = teleportArrived = new TaskCompletionSource<bool>(Async);
            _ = CompleteTeleportAsync(worldSession, arrived.Task);
            TeleportStarted?.Invoke();
        }

        /// <summary>
        /// Reports that the character has arrived, <see cref="ClientSessionOptions.TeleportCompleteDelay"/> after the teleport began
        /// (or when <see cref="NotifyPortalAnimationComplete"/> fires if <see cref="ClientSessionOptions.ManualLoginCompleteNotification"/> is enabled).
        /// retail: gmSmartBoxUI::UseTime, CPlayerSystem::SendLoginCompleteNotification
        /// </summary>
        private async Task CompleteTeleportAsync(int session, Task arrived)
        {
            var began = timeProvider.GetTimestamp();
            var hasArrived = false;

            try
            {
                if (options.ManualLoginCompleteNotification)
                {
                    await arrived.ConfigureAwait(false);
                    readyForTeleportComplete = true;
                    var gate = manualTeleportComplete;
                    if (gate != null)
                        await gate.Task.ConfigureAwait(false);
                }
                else
                {
                    await Task.Delay(options.TeleportCompleteDelay, timeProvider).ConfigureAwait(false);
                    await arrived.ConfigureAwait(false);
                }

                if (session != worldSession || !inWorld)
                    return;

                SendAction(new GameActionLoginComplete());
                SessionLog.TeleportCompleted(logger, timeProvider.GetElapsedTime(began).TotalSeconds);
                hasArrived = true;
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
                {
                    teleporting = false;
                    readyForTeleportComplete = false;
                }
            }

            if (hasArrived)
                TeleportCompleted?.Invoke();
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
            QueueAction(new GameActionHouseQuery());
            QueueAction(new GameActionAllegianceUpdateRequest(PanelOpen: true));
        }

        /// <summary>
        /// Answers the server's dat check with the iterations the client holds.
        /// Retail lists the portal, language and cell files, in that order, as captures show, and the high resolution one
        /// only when the server's product id asks for it.
        /// retail: CLCache::OnServerInterrogation
        /// </summary>
        private void AnswerDatCheck(uint productId)
        {
            var iterations = new List<DatIterationList> { options.Dats.Portal, options.Dats.Language, options.Dats.Cell };
            // retail: CLCache::LoadHighResDat, "HiFi" as the file type
            if ((productId & 4) != 0 && options.Dats.HighRes is { } highRes)
                iterations.Add(highRes);

            Send(new GameMessageDDDInterrogationResponse(English, iterations, Array.Empty<DatIterationList>(), Flags: 0));
            SessionLog.DatCheckAnswered(logger);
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
        /// Drops the world's servers and numbers the actions from 1 again. Retail does both before it asks to enter the world, on the server's
        /// go-ahead and on its answer to the log off.<para />
        /// retail: ClientNet::ExitWorldDisconnect, which calls Proto_UI::SetEventCounter
        /// </summary>
        private void ReturnToLogonServer()
        {
            Connection.LeaveWorld();
            outbox.RestartActions();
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
            manualLoginComplete?.TrySetCanceled();
            manualTeleportComplete?.TrySetCanceled();
            readyForLoginComplete = false;
            readyForTeleportComplete = false;
            movement.LeaveWorld();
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
            foreach (var character in Characters.GetValueOrDefault().Characters)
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
            movement.LeaveWorld();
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
            manualLoginComplete?.TrySetCanceled();
            manualTeleportComplete?.TrySetCanceled();
            readyForLoginComplete = false;
            readyForTeleportComplete = false;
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
