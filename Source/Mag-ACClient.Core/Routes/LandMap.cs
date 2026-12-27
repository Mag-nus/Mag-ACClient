using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;

using ACE.Entity;
using ACE.Physics.Common;

namespace Mag_ACClient.Core.Routes
{
    /// <summary>
    /// The land of the world in squares of 12 m, to look for a way over kilometers of it: around the sea, and around slopes that are too steep to
    /// walk up.
    /// It is made from the physics' own ground, and only as far as it is asked about. Walls, trees and houses aren't in it:
    /// <see cref="Motion"/> gets around those as the character comes to them.<para />
    /// One serves every client in the process, from any thread.
    /// </summary>
    internal sealed class LandMap
    {
        private const float Side = 12f;
        private const int SidesInBlock = 16;
        private const int BlocksAcross = 255;
        private const int Across = SidesInBlock * BlocksAcross;

        /// <summary>
        /// How far from a place that can't be walked on itself, such as the foot of a cliff, the nearest that can be is looked for.
        /// </summary>
        private const int MostSquaresAside = 3;

        private const float Diagonal = 1.41421356f;

        private static readonly (int X, int Y)[] steps = { (0, 1), (1, 0), (0, -1), (-1, 0), (1, 1), (1, -1), (-1, -1), (-1, 1) };

        private readonly PhysicsWorld world;
        private readonly ConcurrentDictionary<int, bool[]> blocks = new ConcurrentDictionary<int, bool[]>();

        public LandMap(PhysicsData data)
        {
            world = new PhysicsWorld(data);
        }

        /// <summary>
        /// How many landblocks have been read.
        /// </summary>
        public int BlockCount => blocks.Count;

        /// <summary>
        /// Where a position is on the whole map, in meters from its south-west corner.
        /// </summary>
        public static Vector2 ToMap(in WorldPosition position)
        {
            return new Vector2(
                position.LandblockX * WorldPosition.LandblockLength + position.Frame.Origin.X,
                position.LandblockY * WorldPosition.LandblockLength + position.Frame.Origin.Y);
        }

        /// <summary>
        /// The place outdoors at a point of the map. It doesn't say how high it is.
        /// </summary>
        public static WorldPosition FromMap(Vector2 point)
        {
            const float cellLength = 24f;

            var blockX = (uint)(point.X / WorldPosition.LandblockLength);
            var blockY = (uint)(point.Y / WorldPosition.LandblockLength);
            var inBlock = new Vector3(point.X - blockX * WorldPosition.LandblockLength, point.Y - blockY * WorldPosition.LandblockLength, 0);
            var cell = 1 + (uint)(inBlock.X / cellLength) * 8 + (uint)(inBlock.Y / cellLength);

            return new WorldPosition(blockX << 24 | blockY << 16 | cell, inBlock, Quaternion.Identity);
        }

        /// <summary>
        /// Looks for a way over the land.
        /// </summary>
        /// <param name="way">The corners of the way, the last of them the end.</param>
        /// <returns>False when there is none, or none that isn't many times as long as the straight line.</returns>
        public bool TryFindWay(Vector2 from, Vector2 to, out List<Vector2> way, out float meters)
        {
            way = null;
            meters = 0;

            if (!TryGetOpenSquare(from, out var start) || !TryGetOpenSquare(to, out var end))
                return false;

            if (IsLineOpen(from, to))
            {
                way = new List<Vector2> { to };
                meters = Vector2.Distance(from, to);
                return true;
            }

            var straight = Vector2.Distance(from, to) / Side;
            var most = 3000 + (int)Math.Min(3 * straight * straight, 150000);

            // A way that isn't there is mostly given away by one of the two ends, such as a small island. So a second search goes the other way.
            var search = new Search(this, start, end);
            var back = new Search(this, end, start);

            for (var count = 0; count < most; count++)
            {
                if (search.Advance() is bool found)
                {
                    if (!found)
                        return false;

                    way = Straighten(from, search.GetWay(), to);
                    break;
                }

                if (back.Advance() == false)
                    return false;
            }

            if (way == null)
                return false;

            var last = from;
            foreach (var corner in way)
            {
                meters += Vector2.Distance(last, corner);
                last = corner;
            }

            return true;
        }

        /// <summary>
        /// Whether the character can stand on a square: it isn't too steep, and not in a landblock that is all water.
        /// </summary>
        private bool IsOpen(int x, int y)
        {
            if (x < 0 || y < 0 || x >= Across || y >= Across)
                return false;

            return GetBlock(x / SidesInBlock, y / SidesInBlock)[x % SidesInBlock * SidesInBlock + y % SidesInBlock];
        }

        private bool[] GetBlock(int blockX, int blockY)
        {
            var number = blockX << 8 | blockY;
            return blocks.TryGetValue(number, out var known) ? known : blocks.GetOrAdd(number, Read((uint)number << 16 | 0xFFFF));
        }

        private bool[] Read(uint landblockId)
        {
            var open = new bool[SidesInBlock * SidesInBlock];

            if (!world.Data.CellDat.AllFiles.ContainsKey(landblockId))
                return open;

            var block = world.CreateLandblock(landblockId);

            // The physics lets nobody into a landblock that is all water, and has everybody wade through other water.
            if (block.WaterType == WaterType.EntirelyWater)
                return open;

            for (var x = 0; x < SidesInBlock; x++)
            {
                for (var y = 0; y < SidesInBlock; y++)
                {
                    var middle = new Vector2((x + 0.5f) * Side, (y + 0.5f) * Side);
                    open[x * SidesInBlock + y] = IsWalkable(block.LandCells[x / 2 * Landblock.SideCellCount + y / 2], middle);
                }
            }

            return open;
        }

