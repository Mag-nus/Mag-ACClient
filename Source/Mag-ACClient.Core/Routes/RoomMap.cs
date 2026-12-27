using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;

namespace Mag_ACClient.Core.Routes
{
    /// <summary>
    /// How the indoor cells of the dat files hang together, to tell which places of a dungeon can be walked to from which, and what leads outside.
    /// Doors count as open.<para />
    /// One serves every client in the process, from any thread.
    /// </summary>
    internal sealed class RoomMap
    {
        private sealed class Room
        {
            public Vector3 Origin;
            public uint[] Next;
            public bool HasWayOut;
        }

        // What a cell's opening has for a neighbor when it opens to the land.
        private const ushort Outside = 0xFFFF;

        private readonly CellDatDatabase dat;
        private readonly ConcurrentDictionary<uint, Room> rooms = new ConcurrentDictionary<uint, Room>();
        private readonly ConcurrentDictionary<uint, bool> leadsOutside = new ConcurrentDictionary<uint, bool>();

        public RoomMap(CellDatDatabase dat)
        {
            this.dat = dat;
        }

        /// <summary>
        /// Whether one can walk out onto the land from an indoor cell, as from a house, and not from a dungeon.
        /// Nothing but the answer is kept: it is asked about the ends of every portal, and there are a thousand dungeons.
        /// </summary>
        public bool LeadsOutside(uint cell)
        {
            if (leadsOutside.TryGetValue(cell, out var known))
                return known;

            var seen = new HashSet<uint> { cell };

            // The land opens into buildings only, and most dungeons have a landblock without any.
            if (!HasBuildings(cell))
                return leadsOutside[cell] = false;

            var queue = new Queue<uint>();
            queue.Enqueue(cell);
            var leadsOut = false;

            while (queue.TryDequeue(out var at))
            {
                var room = rooms.TryGetValue(at, out var kept) ? kept : Read(at);
                leadsOut |= room.HasWayOut;

                foreach (var next in room.Next)
                {
                    if (seen.Add(next))
                        queue.Enqueue(next);
                }
            }

            // They all hang together, so it goes for each of them.
            foreach (var one in seen)
                leadsOutside[one] = leadsOut;

            return leadsOut;
        }

        /// <summary>
        /// Looks for a way from one place in a dungeon to another of the same dungeon, cell by cell.
        /// </summary>
        /// <param name="way">The cells to go through, the first and the last among them.</param>
        public bool TryFindWay(uint from, uint to, out List<uint> way, out float meters)
        {
            way = null;
            meters = 0;

            var known = new Dictionary<uint, (float Meters, uint Before)> { [from] = (0, 0) };
            var open = new PriorityQueue<uint, float>();
            open.Enqueue(from, 0);

            while (open.TryDequeue(out var cell, out var soFar))
            {
                if (soFar > known[cell].Meters)
                    continue;

                if (cell == to)
                {
                    meters = soFar;
                    way = new List<uint>();

                    for (var at = to; at != from; at = known[at].Before)
                        way.Add(at);

                    way.Add(from);
                    way.Reverse();
                    return true;
                }

                var room = Get(cell);

                foreach (var next in room.Next)
                {
                    var there = soFar + Vector3.Distance(room.Origin, Get(next).Origin);

                    if (known.TryGetValue(next, out var before) && before.Meters <= there)
                        continue;

                    known[next] = (there, cell);
                    open.Enqueue(next, there);
                }
            }

            return false;
        }

        private bool HasBuildings(uint cell)
        {
            var id = cell & 0xFFFF0000 | 0xFFFE;

            if (!dat.AllFiles.ContainsKey(id))
                return false;

            var info = new LandblockInfo();
            Unpack(info, id);
            return info.Buildings.Count > 0;
        }

        private Room Get(uint cell)
        {
            return rooms.TryGetValue(cell, out var known) ? known : rooms.GetOrAdd(cell, Read(cell));
        }

        private Room Read(uint id)
        {
            var next = new List<uint>();

            if (!dat.AllFiles.ContainsKey(id))
                return new Room { Next = next.ToArray() };

            var cell = new EnvCell();
            Unpack(cell, id);
            var hasWayOut = false;

            foreach (var portal in cell.CellPortals)
            {
                if (portal.OtherCellId == Outside)
                    hasWayOut = true;
                else
                    next.Add(id & 0xFFFF0000 | portal.OtherCellId);
            }

            return new Room { Origin = cell.Position.Origin, Next = next.ToArray(), HasWayOut = hasWayOut };
        }

        /// <summary>
        /// Reads a file of the dat. Not with ReadFromDat, which would keep all of it for as long as the process runs.
        /// </summary>
        private void Unpack(FileType file, uint id)
        {
            using (var reader = new BinaryReader(new MemoryStream(dat.GetReaderForFile(id).Buffer)))
                file.Unpack(reader);
        }
    }
}
