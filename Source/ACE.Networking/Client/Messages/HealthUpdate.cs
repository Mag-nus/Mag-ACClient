using System;

using ACE.Networking.Common.GameEvent;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// How much of its health a creature has, which the server sends when asked and while the creature is being fought.
    /// retail: CM_Combat::DispatchUI_QueryHealthResponse
    /// </summary>
    /// <param name="Health">The part of its health it has left, from 0 to 1.</param>
    public readonly record struct HealthUpdate(uint ObjectId, float Health)
    {
        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, the creature and its health.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out HealthUpdate update)
        {
            return TryParse(message, out update, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out HealthUpdate update, out int length)
        {
            var reader = GameEventReader.Open(message, GameEventType.UpdateHealth);
            var objectId = reader.ReadUInt32();

            update = new HealthUpdate(objectId, reader.ReadSingle());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
