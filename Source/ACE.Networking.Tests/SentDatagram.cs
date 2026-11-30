using System;

using ACE.Networking.Client.Protocol;
using ACE.Networking.Common;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// A datagram the client sent, with when and where.
    /// </summary>
    internal sealed class SentDatagram
    {
        public double Time;
        public ServerPort Port;
        public byte[] Data;

        public uint Sequence => BitConverter.ToUInt32(Data, 0);

        public PacketHeaderFlags Flags => (PacketHeaderFlags)BitConverter.ToUInt32(Data, 4);

        public ushort RecipientId => BitConverter.ToUInt16(Data, 12);

        public ushort Interval => BitConverter.ToUInt16(Data, 14);

        public ushort Iteration => BitConverter.ToUInt16(Data, 18);

        public bool Has(PacketHeaderFlags flag)
        {
            return (Flags & flag) != 0;
        }
    }
}
