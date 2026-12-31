using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using ACE.DatLoader.FileTypes;

namespace ACE.DatLoader
{
    public class CellDatDatabase : DatDatabase
    {
        /// <summary>
        /// Landblocks that are whole, and apart from them those that have what they show from outdoors.
        /// </summary>
        private readonly ConcurrentDictionary<(uint, bool), bool> settled = new ConcurrentDictionary<(uint, bool), bool>();

        /// <summary>
        /// Asks for a record that the dat lacks, and says whether it is still expected. Null where nothing downloads records.
        /// </summary>
        public Func<DatFileType, uint, bool> RequestRecord { get; set; }

        public CellDatDatabase(string filename, bool keepOpen = false) : base(filename, keepOpen)
        {
        }

        /// <summary>
        /// Whether a record the dat lacks is still expected. Asks for it if so.
        /// </summary>
        public bool Awaits(DatFileType type, uint fileId) => !Contains(fileId) && RequestRecord != null && RequestRecord(type, fileId);

        /// <summary>
        /// Whether anything of a cell's landblock is still expected: its terrain, its info or one of its rooms. Asks for what is missing.
        /// For an outdoor cell the only rooms are those the portals of the buildings name: the dungeon under the land isn't asked for.
        /// retail: CLandBlockInfo::PreFetchCells and, indoors, CEnvCell::PreFetchCells
        /// </summary>
        public bool AwaitsLandblock(uint cellId)
        {
            var landblockId = cellId | 0xFFFF;
            var indoors = IsIndoors(cellId);

            if (RequestRecord == null || settled.ContainsKey((landblockId, indoors)))
                return false;

            // The info comes with the landblock.
            if (Awaits(DatFileType.LandBlock, landblockId))
                return true;

            var awaits = false;
            var whole = Contains(landblockId);

            if (whole && ReadFromDat<CellLandblock>(landblockId).HasObjects)
            {
                var infoId = landblockId - 1;

                if (Awaits(DatFileType.LandBlockInfo, infoId))
                    return true;

                whole = Contains(infoId);

                if (whole)
                {
                    var info = ReadFromDat<LandblockInfo>(infoId);
                    var rooms = indoors
                        ? Enumerable.Range(0x100, (int)info.NumCells).Select(room => (uint)room)
                        : info.Buildings.SelectMany(building => building.Portals)
                            .SelectMany(portal => portal.StabList.Append(portal.OtherCellId))
                            .Where(room => room >= 0x100 && room < 0x100 + info.NumCells)
                            .Select(room => (uint)room)
                            .Distinct();

                    foreach (var room in rooms)
                    {
                        var roomId = (landblockId & 0xFFFF0000) + room;

                        if (Contains(roomId))
                            continue;

                        whole = false;
                        awaits |= Awaits(DatFileType.EnvCell, roomId);
                    }
                }
            }

            if (whole)
                settled.TryAdd((landblockId, indoors), true);

            return awaits;
        }

        /// <summary>
        /// Whether the dat has all of a cell's landblock that <see cref="AwaitsLandblock"/> looks for, which is not so after records were given up.
        /// </summary>
        public bool IsWhole(uint cellId) => !AwaitsLandblock(cellId) && (RequestRecord == null || settled.ContainsKey((cellId | 0xFFFF, IsIndoors(cellId))));

        private static bool IsIndoors(uint cellId) => (cellId & 0xFFFF) is >= 0x100 and < 0xFFFE;

        /// <summary>
        /// Whether a landblock can be loaded: the dat has it and nothing more of it is expected.
        /// </summary>
        public bool HasLandblock(uint cellId)
        {
            var landblockId = cellId | 0xFFFF;

            // Where records are downloaded, one without the info it needs is not loaded either: it would stay without its buildings.
            return !AwaitsLandblock(cellId) && Contains(landblockId)
                && (RequestRecord == null || Contains(landblockId - 1) || !ReadFromDat<CellLandblock>(landblockId).HasObjects);
        }

        public void ExtractLandblockContents(string path)
        {
            foreach (KeyValuePair<uint, DatFile> entry in AllFiles)
            {
                string thisFolder = Path.Combine(path, (entry.Value.ObjectId >> 16).ToString("X4"));

                if (!Directory.Exists(thisFolder))
                    Directory.CreateDirectory(thisFolder);

                // Use the DatReader to get the file data - file blocks can extend over block size.
                DatReader dr = GetReaderForFile(entry.Value.ObjectId) ?? GetRawReaderForFile(entry.Value.ObjectId);

                string hex = entry.Value.ObjectId.ToString("X8");
                string thisFile = Path.Combine(thisFolder, hex + ".bin");
                File.WriteAllBytes(thisFile, dr.Buffer);
            }
        }
    }
}
