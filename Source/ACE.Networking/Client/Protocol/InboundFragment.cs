using System;
using System.Buffers.Binary;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// One fragment of a message, as it sits in a received packet.
    /// </summary>
    internal readonly ref struct InboundFragment
    {
        /// <summary>
        /// The message's sequence number: the low half of its 64-bit blob ID.
        /// </summary>
        public readonly uint Sequence;

        /// <summary>
        /// The high half of the blob ID: ephemeral flag, ordering type, server ID and ordering stamp.
        /// </summary>
        public readonly uint Id;

        public readonly ushort Count;
        public readonly ushort Index;
        public readonly ushort Queue;
        public readonly ReadOnlySpan<byte> Data;

        public InboundFragment(ReadOnlySpan<byte> fragment)
        {
            Sequence = BinaryPrimitives.ReadUInt32LittleEndian(fragment);
            Id       = BinaryPrimitives.ReadUInt32LittleEndian(fragment.Slice(4));
            Count    = BinaryPrimitives.ReadUInt16LittleEndian(fragment.Slice(8));
            Index    = BinaryPrimitives.ReadUInt16LittleEndian(fragment.Slice(12));
            Queue    = BinaryPrimitives.ReadUInt16LittleEndian(fragment.Slice(14));
            Data     = fragment.Slice(WireFormat.FragmentHeaderSize);
        }
    }
}
