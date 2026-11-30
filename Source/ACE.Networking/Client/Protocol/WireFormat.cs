using System;

using ACE.Common.Cryptography;
using ACE.Networking.Common;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// Sizes and layout of a datagram: a 20-byte header, optional headers in ascending flag order, then fragments.
    /// </summary>
    internal static class WireFormat
    {
        public const int HeaderSize = 20;

        /// <summary>
        /// Most bytes that may follow the header.
        /// retail: FlowQueue::CoalesceData (0x1D0)
        /// </summary>
        public const int MaxPayloadSize = 464;

        public const int MaxDatagramSize = HeaderSize + MaxPayloadSize;

        public const int FragmentHeaderSize = 16;

        /// <summary>
        /// retail: NetBlob::Fragmentize (0x1C0)
        /// </summary>
        public const int MaxFragmentDataSize = 448;

        /// <summary>
        /// Stands in for the checksum field while the header is summed.
        /// retail: SharedNet::ChecksumHeader
        /// </summary>
        public const uint HeaderChecksumSeed = 0xBADD70DD;

        /// <summary>
        /// Headers that never start a packet on their own.
        /// They wait for a packet that is going out anyway.
        /// retail: FlowQueue::TransmitNewPackets
        /// </summary>
        public const PacketHeaderFlags PiggybackOnly =
            PacketHeaderFlags.TimeSync | PacketHeaderFlags.EchoRequest | PacketHeaderFlags.EchoResponse | PacketHeaderFlags.Flow;

        /// <summary>
        /// Headers that give a packet its own sequence number and an encrypted checksum, and that are kept for resends.
        /// The others are disposable.
        /// retail: NetPacket::AddOptionalHeader
        /// </summary>
        public const PacketHeaderFlags Sequenced =
            PacketHeaderFlags.TimeSync | PacketHeaderFlags.EchoRequest | PacketHeaderFlags.EchoResponse | PacketHeaderFlags.Flow |
            PacketHeaderFlags.NetErrorDisconnect;

        public const PacketHeaderFlags Known =
            PacketHeaderFlags.Retransmission | PacketHeaderFlags.EncryptedChecksum | PacketHeaderFlags.BlobFragments |
            PacketHeaderFlags.ServerSwitch | PacketHeaderFlags.LogonServerAddr | PacketHeaderFlags.EmptyHeader1 |
            PacketHeaderFlags.Referral | PacketHeaderFlags.RequestRetransmit | PacketHeaderFlags.RejectRetransmit |
            PacketHeaderFlags.AckSequence | PacketHeaderFlags.Disconnect | PacketHeaderFlags.LoginRequest |
            PacketHeaderFlags.WorldLoginRequest | PacketHeaderFlags.ConnectRequest | PacketHeaderFlags.ConnectResponse |
            PacketHeaderFlags.NetError | PacketHeaderFlags.NetErrorDisconnect | PacketHeaderFlags.CICMDCommand |
            PacketHeaderFlags.TimeSync | PacketHeaderFlags.EchoRequest | PacketHeaderFlags.EchoResponse | PacketHeaderFlags.Flow;

        public static uint Checksum(Span<byte> data)
        {
            return Hash32.Calculate(data, data.Length);
        }

        /// <summary>
        /// True when sequence number <paramref name="a"/> comes after <paramref name="b"/>, allowing for wraparound.
        /// </summary>
        public static bool IsNewer(uint a, uint b)
        {
            return (int)(a - b) > 0;
        }

        /// <summary>
        /// True when interval or stamp <paramref name="a"/> comes after <paramref name="b"/>, allowing for wraparound.
        /// </summary>
        public static bool IsNewer(ushort a, ushort b)
        {
            return (short)(a - b) > 0;
        }
    }
}
