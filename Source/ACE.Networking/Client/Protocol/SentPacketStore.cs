using System;
using System.Collections.Generic;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// Sequenced packets the server hasn't acknowledged yet, kept so they can be sent again on request.
    /// </summary>
    internal sealed class SentPacketStore
    {
        private readonly Dictionary<uint, SentPacket> packets = new Dictionary<uint, SentPacket>();
        private uint oldest;

        public int Count => packets.Count;

        /// <summary>
        /// Adds a packet.
        /// Sequence numbers must be added in order, with no gaps.
        /// </summary>
        public void Add(SentPacket packet)
        {
            if (packets.Count == 0)
                oldest = packet.Sequence;

            packets[packet.Sequence] = packet;
        }

        public bool TryGet(uint sequence, out SentPacket packet)
        {
            return packets.TryGetValue(sequence, out packet);
        }

        /// <summary>
        /// Drops every packet older than <paramref name="highestReceived"/>.
        /// The packet with that sequence itself is kept.
        /// retail: SentPacketStore::Flush
        /// </summary>
        public void Acknowledge(uint highestReceived)
        {
            while (packets.Count > 0 && WireFormat.IsNewer(highestReceived, oldest))
                packets.Remove(oldest++);
        }
    }
}
