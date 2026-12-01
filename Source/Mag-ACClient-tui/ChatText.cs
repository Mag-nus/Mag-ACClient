using System;

using ACE.Entity.Enum;
using Mag_ACClient.Core;
using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui
{
    /// <summary>
    /// Turns what the character hears into lines for the chat window.
    /// The wording is this client's own: the retail client's is in the dat files, which this client doesn't read yet.
    /// The colors follow Holtburger's.
    /// </summary>
    internal static class ChatText
    {
        public static ChatLine From(ChatMessage chat, uint characterId)
        {
            return new ChatLine(Word(chat, characterId), ColorOf(chat), KindOf(chat));
        }

        private static string Word(ChatMessage chat, uint characterId)
        {
            switch (chat.Kind)
            {
                case ChatKind.Speech:
                    return chat.SenderId == characterId && characterId != 0 ? $"You say, \"{chat.Text}\"" : $"{chat.SenderName} says, \"{chat.Text}\"";

                case ChatKind.Emote:
                    return $"{chat.SenderName} {chat.Text}";

                case ChatKind.Tell:
                    return $"{chat.SenderName} tells you, \"{chat.Text}\"";

                // The server sends the character's own words back with no name on them.
                case ChatKind.Channel:
                    return $"[{chat.Channel}] {(string.IsNullOrEmpty(chat.SenderName) ? "You" : chat.SenderName)} says, \"{chat.Text}\"";

                case ChatKind.Room:
                    return $"[{chat.RoomType}] {chat.SenderName} says, \"{chat.Text}\"";

                case ChatKind.Error:
                    return string.IsNullOrEmpty(chat.Text) ? $"{chat.Error.Error}" : chat.Text;

                default:
                    return chat.Text ?? string.Empty;
            }
        }

        private static ChatLineKind KindOf(ChatMessage chat)
        {
            switch (chat.Type)
            {
                case ChatMessageType.Combat:
                case ChatMessageType.CombatEnemy:
                case ChatMessageType.CombatSelf:
                    return ChatLineKind.Combat;

                case ChatMessageType.Magic:
                case ChatMessageType.Spellcasting:
                    return ChatLineKind.Magic;

                default:
                    return ChatLineKind.Chat;
            }
        }

        private static Color ColorOf(ChatMessage chat)
        {
            switch (chat.Kind)
            {
                case ChatKind.Error:
                    return Color.Red;

                case ChatKind.Tell:
                    return Color.Magenta;

                case ChatKind.Emote:
                    return Color.Green;

                case ChatKind.Popup:
                    return Color.Yellow;
            }

            switch (chat.Type)
            {
                case ChatMessageType.Tell:
                case ChatMessageType.OutgoingTell:
                case ChatMessageType.AdminTell:
                    return Color.Magenta;

                case ChatMessageType.Emote:
                    return Color.Green;

                case ChatMessageType.Combat:
                case ChatMessageType.CombatEnemy:
                case ChatMessageType.CombatSelf:
                    return Color.LightRed;

                case ChatMessageType.Magic:
                case ChatMessageType.Spellcasting:
                    return Color.LightMagenta;

                case ChatMessageType.Fellowship:
                    return Color.LightGreen;

                case ChatMessageType.Allegiance:
                    return Color.LightCyan;

                case ChatMessageType.Help:
                case ChatMessageType.Advancement:
                    return Color.Yellow;

                case ChatMessageType.Broadcast:
                case ChatMessageType.System:
                case ChatMessageType.WorldBroadcast:
                    return Color.LightBlue;

                case ChatMessageType.Appraisal:
                case ChatMessageType.Recall:
                case ChatMessageType.Craft:
                case ChatMessageType.Salvaging:
                    return Color.Cyan;
            }

            // A channel or a chat room with no type of its own.
            return chat.Kind == ChatKind.Channel || chat.Kind == ChatKind.Room ? Color.LightYellow : Color.White;
        }
    }
}
