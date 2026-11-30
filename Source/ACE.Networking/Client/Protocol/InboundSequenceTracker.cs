using System;
using System.Collections.Generic;

using ACE.Common.Cryptography;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// Tracks which sequenced packets have arrived, which are missing, and the checksum key each one must use.
    /// The sender takes one key from its generator for each new sequence number, in order.
    /// So a missing packet's key has to be kept until that packet shows up.
    /// retail: SharedNet::ProcessNewSeqNum, SharedNet::ProcessNewestSeqNum, ReceiverData::AddNakked
    /// </summary>
    internal sealed class InboundSequenceTracker
    {
        private readonly ISAAC keys;

        /// <summary>
        /// Keys already generated for the sequences after <see cref="Highest"/>, nearest first.
        /// </summary>
        private readonly List<uint> upcoming = new List<uint>();

        private readonly SortedDictionary<uint, uint> missing = new SortedDictionary<uint, uint>();

        public InboundSequenceTracker(uint seed)
        {
            keys = new ISAAC(BitConverter.GetBytes(seed));
        }

        /// <summary>
        /// The highest sequence number received.
        /// retail: ReceiverData::Init starts it at 1
        /// </summary>
        public uint Highest { get; private set; } = 1;

        public int MissingCount => missing.Count;

        /// <summary>
        /// Finds the key an encrypted packet must have been signed with, without changing anything.
        /// Returns false for a packet that already arrived.
        /// </summary>
        public bool TryPeekKey(uint sequence, out uint key)
        {
            if (!WireFormat.IsNewer(sequence, Highest))
                return missing.TryGetValue(sequence, out key);

            var ahead = (int)(sequence - Highest);
            GenerateUpcoming(ahead);

            key = upcoming[ahead - 1];
            return true;
        }

        /// <summary>
        /// Records a packet whose checksum has been verified.
        /// Any sequences it skipped become missing.
        /// A plain-checksum packet carries the last sequence its sender used without being that packet, so that sequence becomes missing too.
        /// </summary>
        public void Accept(uint sequence, bool encrypted)
        {
            if (!WireFormat.IsNewer(sequence, Highest))
            {
                if (encrypted)
                    missing.Remove(sequence);
                return;
            }

            var ahead = (int)(sequence - Highest);
            var nowMissing = encrypted ? ahead - 1 : ahead;

            GenerateUpcoming(ahead);

            for (var i = 0; i < nowMissing; i++)
                missing[Highest + 1 + (uint)i] = upcoming[i];

            // An encrypted packet used its key.
            // A plain one left its sequence's key with the missing entry.
            upcoming.RemoveRange(0, ahead);
            Highest = sequence;
        }

        /// <summary>
        /// Stops waiting for a sequence the sender says it can't send again.
        /// retail: SharedNet::HandleEmptyAck
        /// </summary>
        public void Forget(uint sequence)
        {
            missing.Remove(sequence);
        }

        /// <summary>
        /// Copies the lowest missing sequences and returns how many.
        /// retail: ReceiverData::GetNaks
        /// </summary>
        public int CopyMissing(Span<uint> destination)
        {
            var count = 0;

            foreach (var sequence in missing.Keys)
            {
                if (count == destination.Length)
                    break;
                destination[count++] = sequence;
            }

            return count;
        }

        private void GenerateUpcoming(int count)
        {
            while (upcoming.Count < count)
                upcoming.Add(keys.Next());
        }
    }
}
