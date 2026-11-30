using System;
using System.Buffers.Binary;
using System.Text;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// Reads the fields of a message in order.
    /// Every read reports whether the bytes were there, so a short message is refused, not misread.
    /// </summary>
    internal ref struct MessageReader
    {
        private ReadOnlySpan<byte> remaining;

        public MessageReader(ReadOnlySpan<byte> message)
        {
            remaining = message;
        }

        public readonly int Remaining => remaining.Length;

        public bool TryReadUInt32(out uint value)
        {
            if (remaining.Length < 4)
            {
                value = 0;
                return false;
            }

            value = BinaryPrimitives.ReadUInt32LittleEndian(remaining);
            remaining = remaining.Slice(4);
            return true;
        }

        public bool TryReadInt32(out int value)
        {
            var read = TryReadUInt32(out var unsigned);
            value = (int)unsigned;
            return read;
        }

        /// <summary>
        /// Reads a 16-bit length, then the characters, then the padding that brings the field to a multiple of 4 bytes.
        /// retail: AC1Legacy::PStringBase::Pack
        /// </summary>
        public bool TryReadString16(out string value)
        {
            value = null;

            if (remaining.Length < 2)
                return false;

            var length = (int)BinaryPrimitives.ReadUInt16LittleEndian(remaining);
            var size = (2 + length + 3) & ~3;
            if (size > remaining.Length)
                return false;

            value = Encoding.Latin1.GetString(remaining.Slice(2, length));
            remaining = remaining.Slice(size);
            return true;
        }
    }
}
