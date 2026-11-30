using System;
using System.Numerics;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// Where an object is now.
    /// </summary>
    /// <param name="Velocity">
    /// Zero unless <paramref name="Flags"/> has <see cref="UpdatePositionFlag.Velocity"/>.
    /// The retail client skips over it without reading it.
    /// </param>
    /// <param name="PlacementId">Zero unless <paramref name="Flags"/> has <see cref="UpdatePositionFlag.Placement"/>.</param>
    public readonly record struct PositionUpdate(
        uint ObjectId,
        UpdatePositionFlag Flags,
        WorldPosition Position,
        Vector3 Velocity,
        uint PlacementId,
        ushort InstanceSequence,
        ushort PositionSequence,
        ushort TeleportSequence,
        ushort ForcePositionSequence)
    {
        /// <summary>
        /// Whether the object is standing on something.
        /// </summary>
        public bool IsGrounded => (Flags & UpdatePositionFlag.Contact) != 0;

        /// <summary>
        /// Reads a whole message, opcode included.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out PositionUpdate update)
        {
            return TryParse(message, out update, out _);
        }

        /// <summary>
        /// retail: PositionPack::UnPack
        /// </summary>
        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out PositionUpdate update, out int length)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.UpdatePosition)
                reader.Fail();

            var objectId = reader.ReadUInt32();
            var flags = (UpdatePositionFlag)reader.ReadUInt32();
            var cell = reader.ReadUInt32();
            var origin = reader.ReadVector3();

            // A part of the orientation that is zero isn't sent.
            var w = (flags & UpdatePositionFlag.ZeroQw) != 0 ? 0 : reader.ReadSingle();
            var x = (flags & UpdatePositionFlag.ZeroQx) != 0 ? 0 : reader.ReadSingle();
            var y = (flags & UpdatePositionFlag.ZeroQy) != 0 ? 0 : reader.ReadSingle();
            var z = (flags & UpdatePositionFlag.ZeroQz) != 0 ? 0 : reader.ReadSingle();

            var velocity = (flags & UpdatePositionFlag.Velocity) != 0 ? reader.ReadVector3() : Vector3.Zero;
            var placementId = (flags & UpdatePositionFlag.Placement) != 0 ? reader.ReadUInt32() : 0;

            var instanceSequence = reader.ReadUInt16();
            var positionSequence = reader.ReadUInt16();
            var teleportSequence = reader.ReadUInt16();
            var forcePositionSequence = reader.ReadUInt16();

            var position = new WorldPosition(cell, origin, new Quaternion(x, y, z, w));
            update = new PositionUpdate(objectId, flags, position, velocity, placementId, instanceSequence, positionSequence, teleportSequence, forcePositionSequence);
            length = reader.Position;

            if (reader.Failed)
                update = default;

            return !reader.Failed;
        }
    }
}
