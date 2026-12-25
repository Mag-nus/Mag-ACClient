using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.Entity;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// Looks for a way from where the character stands to an object, around what is in between.
    /// It goes over the ground square by square, the nearest to the object first, and has a probe try the walk from each square to the next.
    /// The way it finds is then made straight: every place that the character can walk past in a line is left out.<para />
    /// It does a part of the work at a time, so that a frame doesn't wait for all of it.
    /// The retail client has nothing of the kind.
    /// </summary>
    internal sealed class PathSearch
    {
        /// <summary>
        /// The meters of walks that a search may try before it gives up.
        /// On open ground that goes over some 65 m to every side.
        /// </summary>
        public const float MostMeters = 25000f;

        // The side of a square.
        // A door's opening is hardly wider than the body, and with wider squares fewer of the walks tried would go through it.
        private const float Square = 1f;

        private const float Diagonal = 1.41421356f;

        // How much more a square's distance to the object counts than the way already gone, which keeps the search from spreading sideways.
        private const float Greed = 1.2f;

        // Two places over the same square and no further apart in height than this are the same place. Others are on different floors.
        private const float SameFloor = 1.5f;

        // From this much further than near enough, the walk straight to the object is tried.
        private const float LastStretch = 1.5f;

        private static readonly (int X, int Y)[] steps = { (0, 1), (1, 0), (0, -1), (-1, 0), (1, 1), (1, -1), (-1, -1), (-1, 1) };

        private readonly PathProbe probe;
        private readonly Vector2 goal;
        private readonly float near;
        private readonly Vector2 shift;
        private readonly Func<Footing, bool> isThere;
        private readonly float metersBefore;
        private readonly Dictionary<(int X, int Y), Node> squares = new Dictionary<(int X, int Y), Node>();
        private readonly PriorityQueue<Node, float> open = new PriorityQueue<Node, float>();

        /// <param name="probe">What tries each walk.</param>
        /// <param name="start">Where the character stands.</param>
        /// <param name="goal">Where the object is.</param>
        /// <param name="near">How near the object the search heads for, in meters on the map.</param>
        /// <param name="isThere">
        /// Whether a body that stands at a place is at the object.
        /// A place that is near enough on the map may be on another floor, or have a wall between.
        /// </param>
        /// <param name="isShifted">Whether the squares lie half a square further north and east than those of a search that isn't.</param>
        public PathSearch(PathProbe probe, in Footing start, in WorldPosition goal, float near, Func<Footing, bool> isThere, bool isShifted = false)
        {
            IsShifted = isShifted;
            shift = isShifted ? new Vector2(Square / 2) : Vector2.Zero;

            this.probe = probe;
            this.near = near;
            this.isThere = isThere;
            this.goal = start.To(goal);

            Start = start;
            Goal = goal;
            metersBefore = probe.Meters;

            var first = new Node { Place = start };
            squares[(0, 0)] = first;
            open.Enqueue(first, 0);
        }

        public Footing Start { get; }

        public WorldPosition Goal { get; }

        public bool IsShifted { get; }

        /// <summary>
        /// The places to go by, in order, once a way is found. At the last of them the character is at the object.
        /// It is empty when the character is there where it stands.
        /// </summary>
        public List<Footing> Way { get; private set; }

        /// <summary>
        /// How many meters of walks it has tried.
        /// </summary>
        public float Meters => probe.Meters - metersBefore;

        /// <summary>
        /// Goes on looking.
        /// </summary>
        /// <param name="meters">How many meters of walks it may try this time.</param>
        /// <returns>True when it has found a way, false when there is none that it can find, and null when it hasn't finished.</returns>
        public bool? Advance(float meters)
        {
            var until = probe.Meters + meters;

            while (open.TryDequeue(out var node, out _))
            {
                // A square is queued again when a shorter way to it turns up. The first time it comes out counts.
                if (node.IsDone)
                    continue;

                node.IsDone = true;

                if (TryFinish(node))
                    return true;

                foreach (var step in steps)
                    TryStep(node, step.X, step.Y);

                if (Meters >= MostMeters)
                    return false;

                if (probe.Meters >= until)
                    return null;
            }

            return false;
        }

        /// <summary>
        /// A way straightened: of the places it goes by, only those are kept that the character can't walk past in a line.
        /// </summary>
        public static List<Footing> Straighten(PathProbe probe, in Footing start, List<Footing> places)
        {
            var way = new List<Footing>();
            var at = start;

            for (var from = -1; from < places.Count - 1;)
            {
                // The next place is one the search walked to. Further ones are tried twice as far each time, and then what lies between.
                var best = from + 1;
                var bestPlace = places[best];
                var blocked = places.Count;

                for (var span = 2; best + 1 < blocked; span *= 2)
                {
                    var tried = Math.Min(from + span, places.Count - 1);

                    if (TryLine(probe, at, places[tried], out var reached))
                    {
                        best = tried;
                        bestPlace = reached;

                        if (tried == places.Count - 1)
                            break;
                    }
                    else
                    {
                        blocked = tried;
                        break;
                    }
                }

                while (blocked - best > 1 && blocked < places.Count)
                {
                    var tried = (best + blocked) / 2;

                    if (TryLine(probe, at, places[tried], out var reached))
                    {
                        best = tried;
                        bestPlace = reached;
                    }
                    else
                        blocked = tried;
                }

                way.Add(bestPlace);
                at = bestPlace;
                from = best;
            }

            return way;
        }

        /// <summary>
        /// Whether the character can walk in a line from one place to another, and comes out on the same floor.
        /// </summary>
        /// <param name="reached">Where the walk ends. It may be the variable that holds the start, but not the one that holds the end.</param>
        public static bool TryLine(PathProbe probe, in Footing from, in Footing to, out Footing reached)
        {
            return probe.TryWalk(from, from.To(to.Position), out reached) && Math.Abs(reached.Height - to.Height) < SameFloor;
        }

        private bool TryFinish(Node node)
        {
            var end = node.Place;
            var walksOn = !isThere(end);

            // The last stretch, from a square that is not much further than near enough: the walk straight toward the object.
            if (walksOn)
            {
                var rest = goal - Start.To(node.Place.Position);
                var distance = rest.Length();

                if (distance <= near || distance > near + LastStretch)
                    return false;

                if (!probe.TryWalk(node.Place, rest * ((distance - near) / distance), out end) || !isThere(end))
                    return false;
            }

            var places = new List<Footing>();

            if (walksOn)
                places.Add(end);

            for (var back = node; back.From != null; back = back.From)
                places.Add(back.Place);

            places.Reverse();
            Way = Straighten(probe, Start, places);

            return true;
        }

        private void TryStep(Node node, int stepX, int stepY)
        {
            var x = node.X + stepX;
            var y = node.Y + stepY;
            var cost = node.Cost + (stepX != 0 && stepY != 0 ? Diagonal : 1f) * Square;

            // A place already come to by a way that is no longer: there is nothing to gain.
            var known = Find(x, y, node.Place.Height);
            if (known != null && (known.IsDone || known.Cost <= cost))
                return;

            var square = new Vector2(x, y) * Square + shift;

            if (!probe.TryWalk(node.Place, square - Start.To(node.Place.Position), out var reached))
                return;

            var there = Find(x, y, reached.Height);

            if (there == null)
            {
                squares.TryGetValue((x, y), out var others);
                there = new Node { Place = reached, X = x, Y = y, OtherFloor = others };
                squares[(x, y)] = there;
            }
            else if (there.IsDone || there.Cost <= cost)
                return;

            there.Cost = cost;
            there.From = node;

            open.Enqueue(there, cost + Greed * Math.Max(0, (goal - square).Length() - near));
        }

        private Node Find(int x, int y, float height)
        {
            squares.TryGetValue((x, y), out var node);

            while (node != null && Math.Abs(node.Place.Height - height) >= SameFloor)
                node = node.OtherFloor;

            return node;
        }

        /// <summary>
        /// A place the search has come to.
        /// </summary>
        private sealed class Node
        {
            public Footing Place;
            public int X;
            public int Y;

            // The length of the shortest way to it found so far, and the place before it on that way.
            public float Cost;
            public Node From;

            // Another place over the same square, on another floor.
            public Node OtherFloor;

            // Whether the steps from it have been tried.
            public bool IsDone;
        }
    }
}
