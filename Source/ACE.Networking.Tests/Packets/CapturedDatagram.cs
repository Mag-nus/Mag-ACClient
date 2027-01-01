namespace ACE.Networking.Tests.Packets
{
    /// <summary>
    /// One UDP datagram from a capture file.
    /// </summary>
    internal sealed class CapturedDatagram
    {
        public double Time;

        /// <summary>
        /// The IPv4 addresses, as the four bytes of the IP header read in order
        /// </summary>
        public byte[] SourceAddress;

        public byte[] DestinationAddress;
        public ushort SourcePort;
        public ushort DestinationPort;
        public byte[] Payload;
    }
}
