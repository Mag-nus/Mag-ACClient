using System;

using ACE.Networking.Client;
using ACE.Networking.Common.Messages;

namespace Mag_ACClient.Core.Networking
{
    /// <summary>
    /// Reads a message that arrived by the library's definition of its kind.
    /// </summary>
    public static class InboundMessageExtensions
    {
        /// <summary>
        /// Reads a message with an opcode of its own.
        /// False when it is of another kind, or its definition refuses it.
        /// </summary>
        public static bool TryRead<T>(this InboundMessage message, out T read) where T : IGameMessage<T>
        {
            if (message.Opcode != (uint)T.Opcode)
            {
                read = default;
                return false;
            }

            return TryReadBody(message, MessageHeader.Size, out read);
        }

        /// <summary>
        /// Reads a game event.
        /// False when it is another message or event, or its definition refuses it.
        /// </summary>
        public static bool TryReadEvent<T>(this InboundMessage message, out T read) where T : IGameEvent<T>
        {
            if (message.EventType() != T.EventType)
            {
                read = default;
                return false;
            }

            return TryReadBody(message, MessageHeader.GameEventSize, out read);
        }

        /// <summary>
        /// Which game event a message is, or null when it isn't one.
        /// </summary>
        public static GameEventType? EventType(this InboundMessage message)
        {
            return MessageHeader.TryReadGameEvent(message.Data.Span, out _, out _, out var type) ? type : null;
        }

        /// <summary>
        /// The first number after a message's opcode, which in most messages about an object is the object's ID.
        /// 0 when the message is too short to have one.
        /// </summary>
        internal static uint FirstField(this InboundMessage message)
        {
            return message.Data.Length < MessageHeader.Size + sizeof(uint) ? 0 : BitConverter.ToUInt32(message.Data.Span.Slice(MessageHeader.Size));
        }

        /// <summary>
        /// The first number after a game event's header, which in most events about an object is the object's ID.
        /// 0 when the message is too short to have one.
        /// </summary>
        internal static uint FirstEventField(this InboundMessage message)
        {
            return message.Data.Length < MessageHeader.GameEventSize + sizeof(uint) ? 0 : BitConverter.ToUInt32(message.Data.Span.Slice(MessageHeader.GameEventSize));
        }

        private static bool TryReadBody<T>(InboundMessage message, int headerSize, out T read) where T : IMessageBody<T>
        {
            var reader = new MessageReader(message.Data.Span.Slice(headerSize));

            return T.TryRead(ref reader, out read) && !reader.Failed;
        }
    }
}
