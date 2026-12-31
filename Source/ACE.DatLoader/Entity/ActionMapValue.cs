using System.Collections.Generic;
using System.IO;

namespace ACE.DatLoader.Entity
{
    public class ActionMapValue : IUnpackable, IPackable
    {
        public uint MagicNumber { get; set; } // 0
        public byte DummyFlag { get; set; }    // a bool that the client writes as false and keeps nowhere
        public uint ToggleType { get; set; }
        public List<uint> ListDummy { get; set; } = new List<uint>();
        public UserBindingValue UserBindingData { get; set; }

        public void Unpack(BinaryReader reader)
        {
            MagicNumber = reader.ReadUInt32();
            DummyFlag = reader.ReadByte();
            ToggleType = reader.ReadUInt32();
            ListDummy.Unpack(reader);
            UserBindingData = new UserBindingValue();
            UserBindingData.Unpack(reader); 
        }

        public void Pack(BinaryWriter writer)
        {
            writer.Write(MagicNumber);
            writer.Write(DummyFlag);
            writer.Write(ToggleType);
            ListDummy.Pack(writer);
            UserBindingData.Pack(writer);
        }
    }
}
