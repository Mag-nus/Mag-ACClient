using System;

using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// What an object is now doing.
    /// retail: CPhysics::SetObjectMovement
    /// </summary>
    public sealed class MotionUpdate
    {
        private MotionUpdate()
        {
        }

        public uint ObjectId { get; private set; }

        /// <summary>
        /// Which creation of the object is meant.
        /// </summary>
        public ushort InstanceSequence { get; private set; }

        /// <summary>
        /// Counts the object's motion updates, so that one that arrives late isn't applied.
        /// </summary>
        public ushort MovementSequence { get; private set; }

        /// <summary>
        /// Counts the moves the server has made for the object, as against those the object's own client made.
        /// </summary>
        public ushort ServerControlSequence { get; private set; }

        /// <summary>
        /// Whether the motion is the object's own doing: for a player's character, that its client made it.
        /// </summary>
        public bool IsAutonomous { get; private set; }

        public MotionData Motion { get; private set; }

        /// <summary>
        /// Reads a whole message, opcode included.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out MotionUpdate update)
        {
            return TryParse(message, out update, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out MotionUpdate update, out int length)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.Motion)
                reader.Fail();

            update = new MotionUpdate
            {
                ObjectId = reader.ReadUInt32(),
                InstanceSequence = reader.ReadUInt16(),
                MovementSequence = reader.ReadUInt16(),
                ServerControlSequence = reader.ReadUInt16(),
                IsAutonomous = reader.ReadByte() != 0,
            };

            reader.Align();
            update.Motion = MotionData.Read(ref reader);

            length = reader.Position;
            if (reader.Failed)
                update = null;

            return !reader.Failed;
        }
    }
}
