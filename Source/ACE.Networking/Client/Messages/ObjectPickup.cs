using System;

using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// An object that has left the world for someone's pack or hands.
    /// It still exists: it just isn't anywhere.
    /// retail: SmartBox::HandlePickupEvent
    /// </summary>
    /// <param name="InstanceSequence">Which creation of the object is meant.</param>
    /// <param name="PositionSequence">Counts the object's moves, of which this is one.</param>
    public readonly record struct ObjectPickup(uint ObjectId, ushort InstanceSequence, ushort PositionSequence)
    {
        /// <summary>
        /// Reads a whole message, opcode included.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out ObjectPickup pickup)
        {
            return TryParse(message, out pickup, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out ObjectPickup pickup, out int length)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.PickupEvent)
                reader.Fail();

            var objectId = reader.ReadUInt32();
            var instance = reader.ReadUInt16();

            pickup = new ObjectPickup(objectId, instance, reader.ReadUInt16());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
