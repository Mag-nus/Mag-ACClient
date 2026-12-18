using System;
using System.Buffers.Binary;
using System.Diagnostics;

using ACE.Networking.Common;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// Builds one datagram in a caller's buffer.
    /// Add optional headers in ascending flag order, then fragments, then call <see cref="Finish"/>.
    /// </summary>
    internal ref struct PacketWriter
    {
        private readonly Span<byte> buffer;
        private int length;
        private int fragmentsStart;
        private uint payloadChecksum;

        public PacketWriter(Span<byte> buffer)
        {
            Debug.Assert(buffer.Length >= WireFormat.MaxDatagramSize);

            this.buffer = buffer;
            length = WireFormat.HeaderSize;
            fragmentsStart = 0;
            payloadChecksum = 0;
            Flags = PacketHeaderFlags.None;
        }

        public PacketHeaderFlags Flags { get; private set; }

        public readonly int PayloadLength => length - WireFormat.HeaderSize;

        /// <summary>
        /// The fragments written so far, headers included.
        /// </summary>
        public readonly ReadOnlySpan<byte> Fragments => fragmentsStart == 0 ? default : buffer.Slice(fragmentsStart, length - fragmentsStart);

        public void WriteRetransmitRequest(ReadOnlySpan<uint> sequences)
        {
            WriteSequenceList(PacketHeaderFlags.RequestRetransmit, sequences);
        }

        public void WriteRetransmitReject(ReadOnlySpan<uint> sequences)
        {
            WriteSequenceList(PacketHeaderFlags.RejectRetransmit, sequences);
        }

        public void WriteAck(uint highestSequenceReceived)
        {
            var bytes = Begin(PacketHeaderFlags.AckSequence, 4);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, highestSequenceReceived);
            End(bytes);
        }

        /// <summary>
        /// The empty header a client sends when it logs off.
        /// retail: ClientNet::LogOffServer
        /// </summary>
        public void WriteDisconnect()
        {
            End(Begin(PacketHeaderFlags.Disconnect, 0));
        }

        /// <summary>
        /// The login header takes the rest of the packet, so nothing else can be added.
        /// </summary>
        public void WriteLoginRequest(string account, string password, uint timestamp, string clientVersion = LoginRequest.ClientVersion)
        {
            Debug.Assert(Flags == PacketHeaderFlags.None);

            var size = LoginRequest.Write(buffer.Slice(length, WireFormat.MaxPayloadSize), account, password, timestamp, clientVersion);
            End(Begin(PacketHeaderFlags.LoginRequest, size));
        }

        public void WriteConnectResponse(ulong cookie)
        {
            var bytes = Begin(PacketHeaderFlags.ConnectResponse, 8);
            BinaryPrimitives.WriteUInt64LittleEndian(bytes, cookie);
            End(bytes);
        }

        public void WriteNetErrorDisconnect(uint stringId, uint tableId)
        {
            var bytes = Begin(PacketHeaderFlags.NetErrorDisconnect, 8);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, stringId);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.Slice(4), tableId);
            End(bytes);
        }

        public void WriteCommand(uint command, uint parameter)
        {
            var bytes = Begin(PacketHeaderFlags.CICMDCommand, 8);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, command);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.Slice(4), parameter);
            End(bytes);
        }

        public void WriteTimeSync(double time)
        {
            var bytes = Begin(PacketHeaderFlags.TimeSync, 8);
            BinaryPrimitives.WriteDoubleLittleEndian(bytes, time);
            End(bytes);
        }

        public void WriteEchoRequest(float localTime)
        {
            var bytes = Begin(PacketHeaderFlags.EchoRequest, 4);
            BinaryPrimitives.WriteSingleLittleEndian(bytes, localTime);
            End(bytes);
        }

        /// <summary>
        /// Answers an echo request with the time it carried, and how long the answer waited before it was sent.
        /// </summary>
        public void WriteEchoResponse(float requestTime, float holdingTime)
        {
            var bytes = Begin(PacketHeaderFlags.EchoResponse, 8);
            BinaryPrimitives.WriteSingleLittleEndian(bytes, requestTime);
            BinaryPrimitives.WriteSingleLittleEndian(bytes.Slice(4), holdingTime);
            End(bytes);
        }

        public void WriteFlow(uint bytesReceived, ushort interval)
        {
            var bytes = Begin(PacketHeaderFlags.Flow, 6);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, bytesReceived);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.Slice(4), interval);
            End(bytes);
        }

        public void WriteFragment(uint sequence, uint id, ushort count, ushort index, ushort queue, ReadOnlySpan<byte> data)
        {
            Debug.Assert(data.Length <= WireFormat.MaxFragmentDataSize);

            var size = WireFormat.FragmentHeaderSize + data.Length;
            var bytes = BeginFragments(size);

            BinaryPrimitives.WriteUInt32LittleEndian(bytes, sequence);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.Slice(4), id);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.Slice(8), count);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.Slice(10), (ushort)size);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.Slice(12), index);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.Slice(14), queue);
            data.CopyTo(bytes.Slice(WireFormat.FragmentHeaderSize));

            // A fragment's header and data are summed separately.
            payloadChecksum += WireFormat.Checksum(bytes.Slice(0, WireFormat.FragmentHeaderSize));
            payloadChecksum += WireFormat.Checksum(bytes.Slice(WireFormat.FragmentHeaderSize));
        }

        /// <summary>
        /// Adds fragments exactly as an earlier packet carried them, for a resend.
        /// </summary>
        public void WriteFragments(ReadOnlySpan<byte> fragments)
        {
            var bytes = BeginFragments(fragments.Length);
            fragments.CopyTo(bytes);

            while (bytes.Length > 0)
            {
                var size = (int)BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(10));
                payloadChecksum += WireFormat.Checksum(bytes.Slice(0, WireFormat.FragmentHeaderSize));
                payloadChecksum += WireFormat.Checksum(bytes.Slice(WireFormat.FragmentHeaderSize, size - WireFormat.FragmentHeaderSize));
                bytes = bytes.Slice(size);
            }
        }

        /// <summary>
        /// Writes the header and checksum, and returns the datagram's length.
        /// With a <paramref name="checksumKey"/> the checksum is encrypted.
        /// </summary>
        public int Finish(uint sequence, ushort recipientId, ushort interval, ushort iteration, uint? checksumKey = null, bool retransmission = false)
        {
            if (checksumKey.HasValue)
                Flags |= PacketHeaderFlags.EncryptedChecksum;
            if (retransmission)
                Flags |= PacketHeaderFlags.Retransmission;

            var header = buffer.Slice(0, WireFormat.HeaderSize);
            BinaryPrimitives.WriteUInt32LittleEndian(header, sequence);
            BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(4), (uint)Flags);
            BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(8), WireFormat.HeaderChecksumSeed);
            BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(12), recipientId);
            BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(14), interval);
            BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(16), (ushort)PayloadLength);
            BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(18), iteration);

            // retail: only the payload's checksum is encrypted (FlowQueue::TransmitNewPackets)
            var checksum = WireFormat.Checksum(header) + (payloadChecksum ^ (checksumKey ?? 0));
            BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(8), checksum);

            return length;
        }

        private void WriteSequenceList(PacketHeaderFlags flag, ReadOnlySpan<uint> sequences)
        {
            var bytes = Begin(flag, 4 + sequences.Length * 4);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)sequences.Length);
            for (var i = 0; i < sequences.Length; i++)
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.Slice(4 + i * 4), sequences[i]);
            End(bytes);
        }

        private Span<byte> Begin(PacketHeaderFlags flag, int size)
        {
            Debug.Assert(fragmentsStart == 0, "Optional headers come before fragments.");
            Debug.Assert((uint)flag > ((uint)Flags & ~0x7u), "Optional headers go in ascending flag order.");
            Debug.Assert(PayloadLength + size <= WireFormat.MaxPayloadSize);

            Flags |= flag;
            var bytes = buffer.Slice(length, size);
            length += size;
            return bytes;
        }

        /// <summary>
        /// retail: each optional header is summed on its own (NetPacket::AddOptionalHeader)
        /// </summary>
        private void End(Span<byte> bytes)
        {
            payloadChecksum += WireFormat.Checksum(bytes);
        }

        private Span<byte> BeginFragments(int size)
        {
            Debug.Assert(PayloadLength + size <= WireFormat.MaxPayloadSize);

            if (fragmentsStart == 0)
                fragmentsStart = length;

            Flags |= PacketHeaderFlags.BlobFragments;
            var bytes = buffer.Slice(length, size);
            length += size;
            return bytes;
        }
    }
}
