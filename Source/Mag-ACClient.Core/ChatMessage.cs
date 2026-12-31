using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;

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
        /// Who a tell was said to.
        /// </summary>
        public uint TargetId { get; private set; }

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
        public ChatType RoomType { get; internal set; }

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
        public static bool TryRead(ArrivedMessage message, out ChatMessage chat)
        {
            chat = null;

            switch ((GameMessageOpcode)message.Opcode)
            {
                case GameMessageOpcode.HearSpeech:
                    if (message.TryRead(out GameMessageHearSpeech speech))
                    {
                        chat = new ChatMessage
                        {
                            Kind = ChatKind.Speech,
                            Text = speech.Text,
                            SenderName = speech.SenderName,
                            SenderId = speech.SenderId,
                            Type = speech.Type,
                        };
                    }

                    break;

                case GameMessageOpcode.HearRangedSpeech:
                    if (message.TryRead(out GameMessageHearRangedSpeech ranged))
                    {
                        chat = new ChatMessage
                        {
                            Kind = ChatKind.Speech,
                            Text = ranged.Text,
                            SenderName = ranged.SenderName,
                            SenderId = ranged.SenderId,
                            Type = ranged.Type,
                            Range = ranged.Range,
                        };
                    }

                    break;

                case GameMessageOpcode.EmoteText:
                    if (message.TryRead(out GameMessageEmoteText emote))
                        chat = FromEmote(emote.SenderId, emote.SenderName, emote.Text);

                    break;

                case GameMessageOpcode.SoulEmote:
                    if (message.TryRead(out GameMessageSoulEmote soulEmote))
                        chat = FromEmote(soulEmote.SenderId, soulEmote.SenderName, soulEmote.Text);

                    break;

                case GameMessageOpcode.ServerMessage:
                    if (message.TryRead(out GameMessageServerMessage line))
                        chat = new ChatMessage { Kind = ChatKind.ServerText, Text = line.Text, Type = line.Type };

                    break;

                case GameMessageOpcode.TurbineChat:
                    if (message.TryRead(out GameMessageTurbineChat turbine) && turbine.Event is TurbineChatEvent room)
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

                // The last retail client (11.6096) takes these two as messages of their own as well as game events.
                // Each has the one string of the kind without "EoR", and is shown as that kind is.
                // retail: UIQueueManager::ProcessNetBlobData
                case GameMessageOpcode.CommunicationTransientStringEoR:
                    if (message.TryReadFieldsAs(out GameEventCommunicationTransientString laterTransient))
                        chat = new ChatMessage { Kind = ChatKind.Transient, Text = laterTransient.Text };

                    break;

                case GameMessageOpcode.PopupStringEoR:
                    if (message.TryReadFieldsAs(out GameEventPopupString laterPopup))
                        chat = new ChatMessage { Kind = ChatKind.Popup, Text = laterPopup.Text };

                    break;

                case GameMessageOpcode.GameEvent:
                    chat = ReadEvent(message);
                    break;
            }

            return chat != null;
        }

        /// <summary>
        /// retail: ClientCommunicationSystem::Handle_Communication__HearEmote shows it as an emote.
        /// </summary>
        private static ChatMessage FromEmote(uint senderId, string senderName, string text)
        {
            return new ChatMessage { Kind = ChatKind.Emote, Text = text, SenderName = senderName, SenderId = senderId, Type = ChatMessageType.Emote };
        }

        private static ChatMessage ReadEvent(ArrivedMessage message)
        {
            switch (message.EventType())
            {
                case GameEventType.Tell:
                    if (!message.TryReadEvent(out GameEventTell tell))
                        return null;

                    return new ChatMessage
                    {
                        Kind = ChatKind.Tell,
                        Text = tell.Text,
                        SenderName = tell.SenderName,
                        SenderId = tell.SenderId,
                        TargetId = tell.TargetId,
                        Type = tell.Type,
                    };

                case GameEventType.ChannelBroadcast:
                    if (!message.TryReadEvent(out GameEventChannelBroadcast broadcast))
                        return null;

                    return new ChatMessage { Kind = ChatKind.Channel, Text = broadcast.Text, SenderName = broadcast.SenderName, Channel = broadcast.Channel };

                case GameEventType.CommunicationTransientString:
                    if (!message.TryReadEvent(out GameEventCommunicationTransientString transient))
                        return null;

                    return new ChatMessage { Kind = ChatKind.Transient, Text = transient.Text };

                case GameEventType.PopupString:
                    return message.TryReadEvent(out GameEventPopupString popup) ? new ChatMessage { Kind = ChatKind.Popup, Text = popup.Text } : null;

                case GameEventType.CommunicationTransientStringEoR:
                    if (!message.TryReadEventFieldsAs(out GameEventCommunicationTransientString laterTransient))
                        return null;

                    return new ChatMessage { Kind = ChatKind.Transient, Text = laterTransient.Text };

                case GameEventType.PopupStringEoR:
                    return message.TryReadEventFieldsAs(out GameEventPopupString laterPopup) ? new ChatMessage { Kind = ChatKind.Popup, Text = laterPopup.Text } : null;

                case GameEventType.WeenieError:
                    return message.TryReadEvent(out GameEventWeenieError error) ? FromError(new ErrorNotice(error.Error, 0, null)) : null;

                case GameEventType.WeenieErrorWithString:
                    if (!message.TryReadEvent(out GameEventWeenieErrorWithString errorWithText))
                        return null;

                    return FromError(new ErrorNotice(WeenieError.None, errorWithText.Error, errorWithText.Text));

                default:
                    return null;
            }
        }

        private static ChatMessage FromError(ErrorNotice error)
        {
            return new ChatMessage { Kind = ChatKind.Error, Text = error.Text, Error = error };
        }
    }
}
