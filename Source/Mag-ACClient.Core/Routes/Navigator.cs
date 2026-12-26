using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.GameEvents;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core.Routes
{
    /// <summary>
    /// Takes the character to a place anywhere in the world: on foot, through portals and by recalls.<para />
    /// The way is worked out again after each portal and recall, and when something was in the way or a portal didn't take the character.
    /// So it doesn't matter where the character ends up on the way, or that a server's world isn't quite the one in <see cref="PortalList"/>.
    /// </summary>
    public sealed class Navigator
    {
        /// <summary>
        /// A journey the character is on, and what has been learned on it.
        /// </summary>
        private sealed class Trip
        {
            public RouteGoal Goal;
            public RouteOptions Options;
            public readonly HashSet<MappedPortal> Closed = new HashSet<MappedPortal>();

            /// <summary>
            /// The names of the recalls that didn't work.
            /// </summary>
            public readonly HashSet<string> Refused = new HashSet<string>();

            /// <summary>
            /// What went wrong last, to tell when there is no other way.
            /// </summary>
            public UseResult? Problem;
        }

        private const string Underway = "The character is on its way already";
        private const string NoWay = "No way there is known";
        private const string NoWayForIt = "The only way there that is known has a portal that asks for a quest or another level";
        private const string NoPhysics = "The client has no dat files to find the way with";

        // How near to a portal the character goes before it looks for it.
        private const float NearPortal = 5f;

        // How near the corners of a way are gone to.
        private const float NearCorner = 4f;

        // A journey that begins anew this many times isn't getting anywhere.
        private const int MostLegs = 100;

        private const int MostUses = 5;

        private static readonly TimeSpan poll = TimeSpan.FromMilliseconds(200);
        private static readonly TimeSpan portalAppears = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan betweenPortals = TimeSpan.FromSeconds(1.5);
        private static readonly TimeSpan intoPortal = TimeSpan.FromSeconds(60);

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly CharacterState character;
        private readonly Motion motion;
        private readonly Travel travel;
        private readonly Recalls recalls;
        private readonly RouteMap map;
        private readonly TimeProvider timeProvider;

        private int isUnderway;
        private volatile bool hasDied;
        private int arrivals;

        internal Navigator(ClientSession session, ObjectTable objects, CharacterState character, Motion motion, Travel travel, Recalls recalls, RouteMap map,
            TimeProvider timeProvider)
        {
            this.session = session;
            this.objects = objects;
            this.character = character;
            this.motion = motion;
            this.travel = travel;
            this.recalls = recalls;
            this.map = map;
            this.timeProvider = timeProvider;

            travel.Arrived += () => Interlocked.Increment(ref arrivals);
        }

        /// <summary>
        /// Works out the way from where the character is, without going it.
        /// </summary>
        /// <returns>The way, or null and why there is none.</returns>
        public async Task<(UseResult Answer, Route Route)> PlanAsync(RouteGoal goal, RouteOptions options, CancellationToken cancellationToken = default)
        {
            if (map == null || !motion.IsAvailable)
                return (UseResult.Declined(NoPhysics), null);

            var trip = new Trip { Goal = goal, Options = options };
            var route = await PlanAsync(trip, cancellationToken).ConfigureAwait(false);
            return route != null ? (UseResult.Done, route) : (UseResult.Declined(await WhyNoWayAsync(trip, cancellationToken).ConfigureAwait(false)), null);
        }

        /// <summary>
        /// Takes the character to a place, and waits until it is there.
        /// </summary>
        public async Task<UseResult> GoAsync(RouteGoal goal, RouteOptions options, CancellationToken cancellationToken = default)
        {
            if (map == null || !motion.IsAvailable)
                return UseResult.Declined(NoPhysics);

            if (Interlocked.Exchange(ref isUnderway, 1) != 0)
                return UseResult.Declined(Underway);

            try
            {
                return await GoAsync(new Trip { Goal = goal, Options = options }, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                Volatile.Write(ref isUnderway, 0);
            }
        }

        internal void Process(ArrivedMessage message)
        {
            if (message.TryReadEvent(out GameEventVictimNotification _))
                hasDied = true;
        }

        private async Task<UseResult> GoAsync(Trip trip, CancellationToken cancellationToken)
        {
            hasDied = false;

            for (var leg = 0; leg < MostLegs; leg++)
            {
                while (session.IsTeleporting)
                    await Task.Delay(poll, timeProvider, cancellationToken).ConfigureAwait(false);

                if (hasDied)
                    return UseResult.Refused("The character died on the way");

                var route = await PlanAsync(trip, cancellationToken).ConfigureAwait(false);

                if (route == null)
                {
                    // Nobody has told the client where the character's lifestone is. It may lead on from there.
                    var lifestone = recalls.GetAll().Find(recall => recall.Place == RecallPlace.Lifestone);

                    if (!trip.Options.UsesRecalls || lifestone.Position != null || trip.Refused.Contains(lifestone.Name))
                        return trip.Problem ?? UseResult.Refused(await WhyNoWayAsync(trip, cancellationToken).ConfigureAwait(false));

                    await RecallAsync(trip, lifestone, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (route.Steps.Count == 0)
                    return UseResult.Done;

                var end = await GoToNextLandingAsync(trip, route.Steps, cancellationToken).ConfigureAwait(false);
                if (end is UseResult ended)
                    return ended;
            }

            return trip.Problem ?? UseResult.Refused("The character isn't getting any nearer");
        }

        private async Task<string> WhyNoWayAsync(Trip trip, CancellationToken cancellationToken)
        {
            return await PlanAsync(trip, cancellationToken, asAnyone: true).ConfigureAwait(false) != null ? NoWayForIt : NoWay;
        }

        /// <param name="asAnyone">Whether to take the portals that ask for a quest or a level the character doesn't have.</param>
        private Task<Route> PlanAsync(Trip trip, CancellationToken cancellationToken, bool asAnyone = false)
        {
            if (motion.Position is not WorldPosition here || !here.IsInWorld)
                return Task.FromResult<Route>(null);

            var request = new RouteRequest
            {
                From = here,
                Goal = trip.Goal,
                Within = trip.Options.Within,
                Level = asAnyone ? null : character.GetInt(PropertyInt.Level) ?? 1,
                Speed = motion.RunSpeed,
                UsesQuestPortals = asAnyone || trip.Options.UsesQuestPortals,
                Recalls = trip.Options.UsesRecalls ? recalls.GetAll().FindAll(recall => IsOfUse(recall, trip)) : new List<Recall>(),
                Closed = trip.Closed,
            };

            // The first one reads thousands of places from the dat files, which takes a second or two.
            return Task.Run(() => map.Plan(request), cancellationToken);
        }

        private bool IsOfUse(Recall recall, Trip trip)
        {
            return recall.Position != null && !trip.Refused.Contains(recall.Name) && (trip.Options.UsesItemsUp || !recall.IsUsedUp) && recalls.IsReady(recall);
        }

        /// <summary>
        /// Goes the way up to the next portal or recall and through it, or to the end.
        /// Returns what came of the journey when it is over, and null when the way is to be worked out again from here.
        /// </summary>
        private async Task<UseResult?> GoToNextLandingAsync(Trip trip, IReadOnlyList<RouteStep> steps, CancellationToken cancellationToken)
        {
            var landed = Volatile.Read(ref arrivals);

            foreach (var step in steps)
            {
                if (step.Kind == RouteStepKind.Recall)
                {
                    await RecallAsync(trip, step.Recall, cancellationToken).ConfigureAwait(false);
                    return null;
                }

                if (step.Kind == RouteStepKind.Portal)
                {
                    await GoThroughAsync(trip, step.Portal, cancellationToken).ConfigureAwait(false);
                    return null;
                }

                var isLast = step.Portal == null;
                var outcome = await WalkAsync(step, isLast ? trip.Options.Within * 0.8f : NearPortal, isLast ? trip.Goal.IsHeightKnown : true, cancellationToken).ConfigureAwait(false);

                if (outcome == PursuitOutcome.Stopped)
                    return UseResult.Declined(PursuitWording.Describe(outcome));

                // The character walked into a portal, or something else took it away.
                if (session.IsTeleporting || landed != Volatile.Read(ref arrivals))
                    return null;

                if (outcome == PursuitOutcome.Interrupted)
                {
                    await Task.Delay(betweenPortals, timeProvider, cancellationToken).ConfigureAwait(false);
                    return null;
                }

                if (outcome != PursuitOutcome.Done)
                {
                    var problem = UseResult.Refused($"The character didn't get to {(isLast ? "the place" : $"the {step.Name}")}: {PursuitWording.Describe(outcome)}");

                    if (isLast)
                        return problem;

                    trip.Problem = problem;
                    trip.Closed.Add(step.Portal);
                    return null;
                }

                if (isLast)
                    return UseResult.Done;
            }

            return null;
        }

        /// <summary>
        /// Walks a way corner by corner. One that can't be come to is left out.
        /// </summary>
        private async Task<PursuitOutcome> WalkAsync(RouteStep step, float within, bool isHeightKnown, CancellationToken cancellationToken)
        {
            var outcome = PursuitOutcome.Done;
            var wasBlocked = false;

            for (var i = 0; i < step.Way.Count; i++)
            {
                var isLast = i == step.Way.Count - 1;
                var place = step.Way[i];
                var meters = motion.Position is WorldPosition here ? WorldGeometry.GetDistance(here, place) : 0;
                var timeout = TimeSpan.FromSeconds(60 + 4 * Math.Max(meters, step.Meters / step.Way.Count) / motion.RunSpeed);

                outcome = await motion.GoToPlaceAsync(place, isLast && isHeightKnown, isLast ? within : NearCorner, timeout, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();

                var isBlocked = outcome is PursuitOutcome.Blocked or PursuitOutcome.TimedOut;

                if (outcome != PursuitOutcome.Done && !isBlocked || isBlocked && (wasBlocked || isLast))
                    return outcome;

                wasBlocked = isBlocked;
            }

            return outcome;
        }

        private async Task RecallAsync(Trip trip, Recall recall, CancellationToken cancellationToken)
        {
            var result = await recalls.UseAsync(recall, cancellationToken).ConfigureAwait(false);

            // A spell that fizzled is cast again, for as long as there is mana for it.
            if (!result.Succeeded && result.Error != WeenieError.YourSpellFizzled)
            {
                trip.Problem = result;
                trip.Refused.Add(recall.Name);
            }
        }

        private async Task GoThroughAsync(Trip trip, MappedPortal portal, CancellationToken cancellationToken)
        {
            if (await FindAsync(portal, cancellationToken).ConfigureAwait(false) is not KnownObject found)
            {
                // It took the character while it was looked for.
                if (session.IsTeleporting)
                    return;

                trip.Problem = UseResult.Refused($"The {portal.Name} isn't there");
                trip.Closed.Add(portal);
                return;
            }

            var result = UseResult.Done;

            for (var use = 0; use < MostUses; use++)
            {
                result = await travel.GoThroughAsync(found.Id, intoPortal, cancellationToken).ConfigureAwait(false);

                if (result.Error != WeenieError.YouHaveBeenTeleportedTooRecently)
                    break;

                await Task.Delay(betweenPortals, timeProvider, cancellationToken).ConfigureAwait(false);
            }

            if (!result.Succeeded)
                trip.Problem = result;

            // One that leads elsewhere than it should would be gone through again and again.
            if (!result.Succeeded || motion.Position is WorldPosition here && here.Landblock != portal.Destination.Landblock)
                trip.Closed.Add(portal);
        }

        /// <summary>
        /// The portal's object, which can take a moment to come after the character has arrived.
        /// </summary>
        private async Task<KnownObject> FindAsync(MappedPortal portal, CancellationToken cancellationToken)
        {
            var started = timeProvider.GetTimestamp();

            while (true)
            {
                var found = objects.ToArray()
                    .Where(known => (known.Weenie.ObjectFlags & ObjectDescriptionFlag.Portal) != 0 && PortalList.IsAt(known.Position, portal.Position))
                    .OrderByDescending(known => known.Name == portal.Name)
                    .FirstOrDefault();

                if (found != null || session.IsTeleporting || timeProvider.GetElapsedTime(started) > portalAppears)
                    return found;

                await Task.Delay(poll, timeProvider, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
