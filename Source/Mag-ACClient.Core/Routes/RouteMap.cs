using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

using ACE.Entity;
using ACE.Physics.Common;

namespace Mag_ACClient.Core.Routes
{
    /// <summary>
    /// Works out the quickest way from one place in the world to another, on foot, through portals and by recalls.<para />
    /// It takes every walk to be a straight line at first, and looks at the ground only for the walks of the way that comes out best.
    /// If one of them turns out to be longer, or not to be possible, it works the way out again.<para />
    /// One serves every client in the process, from any thread.
    /// </summary>
    internal sealed class RouteMap
    {
        /// <summary>
        /// A place and what can be walked to from it: all of the land and the houses on it, or one dungeon.
        /// </summary>
        private readonly struct Spot
        {
            public Spot(WorldPosition position, uint area)
            {
                Position = position;
                Area = area;
                Map = LandMap.ToMap(position);
            }

            public WorldPosition Position { get; }

            public uint Area { get; }

            public Vector2 Map { get; }

            /// <summary>
            /// The least there can be to walk to another place that can be walked to.
            /// </summary>
            public float DistanceTo(in Spot other)
            {
                return Area == Land ? Vector2.Distance(Map, other.Map) : Vector3.Distance(Position.Frame.Origin, other.Position.Frame.Origin);
            }
        }

        /// <summary>
        /// A place the way can lead by: its start, or where a recall or a portal ends.
        /// </summary>
        private struct Stop
        {
            public Spot Spot;
            public double Seconds;
            public bool IsDone;

            // How the character gets here: from which stop, and with which portal, or with a recall if that is -1.
            public int Before;
            public int Portal;
        }

        private const uint Land = 0;

        // From live runs: a recall's gesture takes 15 s and portal space 7. A portal takes a moment to walk into, and ACE wants 3.5 s between two.
        // By a spell or an item it took 7 to 13.5 s, with the change of weapon.
        private const double RecallSeconds = 22;
        private const double SpellSeconds = 12;
        private const double PortalSeconds = 10;

        private readonly LandMap land;
        private readonly RoomMap rooms;
        private readonly Lazy<Places> places;

        public RouteMap(PhysicsData data)
        {
            land = new LandMap(data);
            rooms = new RoomMap(data.CellDat);
            places = new Lazy<Places>(() => new Places(this));
        }

        /// <summary>
        /// The portals and where they lead, arranged for the search.
        /// </summary>
        private sealed class Places
        {
            public readonly Spot[] Entrances;
            public readonly Spot[] Landings;
            public readonly int[] LandingOf;
            public readonly Dictionary<uint, List<int>> PortalsIn = new Dictionary<uint, List<int>>();

            /// <summary>
            /// The meters to walk from each landing to the portals that were looked at, which don't change. Infinity when there is no way.
            /// </summary>
            public readonly ConcurrentDictionary<int, float>[] Walks;

            public Places(RouteMap map)
            {
                var portals = PortalList.Portals;
                var landings = new List<Spot>();
                var known = new Dictionary<WorldPosition, int>();
                Entrances = new Spot[portals.Count];
                LandingOf = new int[portals.Count];

                for (var i = 0; i < portals.Count; i++)
                {
                    Entrances[i] = map.SpotAt(portals[i].Position);

                    if (!PortalsIn.TryGetValue(Entrances[i].Area, out var there))
                        PortalsIn[Entrances[i].Area] = there = new List<int>();

                    there.Add(i);

                    if (!known.TryGetValue(portals[i].Destination, out LandingOf[i]))
                    {
                        known[portals[i].Destination] = LandingOf[i] = landings.Count;
                        landings.Add(map.SpotAt(portals[i].Destination));
                    }
                }

                Landings = landings.ToArray();
                Walks = new ConcurrentDictionary<int, float>[Landings.Length];
            }
        }

