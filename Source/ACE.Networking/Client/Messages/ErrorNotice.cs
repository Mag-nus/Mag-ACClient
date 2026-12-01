using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameEvent;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The server's word that something failed or can't be done, as a number.
    /// The retail client shows the line of text it has for that number.
    /// </summary>
    /// <param name="Error">Which line, when the message carries no text.</param>
    /// <param name="ErrorWithText">Which line, when the message carries text to put in it.</param>
    /// <param name="Text">The text to put in the line, such as a name, or null.</param>
    public readonly record struct ErrorNotice(WeenieError Error, WeenieErrorWithString ErrorWithText, string Text)
    {
        public bool HasText => Text != null;

        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, and the error.
        /// retail: CM_Communication::DispatchUI_WeenieError, CM_Communication::DispatchUI_WeenieErrorWithString
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out ErrorNotice notice)
        {
            return TryParse(message, out notice, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out ErrorNotice notice, out int length)
        {
            var reader = GameEventReader.Open(message, GameEventType.WeenieError);
            if (!reader.Failed)
            {
                notice = new ErrorNotice((WeenieError)reader.ReadUInt32(), 0, null);
            }
            else
            {
                reader = GameEventReader.Open(message, GameEventType.WeenieErrorWithString);
                var error = (WeenieErrorWithString)reader.ReadUInt32();
                notice = new ErrorNotice(0, error, reader.ReadString16());
            }

            length = reader.Position;
            return !reader.Failed;
        }
    }
}
