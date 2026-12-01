using System;

using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// How many are now in a stack of items, and what the stack is worth.
    /// retail: ClientObjMaintSystem::UpdateStackSize
    /// </summary>
    /// <param name="Sequence">
    /// Counts the changes to the stack's size, like a <see cref="PropertyUpdate"/>'s.
    /// Compare with <see cref="PropertyUpdate.IsStale"/>.
    /// </param>
    public readonly record struct StackSizeUpdate(byte Sequence, uint ItemId, uint Amount, uint Value)
    {
        /// <summary>
        /// Reads a whole message, opcode included.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out StackSizeUpdate update)
        {
            return TryParse(message, out update, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out StackSizeUpdate update, out int length)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.SetStackSize)
                reader.Fail();

            // Not padded: the numbers after the one-byte sequence sit at odd offsets.
            var sequence = reader.ReadByte();
            var itemId = reader.ReadUInt32();
            var amount = reader.ReadUInt32();

            update = new StackSizeUpdate(sequence, itemId, amount, reader.ReadUInt32());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
