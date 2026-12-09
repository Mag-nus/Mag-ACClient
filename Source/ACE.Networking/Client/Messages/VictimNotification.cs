using System;

using ACE.Networking.Common.GameEvent;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The server's word to the character that it has died, with the line the player reads: "Frozen Wight Sorcerer's attack stops you cold!".
    /// retail: ClientCombatSystem::HandleVictimNotificationEvent
    /// </summary>
    public readonly record struct VictimNotification(string Text)
    {
        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, and the text.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out VictimNotification notification)
        {
            return TryParse(message, out notification, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out VictimNotification notification, out int length)
        {
            var reader = GameEventReader.Open(message, GameEventType.VictimNotification);

            notification = new VictimNotification(reader.ReadString16());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
