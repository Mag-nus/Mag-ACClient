using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameEvent;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// A question the server puts to the player, to be answered yes or no: whether to accept an oath of allegiance, join a fellowship, go on
    /// with a crafting step and so on.
    /// The answer is <see cref="ConfirmationMessages.Response"/>, under the same type and context.
    /// retail: CM_Character::DispatchUI_ConfirmationRequest, ClientUISystem::Handle_Character__ConfirmationRequest
    /// </summary>
    /// <param name="ContextId">The server's number for this question, which the answer repeats.</param>
    /// <param name="Text">
    /// For a plain yes or no, the question itself.
    /// For the other types it is what the retail client puts into its own wording of the question, such as a player's or a skill's name.
    /// </param>
    public readonly record struct ConfirmationRequest(ConfirmationType Type, uint ContextId, string Text)
    {
        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, and the question.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out ConfirmationRequest request)
        {
            return TryParse(message, out request, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out ConfirmationRequest request, out int length)
        {
            var reader = GameEventReader.Open(message, GameEventType.CharacterConfirmationRequest);
            var type = (ConfirmationType)reader.ReadUInt32();
            var contextId = reader.ReadUInt32();

            request = new ConfirmationRequest(type, contextId, reader.ReadString16());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
