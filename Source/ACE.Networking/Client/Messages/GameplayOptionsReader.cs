using System;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// Finds where a character's gameplay options end.
    /// They hold the positions of the retail client's windows, in the format of the client's own archives.
    /// Nothing says how long they are.<para />
    /// The retail client learns each property's type from its dat files.
    /// Here the types of the properties it stores are written out, and options with any other property are refused.
    /// retail: PropertyCollection::Serialize, BaseProperty::Serialize
    /// </summary>
    internal static class GameplayOptionsReader
    {
        private const uint TextType = 0x1000007F;
        private const uint DefaultOpacity = 0x10000080;
        private const uint ActiveOpacity = 0x10000081;
        private const uint PlacementX = 0x10000086;
        private const uint PlacementY = 0x10000087;
        private const uint PlacementWidth = 0x10000088;
        private const uint PlacementHeight = 0x10000089;
        private const uint PlacementVisibility = 0x1000008A;
        private const uint Placement = 0x1000008B;
        private const uint PlacementArray = 0x1000008C;
        private const uint PlacementTitle = 0x1000008D;

        /// <summary>
        /// The retail client's options nest three deep.
        /// </summary>
        private const int MaxDepth = 8;

        public static void Skip(ref MessageReader reader)
        {
            // The version of the archive format.
            reader.ReadUInt32();
            SkipTable(ref reader, 0);
        }

        /// <summary>
        /// retail: SerializeIntrusiveHashTable
        /// </summary>
        private static void SkipTable(ref MessageReader reader, int depth)
        {
            // The sender's choice of bucket count.
            reader.ReadByte();

            // Each entry is a key, which repeats the property's name, and the property.
            var count = reader.ReadCompressedCount(9);
            for (var i = 0; i < count; i++)
            {
                reader.ReadUInt32();
                SkipProperty(ref reader, depth);
            }
        }

        private static void SkipProperty(ref MessageReader reader, int depth)
        {
            if (depth > MaxDepth)
                reader.Fail();

            if (reader.Failed)
                return;

            switch (reader.ReadUInt32())
            {
                case TextType:
                    reader.Skip(8);
                    break;

                case DefaultOpacity:
                case ActiveOpacity:
                case PlacementX:
                case PlacementY:
                case PlacementWidth:
                case PlacementHeight:
                    reader.Skip(4);
                    break;

                case PlacementVisibility:
                    reader.Skip(1);
                    break;

                case PlacementTitle:
                    SkipStringInfo(ref reader);
                    break;

                case Placement:
                    SkipTable(ref reader, depth + 1);
                    break;

                case PlacementArray:
                    var count = reader.ReadCount(5);
                    for (var i = 0; i < count; i++)
                        SkipProperty(ref reader, depth + 1);
                    break;

                default:
                    reader.Fail();
                    break;
            }
        }

        /// <summary>
        /// retail: StringInfo::Serialize
        /// </summary>
        private static void SkipStringInfo(ref MessageReader reader)
        {
            // The text itself, in 16-bit characters, or the ID of a string in the dat files and of its table.
            if (reader.ReadByte() == 1)
                reader.Skip(reader.ReadCompressedCount(2) * 2);
            else
                reader.Skip(8);

            // Three strings that the retail client always writes, and always writes empty.
            var hasStrings = reader.ReadByte();
            if (hasStrings > 1)
                reader.Fail();

            for (var i = 0; i < 3 && hasStrings == 1; i++)
                reader.Skip(reader.ReadCompressedCount(1));

            // The values to put into the text, which a window title doesn't have.
            reader.ReadByte();
            if (reader.ReadCompressedCount(1) != 0)
                reader.Fail();
        }
    }
}
