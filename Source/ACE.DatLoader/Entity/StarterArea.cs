using System.Collections.Generic;
using System.IO;

namespace ACE.DatLoader.Entity
{
    public class StarterArea : IUnpackable, IPackable
    {
        public string Name { get; set; }
        public List<Position> Locations { get; set; } = new List<Position>();

        public void Unpack(BinaryReader reader)
        {
            Name = reader.ReadPString(1);

            Locations.UnpackSmartArray(reader);
        }

        public void Pack(BinaryWriter writer)
        {
            writer.WritePString(Name, 1);

            Locations.PackSmartArray(writer);
        }
    }
}
