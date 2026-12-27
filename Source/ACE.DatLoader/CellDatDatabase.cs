using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;

using ACE.DatLoader.FileTypes;

namespace ACE.DatLoader
{
    public class CellDatDatabase : DatDatabase
    {
        /// <summary>
        /// Landblocks that are whole.
        /// </summary>
        private readonly ConcurrentDictionary<uint, bool> settled = new ConcurrentDictionary<uint, bool>();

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
        /// </summary>
        public bool AwaitsLandblock(uint cellId)
        {
            var landblockId = cellId | 0xFFFF;

            if (RequestRecord == null || settled.ContainsKey(landblockId))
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
                    var rooms = ReadFromDat<LandblockInfo>(infoId).NumCells;

                    for (var i = 0u; i < rooms; i++)
                    {
                        var roomId = (landblockId & 0xFFFF0000) + 0x100 + i;

                        if (Contains(roomId))
                            continue;

                        whole = false;
                        awaits |= Awaits(DatFileType.EnvCell, roomId);
                    }
                }
            }

            if (whole)
                settled.TryAdd(landblockId, true);

            return awaits;
        }

        /// <summary>
        /// Whether a landblock can be loaded: the dat has it and nothing more of it is expected.
        /// </summary>
        public bool HasLandblock(uint cellId) => !AwaitsLandblock(cellId) && Contains(cellId | 0xFFFF);

        public void ExtractLandblockContents(string path)
        {
            foreach (KeyValuePair<uint, DatFile> entry in AllFiles)
            {
                string thisFolder = Path.Combine(path, (entry.Value.ObjectId >> 16).ToString("X4"));

                if (!Directory.Exists(thisFolder))
                    Directory.CreateDirectory(thisFolder);

                // Use the DatReader to get the file data - file blocks can extend over block size.
                DatReader dr = GetReaderForFile(entry.Value.ObjectId);

                string hex = entry.Value.ObjectId.ToString("X8");
                string thisFile = Path.Combine(thisFolder, hex + ".bin");
                File.WriteAllBytes(thisFile, dr.Buffer);
            }
        }
    }
}
