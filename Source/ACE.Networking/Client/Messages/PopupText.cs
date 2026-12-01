using System;

using ACE.Networking.Common.GameEvent;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// Text the retail client shows in a window of its own, which the player has to dismiss.
    /// </summary>
    public readonly record struct PopupText(string Text)
    {
        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, and the text.
        /// retail: CM_Communication::DispatchUI_PopUpString
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out PopupText text)
        {
            return TryParse(message, out text, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out PopupText text, out int length)
        {
            var reader = GameEventReader.Open(message, GameEventType.PopupString);

            text = new PopupText(reader.ReadString16());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
