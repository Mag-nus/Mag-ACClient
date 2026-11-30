using System;
using System.Buffers.Binary;

using ACE.Networking.Common;

namespace ACE.Networking.Client
{
    /// <summary>
    /// A whole message from the server, reassembled from its fragments.
    /// </summary>
    public readonly struct InboundMessage
    {
        public InboundMessage(GameMessageGroup queue, ReadOnlyMemory<byte> data)
        {
            Queue = queue;
            Data = data;
        }

        /// <summary>
        /// The queue the server sent it on.
        /// </summary>
        public GameMessageGroup Queue { get; }

        /// <summary>
        /// The message, starting with its opcode.
        /// </summary>
        public ReadOnlyMemory<byte> Data { get; }

        /// <summary>
        /// The first 4 bytes, or 0 if the message is shorter than that.
        /// </summary>
        public uint Opcode => Data.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(Data.Span) : 0;
    }
}
