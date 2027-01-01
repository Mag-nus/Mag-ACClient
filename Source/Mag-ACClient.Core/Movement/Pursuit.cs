using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Physics.Common;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// Takes the character to an object or a place, or keeps it near an object, with the keys a player would hold: forward, and left or right to
    /// keep the object ahead.
    /// It goes straight at the object while nothing is in between.
    /// Otherwise it stands, has a <see cref="PathSearch"/> look for a way around, and goes by the places of that way.
    /// To a place further off than a search can reach it goes leg by leg, and what is said of the object here then goes for the end of the leg.
    /// A closed door that a player may use counts as open for a way. The character stands before it, uses it and goes on once it is open.<para />
    /// The retail client has nothing of the kind: its player steers, and so does a plugin, with these keys and with the turn that the client has for
    /// plugins (CommandInterpreter::TurnToHeading).
    /// So the server is told what it is told of a player who runs there.<para />
    /// It belongs to <see cref="CharacterWorld"/>, which calls it with its lock held.
    /// </summary>
    internal sealed class Pursuit
    {
        // How many degrees to one side the object may be before the character turns to it with a turn key, and when the key is let go again.
        // A frame of the key turns up to 7.6 degrees, so the two are further apart than that.
        private const float SteerFrom = 8f;
        private const float SteerUntil = 4f;

        // Further to one side than this, a character that is under way stops and turns on the spot, or it would circle an object that is near.
        private const float TurnOnTheSpotFrom = 60f;

        // Two that touch are as near as they get, whatever distance was asked for.
        private const double Touching = 0.1;

        // A follower that has come near sets off again when the object is this much further than the distance asked for.
        // Otherwise it would start and stop at every step the object takes.
        private const float FollowSlack = 1f;

        // A character that goes straight and came no nearer by this much in this many seconds is held up, and gives up.
        private const float Progress = 0.25f;
        private const double HeldUpAfter = 3.0;

        // One that can look for a way does so when it holds the key that long and has not moved by that much.
        // Whether it came nearer says nothing here: an object that runs from it holds nothing up.
        private const double LooksForAWayAfter = 1.5;

        // On a way around something the character turns on the spot from fewer degrees, so that it turns a corner where the way has it.
        private const float TurnAtACornerFrom = 30f;

        // It sets off on one with hardly any error. A way may run right along a face or the edge of deep water, and a few degrees toward that
        // hold the body where it is.
        private const float SetOffOnAWayFrom = 0.1f;

        // A place on the way is reached within this distance on the map, or once the character has gone past it.
        private const float PlaceReached = 0.4f;

        // How far the object may move before a way that led to it, or a line to it that was found free, counts for nothing.
        private const float Stale = 3f;

        // A place outdoors that is further off on the map than this is gone to in legs, each of which brings the character so much nearer to it.
        // A search covers some 65 m of open ground to every side, and has to have room to go around things.
        private const float LongestLastLeg = 60f;
        private const float Leg = 40f;

        // A leg is over within this distance of its end, so that a character that runs goes on into the next.
        private const float LegReached = 1f;

        // How many meters of walks a search may try in one frame, so that the world's lock is held no longer than a frame can spare.
        private const float MetersAFrame = 300f;

        // How often a way is looked for before the character gives up.
        private const int MostSearches = 5;

        // How long a follower that found no way stands before it looks again: twice as long each time, while the object stays where it is.
        // A search that finds nothing is the longest there is, since it goes over all the ground it may.
        private const double LooksAgainAfter = 5.0;
        private const double LooksAgainAtLeastEvery = 60.0;

        // How far ahead on its way the character looks for a closed door, to stand before it and use it.
        private const float OpensADoorFrom = 1.5f;

        // It looks ahead only while a door that could be opened is this near.
        private const float DoorsNear = 6f;

        // How long it waits for a door it has used. A retail server's doors opened 0.4 s after the use at the median: 1,010 uses in 300 captures.
        // The server says of a locked one that it is. In the retail captures it didn't 5 times in 309, and then the time is all there is to tell by.
        private const double DoorOpensWithin = 5.0;

        // How long a door that didn't open counts as one that won't.
        private const double StaysShut = 60.0;

        private readonly float within;
        private readonly PathFinding finding;
        private readonly double deadline;
        private readonly TaskCompletionSource<PursuitOutcome> completion =
            new TaskCompletionSource<PursuitOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);

        private bool goesForward;
        private MotionCommand turnKey;
        private bool turnsOnTheSpot;
        private bool isNear;

        // How near the place the character is at the end of this leg, in meters on the map. 0 on the last leg, and not a number before the first.
        private float legEnd = float.NaN;
        private float nearest;
        private double nearestAt;
        private WorldPosition movedFrom;
        private double movedAt;

        // The way around, the next place on it, where the leg to that place began, and where the object was when the way was found.
        private List<Footing> way;
        private int next;
        private WorldPosition legFrom;
        private WorldPosition ledTo;

        // Where the object was when the line to it was last found free, and when it was last found not to be.
        private WorldPosition? freeTo;
        private WorldPosition? heldFrom;

        // The search for a way, which begins once the character has come to a stand.
        private bool isLooking;
        private PathSearch search;
        private bool searchSweeps;

        // Whether a sweep searches first. Once the body's walk couldn't follow what one found, it doesn't.
        private bool sweeps;
        private WorldPosition stoodAt;
        private int searches;

        // Where the object was when a search last found no way to it, when that was, and how long the character waits while the object stays there.
        private WorldPosition? noWayTo;
        private double noWayAt;
        private double looksAgainAfter = LooksAgainAfter;

        private WalkProbe walk;
        private SweepProbe sweep;

        // Where the two were when it was last asked whether the character is at the object, and the answer. It is asked again when one has moved.
        private WorldPosition askedFrom;
        private WorldPosition askedOf;
        private bool wasThere;

        // The door that the character stands before to have it open, when it used it (not a number until then), and the door that the server
        // is still to be asked to open.
        private PhysicsObj door;
        private double doorUsedAt;
        private uint doorToUse;

        // Whether the server has said that this door is locked, whether it is being unlocked, and the doors that this was tried on.
        private bool isLocked;
        private bool isUnlocking;
        private uint doorToUnlock;
        private readonly HashSet<uint> tried = new HashSet<uint>();

        // The doors that didn't open, and when that was found.
        private readonly Dictionary<uint, double> shut = new Dictionary<uint, double>();
        private readonly Func<uint, bool> isShut;
        private double time;

        /// <param name="targetId">The object, or 0 for a place.</param>
        /// <param name="within">How near the object the character is to come, in meters from the one's middle to the other's.</param>
        /// <param name="follows">Whether it goes on after the character has come near, for as long as the object is there.</param>
        /// <param name="deadline">The time of the world by which the character has to be there, or null for no limit.</param>
        /// <param name="finding">How it looks for a way around what is in between.</param>
        public Pursuit(uint targetId, float within, bool follows, double? deadline, PathFinding finding)
        {
            TargetId = targetId;
            Follows = follows;
            this.within = within;
            this.deadline = deadline ?? double.PositiveInfinity;
            this.finding = finding;

            sweeps = finding == PathFinding.Sweep;
            isShut = IsShut;
        }

        public uint TargetId { get; }

        /// <summary>
        /// The place the character is sent to, or null when it is an object.
        /// </summary>
        public Destination? Place { get; init; }

        /// <summary>
        /// Whether a place that is far off is gone to in legs. In a dungeon a way may lead anywhere before it comes nearer.
        /// </summary>
        public bool GoesInLegs { get; init; }

        public bool Follows { get; }

        /// <summary>
        /// Whether a locked door in the way is to be unlocked.
        /// </summary>
        public bool Unlocks { get; init; }

        /// <summary>
        /// The portals of the world, which the ways keep clear of.
        /// </summary>
        public IReadOnlyList<PhysicsObj> Portals { get; init; } = Array.Empty<PhysicsObj>();

        /// <summary>
        /// How many searches for a way it has made.
        /// </summary>
        public int Searches => searches;

        /// <summary>
        /// How it ended, once it has.
        /// </summary>
        public Task<PursuitOutcome> Completion => completion.Task;

        /// <summary>
        /// The door that the server is to be asked to open, or 0. It is given out once.
        /// The world asks after the frame, with its lock let go.
        /// </summary>
        public uint TakeDoorToUse()
        {
            var id = doorToUse;
            doorToUse = 0;

            return id;
        }

        /// <summary>
        /// The door that is to be unlocked, or 0. It is given out once, and the character stands before it until <see cref="OnUnlocked"/>.
        /// </summary>
        public uint TakeDoorToUnlock()
        {
            var id = doorToUnlock;
            doorToUnlock = 0;

            return id;
        }

        /// <summary>
        /// The server has said that a door is locked, as it does when somebody uses it.
        /// </summary>
        public void OnLocked(uint doorId)
        {
            if (door != null && door.Id == doorId && !double.IsNaN(doorUsedAt))
                isLocked = true;
        }

        /// <summary>
        /// The end of what <see cref="TakeDoorToUnlock"/> asked for. A door that is unlocked is used again.
        /// </summary>
        public void OnUnlocked(uint doorId, bool isOpen)
        {
            if (door == null || door.Id != doorId || !isUnlocking)
                return;

            isUnlocking = false;
            isLocked = !isOpen;
            doorUsedAt = isOpen ? double.NaN : doorUsedAt;
        }

        /// <summary>
        /// One frame of it: the keys are pressed or let go as the object now lies.
        /// </summary>
        /// <param name="destination">The object as it now is, or the place. Null if the world no longer has the object in a place of its own.</param>
        /// <param name="doors">The doors of the world.</param>
        /// <returns>How it ended, or null while it goes on.</returns>
        public PursuitOutcome? Step(CharacterCommands commands, Destination? destination, double now, Doors doors)
        {
            if (destination is not Destination target)
                return PursuitOutcome.NoObject;

            time = now;

            // retail: CommandInterpreter::LoseControlToServer. The server moves the character, and the keys count for nothing until one is pressed.
            // Not while a door opens: the server turns the character to what it uses, or takes it there, and that is no end of the way.
            if (commands.ControlledByServer && door == null)
                return PursuitOutcome.Interrupted;

            var player = commands.Player;
            var place = player.Position;
            var goal = target.Position;
            var distance = target.DistanceFrom(place);

            if (door != null && HasWaitedFor(door, now))
            {
                var wasShut = Doors.CanBeOpened(door);
                door = null;

                // The door is no longer between the two, and neither of them has moved.
                askedFrom = default;

                // retail: CommandInterpreter::TakeControlFromServer, as a key does. A character that is dead stays with the server.
                commands.TakeControlFromServer();
                if (commands.ControlledByServer)
                    return PursuitOutcome.Interrupted;

                if (wasShut)
                    return BeginToLook(commands);
            }

            if (IsThereNow(player, target))
            {
                LetGo(commands);

                // it stands once a turn that was begun has ended
                if (turnsOnTheSpot && player.IsMovingTo())
                    return null;

                turnsOnTheSpot = false;
                isNear = true;

                way = null;
                freeTo = null;
                heldFrom = null;
                noWayTo = null;
                isLooking = false;
                search = null;

                // The server may still be taking the character to a door that it has no use for now.
                if (door != null)
                {
                    door = null;
                    commands.TakeControlFromServer();
                }

                return Follows ? null : PursuitOutcome.Done;
            }

            if (isNear && distance <= within + FollowSlack)
                return null;

            isNear = false;

            if (now >= deadline)
                return PursuitOutcome.TimedOut;

            // It stands before a door until that has opened.
            if (door != null)
            {
                UseOnceItStands(player, now);
                return null;
            }

            if (isLooking)
            {
                using (doors.HoldOpen(isShut))
                    return Look(player, target, now);
            }

            if (turnsOnTheSpot)
            {
                if (player.IsMovingTo())
                    return null;

                turnsOnTheSpot = false;
            }

            if (finding != PathFinding.Straight)
            {
                bool has;
                PursuitOutcome? ended;

                using (doors.HoldOpen(isShut))
                    has = HasAWay(commands, player, target, now, out ended);

                if (!has)
                    return ended;
            }

            // It heads for the next place on the way around, or for the object itself.
            var aim = way != null ? way[next].Position : goal;
            var left = way != null ? OnTheMap(place, aim).Length() : distance;
            var heading = place.Heading(aim);
            var aside = ToOneSide(heading - place.Frame.GetHeading());

            var most = way != null ? (goesForward ? TurnAtACornerFrom : SetOffOnAWayFrom) : (goesForward ? TurnOnTheSpotFrom : SteerFrom);

            if (Math.Abs(aside) > most)
            {
                LetGo(commands);
                commands.TurnToHeading(heading, run: true);
                turnsOnTheSpot = true;

                return null;
            }

            // A player stands before a door to use it: the server turns the character to the door, and a key that is held ends that.
            if (finding != PathFinding.Straight && ClosedDoorAhead(player, target, aim, doors) is PhysicsObj closed)
            {
                LetGo(commands);

                door = closed;
                doorUsedAt = double.NaN;
                isLocked = false;
                isUnlocking = false;
                stoodAt = default;

                return null;
            }

            if (!goesForward)
            {
                commands.HandleKeyboardCommand((uint)MotionCommand.WalkForward, true);
                goesForward = true;
                nearest = left;
                nearestAt = now;
                movedFrom = place;
                movedAt = now;
            }

            Steer(commands, aside);

            if (finding == PathFinding.Straight)
            {
                if (left < nearest - Progress)
                {
                    nearest = left;
                    nearestAt = now;
                }
                else if (!Follows && now - nearestAt >= HeldUpAfter)
                    return PursuitOutcome.Blocked;
            }
            else if (place.Distance(movedFrom) > Progress)
            {
                movedFrom = place;
                movedAt = now;
            }
            else if (now - movedAt >= LooksForAWayAfter)
            {
                (walk ??= NewWalk(player)).HeldUpAt(place);
                return BeginToLook(commands);
            }

            return null;
        }

        /// <summary>
        /// Sees to it that the character knows where to head: along a way it has found, or straight at the object when nothing is in between.
        /// </summary>
        /// <param name="ended">How the pursuit ended, when it has: no way is left to try.</param>
        /// <returns>False when it has to stand: it looks for a way, has found none, or has given up.</returns>
        private bool HasAWay(CharacterCommands commands, PhysicsObj player, in Destination target, double now, out PursuitOutcome? ended)
        {
            ended = null;

            var place = player.Position;
            var goal = target.Position;

            if (GoesInLegs)
                BeginLegWhenDue(OnTheMap(place, goal).Length());

            // The object has moved on. The way still serves while nothing is between its end and the object.
            if (way != null && ledTo.Distance(goal) > Stale)
            {
                if (IsFree(way[way.Count - 1], player, target))
                    ledTo = goal;
                else
                    way = null;
            }

            if (way != null)
            {
                while (next < way.Count && HasReached(place, way[next].Position))
                {
                    legFrom = way[next].Position;
                    next++;
                }

                if (next < way.Count)
                    return true;

                // From the end of a way the line to the object was found free. From the end of a leg nothing was tried.
                way = null;
                freeTo = legEnd > 0 ? null : ledTo;
            }

            if (freeTo is WorldPosition free && free.Distance(goal) <= Stale)
                return true;

            // A follower that found no way stands for a while before it looks again, and for longer while the object stays where it was.
            var waits = noWayTo is WorldPosition none && now < noWayAt + (none.Distance(goal) <= Stale ? looksAgainAfter : LooksAgainAfter);

            if (waits && heldFrom is WorldPosition held && held.Distance(goal) <= Stale)
            {
                LetGo(commands);
                return false;
            }

            // In the air nothing can be tried, and the character goes on as it was.
            if (!Footing.TryStand(player, out var from))
                return true;

            walk ??= NewWalk(player);

            if (IsFree(from, player, target))
            {
                freeTo = goal;
                return true;
            }

            freeTo = null;
            heldFrom = goal;

            if (waits)
            {
                LetGo(commands);
                return false;
            }

            ended = BeginToLook(commands);
            return false;
        }

        private WalkProbe NewWalk(PhysicsObj player)
        {
            return new WalkProbe(player) { Portals = Portals, TargetId = TargetId };
        }

        /// <summary>
        /// Begins the next leg to a place when the character is at the end of the last.
        /// </summary>
        /// <param name="left">How far off the place is, on the map.</param>
        private void BeginLegWhenDue(float left)
        {
            if (left > legEnd + LegReached || legEnd == 0)
                return;

            legEnd = left > LongestLastLeg ? left - Leg : 0;

            way = null;
            freeTo = null;
            heldFrom = null;
            searches = 0;
        }

        /// <summary>
        /// The closed door that the character is about to walk into on its way to a place, if it is one that it could open.
        /// </summary>
        private PhysicsObj ClosedDoorAhead(PhysicsObj player, in Destination target, in WorldPosition aim, Doors doors)
        {
            if (!doors.IsOneNear(player.Position, DoorsNear, isShut))
                return null;

            var line = player.Position.GetOffset(aim);
            var length = line.Length();

            if (length < PhysicsGlobals.Epsilon)
                return null;

            walk ??= NewWalk(player);

            var met = walk.Meets(player.Position, player.CurCell, line * (Math.Min(length, OpensADoorFrom) / length));

            // A door that the character was sent to is not one in its way.
            return met != null && !ReferenceEquals(met, target.Body) && Doors.CanBeOpened(met) && !IsShut(met.Id) ? met : null;
        }

        /// <summary>
        /// Whether the wait for a door is over: it is open or gone, or it has stayed shut for too long and is now known not to open.
        /// </summary>
        private bool HasWaitedFor(PhysicsObj waitedFor, double now)
        {
            if (!Doors.CanBeOpened(waitedFor))
                return true;

            if (isUnlocking || double.IsNaN(doorUsedAt) || !isLocked && now - doorUsedAt < DoorOpensWithin)
                return false;

            if (Unlocks && tried.Add(waitedFor.Id))
            {
                isUnlocking = true;
                doorToUnlock = waitedFor.Id;
                return false;
            }

            shut[waitedFor.Id] = now;
            return true;
        }

        /// <summary>
        /// Has the server asked to open the door that the character stands before, once it does stand.
        /// </summary>
        private void UseOnceItStands(PhysicsObj player, double now)
        {
            if (!double.IsNaN(doorUsedAt))
                return;

            // A character goes on for a moment after its keys are let go.
            if (player.Position != stoodAt)
            {
                stoodAt = player.Position;
                return;
            }

            doorToUse = door.Id;
            doorUsedAt = now;
        }

        private bool IsShut(uint doorId)
        {
            return shut.TryGetValue(doorId, out var since) && time - since < StaysShut;
        }

        /// <summary>
        /// Whether the body can walk from a place straight to the object, as near as it has to come.
        /// </summary>
        private bool IsFree(in Footing from, PhysicsObj player, in Destination target)
        {
            var line = from.To(target.Position);
            var length = line.Length();
            var near = Near(player, target);
            var end = from;

            if (length > near && !walk.TryWalk(from, line * ((length - near) / length), out end))
                return false;

            // Near enough on the map, the object may still be on another floor or behind a wall.
            return IsAtTheEnd(end, player, target);
        }

        /// <summary>
        /// Whether the character is at the object where it now stands.
        /// </summary>
        private bool IsThereNow(PhysicsObj player, in Destination target)
        {
            var place = player.Position;
            var goal = target.Position;

            if (place != askedFrom || goal != askedOf)
            {
                askedFrom = place;
                askedOf = goal;
                wasThere = IsThere(place, player.CurCell, player, target);
            }

            return wasThere;
        }

        /// <summary>
        /// Whether the character would be at the object if it stood at a place: the two touch, or it is as near as was asked for and nothing
        /// but creatures is in between.
        /// A distance alone would have the character there with a wall between the two, or on the floor below the object.
        /// </summary>
        private bool IsThere(in WorldPosition place, ObjCell cell, PhysicsObj player, in Destination target)
        {
            var goal = target.Position;

            if (target.Body != null
                && WorldPosition.CylinderDistance(player.GetRadius(), player.GetHeight(), place, target.Radius, target.Height, goal) <= Touching)
                return true;

            if (target.DistanceFrom(place) > within)
                return false;

            // Of a place on the map it isn't known on which floor it is, or on which side of a wall.
            return !target.IsHeightKnown || (walk ??= NewWalk(player)).Sees(place, cell, target);
        }

        /// <summary>
        /// Whether the character, if it stood at a place, would be where a way has to lead: at the object, or at the end of the leg.
        /// </summary>
        private bool IsAtTheEnd(in Footing place, PhysicsObj player, in Destination target)
        {
            if (legEnd > 0)
                return OnTheMap(place.Position, target.Position).Length() <= legEnd + PlaceReached;

            return IsThere(place.Position, place.Cell, player, target);
        }

        /// <summary>
        /// Has the character stand and look for a way, unless it has looked often enough.
        /// </summary>
        private PursuitOutcome? BeginToLook(CharacterCommands commands)
        {
            way = null;
            freeTo = null;

            if (!Follows && searches >= MostSearches)
                return PursuitOutcome.Blocked;

            LetGo(commands);

            isLooking = true;
            search = null;
            stoodAt = default;

            return null;
        }

        /// <summary>
        /// One frame of looking for a way, while the character stands.
        /// </summary>
        private PursuitOutcome? Look(PhysicsObj player, in Destination target, double now)
        {
            if (search == null)
            {
                // A character goes on for a moment after its keys are let go. The search starts from where it comes to a stand.
                if (player.Position != stoodAt)
                {
                    stoodAt = player.Position;
                    return null;
                }

                if (!Footing.TryStand(player, out var from))
                    return null;

                walk ??= NewWalk(player);
                searchSweeps = sweeps;
                searches++;

                search = SearchWith(searchSweeps ? sweep ??= new SweepProbe(player) { Portals = Portals, TargetId = TargetId } : walk, from, player, target);
            }

            var found = search.Advance(MetersAFrame);
            if (found == null)
                return null;

            var done = search;
            search = null;

            // The body's own walk has the last word on a sweep's search.
            // When the sweep found no way, or one that the walk can't follow, the walk searches itself, from now on.
            if (searchSweeps && (found == false || !CanWalk(done)))
            {
                sweeps = false;
                searchSweeps = false;
                searches++;
                search = SearchWith(walk, done.Start, player, target);

                return null;
            }

            // A door's opening is hardly wider than the body, and whether a walk from square to square goes through it is a matter of where the
            // squares lie, which is where the character stands. So it goes over the ground once more, with other squares.
            if (found == false && !done.IsShifted)
            {
                search = SearchWith(walk, done.Start, player, target, isShifted: true);
                return null;
            }

            isLooking = false;

            if (found == true)
            {
                way = done.Way;
                next = 0;
                legFrom = done.Start.Position;
                ledTo = done.Goal;
                noWayTo = null;

                return null;
            }

            if (!Follows)
                return PursuitOutcome.Blocked;

            looksAgainAfter = noWayTo is WorldPosition before && before.Distance(done.Goal) <= Stale
                ? Math.Min(looksAgainAfter * 2, LooksAgainAtLeastEvery)
                : LooksAgainAfter;
            noWayTo = done.Goal;
            noWayAt = now;
            heldFrom = done.Goal;

            return null;
        }

        private bool CanWalk(PathSearch found)
        {
            var at = found.Start;

            foreach (var place in found.Way)
            {
                if (!PathSearch.TryLine(walk, at, place, out at))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// How near the object a walk is tried and a way is looked for, on the map.
        /// It is the distance asked for as it shows on the map of the steepest ground a body can stand on, so that the character is within
        /// that distance there whatever the slope, and no nearer than two that touch.
        /// </summary>
        private float Near(PhysicsObj player, in Destination target)
        {
            if (legEnd > 0)
                return legEnd;

            var near = within * PhysicsGlobals.FloorZ;

            if (target.Body != null)
                near = Math.Max(near, player.GetRadius() + target.Radius + (float)Touching);

            return Math.Max(0, near - PlaceReached / 2);
        }

        private PathSearch SearchWith(PathProbe probe, in Footing from, PhysicsObj player, in Destination target, bool isShifted = false)
        {
            // The end of a leg stays where it is while the character stands and looks.
            var end = target;

            return new PathSearch(probe, from, target.Position, Near(player, target), place => IsAtTheEnd(place, player, end), isShifted);
        }

        private bool HasReached(in WorldPosition place, in WorldPosition reached)
        {
            var rest = OnTheMap(place, reached);

            return rest.Length() <= PlaceReached || Vector2.Dot(rest, OnTheMap(legFrom, reached)) <= 0;
        }

        private static Vector2 OnTheMap(in WorldPosition from, in WorldPosition to)
        {
            var offset = from.GetOffset(to);

            return new Vector2(offset.X, offset.Y);
        }

        /// <summary>
        /// Ends it: the keys it holds are let go, and whoever waits for it is told how it went.
        /// </summary>
        public void End(CharacterCommands commands, PursuitOutcome outcome)
        {
            LetGo(commands);
            completion.TrySetResult(outcome);
        }

        /// <summary>
        /// Ends it with the keys left as they are: the character is gone, or is about to be stopped altogether.
        /// </summary>
        public void Abandon(PursuitOutcome outcome)
        {
            completion.TrySetResult(outcome);
        }

        /// <summary>
        /// Holds the turn key of the side the object is on, and lets it go once the object is ahead again.
        /// </summary>
        /// <param name="aside">How far to one side the object is, in degrees: to the right if positive.</param>
        private void Steer(CharacterCommands commands, float aside)
        {
            var wanted = turnKey;

            if (Math.Abs(aside) > SteerFrom)
                wanted = aside > 0 ? MotionCommand.TurnRight : MotionCommand.TurnLeft;
            else if (Math.Abs(aside) < SteerUntil || (aside > 0) != (turnKey == MotionCommand.TurnRight))
                wanted = MotionCommand.Invalid;

            if (wanted == turnKey)
                return;

            if (turnKey != MotionCommand.Invalid)
                commands.HandleKeyboardCommand((uint)turnKey, false);

            if (wanted != MotionCommand.Invalid)
                commands.HandleKeyboardCommand((uint)wanted, true);

            turnKey = wanted;
        }

        private void LetGo(CharacterCommands commands)
        {
            if (turnKey != MotionCommand.Invalid)
            {
                commands.HandleKeyboardCommand((uint)turnKey, false);
                turnKey = MotionCommand.Invalid;
            }

            if (goesForward)
            {
                commands.HandleKeyboardCommand((uint)MotionCommand.WalkForward, false);
                goesForward = false;
            }
        }

        /// <summary>
        /// A difference between two headings as a turn of half a circle at most: to the right if positive, to the left if negative.
        /// </summary>
        private static float ToOneSide(float degrees)
        {
            degrees %= 360f;

            if (degrees > 180f)
                return degrees - 360f;

            return degrees < -180f ? degrees + 360f : degrees;
        }
    }
}
