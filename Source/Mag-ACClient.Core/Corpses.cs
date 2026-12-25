using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The corpses that the character leaves: where they are, going back for what is on them, and letting others loot one.<para />
    /// The retail client keeps no record of its own. Its player finds the way back, by the place of the last death outdoors at most, which the server
    /// tells. So the way back is this client's, and each step of it asks the server for what the retail client's player would ask for.
    /// </summary>
    public sealed class Corpses
    {
        /// <summary>
        /// A permission that the server hasn't answered yet.
        /// </summary>
        private sealed record PermitRequest(bool IsGiven, TaskCompletionSource<UseResult> Answer);

        // As near as the retail client's player has to come to use one, and as near as the character goes to where one should be.
        private const float WithinReach = 1.5f;
        private const float NearPlace = 3f;

        // How far off a corpse may be to be walked to by itself, and how far from the place of a death its corpse can lie.
        private const float InView = 80f;
        private const float SamePlace = 10f;

        // The server takes the dead character to its lifestone: ACE some 5 s after the death.
        private static readonly TimeSpan longestDeath = TimeSpan.FromSeconds(30);

        // How long the server may take to tell of a corpse once the character is there.
        private static readonly TimeSpan longestDescription = TimeSpan.FromSeconds(5);

        private static readonly TimeSpan pollInterval = TimeSpan.FromSeconds(0.25);

        private static readonly TimeSpan beforeNextTry = TimeSpan.FromSeconds(0.5);
        private const int MostTries = 10;

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly CharacterState character;
        private readonly Inventory inventory;
        private readonly GroundContainer container;
        private readonly Motion motion;
        private readonly TimeProvider timeProvider;
        private readonly Lock gate = new Lock();

        // Those whose corpse the character hasn't been back to, the last one at the end.
        private readonly List<Death> deaths = new List<Death>();

        private readonly List<PermitRequest> permits = new List<PermitRequest>();

        // Set when the dead character has arrived at its lifestone.
        private TaskCompletionSource revived;

        internal Corpses(ClientSession session, ObjectTable objects, CharacterState character, Inventory inventory, GroundContainer container, Motion motion,
            TimeProvider timeProvider)
        {
            this.session = session;
            this.objects = objects;
            this.character = character;
            this.inventory = inventory;
            this.container = container;
            this.motion = motion;
            this.timeProvider = timeProvider;

            session.TeleportCompleted += () =>
            {
                lock (gate)
                    revived?.TrySetResult();
            };
        }

        /// <summary>
        /// The character's deaths since it entered the world whose corpse it hasn't been back to, the last one first.
        /// </summary>
        public Death[] Deaths
        {
            get
            {
                lock (gate)
                {
                    var last = deaths.ToArray();
                    Array.Reverse(last);
                    return last;
                }
            }
        }

        /// <summary>
        /// Where the character last died outdoors, at any time, or null when it never did. The server keeps it.
        /// retail: ClientCommunicationSystem::DoCorpse
        /// </summary>
        public WorldPosition? LastOutside => character.GetPosition(PositionType.LastOutsideDeath);

        /// <summary>
        /// Goes back to the character's last corpse, takes everything from it, and puts on again what the character wore when it died.
        /// The corpse is the one in view, or else the character walks to where it died. That has to be somewhere it can walk to.
        /// </summary>
        /// <param name="walkTimeout">How long the way may take.</param>
        /// <param name="unlocks">Whether the character may use a key or a lockpick on a door in the way.</param>
        /// <param name="cancellationToken">Leaves the rest as it is.</param>
        public async Task<RecoveryResult> RecoverAsync(TimeSpan walkTimeout, PathFinding finding = PathFinding.Walk, bool unlocks = false,
            CancellationToken cancellationToken = default)
        {
            await WhenRevivedAsync(cancellationToken).ConfigureAwait(false);

            Death death;

            lock (gate)
                death = deaths.Count > 0 ? deaths[^1] : null;

            if (FindOwn([]) == null)
            {
                if (death?.Place is not WorldPosition place)
                    return new RecoveryResult(0, "There is no corpse of the character's here, and it hasn't died since it entered the world");

                var outcome = await motion.GoToPlaceAsync(place, true, NearPlace, walkTimeout, finding, cancellationToken, unlocks).ConfigureAwait(false);

                if (outcome != PursuitOutcome.Done && FindOwn([]) == null)
                    return new RecoveryResult(0, PursuitWording.Describe(outcome));

                for (var waited = TimeSpan.Zero; FindOwn([]) == null; waited += pollInterval)
                {
                    if (waited >= longestDescription)
                    {
                        Forget(death, null);
                        return new RecoveryResult(0, "The corpse is gone");
                    }

                    await Task.Delay(pollInterval, timeProvider, cancellationToken).ConfigureAwait(false);
                }
            }

            var taken = 0;
            var problems = new List<string>();
            var visited = new HashSet<uint>();

            // There may be several, after a death on the way to the first.
            while (FindOwn(visited) is KnownObject corpse)
            {
                visited.Add(corpse.Id);

                var emptied = await EmptyAsync(corpse, walkTimeout, finding, unlocks, cancellationToken).ConfigureAwait(false);
                taken += emptied.Taken;

                if (emptied.Succeeded)
                    Forget(death, corpse);
                else
                    problems.Add(emptied.Problem);
            }

            if (death != null)
                problems.AddRange(await DressAsync(death.Outfit, cancellationToken).ConfigureAwait(false));

            return new RecoveryResult(taken, problems.Count == 0 ? null : string.Join("; ", problems));
        }

        /// <summary>
        /// Lets another player loot one of the character's corpses, and waits for the server's answer. They have to be in the world, and to have the
        /// option on that has them accept it (<see cref="CharacterOptions1.AcceptLootPermits"/>). It is for one corpse, and for an hour.
        /// retail: ClientCommunicationSystem::DoPermit
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public Task<UseResult> PermitAsync(string playerName, CancellationToken cancellationToken = default)
        {
            return AskAsync(new GameActionAddPlayerPermission(playerName), isGiven: true, cancellationToken);
        }

        /// <summary>
        /// Takes back a permission to loot one of the character's corpses.
        /// retail: ClientCommunicationSystem::DoPermit
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public Task<UseResult> RevokeAsync(string playerName, CancellationToken cancellationToken = default)
        {
            return AskAsync(new GameActionRemovePlayerPermission(playerName), isGiven: false, cancellationToken);
        }

        internal void Process(ArrivedMessage message)
        {
            if (message.TryReadEvent(out GameEventVictimNotification notification))
                OnDeath(notification.Text);
            else if (message.TryRead(out GameMessageServerMessage line) && line.Type == ChatMessageType.Broadcast)
                OnLine(line.Text);
        }

        /// <summary>
        /// Forgets the deaths of a stay in the world that is over.
        /// </summary>
        internal void Reset()
        {
            lock (gate)
            {
                deaths.Clear();
                revived?.TrySetCanceled();
                revived = null;

                foreach (var request in permits)
                    request.Answer.TrySetCanceled();

                permits.Clear();
            }
        }

        /// <summary>
        /// The server says so first of all: the character still wears what it wore, and is where it died.
        /// </summary>
        private void OnDeath(string text)
        {
            var place = motion.Position ?? (objects.Player is { } player && player.Position.IsInWorld ? player.Position : null);
            var outfit = inventory.GetOutfit();

            lock (gate)
            {
                // It may have died nearly naked, on the way to an earlier corpse that has its things.
                if (deaths.Count > 0)
                {
                    foreach (var item in deaths[^1].Outfit)
                    {
                        if (!outfit.Exists(worn => worn.ItemId == item.ItemId))
                            outfit.Add(item);
                    }
                }

                deaths.Add(new Death(text ?? string.Empty, place, outfit, timeProvider.GetTimestamp()));

                revived?.TrySetResult();
                revived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        private async Task WhenRevivedAsync(CancellationToken cancellationToken)
        {
            Task arrival;

            lock (gate)
                arrival = revived?.Task;

            if (arrival == null)
                return;

            try
            {
                await arrival.WaitAsync(longestDeath, timeProvider, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // It wasn't taken anywhere, so it goes from where it is.
            }
        }

        /// <summary>
        /// The nearest corpse of the character's own that is in view, other than these.
        /// </summary>
        private KnownObject FindOwn(HashSet<uint> visited)
        {
            var name = objects.Player?.Name;
            if (name == null)
                return null;

            KnownObject nearest = null;
            var least = InView;

            foreach (var known in objects.ToArray())
            {
                if ((known.Weenie.ObjectFlags & ObjectDescriptionFlag.Corpse) == 0 || known.Name != $"Corpse of {name}" || visited.Contains(known.Id))
                    continue;

                if (objects.GetDistance(known) is float distance && distance <= least)
                {
                    nearest = known;
                    least = distance;
                }
            }

            return nearest;
        }

        private async Task<RecoveryResult> EmptyAsync(KnownObject corpse, TimeSpan walkTimeout, PathFinding finding, bool unlocks, CancellationToken cancellationToken)
        {
            // Without the dat files the server walks the character to it, when it is asked to open it.
            if (motion.IsAvailable)
            {
                var outcome = await motion.GoToAsync(corpse.Id, WithinReach, walkTimeout, finding, cancellationToken, unlocks).ConfigureAwait(false);
                if (outcome != PursuitOutcome.Done)
                    return new RecoveryResult(0, PursuitWording.Describe(outcome));
            }

            var opened = await container.OpenAsync(corpse.Id, cancellationToken).ConfigureAwait(false);

            // After taking something from another corpse the character still stands up for a while.
            for (var tries = 1; opened.Error == WeenieError.YoureTooBusy && tries < MostTries; tries++)
            {
                await Task.Delay(beforeNextTry, timeProvider, cancellationToken).ConfigureAwait(false);
                opened = await container.OpenAsync(corpse.Id, cancellationToken).ConfigureAwait(false);
            }

            if (!opened.Succeeded)
                return new RecoveryResult(0, opened.Message ?? opened.Error.ToString());

            var result = await container.TakeAllAsync(cancellationToken).ConfigureAwait(false);

            // ACE lets an empty corpse rot, and it may be gone already.
            if (container.OpenId == corpse.Id)
                await container.CloseAsync(cancellationToken).ConfigureAwait(false);

            return result;
        }

        /// <summary>
        /// Puts on what is carried of an outfit. What the character has put on since comes off only where it is in the way.
        /// </summary>
        private async Task<List<string>> DressAsync(IReadOnlyList<OutfitItem> outfit, CancellationToken cancellationToken)
        {
            var problems = new List<string>();
            var wanted = new List<OutfitItem>();
            var places = EquipMask.None;
            var isDressed = true;

            foreach (var item in outfit)
            {
                if (!objects.TryGet(item.ItemId, out var known) || !PackRules.IsCarried(objects, known, objects.PlayerId))
                    continue;

                wanted.Add(item);

                if (known.WielderId != objects.PlayerId)
                {
                    isDressed = false;
                    places |= known.Weenie.ValidLocations ?? EquipMask.None;
                }
            }

            if (isDressed)
                return problems;

            foreach (var item in inventory.GetOutfit())
            {
                if (!wanted.Exists(one => one.ItemId == item.ItemId) && objects.TryGet(item.ItemId, out var worn) && (worn.WieldLocation & places) == 0)
                    wanted.Add(item);
            }

            foreach (var (itemId, result) in await inventory.WearAsync(wanted, cancellationToken).ConfigureAwait(false))
            {
                var name = objects.TryGet(itemId, out var known) ? known.Name : $"0x{itemId:X8}";
                problems.Add($"{name}: {result.Message ?? result.Error.ToString()}");
            }

            return problems;
        }

        /// <summary>
        /// Drops a death whose corpse needs no visit any more, and any others at the same place as a corpse that is empty now.
        /// </summary>
        private void Forget(Death death, KnownObject corpse)
        {
            lock (gate)
                deaths.RemoveAll(one => one == death || corpse != null && one.Place is WorldPosition place && place.Distance(corpse.Position) <= SamePlace);
        }

        /// <summary>
        /// The server answers with a line of its own. The first of each pair is in the retail captures where there is one, and the other is ACE's.
        /// </summary>
        private void OnLine(string text)
        {
            var line = text?.Trim() ?? string.Empty;
            UseResult answer;
            bool? isGiven;

            if (line.StartsWith("You have given permission to ", StringComparison.Ordinal) || line.EndsWith(" already has permission to loot your corpse.", StringComparison.Ordinal))
                (answer, isGiven) = (UseResult.Done, true);
            else if (line.EndsWith("'s permission to loot your corpse has been revoked.", StringComparison.Ordinal)
                || line.EndsWith(" doesn't have permission to loot your corpse.", StringComparison.Ordinal))
                (answer, isGiven) = (UseResult.Done, false);
            else if (line.EndsWith(" is not accepting permissions at this time.", StringComparison.Ordinal)
                || line.EndsWith(" is not accepting corpse looting permissions from other players.", StringComparison.Ordinal)
                || line == "You already have permission to loot your corpse.")
                (answer, isGiven) = (UseResult.Refused(line), true);
            else if (line == "You always have permission to loot your corpse.")
                (answer, isGiven) = (UseResult.Refused(line), false);
            else if (line.EndsWith(" is not online.", StringComparison.Ordinal))
                (answer, isGiven) = (UseResult.Refused(line), null);
            else
                return;

            lock (gate)
                permits.Find(request => !request.Answer.Task.IsCompleted && (isGiven == null || request.IsGiven == isGiven))?.Answer.TrySetResult(answer);
        }

        private async Task<UseResult> AskAsync<T>(T action, bool isGiven, CancellationToken cancellationToken) where T : IGameAction<T>
        {
            var request = new PermitRequest(isGiven, new TaskCompletionSource<UseResult>(TaskCreationOptions.RunContinuationsAsynchronously));

            lock (gate)
                permits.Add(request);

            try
            {
                session.SendAction(action);
                return await request.Answer.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                lock (gate)
                    permits.Remove(request);
            }
        }
    }
}
