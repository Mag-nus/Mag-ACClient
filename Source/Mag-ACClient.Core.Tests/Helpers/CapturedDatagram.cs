using System;

namespace Mag_ACClient.Core.Tests.Helpers
{
    /// <summary>
    /// One UDP datagram from a capture file.
    /// </summary>
    internal sealed class CapturedDatagram
    {
        public double Time;
        public ushort SourcePort;
        public ushort DestinationPort;
        public byte[] Payload;
    }
}
