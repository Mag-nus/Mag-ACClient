using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ACE.DatLoader.Entity
{
    public class SoundData : IUnpackable, IPackable
    {

        public List<SoundTableData> Data { get; set; } = new List<SoundTableData>();
        // The tables inside this one, none in the retail files. retail: SoundTableData::UnPack reads each as it reads this.
        public Dictionary<uint, SoundData> SubTables { get; set; } = new Dictionary<uint, SoundData>();

        public void Unpack(BinaryReader reader)
        {
            Data.Unpack(reader);
            SubTables.Unpack(reader);
        }

        public void Pack(BinaryWriter writer)
        {
            Data.Pack(writer);
            SubTables.Pack(writer);
        }
    }
}
