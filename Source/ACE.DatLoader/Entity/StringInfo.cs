using ACE.DatLoader.FileTypes;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ACE.DatLoader.Entity
{
    public class StringInfo : IUnpackable, IPackable
    {
        public byte m_strToken { get; set; }

        // This is the Hashed string value, the key in the TableId
        public uint StringId { get; set; }
        // The StringTable (0x23) to lookup the StringId in.
        public uint TableId { get; set; }
        public byte m_Override { get; set; }
        public byte VariablesBucketSizeIndex { get; set; }
        public Dictionary<uint, StringInfoData> Variables { get; set; } = new Dictionary<uint, StringInfoData>();

        public List<string> Strings { get; set; }

        // The text itself, in place of StringId and TableId when m_strToken is LiteralToken
        public string Text { get; set; }

        public const byte LiteralToken = 1;

        public void Unpack(BinaryReader reader)
        {
            m_strToken = reader.ReadByte();

            if (m_strToken == LiteralToken)
                Text = reader.ReadUnicodeString();
            else
            {
                StringId = reader.ReadUInt32();
                TableId = reader.ReadUInt32();
            }

            // When set, three strings follow, which the retail client writes empty
            m_Override = reader.ReadByte();
            if (m_Override == 1)
                Strings = new List<string> { reader.ReadPString(1), reader.ReadPString(1), reader.ReadPString(1) };

            VariablesBucketSizeIndex = reader.ReadByte();
            Variables.UnpackSmartArray(reader);
        }

        public void Pack(BinaryWriter writer)
        {
            writer.Write(m_strToken);

            if (m_strToken == LiteralToken)
                writer.WriteUnicodeString(Text);
            else
            {
                writer.Write(StringId);
                writer.Write(TableId);
            }

            writer.Write(m_Override);
            if (m_Override == 1)
            {
                foreach (var value in Strings)
                    writer.WritePString(value, 1);
            }

            writer.Write(VariablesBucketSizeIndex);
            Variables.PackSmartArray(writer);
        }
    }
}
