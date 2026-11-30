using System;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The server's counters for the kinds of change an object goes through.
    /// Each update carries the counters it belongs to, so one that arrives after a newer one can be told apart and dropped.
    /// retail: PhysicsTimeStamp
    /// </summary>
    /// <param name="Instance">Goes up each time the server creates the object anew under the same ID.</param>
    public readonly record struct ObjectSequences(
        ushort Position,
        ushort Movement,
        ushort State,
        ushort Vector,
        ushort Teleport,
        ushort ServerControlledMove,
        ushort ForcePosition,
        ushort Appearance,
        ushort Instance)
    {
        /// <summary>
        /// Whether a counter is ahead of another.
        /// The counters wrap around, so the one less than half the range ahead is the newer.
        /// retail: CPhysicsObj::newer_event
        /// </summary>
        public static bool IsNewer(ushort current, ushort candidate)
        {
            if (Math.Abs(candidate - current) > 0x7FFF)
                return candidate < current;

            return current < candidate;
        }

        internal static ObjectSequences Read(ref MessageReader reader)
        {
            var position = reader.ReadUInt16();
            var movement = reader.ReadUInt16();
            var state = reader.ReadUInt16();
            var vector = reader.ReadUInt16();
            var teleport = reader.ReadUInt16();
            var serverControlledMove = reader.ReadUInt16();
            var forcePosition = reader.ReadUInt16();
            var appearance = reader.ReadUInt16();
            var instance = reader.ReadUInt16();

            return new ObjectSequences(position, movement, state, vector, teleport, serverControlledMove, forcePosition, appearance, instance);
        }
    }
}
