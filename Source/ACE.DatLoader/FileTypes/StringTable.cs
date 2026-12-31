using System.Collections.Generic;
using System.IO;

using ACE.DatLoader.Entity;

namespace ACE.DatLoader.FileTypes
{
    [DatFileType(DatFileType.StringTable)]
    public class StringTable : FileType
    {
        public static uint CharacterTitle_FileID = 0x2300000E;

        public uint Version { get; set; }

        public byte StringTableDataBucketSizeIndex { get; set; }

        public List<StringTableData> StringTableData { get; set; } = new List<StringTableData>();

        public override void Unpack(BinaryReader reader)
        {
            Id = reader.ReadUInt32();

            Version = reader.ReadUInt32();

            StringTableDataBucketSizeIndex = reader.ReadByte();

            StringTableData.UnpackSmartArray(reader);
        }

        public override void Pack(BinaryWriter writer)
        {
            writer.Write(Id);

            writer.Write(Version);

            writer.Write(StringTableDataBucketSizeIndex);

            StringTableData.PackSmartArray(writer);
        }
    }
}
