using System;
using System.Buffers.Binary;
using System.Text;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// Writes the fields of a message in order, into a caller's buffer.
    /// </summary>
    internal ref struct MessageWriter
    {
        private readonly Span<byte> buffer;

        public MessageWriter(Span<byte> buffer)
        {
            this.buffer = buffer;
            Length = 0;
        }

        public int Length { get; private set; }

        public void WriteUInt32(uint value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(Length), value);
            Length += 4;
        }

        public void WriteInt32(int value)
        {
            WriteUInt32((uint)value);
        }

        public void WriteBytes(ReadOnlySpan<byte> bytes)
        {
            bytes.CopyTo(buffer.Slice(Length));
            Length += bytes.Length;
        }

        /// <summary>
        /// Writes a 16-bit length, then the characters, then zeros up to a multiple of 4 bytes.
        /// retail: AC1Legacy::PStringBase::Pack
        /// </summary>
        public void WriteString16(string value)
        {
            var length = Encoding.Latin1.GetBytes(value, buffer.Slice(Length + 2));
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.Slice(Length), (ushort)length);

            var size = GetString16Size(length);
            buffer.Slice(Length + 2 + length, size - 2 - length).Clear();
            Length += size;
        }

        public static int GetString16Size(int length)
        {
            return (2 + length + 3) & ~3;
        }
    }
}
