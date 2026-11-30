using System;
using System.Collections.Generic;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// Puts received fragments back together into messages.
    /// retail: Indicator::AcceptFrag, NetBlob::ReceiveAddFragment
    /// </summary>
    internal sealed class FragmentAssembler
    {
        private const uint EphemeralFlag = 0x80000000;

        /// <summary>
        /// For an ephemeral message, the ordering stamp is left out of the key.
        /// retail: NetBlobIDUtils::GetSequenceID
        /// </summary>
        private const ulong SequenceIdMask = 0x00FF0000FFFFFFFF;

        private sealed class PartialMessage
        {
            public ulong BlobId;
            public byte[] Buffer = Array.Empty<byte>();
            public bool[] Received = Array.Empty<bool>();
            public int ReceivedCount;
            public int Length;
        }

        private readonly Dictionary<ulong, PartialMessage> partial = new Dictionary<ulong, PartialMessage>();

        /// <summary>
        /// Messages still waiting for fragments.
        /// Like retail, they never expire.
        /// </summary>
        public int PartialCount => partial.Count;

        /// <summary>
        /// Adds one fragment.
        /// Returns true, with the whole message, when it was the last one missing.
        /// </summary>
        public bool TryAdd(in InboundFragment fragment, out ReadOnlyMemory<byte> message)
        {
            message = default;

            if (fragment.Count == 0 || fragment.Index >= fragment.Count)
                return false;

            if (fragment.Count == 1)
            {
                message = fragment.Data.ToArray();
                return true;
            }

            // Every fragment but the last is full, which is what lets each be placed by its index.
            var isLast = fragment.Index == fragment.Count - 1;
            if (!isLast && fragment.Data.Length != WireFormat.MaxFragmentDataSize)
                return false;

            var blobId = ((ulong)fragment.Id << 32) | fragment.Sequence;
            var key = (fragment.Id & EphemeralFlag) != 0 ? blobId & SequenceIdMask : blobId;

            if (partial.TryGetValue(key, out var entry) && entry.BlobId != blobId)
            {
                // Same sequence ID, different ordering stamp.
                // As decompiled, retail replaces the stored message only when the stored stamp is the newer one, and otherwise drops the fragment.
                // retail: Indicator::AcceptFrag (acclient.c:378070)
                if (!IsNewerStamp(entry.BlobId, blobId))
                    return false;

                partial.Remove(key);
                entry = null;
            }

            if (entry == null)
            {
                entry = new PartialMessage
                {
                    BlobId = blobId,
                    Buffer = new byte[fragment.Count * WireFormat.MaxFragmentDataSize],
                    Received = new bool[fragment.Count],
                };
                partial.Add(key, entry);
            }
            else if (entry.Received.Length != fragment.Count)
                return false;

            if (entry.Received[fragment.Index])
                return false;

            fragment.Data.CopyTo(entry.Buffer.AsSpan(fragment.Index * WireFormat.MaxFragmentDataSize));
            entry.Received[fragment.Index] = true;
            entry.ReceivedCount++;

            if (isLast)
                entry.Length = (fragment.Count - 1) * WireFormat.MaxFragmentDataSize + fragment.Data.Length;

            if (entry.ReceivedCount != fragment.Count)
                return false;

            partial.Remove(key);
            message = new ReadOnlyMemory<byte>(entry.Buffer, 0, entry.Length);
            return true;
        }

        /// <summary>
        /// Compares the 16-bit ordering stamps in two blob IDs.
        /// retail: NetBlobIDUtils::LHSNewerOrderingStamp
        /// </summary>
        private static bool IsNewerStamp(ulong left, ulong right)
        {
            return WireFormat.IsNewer((ushort)(left >> 32), (ushort)(right >> 32));
        }
    }
}
