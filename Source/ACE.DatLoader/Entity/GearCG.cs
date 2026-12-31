using System.IO;

namespace ACE.DatLoader.Entity
{
    public class GearCG : IUnpackable, IPackable
    {
        public string Name { get; set; }
        public uint ClothingTable { get; set; }
        public uint WeenieDefault { get; set; }

        public void Unpack(BinaryReader reader)
        {
            Name            = reader.ReadPString(1);
            ClothingTable   = reader.ReadUInt32();
            WeenieDefault   = reader.ReadUInt32();
        }

        public void Pack(BinaryWriter writer)
        {
            writer.WritePString(Name, 1);
            writer.Write(ClothingTable);
            writer.Write(WeenieDefault);
        }
    }
}
