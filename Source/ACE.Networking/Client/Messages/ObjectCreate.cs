using System;

using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// An object the client is to know about from now on: one in the world near the player, or one the player carries.
    /// </summary>
    public sealed class ObjectCreate
    {
        private ObjectCreate()
        {
        }

        public uint ObjectId { get; private set; }

        public ObjectAppearance Appearance { get; private set; }

        public PhysicsDescription Physics { get; private set; }

        public WeenieDescription Weenie { get; private set; }

        /// <summary>
        /// Reads a whole message, opcode included.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out ObjectCreate created)
        {
            return TryParse(message, out created, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out ObjectCreate created, out int length)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.ObjectCreate)
                reader.Fail();

            created = new ObjectCreate { ObjectId = reader.ReadUInt32() };
            created.Appearance = ObjectAppearance.Read(ref reader);
            created.Physics = PhysicsDescription.Read(ref reader);
            created.Weenie = WeenieDescription.Read(ref reader);

            length = reader.Position;
            if (reader.Failed)
                created = null;

            return !reader.Failed;
        }
    }
}
