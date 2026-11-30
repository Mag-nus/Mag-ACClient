using System;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// Why a received datagram was not acted on.
    /// </summary>
    internal enum DropReason
    {
        None,

        /// <summary>
        /// Its lengths don't add up, or it has flags nobody sends.
        /// </summary>
        Malformed,

        /// <summary>
        /// It needs a connection, and there isn't one yet.
        /// </summary>
        NotConnected,

        /// <summary>
        /// It carries another server's ID, or another connection's iteration.
        /// </summary>
        OtherConnection,

        BadChecksum,

        /// <summary>
        /// A packet that already arrived, or a connect request for the connection that already exists.
        /// </summary>
        Duplicate,

        /// <summary>
        /// Its sequence number is too far ahead, or too many packets are already missing.
        /// </summary>
        SequenceOutOfRange,
    }
}
