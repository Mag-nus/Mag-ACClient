using System;

using ACE.Networking.Common;

namespace ACE.Networking.Tests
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
    }
}
