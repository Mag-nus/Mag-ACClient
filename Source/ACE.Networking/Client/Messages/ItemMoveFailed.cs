using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameEvent;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The server's word that it didn't move an item as the client asked, and why.
    /// The retail client takes it to be about the item it last asked to move, whichever item the message names.
    /// retail: ACCWeenieObject::ServerSaysAttemptFailed
    /// </summary>
    public readonly record struct ItemMoveFailed(uint ItemId, WeenieError Error)
    {
        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, the item and the reason.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out ItemMoveFailed failed)
        {
            return TryParse(message, out failed, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out ItemMoveFailed failed, out int length)
        {
            var reader = GameEventReader.Open(message, GameEventType.InventoryServerSaveFailed);
            var itemId = reader.ReadUInt32();

            failed = new ItemMoveFailed(itemId, (WeenieError)reader.ReadUInt32());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
