using System;

using ACE.Networking.Client;
using ACE.Networking.Common;

namespace Mag_ACClient.Core.Tests.Helpers
{
    /// <summary>
    /// One whole message from a capture file.
    /// </summary>
    internal sealed class CapturedMessage
    {
        public double Time;

        /// <summary>
        /// The number, counting from 1, of the AC packet that completed the message.
        /// </summary>
        public int Packet;

        public bool FromServer;
        public GameMessageGroup Queue;
        public byte[] Data;

        public uint Opcode => BitConverter.ToUInt32(Data, 0);

        /// <summary>
        /// The message as a client's connection would have handed it on.
        /// </summary>
        public InboundMessage ToInbound()
        {
            return new InboundMessage(Queue, Data);
        }
    }
}
