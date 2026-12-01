using System;
using System.Buffers.Binary;

using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// One piece of text for the player, whichever of the server's messages brought it.
    /// </summary>
    public sealed class ChatMessage
    {
        private ChatMessage()
        {
        }

        public ChatKind Kind { get; private set; }

        /// <summary>
        /// The text.
        /// For an error it is the text to put in the error's line, or null.
        /// </summary>
        public string Text { get; private set; }

        /// <summary>
        /// Who said it, or null for text that comes from the server itself.
        /// </summary>
        public string SenderName { get; private set; }

        /// <summary>
        /// The object that said it, or 0.
        /// A channel doesn't say.
        /// </summary>
        public uint SenderId { get; private set; }

        /// <summary>
        /// The kind of text, which the retail client colors and filters by, or null if the message doesn't carry one.
        /// </summary>
        public ChatMessageType? Type { get; private set; }

        /// <summary>
        /// The channel, for <see cref="ChatKind.Channel"/>.
        /// </summary>
        public Channel Channel { get; private set; }

        /// <summary>
        /// The room, for <see cref="ChatKind.Room"/>, by the ID in <see cref="Chat.Rooms"/>.
        /// </summary>
        public uint RoomId { get; private set; }

        /// <summary>
        /// The kind of room, as the sender's client named it.
        /// </summary>
        public ChatType RoomType { get; private set; }

        /// <summary>
        /// How far speech carries, if the server said, and otherwise 0.
        /// </summary>
        public float Range { get; private set; }

        /// <summary>
        /// Which error, for <see cref="ChatKind.Error"/>.
        /// </summary>
        public ErrorNotice Error { get; private set; }

        /// <summary>
        /// Reads one of the server's messages as text for the player.
        /// It returns false for a message that isn't one.
        /// </summary>
        public static bool TryRead(InboundMessage message, out ChatMessage chat)
        {
            var data = message.Data.Span;
            chat = null;

            switch ((GameMessageOpcode)message.Opcode)
            {
                case GameMessageOpcode.HearSpeech:
                case GameMessageOpcode.HearRangedSpeech:
                    if (HeardSpeech.TryParse(data, out var speech))
                    {
                        chat = new ChatMessage
                        {
                            Kind = ChatKind.Speech,
                            Text = speech.Text,
                            SenderName = speech.SenderName,
                            SenderId = speech.SenderId,
                            Type = speech.Type,
                            Range = speech.Range,
                        };
                    }

                    break;

                case GameMessageOpcode.EmoteText:
                case GameMessageOpcode.SoulEmote:
                    if (HeardEmote.TryParse(data, out var emote))
                    {
                        // retail: ClientCommunicationSystem::Handle_Communication__HearEmote shows it as an emote.
                        chat = new ChatMessage
                        {
                            Kind = ChatKind.Emote,
                            Text = emote.Text,
                            SenderName = emote.SenderName,
                            SenderId = emote.SenderId,
                            Type = ChatMessageType.Emote,
                        };
                    }

                    break;

                case GameMessageOpcode.ServerMessage:
                    if (ServerText.TryParse(data, out var line))
                        chat = new ChatMessage { Kind = ChatKind.ServerText, Text = line.Text, Type = line.Type };

                    break;

                case GameMessageOpcode.TurbineChat:
                    if (TurbineChat.TryParse(data, out var room) && room.BlobType == ChatNetworkBlobType.NETBLOB_EVENT_BINARY)
                    {
                        chat = new ChatMessage
                        {
                            Kind = ChatKind.Room,
                            Text = room.Text,
                            SenderName = room.SenderName,
                            SenderId = room.SenderId,
                            RoomId = room.RoomId,
                            RoomType = room.ChatType,
                        };
                    }

                    break;

                case GameMessageOpcode.GameEvent:
                    chat = ReadEvent(data);
                    break;
            }

            return chat != null;
        }

        private static ChatMessage ReadEvent(ReadOnlySpan<byte> data)
        {
            // The opcode, the character, the event's number, then which event it is.
            if (data.Length < 16)
                return null;

            switch ((GameEventType)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12)))
            {
                case GameEventType.Tell:
                    if (!HeardTell.TryParse(data, out var tell))
                        return null;

                    return new ChatMessage { Kind = ChatKind.Tell, Text = tell.Text, SenderName = tell.SenderName, SenderId = tell.SenderId, Type = tell.Type };

                case GameEventType.ChannelBroadcast:
                    if (!ChannelBroadcast.TryParse(data, out var broadcast))
                        return null;

                    return new ChatMessage { Kind = ChatKind.Channel, Text = broadcast.Text, SenderName = broadcast.SenderName, Channel = broadcast.Channel };

                case GameEventType.CommunicationTransientString:
                    return TransientText.TryParse(data, out var transient) ? new ChatMessage { Kind = ChatKind.Transient, Text = transient.Text } : null;

                case GameEventType.PopupString:
                    return PopupText.TryParse(data, out var popup) ? new ChatMessage { Kind = ChatKind.Popup, Text = popup.Text } : null;

                case GameEventType.WeenieError:
                case GameEventType.WeenieErrorWithString:
                    return ErrorNotice.TryParse(data, out var error) ? new ChatMessage { Kind = ChatKind.Error, Text = error.Text, Error = error } : null;

                default:
                    return null;
            }
        }
    }
}
