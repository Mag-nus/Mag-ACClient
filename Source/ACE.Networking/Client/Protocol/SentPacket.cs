using System;

using ACE.Networking.Common;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// What a sequenced packet carried that a resend must carry again.
    /// Disposable headers (acks and retransmit requests) are left out.
    /// retail: SentPacketStore::AddSentPacket
    /// </summary>
    internal sealed class SentPacket
    {
        public uint Sequence;

        /// <summary>
        /// The key its checksum was encrypted with.
        /// A resend uses it again.
        /// </summary>
        public uint ChecksumKey;

        /// <summary>
        /// Which of TimeSync, EchoRequest, EchoResponse, Flow and NetErrorDisconnect it carried.
        /// </summary>
        public PacketHeaderFlags Headers;

        /// <summary>
        /// The time in the echo request it answered.
        /// </summary>
        public float EchoRequestTime;

        /// <summary>
        /// When that request arrived, so a resend can say how long the answer has now been held.
        /// </summary>
        public double EchoRequestReceivedTime;

        public uint FlowBytes;
        public ushort FlowInterval;

        /// <summary>
        /// Its fragments, headers included, or null if it had none.
        /// </summary>
        public byte[] Fragments;
    }
}
