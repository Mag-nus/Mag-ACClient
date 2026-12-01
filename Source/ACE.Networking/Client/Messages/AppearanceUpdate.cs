using System;

using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// How an object now looks: for a character, after it puts something on or takes it off.
    /// retail: SmartBox::HandleObjDescEvent
    /// </summary>
    public sealed class AppearanceUpdate
    {
        private AppearanceUpdate()
        {
        }

        public uint ObjectId { get; private set; }

        public ObjectAppearance Appearance { get; private set; }

        /// <summary>
        /// Which creation of the object is meant.
        /// </summary>
        public ushort InstanceSequence { get; private set; }

        /// <summary>
        /// Counts the object's changes of appearance, so that one that arrives late isn't applied.
        /// </summary>
        public ushort AppearanceSequence { get; private set; }

        /// <summary>
        /// Reads a whole message, opcode included.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out AppearanceUpdate update)
        {
            return TryParse(message, out update, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out AppearanceUpdate update, out int length)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.ObjDescEvent)
                reader.Fail();

            update = new AppearanceUpdate { ObjectId = reader.ReadUInt32() };
            update.Appearance = ObjectAppearance.Read(ref reader);
            update.InstanceSequence = reader.ReadUInt16();
            update.AppearanceSequence = reader.ReadUInt16();

            length = reader.Position;
            if (reader.Failed)
                update = null;

            return !reader.Failed;
        }
    }
}
