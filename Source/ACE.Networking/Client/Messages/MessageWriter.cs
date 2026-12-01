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

        public void WriteDouble(double value)
        {
            BinaryPrimitives.WriteDoubleLittleEndian(buffer.Slice(Length), value);
            Length += 8;
        }

        public void WriteSingle(float value)
        {
            BinaryPrimitives.WriteSingleLittleEndian(buffer.Slice(Length), value);
            Length += 4;
        }

        public void WriteUInt16(ushort value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.Slice(Length), value);
            Length += 2;
        }

        public void WriteByte(byte value)
        {
            buffer[Length] = value;
            Length++;
        }

        /// <summary>
        /// Writes zeros up to a multiple of 4 bytes.
        /// retail: PackObj::ALIGN_PTR
        /// </summary>
        public void Align()
        {
            while ((Length & 3) != 0)
                WriteByte(0);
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
            var length = WireText.GetBytes(value, buffer.Slice(Length + 2));
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.Slice(Length), (ushort)length);

            var size = GetString16Size(length);
            buffer.Slice(Length + 2 + length, size - 2 - length).Clear();
            Length += size;
        }

        public static int GetString16Size(int length)
        {
            return (2 + length + 3) & ~3;
        }

        /// <summary>
        /// How many bytes <see cref="WriteString16"/> takes for this text.
        /// </summary>
        public static int GetString16Size(string value)
        {
            return GetString16Size(WireText.GetByteCount(value));
        }

        /// <summary>
        /// Writes a count of characters in 1 or 2 bytes, then the characters in 16 bits each, with no padding.
        /// retail: PStringBase&lt;unsigned short&gt;::Serialize, SB_As32Bit_Compressed::Serialize
        /// </summary>
        /// <exception cref="ArgumentException">The text is longer than 16,383 characters.</exception>
        public void WriteWideString(string value)
        {
            if (value.Length > MaxWideStringLength)
                throw new ArgumentException($"The text can be at most {MaxWideStringLength} characters.", nameof(value));

            if (value.Length < 0x80)
            {
                WriteByte((byte)value.Length);
            }
            else
            {
                WriteByte((byte)(0x80 | (value.Length >> 8)));
                WriteByte((byte)value.Length);
            }

            Length += Encoding.Unicode.GetBytes(value, buffer.Slice(Length));
        }

        /// <summary>
        /// The longest text whose count still fits in 2 bytes.
        /// </summary>
        public const int MaxWideStringLength = 0x3FFF;

        public static int GetWideStringSize(string value)
        {
            return (value.Length < 0x80 ? 1 : 2) + (value.Length * 2);
        }
    }
}
