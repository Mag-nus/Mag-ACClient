using System;
using System.Buffers.Binary;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// Walks the fragments of a packet that <see cref="InboundPacket.TryParse"/> has already checked.
    /// </summary>
    internal ref struct FragmentEnumerator
    {
        private ReadOnlySpan<byte> remaining;
        private ReadOnlySpan<byte> current;

        public FragmentEnumerator(ReadOnlySpan<byte> fragments)
        {
            remaining = fragments;
            current = default;
        }

        public readonly InboundFragment Current => new InboundFragment(current);

        public readonly FragmentEnumerator GetEnumerator()
        {
            return this;
        }

        public bool MoveNext()
        {
            if (remaining.Length < WireFormat.FragmentHeaderSize)
                return false;

            var size = (int)BinaryPrimitives.ReadUInt16LittleEndian(remaining.Slice(10));
            current = remaining.Slice(0, size);
            remaining = remaining.Slice(size);
            return true;
        }
    }
}
