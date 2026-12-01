using System;

using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// An item the character had that is gone for good: used up, sold, given away or destroyed.
    /// retail: ACCWeenieObject::ServerSaysRemove
    /// </summary>
    public readonly record struct ItemRemoved(uint ItemId)
    {
        /// <summary>
        /// Reads a whole message, opcode included.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out ItemRemoved removed)
        {
            return TryParse(message, out removed, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out ItemRemoved removed, out int length)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.InventoryRemoveObject)
                reader.Fail();

            removed = new ItemRemoved(reader.ReadUInt32());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