        /// <summary>
        /// Works out the way. Returns null when there is none.
        /// </summary>
        public Route Plan(RouteRequest request)
        {
            var known = places.Value;
            var goals = new Spot[request.Goal.Places.Count];

            for (var i = 0; i < goals.Length; i++)
                goals[i] = SpotAt(request.Goal.Places[i]);

            // The start and the recalls come first among the stops, and then where each portal ends.
            var first = 1 + request.Recalls.Count;
            var stops = new Stop[first + known.Landings.Length];
            stops[0].Spot = SpotAt(request.From);

            for (var i = 0; i < request.Recalls.Count; i++)
                stops[1 + i].Spot = SpotAt(request.Recalls[i].Position.Value);

            for (var i = 0; i < known.Landings.Length; i++)
                stops[first + i].Spot = known.Landings[i];

            var usable = new bool[known.Entrances.Length];
            for (var i = 0; i < usable.Length; i++)
            {
                var portal = PortalList.Portals[i];
                usable[i] = portal.Takes(request.Level) && (request.UsesQuestPortals || portal.Quest.Length == 0) && !request.Closed.Contains(portal);
            }

            // The walks of this plan alone: from the start and the recalls to a portal, and from anywhere to the goal, which has a number below 0.
            var walks = new Dictionary<(int Stop, int To), float>();

            while (true)
            {
                var last = Search(request, known, stops, first, goals, usable, walks, out var goal);
                if (last < 0)
                    return null;

                var isSettled = true;
                var to = -1 - goal;

                for (var at = last; at >= 0; to = stops[at].Portal, at = stops[at].Before)
                {
                    // A recall is made from where the character stands.
                    if (at < last && to == -1)
                        continue;

                    var end = to < 0 ? goals[-1 - to] : known.Entrances[to];
                    var before = WalkFrom(known, stops, first, walks, at, to) ?? -1;

                    if (before < 0)
                    {
                        var meters = Measure(stops[at].Spot, end);
                        Keep(known, first, walks, at, to, meters);
                        isSettled &= meters <= stops[at].Spot.DistanceTo(end) + 1;
                    }
                }

                if (isSettled)
                    return Describe(request, known, stops, goals, last, goal);
            }
        }

        private int Search(RouteRequest request, Places known, Stop[] stops, int first, Spot[] goals, bool[] usable,
            Dictionary<(int Stop, int To), float> walks, out int goal)
        {
            var open = new PriorityQueue<int, double>();
            var best = double.PositiveInfinity;
            var last = -1;
            goal = -1;

            for (var i = 0; i < stops.Length; i++)
            {
                stops[i].Seconds = i == 0 ? 0 : i < first ? GetSeconds(request.Recalls[i - 1]) : double.PositiveInfinity;
                stops[i].Before = i > 0 && i < first ? 0 : -1;
                stops[i].Portal = -1;
                stops[i].IsDone = false;

                if (i < first)
                    open.Enqueue(i, stops[i].Seconds);
            }

            while (open.TryDequeue(out var at, out var seconds) && seconds < best)
            {
                if (stops[at].IsDone)
                    continue;

                stops[at].IsDone = true;
                var spot = stops[at].Spot;

                for (var i = 0; i < goals.Length; i++)
                {
                    if (goals[i].Area != spot.Area)
                        continue;

                    var meters = WalkFrom(known, stops, first, walks, at, -1 - i) ?? spot.DistanceTo(goals[i]);
                    var there = seconds + Math.Max(0, meters - request.Within) / request.Speed;

                    if (there < best)
                    {
                        best = there;
                        last = at;
                        goal = i;
                    }
                }

                if (!known.PortalsIn.TryGetValue(spot.Area, out var portals))
                    continue;

                var measured = at >= first ? known.Walks[at - first] : null;

                foreach (var portal in portals)
                {
                    if (!usable[portal])
                        continue;

                    var next = first + known.LandingOf[portal];
                    var meters = spot.DistanceTo(known.Entrances[portal]);

                    if (seconds + PortalSeconds + meters / request.Speed >= stops[next].Seconds)
                        continue;

                    if (measured != null && measured.TryGetValue(portal, out var walked) || at < first && walks.TryGetValue((at, portal), out walked))
                        meters = walked;

                    var there = seconds + PortalSeconds + meters / request.Speed;

                    if (there < stops[next].Seconds && there < best)
                    {
                        stops[next].Seconds = there;
                        stops[next].Before = at;
                        stops[next].Portal = portal;
                        open.Enqueue(next, there);
                    }
                }
            }

            return last;
        }

