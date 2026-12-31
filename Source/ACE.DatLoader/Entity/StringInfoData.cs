using System;
using System.IO;

namespace ACE.DatLoader.Entity
{
    /// <summary>
    /// The value of one variable of a <see cref="StringInfo"/>.
    /// retail: StringInfoData and its subclasses
    /// </summary>
    public class StringInfoData : IUnpackable, IPackable
    {
        /// <summary>
        /// retail: StringInfoData::Create. 1 a StringInfo, 2 and 3 a double (3 formatted), 4 to 7 an integer (5 and 7 formatted).
        /// </summary>
        public ushort Type { get; set; }
        public uint VarId { get; set; }

        public StringInfo StringValue { get; set; }
        public double DoubleValue { get; set; }
        public ushort Precision { get; set; }
        public ulong IntValue { get; set; }

        // Only on the formatted types
        public bool Grouping { get; set; }
        public ushort Base { get; set; }

        public void Unpack(BinaryReader reader)
        {
            Type = reader.ReadUInt16();

            // the client makes nothing of another type, and reads nothing more
            if (Type < 1 || Type > 7)
                return;

            reader.ReadUInt16(); // the type again
            VarId = reader.ReadUInt32();

            switch (Type)
            {
                case 1:
                    StringValue = new StringInfo();
                    StringValue.Unpack(reader);
                    break;
                case 2:
                case 3:
                    DoubleValue = reader.ReadDouble();
                    Precision = reader.ReadUInt16();
                    break;
                default:
                    IntValue = reader.ReadUInt64();
                    break;
            }

            if (Type is 3 or 5 or 7)
            {
                Grouping = reader.ReadBoolean();
                Base = reader.ReadUInt16();
            }
        }

        public void Pack(BinaryWriter writer)
        {
            writer.Write(Type);

            if (Type < 1 || Type > 7)
                return;

            writer.Write(Type);
            writer.Write(VarId);

            switch (Type)
            {
                case 1:
                    StringValue.Pack(writer);
                    break;
                case 2:
                case 3:
                    writer.Write(DoubleValue);
                    writer.Write(Precision);
                    break;
                default:
                    writer.Write(IntValue);
                    break;
            }

            if (Type is 3 or 5 or 7)
            {
                writer.Write(Grouping);
                writer.Write(Base);
            }
        }
    }
}
