using System;
using System.IO;
using System.Text;

namespace Mag_ACClient.Core.Tests.Helpers
{
    /// <summary>
    /// Writes what the messages are made of, apart from the library's own writer, so that a test of what the client reads doesn't rest on it.
    /// </summary>
    internal static class BinaryWriterExtensions
    {
        /// <summary>
        /// A string: its length, its characters, then zeros up to a multiple of four bytes.
        /// </summary>
        public static void WriteString16L(this BinaryWriter writer, string text)
        {
            var bytes = Encoding.Latin1.GetBytes(text);

            writer.Write((ushort)bytes.Length);
            writer.Write(bytes);

            for (var length = sizeof(ushort) + bytes.Length; length % 4 != 0; length++)
                writer.Write((byte)0);
        }

        /// <summary>
        /// A number in two bytes if it is below 0x8000, and otherwise in four, the high half first.
        /// </summary>
        public static void WritePackedDword(this BinaryWriter writer, uint value)
        {
            if (value < 0x8000)
                writer.Write((ushort)value);
            else
                writer.Write((value << 16) | (value >> 16) | 0x8000);
        }

        /// <summary>
        /// The ID of something in the dat files, without the bits that every ID of its type has.
        /// </summary>
        public static void WritePackedDwordOfKnownType(this BinaryWriter writer, uint value, uint type)
        {
            writer.WritePackedDword((value & type) != 0 ? value - type : value);
        }

        /// <summary>
        /// Zeros up to a multiple of four bytes from the start of the message.
        /// </summary>
        public static void Align(this BinaryWriter writer)
        {
            while (writer.BaseStream.Position % 4 != 0)
                writer.Write((byte)0);
        }
    }
}
