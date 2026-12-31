using ACE.DatLoader.Entity;
using System;
using System.Collections.Generic;
using System.IO;

namespace ACE.DatLoader.FileTypes
{
    /// <summary>
    /// SoundTable files contain a listing of which Wav types to play in response to certain events.
    /// They are located in the client_portal.dat and are files starting with 0x20
    /// </summary>
    [DatFileType(DatFileType.SoundTable)]
    public class SoundTable:FileType
    {
        public uint HashKey { get; set; }

        // The table's sounds of its own, under no Enum.Sound. The same in every file.
        public List<SoundTableData> RootData { get; set; } = new List<SoundTableData>();

        // The uint key corresponds to an Enum.Sound
        public Dictionary<uint, SoundData> Data { get; set; } = new Dictionary<uint, SoundData>();
        public ushort DataBucketSize { get; set; }

        public override void Unpack(BinaryReader reader)
        {
            Id = reader.ReadUInt32();
            HashKey = reader.ReadUInt32();
            RootData.Unpack(reader);
            DataBucketSize = Data.UnpackPackedHashTable(reader);
        }

        public override void Pack(BinaryWriter writer)
        {
            writer.Write(Id);
            writer.Write(HashKey);
            RootData.Pack(writer);
            Data.PackPackedHashTable(writer, DataBucketSize);
        }
    }
}
