using System;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// What one client's connections to its servers have in common.
    /// </summary>
    internal sealed class ClientSharedState
    {
        /// <summary>
        /// Added to the local time, it gives the server's clock. Zero until the first TimeSync from any server arrives.<para />
        /// retail: Timer::cur_time, which ClientNet::HandleTimeSynch sets
        /// </summary>
        public double ServerTimeOffset;

        public bool ServerTimeKnown;

        // retail: Proto_UI::SendBlob numbers every message from one counter and stamps it from another. Both start at 1.
        public uint NextMessageSequence = 1;
        public ushort NextMessageStamp = 1;
    }
}
