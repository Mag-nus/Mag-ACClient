using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// An object that is now attached to another, as a weapon is to the hand that holds it.
    /// retail: SmartBox::HandleParentEvent
    /// </summary>
    /// <param name="Location">Where on the parent the child is attached.</param>
    /// <param name="PlacementId">How the child is posed there.</param>
    /// <param name="ParentInstanceSequence">Which creation of the parent is meant.</param>
    /// <param name="ChildPositionSequence">Counts the child's moves, of which this is one.</param>
    public readonly record struct ParentUpdate(uint ParentId, uint ChildId, ParentLocation Location, uint PlacementId, ushort ParentInstanceSequence,
        ushort ChildPositionSequence)
    {
        /// <summary>
        /// Reads a whole message, opcode included.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out ParentUpdate update)
        {
            return TryParse(message, out update, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out ParentUpdate update, out int length)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.ParentEvent)
                reader.Fail();

            var parentId = reader.ReadUInt32();
            var childId = reader.ReadUInt32();
            var location = (ParentLocation)reader.ReadUInt32();
            var placementId = reader.ReadUInt32();
            var instance = reader.ReadUInt16();

            update = new ParentUpdate(parentId, childId, location, placementId, instance, reader.ReadUInt16());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
