using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// A message of the chat rooms, such as General and Trade.
    /// The retail client hands these to a separate chat library, so their format is taken from the captures, not from the client's code.<para />
    /// There are three kinds.
    /// The client sends a request to say something in a room, and the server answers it with a response.
    /// What anyone says in a room reaches the others in it as an event.
    /// </summary>
    public sealed class TurbineChat
    {
        // The opcode and the two sizes, then seven numbers before the second size.
        private const int OuterSizeOffset = 4;
        private const int PayloadSizeOffset = 36;
        private const int PayloadOffset = 40;

        // What follows the text: the speaker, a result and the kind of room.
        private const uint ExtraDataSize = 12;

        // An event's dispatch type has its own numbering, in which 1 is something said in a room.
        private const uint RoomTextEvent = 1;

        private TurbineChat()
        {
        }

        /// <summary>
        /// Which of the three kinds this is: an event, a request or a response.
        /// </summary>
        public ChatNetworkBlobType BlobType { get; private set; }

        /// <summary>
        /// For a request or a response, how the room is named: by its ID in everything the retail client sent.
        /// For an event it is 1, which there means something said in a room.
        /// </summary>
        public ChatNetworkBlobDispatchType DispatchType { get; private set; }

        /// <summary>
        /// The number the client gave its request, which the response repeats.
        /// The retail client counts them from 1.
        /// </summary>
        public uint ContextId { get; private set; }

        /// <summary>
        /// The room, by the ID a <see cref="ChatRoomList"/> gave for it.
        /// A response doesn't name it.
        /// </summary>
        public uint RoomId { get; private set; }

        /// <summary>
        /// Who said it, in an event.
        /// </summary>
        public string SenderName { get; private set; }

        public string Text { get; private set; }

        /// <summary>
        /// The character that said it.
        /// </summary>
        public uint SenderId { get; private set; }

        /// <summary>
        /// The kind of room, as the sender's client named it.
        /// </summary>
        public ChatType ChatType { get; private set; }

        /// <summary>
        /// The result of a request, in a response: 0 when the text was passed on.
        /// </summary>
        public int Result { get; private set; }

        /// <summary>
        /// Reads a whole message, opcode included.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out TurbineChat chat)
        {
            return TryParse(message, out chat, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out TurbineChat chat, out int length)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.TurbineChat)
                reader.Fail();

            // How many bytes follow.
            // The message's own length already says, and ACE writes this size and the next one 8 too large, so neither is checked.
            reader.Skip(4);

            chat = new TurbineChat
            {
                BlobType = (ChatNetworkBlobType)reader.ReadUInt32(),
                DispatchType = (ChatNetworkBlobDispatchType)reader.ReadUInt32(),
            };

            // The target and the transport, each a type and an ID, then a cookie, then how many bytes follow that.
            reader.Skip(24);

            switch (chat.BlobType)
            {
                case ChatNetworkBlobType.NETBLOB_EVENT_BINARY when (uint)chat.DispatchType == RoomTextEvent:
                    chat.RoomId = reader.ReadUInt32();
                    chat.SenderName = reader.ReadWideString();
                    chat.Text = reader.ReadWideString();
                    chat.ReadExtraData(ref reader);
                    break;

                case ChatNetworkBlobType.NETBLOB_REQUEST_BINARY when chat.DispatchType == ChatNetworkBlobDispatchType.ASYNCMETHOD_SENDTOROOMBYID:
                    chat.ReadContext(ref reader);
                    chat.RoomId = reader.ReadUInt32();
                    chat.Text = reader.ReadWideString();
                    chat.ReadExtraData(ref reader);
                    break;

                case ChatNetworkBlobType.NETBLOB_RESPONSE_BINARY:
                    chat.ReadContext(ref reader);
                    chat.Result = reader.ReadInt32();
                    break;

                default:
                    reader.Fail();
                    break;
            }

            length = reader.Position;
            if (reader.Failed)
                chat = null;

            return !reader.Failed;
        }

        /// <summary>
        /// Writes the client's request to say something in a room, as a whole message for the login queue.
        /// </summary>
        /// <param name="contextId">The request's number: 1 for the first, and one more for each after it.</param>
        /// <param name="senderId">The character.</param>
        /// <exception cref="ArgumentException">The text is longer than 16,383 characters.</exception>
        public static byte[] WriteRequest(uint contextId, uint roomId, string text, uint senderId, ChatType chatType)
        {
            ArgumentNullException.ThrowIfNull(text);

            var message = new byte[PayloadOffset + 16 + MessageWriter.GetWideStringSize(text) + 4 + (int)ExtraDataSize];
            var writer = new MessageWriter(message);

            writer.WriteUInt32((uint)GameMessageOpcode.TurbineChat);
            writer.WriteUInt32((uint)(message.Length - OuterSizeOffset - 4));
            writer.WriteUInt32((uint)ChatNetworkBlobType.NETBLOB_REQUEST_BINARY);
            writer.WriteUInt32((uint)ChatNetworkBlobDispatchType.ASYNCMETHOD_SENDTOROOMBYID);

            // The target's type, then the target's ID, the transport's type and ID, and the cookie, which the retail client leaves 0.
            writer.WriteUInt32(1);
            writer.WriteUInt32(0);
            writer.WriteUInt32(0);
            writer.WriteUInt32(0);
            writer.WriteUInt32(0);
            writer.WriteUInt32((uint)(message.Length - PayloadSizeOffset - 4));

            // The context, then the response and the method, which both repeat how the room is named.
            writer.WriteUInt32(contextId);
            writer.WriteUInt32((uint)ChatNetworkBlobDispatchType.ASYNCMETHOD_SENDTOROOMBYID);
            writer.WriteUInt32((uint)ChatNetworkBlobDispatchType.ASYNCMETHOD_SENDTOROOMBYID);

            writer.WriteUInt32(roomId);
            writer.WriteWideString(text);

            writer.WriteUInt32(ExtraDataSize);
            writer.WriteUInt32(senderId);
            writer.WriteUInt32(0);
            writer.WriteUInt32((uint)chatType);

            return message;
        }

        private void ReadContext(ref MessageReader reader)
        {
            ContextId = reader.ReadUInt32();

            // The response and the method, which both repeat the dispatch type.
            reader.Skip(8);
        }

        private void ReadExtraData(ref MessageReader reader)
        {
            if (reader.ReadUInt32() != ExtraDataSize)
                reader.Fail();

            SenderId = reader.ReadUInt32();
            Result = reader.ReadInt32();
            ChatType = (ChatType)reader.ReadUInt32();
        }
    }
}
