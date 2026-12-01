using System;

using ACE.Networking.Common.GameEvent;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// A line of text the retail client shows for a moment over the game view, not in the chat window.
    /// </summary>
    public readonly record struct TransientText(string Text)
    {
        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, and the text.
        /// retail: CM_Communication::DispatchUI_TransientString
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out TransientText text)
        {
            return TryParse(message, out text, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out TransientText text, out int length)
        {
            var reader = GameEventReader.Open(message, GameEventType.CommunicationTransientString);

            text = new TransientText(reader.ReadString16());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
