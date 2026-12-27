using System;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Takes the character through portals and recalls it, and tells when it has arrived somewhere.<para />
    /// The server doesn't answer a recall. It teleports the character, in the retail captures 15 s later, or reports an error.
    /// It does answer the use of a portal, but mostly after the teleport has begun, and an error comes apart from the answer.
    /// So a journey goes by the teleport.
    /// </summary>
    public sealed class Travel
    {
        /// <summary>
        /// A journey the character is on.
        /// </summary>
        private sealed class Journey
        {
            /// <summary>
            /// Set when the teleport begins, to true, or when the server refuses, to false.
            /// </summary>
            public readonly TaskCompletionSource<bool> Begun = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            public readonly TaskCompletionSource<bool> Arrived = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            public bool IsRecall;
            public RecallPlace Place;

            /// <summary>
            /// The server's last word against it, or null.
            /// </summary>
            public UseResult? Refusal;
        }

        // The server walks the character up to a portal in a straight line. From further off than this the character finds its own way first.
        private const float NearPortal = 3f;

        // ACE answers the use of a portal and teleports the character on a later turn.
        private static readonly TimeSpan teleportAfterUse = TimeSpan.FromSeconds(3);

        // What ACE says to a character that is bound to no lifestone, which has no error of its own there.
        private const string NotAttuned = "Your spirit has not been attuned to a sanctuary location.";

        // The lifestone's own words, which are the same in retail and ACE.
        private const string Attuned = "You have attuned your spirit to this Lifestone.";

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly ItemUse itemUse;
        private readonly Motion motion;
        private readonly TimeProvider timeProvider;
        private readonly Lock gate = new Lock();

        private Journey current;
        private bool hasDied;
        private WorldPosition? lifestone;

        internal Travel(ClientSession session, ObjectTable objects, ItemUse itemUse, Motion motion, TimeProvider timeProvider)
        {
            this.session = session;
            this.objects = objects;
            this.itemUse = itemUse;
            this.motion = motion;
            this.timeProvider = timeProvider;

            session.TeleportStarted += OnTeleportStarted;
            session.TeleportCompleted += OnTeleportCompleted;
        }

        /// <summary>
        /// Raised when the character has arrived from a teleport of any kind: a portal, a recall, a spell, or its death.
        /// It may be raised on any thread, and a handler mustn't wait.
        /// </summary>
        public event Action Arrived;

        /// <summary>
        /// Where a recall to the lifestone takes the character, or null when that isn't known.
        /// The server doesn't tell: it is known once the character has used one, or was taken to it.
        /// </summary>
        public WorldPosition? Lifestone
        {
            get
            {
                lock (gate)
                    return lifestone;
            }
        }

        /// <summary>
        /// Where the character is, or null when that isn't known.
        /// </summary>
        internal WorldPosition? Position => GetPosition();

        /// <summary>
        /// Recalls the character, and waits until it has arrived.
        /// It has to stay where it is until the teleport, so it is stopped first.
        /// retail: ClientCommunicationSystem::DoLifestone, DoMarketplace, DoHouseRecall, DoMansionRecall and the others
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting. The server may still teleport the character.</param>
        public async Task<UseResult> RecallAsync(RecallPlace place, CancellationToken cancellationToken = default)
        {
            if (!TryBegin(isRecall: true, out var journey, out var problem))
                return UseResult.Declined(problem);

            journey.Place = place;

            try
            {
                if (motion.IsMoving)
                    motion.StopAll();

                SendRecall(place);
                return await FinishAsync(journey, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                End(journey);
            }
        }

        /// <summary>
        /// Takes the character to a portal and through it, and waits until it has arrived on the other side.
        /// With the dat files the character finds its own way to a portal that isn't right beside it. Without them the server walks it there.
        /// </summary>
        /// <param name="walkTimeout">How long the way to the portal may take.</param>
        /// <param name="cancellationToken">Gives up waiting. The server may still teleport the character.</param>
        public async Task<UseResult> GoThroughAsync(uint portalId, TimeSpan walkTimeout, CancellationToken cancellationToken = default)
        {
            if (!objects.TryGet(portalId, out var portal))
                return UseResult.Declined("The client doesn't know of that object.");

            if ((portal.Weenie.ObjectFlags & ObjectDescriptionFlag.Portal) == 0)
                return UseResult.Declined($"The {portal.Name} isn't a portal");

            if (!TryBegin(isRecall: false, out var journey, out var problem))
                return UseResult.Declined(problem);

            try
            {
                if (motion.IsAvailable && !IsNear(portal))
                {
                    var outcome = await motion.GoToAsync(portalId, NearPortal, walkTimeout, cancellationToken: cancellationToken).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();

                    // The server also takes a character through a portal it walks into, and that ends the walk.
                    if (!journey.Begun.Task.IsCompleted && outcome != PursuitOutcome.Done)
                        return UseResult.Declined($"The character didn't get to the {portal.Name}: {PursuitWording.Describe(outcome)}");
                }

                if (!journey.Begun.Task.IsCompleted && await BeginAsync(journey, token => itemUse.UseAsync(portalId, token), "The portal didn't take the character anywhere",
                    cancellationToken).ConfigureAwait(false) is UseResult refusal)
                    return refusal;

                return await FinishAsync(journey, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                End(journey);
            }
        }

        /// <summary>
        /// Does something that is to teleport the character, such as casting a spell, and waits until it has arrived.
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting. The server may still teleport the character.</param>
        internal async Task<UseResult> TeleportByAsync(Func<CancellationToken, Task<UseResult>> act, CancellationToken cancellationToken)
        {
            if (!TryBegin(isRecall: false, out var journey, out var problem))
                return UseResult.Declined(problem);

            try
            {
                return await BeginAsync(journey, act, "The character wasn't taken anywhere", cancellationToken).ConfigureAwait(false)
                    ?? await FinishAsync(journey, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                End(journey);
            }
        }

        /// <summary>
        /// Notes that the character has just been taken to its lifestone.
        /// </summary>
        internal void NoteLifestone()
        {
            lock (gate)
                lifestone = GetPosition();
        }

        /// <summary>
        /// Takes the server's errors for the journey the character is on.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            Journey journey;

            lock (gate)
            {
                journey = current;

                if (message.TryReadEvent(out GameEventVictimNotification _))
                    hasDied = true;
                else if (message.TryRead(out GameMessageServerMessage said) && said.Text.StartsWith(Attuned, StringComparison.Ordinal))
                    lifestone = GetPosition();
            }

            if (journey == null || journey.Begun.Task.IsCompleted)
                return;

            if (message.TryReadEvent(out GameEventWeenieError reported))
            {
                if (journey.IsRecall ? IsAboutRecall(reported.Error) : IsAboutPortal(reported.Error))
                    Refuse(journey, new UseResult(true, reported.Error, null));
            }
            else if (journey.IsRecall && message.TryRead(out GameMessageServerMessage line) && line.Text == NotAttuned)
            {
                Refuse(journey, UseResult.Refused(line.Text));
            }
        }

        /// <summary>
        /// Forgets the journey of a stay in the world that is over.
        /// </summary>
        internal void Reset()
        {
            Journey abandoned;

            lock (gate)
            {
                abandoned = current;
                current = null;
                hasDied = false;
                lifestone = null;
            }

            abandoned?.Begun.TrySetCanceled();
            abandoned?.Arrived.TrySetCanceled();
        }

        /// <summary>
        /// Whether an error is the server's refusal of a recall. While the character waits for one, others arrive that are about something else.
        /// The first five are the ones in the retail captures. The rest are ACE's.
        /// </summary>
        internal static bool IsAboutRecall(WeenieError error)
        {
            switch (error)
            {
                case WeenieError.YoureTooBusy:
                case WeenieError.YouHaveMovedTooFar:
                case WeenieError.YouHaveBeenInPKBattleTooRecently:
                case WeenieError.YouMustOwnHouseToUseCommand:
                case WeenieError.YourMonarchDoesNotOwnAMansionOrVilla:
                case WeenieError.YouAreNotInAllegiance:
                case WeenieError.YourMonarchsHouseIsNotAMansionOrVilla:
                case WeenieError.YourMonarchHasClosedTheMansion:
                case WeenieError.YourAllegianceDoesNotHaveHometown:
                case WeenieError.ExitTrainingAcademyToUseCommand:
                case WeenieError.OnlyPKsMayUseCommand:
                case WeenieError.OnlyPKLiteMayUseCommand:
                case WeenieError.OlthoiCanOnlyRecallToLifestone:
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Whether an error may be why the server doesn't take the character through a portal.
        /// It says <c>ITeleported</c> after a teleport, and <c>ActionCancelled</c> when the character moves on its way to the portal, which in the
        /// retail captures it then mostly went through all the same.
        /// </summary>
        private static bool IsAboutPortal(WeenieError error)
        {
            return error != WeenieError.None && error != WeenieError.ITeleported && error != WeenieError.ActionCancelled;
        }

        private bool TryBegin(bool isRecall, out Journey journey, out string problem)
        {
            journey = null;
            problem = null;

            lock (gate)
            {
                if (current != null)
                    problem = "The character is on its way already";
                else if (session.IsTeleporting)
                    problem = "The character is in portal space";
                else
                    current = journey = new Journey { IsRecall = isRecall };
            }

            return journey != null;
        }

        private void End(Journey journey)
        {
            lock (gate)
            {
                if (current == journey)
                    current = null;
            }
        }

        private static void Refuse(Journey journey, UseResult refusal)
        {
            journey.Refusal = refusal;

            // A portal's errors come before the answer to its use, which has to be taken in its turn.
            if (journey.IsRecall)
                journey.Begun.TrySetResult(false);
        }

        /// <summary>
        /// Waits until the teleport has begun, and then until the character has arrived.
        /// </summary>
        private static async Task<UseResult> FinishAsync(Journey journey, CancellationToken cancellationToken)
        {
            if (!await journey.Begun.Task.WaitAsync(cancellationToken).ConfigureAwait(false))
                return journey.Refusal.Value;

            await journey.Arrived.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return UseResult.Done;
        }

        /// <summary>
        /// Uses a portal or casts a spell, and waits until the teleport begins. Returns null when it has, and otherwise why it doesn't.
        /// The server's answer may come after that. <see cref="ItemUse"/> goes on waiting for it, so that the next use doesn't take it for its own.
        /// </summary>
        private async Task<UseResult?> BeginAsync(Journey journey, Func<CancellationToken, Task<UseResult>> act, string nothingHappened, CancellationToken cancellationToken)
        {
            // What was said while the character walked was about something else.
            journey.Refusal = null;

            var use = act(cancellationToken);
            await Task.WhenAny(use, journey.Begun.Task).ConfigureAwait(false);

            if (journey.Begun.Task.IsCompleted)
                return null;

            var answer = await use.ConfigureAwait(false);
            if (!answer.Succeeded)
                return answer;

            if (journey.Refusal != null)
                return journey.Refusal;

            try
            {
                await journey.Begun.Task.WaitAsync(teleportAfterUse, timeProvider, cancellationToken).ConfigureAwait(false);
                return null;
            }
            catch (TimeoutException)
            {
                return journey.Refusal ?? UseResult.Refused(nothingHappened);
            }
        }

        private void OnTeleportStarted()
        {
            lock (gate)
                current?.Begun.TrySetResult(true);
        }

        private void OnTeleportCompleted()
        {
            lock (gate)
            {
                if (hasDied || current != null && current.IsRecall && current.Place == RecallPlace.Lifestone && current.Begun.Task.IsCompleted)
                    lifestone = GetPosition();

                hasDied = false;
            }

            Arrived?.Invoke();

            lock (gate)
            {
                if (current != null && current.Begun.Task.IsCompleted)
                    current.Arrived.TrySetResult(true);
            }
        }

        private WorldPosition? GetPosition()
        {
            return motion.Position ?? objects.Player?.Position;
        }

        private bool IsNear(KnownObject portal)
        {
            return objects.Player is KnownObject player && player.Position.IsInWorld && portal.Position.IsInWorld
                && WorldGeometry.GetDistance(player.Position, portal.Position) <= NearPortal;
        }

        private void SendRecall(RecallPlace place)
        {
            switch (place)
            {
                case RecallPlace.Lifestone:
                    session.SendAction(new GameActionTeleToLifestone());
                    break;

                case RecallPlace.Marketplace:
                    session.SendAction(new GameActionTeleToMarketPlace());
                    break;

                case RecallPlace.House:
                    session.SendAction(new GameActionTeleToHouse());
                    break;

                case RecallPlace.Mansion:
                    session.SendAction(new GameActionTeleToMansion());
                    break;

                case RecallPlace.Hometown:
                    session.SendAction(new GameActionRecallAllegianceHometown());
                    break;

                case RecallPlace.PkArena:
                    session.SendAction(new GameActionTeleToPkArena());
                    break;

                case RecallPlace.PkLiteArena:
                    session.SendAction(new GameActionTeleToPklArena());
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(place));
            }
        }
    }
}
