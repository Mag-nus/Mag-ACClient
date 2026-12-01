using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// An object's physics state: whether it is hidden, ethereal, held by gravity and so on.
    /// retail: SmartBox::HandleSetState
    /// </summary>
    /// <param name="InstanceSequence">Which creation of the object is meant.</param>
    /// <param name="StateSequence">Counts the object's changes of state, so that one that arrives late isn't applied.</param>
    public readonly record struct StateUpdate(uint ObjectId, PhysicsState State, ushort InstanceSequence, ushort StateSequence)
    {
        /// <summary>
        /// Reads a whole message, opcode included.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out StateUpdate update)
        {
            return TryParse(message, out update, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out StateUpdate update, out int length)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.SetState)
                reader.Fail();

            var objectId = reader.ReadUInt32();
            var state = (PhysicsState)reader.ReadUInt32();
            var instance = reader.ReadUInt16();

            update = new StateUpdate(objectId, state, instance, reader.ReadUInt16());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
