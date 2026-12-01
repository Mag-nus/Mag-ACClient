using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameEvent;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The server's word that the character's attack is over, with an error if it didn't go as asked.
    /// retail: ClientCombatSystem::HandleAttackDoneEvent
    /// </summary>
    public readonly record struct AttackDone(WeenieError Error)
    {
        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, and the error.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out AttackDone done)
        {
            return TryParse(message, out done, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out AttackDone done, out int length)
        {
            var reader = GameEventReader.Open(message, GameEventType.AttackDone);

            done = new AttackDone((WeenieError)reader.ReadUInt32());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