        /// <summary>
        /// Whether the ground at a point is flat enough. The point can lie on the line between a cell's two triangles, which both have to be then.
        /// </summary>
        private static bool IsWalkable(LandCell cell, Vector2 point)
        {
            foreach (var polygon in cell.Polygons)
            {
                if (polygon.Plane.Normal.Z < PhysicsGlobals.FloorZ && Contains(polygon.Vertices, point))
                    return false;
            }

            return true;
        }

        private static bool Contains(Vector3[] corners, Vector2 point)
        {
            const float slack = 0.01f;
            var isLeft = false;
            var isRight = false;

            for (var i = 0; i < corners.Length; i++)
            {
                var from = corners[i];
                var to = corners[(i + 1) % corners.Length];
                var side = (to.X - from.X) * (point.Y - from.Y) - (to.Y - from.Y) * (point.X - from.X);

                isLeft |= side > slack;
                isRight |= side < -slack;
            }

            return !(isLeft && isRight);
        }

        private bool TryGetOpenSquare(Vector2 point, out int square)
        {
            var x = (int)(point.X / Side);
            var y = (int)(point.Y / Side);
            var nearest = float.MaxValue;
            square = -1;

            for (var i = x - MostSquaresAside; i <= x + MostSquaresAside; i++)
            {
                for (var j = y - MostSquaresAside; j <= y + MostSquaresAside; j++)
                {
                    var aside = i == x && j == y ? -1 : Vector2.DistanceSquared(point, MiddleOf(i, j));

                    if (aside < nearest && IsOpen(i, j))
                    {
                        nearest = aside;
                        square = i * Across + j;
                    }
                }
            }

            return square >= 0;
        }

        private static Vector2 MiddleOf(int x, int y)
        {
            return new Vector2((x + 0.5f) * Side, (y + 0.5f) * Side);
        }

        private static Vector2 MiddleOf(int square)
        {
            return MiddleOf(square / Across, square % Across);
        }

        private bool IsLineOpen(Vector2 from, Vector2 to)
        {
            var count = (int)MathF.Ceiling(Vector2.Distance(from, to) / (Side / 3));

            for (var i = 0; i <= count; i++)
            {
                var point = count == 0 ? to : Vector2.Lerp(from, to, i / (float)count);

                if (!IsOpen((int)(point.X / Side), (int)(point.Y / Side)))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Leaves out the squares that needn't be gone by one after the other.
        /// </summary>
        private List<Vector2> Straighten(Vector2 from, List<int> squares, Vector2 to)
        {
            var way = new List<Vector2>();
            var at = from;

            for (var i = 0; i < squares.Count; i++)
            {
                var next = i + 1 < squares.Count ? MiddleOf(squares[i + 1]) : to;

                if (IsLineOpen(at, next))
                    continue;

                at = MiddleOf(squares[i]);
                way.Add(at);
            }

            way.Add(to);
            return way;
        }

        /// <summary>
        /// An A* search from one square to another, a square at a time.
        /// </summary>
        private sealed class Search
        {
            private readonly LandMap map;
            private readonly int start;
            private readonly int end;
            private readonly Dictionary<int, (float Meters, int Before, bool IsDone)> squares = new Dictionary<int, (float Meters, int Before, bool IsDone)>();
            private readonly PriorityQueue<int, float> open = new PriorityQueue<int, float>();

            public Search(LandMap map, int start, int end)
            {
                this.map = map;
                this.start = start;
                this.end = end;

                squares[start] = (0, -1, false);
                open.Enqueue(start, 0);
            }

            /// <summary>
            /// Looks at one more square. Returns true at the end, false when there are no more to look at, and null otherwise.
            /// </summary>
            public bool? Advance()
            {
                while (open.TryDequeue(out var square, out _))
                {
                    var (meters, before, isDone) = squares[square];
                    if (isDone)
                        continue;

                    if (square == end)
                        return true;

                    squares[square] = (meters, before, true);
                    var x = square / Across;
                    var y = square % Across;

                    foreach (var (stepX, stepY) in steps)
                    {
                        if (!map.IsOpen(x + stepX, y + stepY))
                            continue;

                        var isAslant = stepX != 0 && stepY != 0;
                        if (isAslant && !(map.IsOpen(x + stepX, y) && map.IsOpen(x, y + stepY)))
                            continue;

                        var next = (x + stepX) * Across + y + stepY;
                        var there = meters + (isAslant ? Side * Diagonal : Side);

                        if (squares.TryGetValue(next, out var known) && known.Meters <= there)
                            continue;

                        squares[next] = (there, square, false);
                        open.Enqueue(next, there + LeftFrom(x + stepX, y + stepY));
                    }

                    return null;
                }

                return false;
            }

            public List<int> GetWay()
            {
                var way = new List<int>();

                for (var square = end; square != start; square = squares[square].Before)
                    way.Add(square);

                way.Add(start);
                way.Reverse();
                return way;
            }

            private float LeftFrom(int x, int y)
            {
                var aside = Math.Abs(x - end / Across);
                var along = Math.Abs(y - end % Across);

                return Side * (Math.Max(aside, along) + (Diagonal - 1) * Math.Min(aside, along));
            }
        }
    }
}
