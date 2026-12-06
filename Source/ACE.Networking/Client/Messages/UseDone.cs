using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameEvent;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The server's answer to a use, with an error if it didn't go as asked.
    /// retail: ClientUISystem::Handle_Item__UseDone
    /// </summary>
    public readonly record struct UseDone(WeenieError Error)
    {
        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, and the error.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out UseDone done)
        {
            return TryParse(message, out done, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out UseDone done, out int length)
        {
            var reader = GameEventReader.Open(message, GameEventType.UseDone);

            done = new UseDone((WeenieError)reader.ReadUInt32());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
