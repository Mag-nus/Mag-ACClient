using System.Collections.Generic;
using System.IO;

using ACE.DatLoader.Entity;

namespace ACE.DatLoader.FileTypes
{
    [DatFileType(DatFileType.TabooTable)]
    public class TabooTable : FileType
    {
        public const uint FILE_ID = 0x0E00001E;

        // The audience whose patterns the client's chat filter takes
        private const uint ChatAudience = 1;

        /// <summary>
        /// The key is the audience the patterns are for.
        /// </summary>
        public Dictionary<uint, TabooTableEntry> TabooTableEntries { get; set; } = new Dictionary<uint, TabooTableEntry>();
        public byte TabooTableEntriesBucketSizeIndex { get; set; }

        public override void Unpack(BinaryReader reader)
        {
            Id = reader.ReadUInt32();

            // The client (TabooTable::Serialize) reads a table of tables: for each key, a table of pattern lists.
            TabooTableEntriesBucketSizeIndex = reader.ReadByte();
            var length = reader.ReadCompressedUInt32();

            TabooTableEntries.Unpack(reader, length);
        }

        public override void Pack(BinaryWriter writer)
        {
            writer.Write(Id);

            writer.Write(TabooTableEntriesBucketSizeIndex);
            TabooTableEntries.PackSmartArray(writer);
        }

        public bool ContainsBadWord(string input) => TabooTableEntries.TryGetValue(ChatAudience, out var entry) && entry.ContainsBadWord(input);
    }
}
