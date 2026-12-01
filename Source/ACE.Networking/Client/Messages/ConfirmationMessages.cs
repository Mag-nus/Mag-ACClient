using System;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The arguments of the game action a client answers the server's questions with.
    /// </summary>
    public static class ConfirmationMessages
    {
        /// <summary>
        /// For <c>ConfirmationResponse</c>: yes or no to a <see cref="ConfirmationRequest"/>, under its type and context.
        /// retail: CM_Character::Event_ConfirmationResponse
        /// </summary>
        public static byte[] Response(ConfirmationType type, uint contextId, bool accepted)
        {
            var arguments = new byte[12];
            var writer = new MessageWriter(arguments);
            writer.WriteUInt32((uint)type);
            writer.WriteUInt32(contextId);
            writer.WriteUInt32(accepted ? 1u : 0u);

            return arguments;
        }
    }
}