        private static float? WalkFrom(Places known, Stop[] stops, int first, Dictionary<(int Stop, int To), float> walks, int at, int to)
        {
            if (at >= first && to >= 0)
                return known.Walks[at - first] is { } measured && measured.TryGetValue(to, out var meters) ? meters : null;

            return walks.TryGetValue((at, to), out var walked) ? walked : null;
        }

        private static void Keep(Places known, int first, Dictionary<(int Stop, int To), float> walks, int at, int to, float meters)
        {
            if (at < first || to < 0)
            {
                walks[(at, to)] = meters;
                return;
            }

            if (known.Walks[at - first] == null)
                Interlocked.CompareExchange(ref known.Walks[at - first], new ConcurrentDictionary<int, float>(), null);

            known.Walks[at - first][to] = meters;
        }

        /// <summary>
        /// The meters there are to walk between two places of one area, or infinity.
        /// </summary>
        private float Measure(in Spot from, in Spot to)
        {
            float meters;

            if (from.Area == Land)
                return land.TryFindWay(from.Map, to.Map, out _, out meters) ? meters : float.PositiveInfinity;

            if (!rooms.TryFindWay(from.Position.Cell, to.Position.Cell, out _, out meters))
                return float.PositiveInfinity;

            return Math.Max(meters, from.DistanceTo(to));
        }

        private static double GetSeconds(Recall recall)
        {
            return recall.Place != null ? RecallSeconds : SpellSeconds;
        }

        private Route Describe(RouteRequest request, Places known, Stop[] stops, Spot[] goals, int last, int goal)
        {
            var steps = new List<RouteStep>();

            // Backward, from the end.
            AddWalk(steps, request, stops[last].Spot, goals[goal], null, request.Within);

            for (var at = last; stops[at].Before >= 0; at = stops[at].Before)
            {
                var number = stops[at].Portal;

                if (number < 0)
                {
                    var recall = request.Recalls[at - 1];
                    steps.Add(new RouteStep { Kind = RouteStepKind.Recall, Name = recall.Name, Recall = recall, Position = recall.Position.Value, Seconds = GetSeconds(recall) });
                    continue;
                }

                var portal = PortalList.Portals[number];
                steps.Add(new RouteStep { Kind = RouteStepKind.Portal, Name = portal.Name, Portal = portal, Position = portal.Destination, Seconds = PortalSeconds });
                AddWalk(steps, request, stops[stops[at].Before].Spot, known.Entrances[number], portal, 0);
            }

            steps.Reverse();
            return new Route(steps);
        }

        private void AddWalk(List<RouteStep> steps, RouteRequest request, in Spot from, in Spot to, MappedPortal portal, float within)
        {
            var way = new List<WorldPosition>();
            float meters;

            if (from.Area == Land && land.TryFindWay(from.Map, to.Map, out var corners, out meters))
            {
                for (var i = 0; i < corners.Count - 1; i++)
                    way.Add(LandMap.FromMap(corners[i]));
            }
            else
                meters = Measure(from, to);

            if (meters <= within)
                return;

            way.Add(to.Position);
            steps.Add(new RouteStep
            {
                Kind = RouteStepKind.Walk, Name = portal?.Name, Portal = portal, Position = to.Position, Way = way, Meters = meters, Seconds = meters / request.Speed,
            });
        }

        private Spot SpotAt(in WorldPosition position)
        {
            var isInside = position.IsIndoors && !rooms.LeadsOutside(position.Cell);
            return new Spot(position, isInside ? position.Landblock : Land);
        }
    }
}
