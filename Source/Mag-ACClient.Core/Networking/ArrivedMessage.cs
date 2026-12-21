using System;
using System.Buffers.Binary;

using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;

namespace Mag_ACClient.Core.Networking
{
    /// <summary>
    /// A message from the server while it is being handled.
    /// Its bytes are the connection's own buffer, which the next message overwrites, so whoever wants the message for later keeps a copy of it, with
    /// <see cref="Keep"/>.
    /// </summary>
    public readonly ref struct ArrivedMessage
    {
        public ArrivedMessage(GameMessageGroup queue, ReadOnlySpan<byte> data)
        {
            Queue = queue;
            Data = data;
        }

        /// <summary>
        /// The queue that the server sent it in.
        /// </summary>
        public GameMessageGroup Queue { get; }

        /// <summary>
        /// The message, which starts with its opcode.
        /// </summary>
        public ReadOnlySpan<byte> Data { get; }

        /// <summary>
        /// The first 4 bytes, or 0 for a message shorter than that.
        /// </summary>
        public uint Opcode => Data.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(Data) : 0;

        /// <summary>
        /// A message that was kept is handled as one that has just arrived is.
        /// </summary>
        public static implicit operator ArrivedMessage(InboundMessage kept)
        {
            return new ArrivedMessage(kept.Queue, kept.Data.Span);
        }

        /// <summary>
        /// A copy of the message, to have after the handling of it is over.
        /// </summary>
        public InboundMessage Keep()
        {
            return new InboundMessage(Queue, Data.ToArray());
        }

        /// <summary>
        /// Reads a message with an opcode of its own, by the library's definition of its kind.
        /// False when it is of another kind, or its definition refuses it.
        /// </summary>
        public bool TryRead<T>(out T read) where T : IGameMessage<T>
        {
            if (Opcode != (uint)T.Opcode)
            {
                read = default;
                return false;
            }

            return TryReadBody(MessageHeader.Size, out read);
        }

        /// <summary>
        /// Reads a game event, by the library's definition of its kind.
        /// False when it is another message or event, or its definition refuses it.
        /// </summary>
        public bool TryReadEvent<T>(out T read) where T : IGameEvent<T>
        {
            if (EventType() != T.EventType)
            {
                read = default;
                return false;
            }

            return TryReadBody(MessageHeader.GameEventSize, out read);
        }

        /// <summary>
        /// Reads what follows a message's opcode by the definition of another kind.
        /// For a kind that has no definition of its own and the fields of one that has.
        /// </summary>
        internal bool TryReadFieldsAs<T>(out T read) where T : IMessageBody<T>
        {
            if (Data.Length < MessageHeader.Size)
            {
                read = default;
                return false;
            }

            return TryReadBody(MessageHeader.Size, out read);
        }

        /// <summary>
        /// Reads what follows a game event's header by the definition of another kind of event.
        /// </summary>
        internal bool TryReadEventFieldsAs<T>(out T read) where T : IMessageBody<T>
        {
            if (Data.Length < MessageHeader.GameEventSize)
            {
                read = default;
                return false;
            }

            return TryReadBody(MessageHeader.GameEventSize, out read);
        }

        /// <summary>
        /// Which game event a message is, or null when it isn't one.
        /// </summary>
        public GameEventType? EventType()
        {
            return MessageHeader.TryReadGameEvent(Data, out _, out _, out var type) ? type : null;
        }

        /// <summary>
        /// The first number after a message's opcode, which in most messages about an object is the object's ID.
        /// 0 when the message is too short to have one.
        /// </summary>
        internal uint FirstField()
        {
            return Data.Length < MessageHeader.Size + sizeof(uint) ? 0 : BinaryPrimitives.ReadUInt32LittleEndian(Data.Slice(MessageHeader.Size));
        }

        /// <summary>
        /// The first number after a game event's header, which in most events about an object is the object's ID.
        /// 0 when the message is too short to have one.
        /// </summary>
        internal uint FirstEventField()
        {
            return Data.Length < MessageHeader.GameEventSize + sizeof(uint) ? 0 : BinaryPrimitives.ReadUInt32LittleEndian(Data.Slice(MessageHeader.GameEventSize));
        }

        private bool TryReadBody<T>(int headerSize, out T read) where T : IMessageBody<T>
        {
            var reader = new MessageReader(Data.Slice(headerSize));

            return T.TryRead(ref reader, out read) && !reader.Failed;
        }
    }
}
