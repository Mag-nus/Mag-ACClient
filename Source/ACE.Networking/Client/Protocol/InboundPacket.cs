using System;
using System.Buffers.Binary;

using ACE.Networking.Common;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// A parsed view over one received datagram.
    /// It reads every optional header either side can send, and holds no copy of the data.
    /// </summary>
    internal ref struct InboundPacket
    {
        public uint Sequence;
        public PacketHeaderFlags Flags;
        public uint Checksum;
        public ushort SenderId;
        public ushort Interval;
        public ushort Size;
        public ushort Iteration;

        /// <summary>
        /// Checksum of the header with the seed in place of the checksum field.
        /// </summary>
        public uint HeaderChecksum;

        /// <summary>
        /// Sum of the checksums of each optional header and each fragment.
        /// </summary>
        public uint PayloadChecksum;

        public uint AckSequence;
        public double TimeSync;
        public float EchoRequestTime;
        public float EchoResponseTime;
        public float EchoResponseHoldingTime;
        public uint NetErrorStringId;
        public uint NetErrorTableId;

        /// <summary>
        /// Sequence numbers the sender wants again, 4 bytes each.
        /// </summary>
        public ReadOnlySpan<byte> RetransmitRequest;

        /// <summary>
        /// Sequence numbers the sender can't send again, 4 bytes each.
        /// </summary>
        public ReadOnlySpan<byte> RetransmitReject;

        /// <summary>
        /// Server time, cookie, net ID and both seeds: 32 bytes.
        /// </summary>
        public ReadOnlySpan<byte> ConnectRequest;

        /// <summary>
        /// Every fragment, headers included.
        /// </summary>
        public ReadOnlySpan<byte> Fragments;

        public readonly bool IsPlainChecksumValid => HeaderChecksum + PayloadChecksum == Checksum;

        /// <summary>
        /// The key an encrypted checksum was made with, if the packet is intact.
        /// </summary>
        public readonly uint ChecksumKey => (Checksum - HeaderChecksum) ^ PayloadChecksum;

        public readonly bool Has(PacketHeaderFlags flag)
        {
            return (Flags & flag) != 0;
        }

        public readonly FragmentEnumerator GetFragments()
        {
            return new FragmentEnumerator(Fragments);
        }

        /// <summary>
        /// Parses a datagram.
        /// Returns false if its lengths don't add up or it has flags nobody sends.
        /// The checksum is computed but not judged, because an encrypted one needs the connection's key.
        /// </summary>
        public static bool TryParse(Span<byte> datagram, out InboundPacket packet)
        {
            packet = default;

            if (datagram.Length < WireFormat.HeaderSize)
                return false;

            packet.Sequence  = BinaryPrimitives.ReadUInt32LittleEndian(datagram);
            packet.Flags     = (PacketHeaderFlags)BinaryPrimitives.ReadUInt32LittleEndian(datagram.Slice(4));
            packet.Checksum  = BinaryPrimitives.ReadUInt32LittleEndian(datagram.Slice(8));
            packet.SenderId  = BinaryPrimitives.ReadUInt16LittleEndian(datagram.Slice(12));
            packet.Interval  = BinaryPrimitives.ReadUInt16LittleEndian(datagram.Slice(14));
            packet.Size      = BinaryPrimitives.ReadUInt16LittleEndian(datagram.Slice(16));
            packet.Iteration = BinaryPrimitives.ReadUInt16LittleEndian(datagram.Slice(18));

            if (packet.Size != datagram.Length - WireFormat.HeaderSize || (packet.Flags & ~WireFormat.Known) != 0)
                return false;

            Span<byte> header = stackalloc byte[WireFormat.HeaderSize];
            datagram.Slice(0, WireFormat.HeaderSize).CopyTo(header);
            BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(8), WireFormat.HeaderChecksumSeed);
            packet.HeaderChecksum = WireFormat.Checksum(header);

            var reader = new PayloadReader(datagram.Slice(WireFormat.HeaderSize));
            Span<byte> bytes;

            // Optional headers, in ascending flag order.
            if (packet.Has(PacketHeaderFlags.ServerSwitch) && !reader.TryTake(8, out bytes))
                return false;

            if (packet.Has(PacketHeaderFlags.LogonServerAddr) && !reader.TryTake(16, out bytes))
                return false;

            if (packet.Has(PacketHeaderFlags.Referral) && !reader.TryTake(32, out bytes))
                return false;

            if (packet.Has(PacketHeaderFlags.RequestRetransmit))
            {
                if (!reader.TryTakeSequenceList(out bytes))
                    return false;
                packet.RetransmitRequest = bytes;
            }

            if (packet.Has(PacketHeaderFlags.RejectRetransmit))
            {
                if (!reader.TryTakeSequenceList(out bytes))
                    return false;
                packet.RetransmitReject = bytes;
            }

            if (packet.Has(PacketHeaderFlags.AckSequence))
            {
                if (!reader.TryTake(4, out bytes))
                    return false;
                packet.AckSequence = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
            }

            if (packet.Has(PacketHeaderFlags.LoginRequest) && !reader.TryTake(reader.Remaining, out bytes))
                return false;

            if (packet.Has(PacketHeaderFlags.WorldLoginRequest) && !reader.TryTake(8, out bytes))
                return false;

            if (packet.Has(PacketHeaderFlags.ConnectRequest))
            {
                if (!reader.TryTake(32, out bytes))
                    return false;
                packet.ConnectRequest = bytes;
            }

            if (packet.Has(PacketHeaderFlags.ConnectResponse) && !reader.TryTake(8, out bytes))
                return false;

            if (packet.Has(PacketHeaderFlags.NetError))
            {
                if (!reader.TryTake(8, out bytes))
                    return false;
                packet.NetErrorStringId = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
                packet.NetErrorTableId = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(4));
            }

            if (packet.Has(PacketHeaderFlags.NetErrorDisconnect))
            {
                if (!reader.TryTake(8, out bytes))
                    return false;
                packet.NetErrorStringId = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
                packet.NetErrorTableId = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(4));
            }

            if (packet.Has(PacketHeaderFlags.CICMDCommand) && !reader.TryTake(8, out bytes))
                return false;

            if (packet.Has(PacketHeaderFlags.TimeSync))
            {
                if (!reader.TryTake(8, out bytes))
                    return false;
                packet.TimeSync = BinaryPrimitives.ReadDoubleLittleEndian(bytes);
            }

            if (packet.Has(PacketHeaderFlags.EchoRequest))
            {
                if (!reader.TryTake(4, out bytes))
                    return false;
                packet.EchoRequestTime = BinaryPrimitives.ReadSingleLittleEndian(bytes);
            }

            if (packet.Has(PacketHeaderFlags.EchoResponse))
            {
                if (!reader.TryTake(8, out bytes))
                    return false;
                packet.EchoResponseTime = BinaryPrimitives.ReadSingleLittleEndian(bytes);
                packet.EchoResponseHoldingTime = BinaryPrimitives.ReadSingleLittleEndian(bytes.Slice(4));
            }

            if (packet.Has(PacketHeaderFlags.Flow) && !reader.TryTake(6, out bytes))
                return false;

            if (packet.Has(PacketHeaderFlags.BlobFragments))
            {
                if (!reader.TryTakeFragments(out bytes))
                    return false;
                packet.Fragments = bytes;
            }

            packet.PayloadChecksum = reader.Checksum;
            return reader.Remaining == 0;
        }

        /// <summary>
        /// Walks the bytes after the header, adding up the payload checksum as it goes.
        /// </summary>
        private ref struct PayloadReader
        {
            private readonly Span<byte> payload;
            private int offset;

            public PayloadReader(Span<byte> payload)
            {
                this.payload = payload;
                offset = 0;
                Checksum = 0;
            }

            public uint Checksum { get; private set; }

            public readonly int Remaining => payload.Length - offset;

            /// <summary>
            /// Takes one optional header.
            /// retail: each is summed on its own (NetPacket::AddOptionalHeader)
            /// </summary>
            public bool TryTake(int size, out Span<byte> bytes)
            {
                if (size > Remaining)
                {
                    bytes = default;
                    return false;
                }

                bytes = payload.Slice(offset, size);
                offset += size;
                Checksum += WireFormat.Checksum(bytes);
                return true;
            }

            /// <summary>
            /// Takes a count and that many sequence numbers.
            /// The count is in the checksum but not in <paramref name="sequences"/>.
            /// </summary>
            public bool TryTakeSequenceList(out Span<byte> sequences)
            {
                sequences = default;

                if (Remaining < 4)
                    return false;

                var count = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(offset));
                if (count > (uint)(Remaining - 4) / 4)
                    return false;

                if (!TryTake(4 + (int)count * 4, out var bytes))
                    return false;

                sequences = bytes.Slice(4);
                return true;
            }

            /// <summary>
            /// Takes every remaining byte as fragments, checking that their sizes add up.
            /// </summary>
            public bool TryTakeFragments(out Span<byte> fragments)
            {
                fragments = payload.Slice(offset);

                while (Remaining > 0)
                {
                    if (Remaining < WireFormat.FragmentHeaderSize)
                        return false;

                    // retail: BlobFrag validity is 0x10 <= blobFragSize <= 0x1D0
                    var size = (int)BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(offset + 10));
                    if (size < WireFormat.FragmentHeaderSize || size > WireFormat.MaxPayloadSize || size > Remaining)
                        return false;

                    // A fragment's header and data are summed separately.
                    Checksum += WireFormat.Checksum(payload.Slice(offset, WireFormat.FragmentHeaderSize));
                    Checksum += WireFormat.Checksum(payload.Slice(offset + WireFormat.FragmentHeaderSize, size - WireFormat.FragmentHeaderSize));

                    offset += size;
                }

                return true;
            }
        }
    }
}
