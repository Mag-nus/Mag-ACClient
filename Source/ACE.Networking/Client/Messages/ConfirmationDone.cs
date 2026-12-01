using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameEvent;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The server's word that a question it asked no longer wants an answer, so that the client takes its dialog away.
    /// retail: CM_Character::DispatchUI_ConfirmationDone, CM_Character::SendNotice_AbortConfirmationRequest
    /// </summary>
    public readonly record struct ConfirmationDone(ConfirmationType Type, uint ContextId)
    {
        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, and which question it is.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out ConfirmationDone done)
        {
            return TryParse(message, out done, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out ConfirmationDone done, out int length)
        {
            var reader = GameEventReader.Open(message, GameEventType.CharacterConfirmationDone);
            var type = (ConfirmationType)reader.ReadUInt32();

            done = new ConfirmationDone(type, reader.ReadUInt32());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
