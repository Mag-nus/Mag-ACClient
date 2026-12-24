using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Puts what the character hears into a line of text, for a client to show.
    /// The wording is this client's own: retail's is literals in its code, and the UI formats its lines in ChatLineFormatter.
    /// </summary>
    public static class ChatWording
    {
        /// <param name="characterId">The character that hears it, which is "You" in what it says itself.</param>
        public static string Of(ChatMessage chat, uint characterId)
        {
            ArgumentNullException.ThrowIfNull(chat);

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
    }
}
