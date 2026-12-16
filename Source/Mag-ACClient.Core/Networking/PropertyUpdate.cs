using System;

using ACE.Entity;
using ACE.Networking.Client;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core.Networking
{
    /// <summary>
    /// A change to one property, skill, attribute or vital of an object.
    /// There are 46 such messages, and they share one layout.
    /// It is a sequence number in one byte, the object unless it is the player's own character, which property, and the new value unless the
    /// property is being removed.<para />
    /// The library defines 25 of the 46, each as a message of its own.
    /// All of them are read here in one place, because the client does the same with each.
    /// retail: the CM_Qualities::DispatchUI functions, UIQueueManager::HandleStringUpdateEvents
    /// </summary>
    internal sealed class PropertyUpdate
    {
        private const uint FirstUpdate = (uint)GameMessageOpcode.PrivateUpdatePropertyInt;
        private const uint LastUpdate = 0x02EA;

        // The removals come in the same pairs, but in an order of their own, and the 64-bit one was added later.
        private const uint FirstRemoval = 0x01D1;
        private const uint LastRemoval = 0x01DE;
        private const uint PrivateRemoveInt64 = 0x02B8;
        private const uint PublicRemoveInt64 = 0x02B9;

        private static readonly PropertyUpdateKind[] removalKinds =
        {
            PropertyUpdateKind.Int, PropertyUpdateKind.Bool, PropertyUpdateKind.Float, PropertyUpdateKind.String, PropertyUpdateKind.DataId,
            PropertyUpdateKind.InstanceId, PropertyUpdateKind.Position,
        };

        private PropertyUpdate()
        {
        }

        public PropertyUpdateKind Kind { get; private set; }

        /// <summary>
        /// Whether the property is being removed, in which case there is no value.
        /// </summary>
        public bool IsRemoval { get; private set; }

        /// <summary>
        /// Whether the message names no object, which means the player's own character.
        /// </summary>
        public bool IsPrivate { get; private set; }

        /// <summary>
        /// The object, or 0 if <see cref="IsPrivate"/>.
        /// </summary>
        public uint ObjectId { get; private set; }

        /// <summary>
        /// Counts the changes to this property of this object, so that one that arrives late isn't applied.
        /// Compare with <see cref="IsStale"/>.
        /// </summary>
        public byte Sequence { get; private set; }

        /// <summary>
        /// Which property, as a number from the enum that <see cref="Kind"/> names.
        /// </summary>
        public uint Property { get; private set; }

        public long Integer { get; private set; }

        public double Float { get; private set; }

        public string Text { get; private set; }

        public WorldPosition Position { get; private set; }

        public SkillState Skill { get; private set; }

        public AttributeState Attribute { get; private set; }

        public VitalState Vital { get; private set; }

        /// <summary>
        /// Whether a message's opcode is one of these.
        /// </summary>
        public static bool IsPropertyUpdate(uint opcode)
        {
            return (opcode >= FirstUpdate && opcode <= LastUpdate) || (opcode >= FirstRemoval && opcode <= LastRemoval)
                || opcode == PrivateRemoveInt64 || opcode == PublicRemoveInt64;
        }

        /// <summary>
        /// Whether a change is older than the last one applied to the same property, by their sequence numbers, which wrap around.
        /// The first change to a property is never stale.
        /// retail: WTimeStamper::UpdateTS
        /// </summary>
        public static bool IsStale(byte lastApplied, byte candidate)
        {
            return Math.Abs(candidate - lastApplied) > 127 ? lastApplied < candidate : candidate < lastApplied;
        }

        /// <summary>
        /// False when the message is none of these, or can't be read.
        /// </summary>
        public static bool TryRead(InboundMessage message, out PropertyUpdate update)
        {
            return TryRead(message, out update, out _);
        }

        /// <param name="unread">How many bytes were left after the update.</param>
        internal static bool TryRead(InboundMessage message, out PropertyUpdate update, out int unread)
        {
            var opcode = message.Opcode;

            if (!IsPropertyUpdate(opcode))
            {
                update = null;
                unread = 0;
                return false;
            }

            var reader = new MessageReader(message.Data.Span.Slice(MessageHeader.Size));

            update = new PropertyUpdate();

            if (opcode >= FirstUpdate && opcode <= LastUpdate)
            {
                // Each kind has a private opcode and then a public one, in the order of the kinds.
                update.Kind = (PropertyUpdateKind)((opcode - FirstUpdate) / 2);
                update.IsPrivate = ((opcode - FirstUpdate) & 1) == 0;
            }
            else if (opcode >= FirstRemoval && opcode <= LastRemoval)
            {
                update.Kind = removalKinds[(opcode - FirstRemoval) / 2];
                update.IsPrivate = ((opcode - FirstRemoval) & 1) == 0;
                update.IsRemoval = true;
            }
            else
            {
                update.Kind = PropertyUpdateKind.Int64;
                update.IsPrivate = opcode == PrivateRemoveInt64;
                update.IsRemoval = true;
            }

            // None of this is padded: the numbers after the one-byte sequence sit at odd offsets.
            update.Sequence = reader.ReadByte();

            // Servers send a public string update's property before its object, and every other public update's object first.
            // The retail client reads all of them object first, so on it a public string update names an object that doesn't exist, and does nothing.
            // retail: UIQueueManager::HandleStringUpdateEvents
            var propertyFirst = update.Kind == PropertyUpdateKind.String && !update.IsRemoval;

            if (!update.IsPrivate && !propertyFirst)
                update.ObjectId = reader.ReadUInt32();

            // A skill's number is a part of its state.
            if (update.Kind == PropertyUpdateKind.Skill)
            {
                update.Skill = SkillState.Read(ref reader);
                update.Property = update.Skill.Key;
            }
            else
            {
                update.Property = reader.ReadUInt32();
            }

            if (!update.IsPrivate && propertyFirst)
                update.ObjectId = reader.ReadUInt32();

            if (!update.IsRemoval)
                update.ReadValue(ref reader);

            unread = reader.Remaining;
            if (reader.Failed)
                update = null;

            return !reader.Failed;
        }

        private void ReadValue(ref MessageReader reader)
        {
            switch (Kind)
            {
                case PropertyUpdateKind.Int:
                    Integer = reader.ReadInt32();
                    break;

                case PropertyUpdateKind.Int64:
                    Integer = reader.ReadInt64();
                    break;

                case PropertyUpdateKind.Float:
                    Float = reader.ReadDouble();
                    break;

                case PropertyUpdateKind.String:
                    // The one value that is padded, before and after.
                    reader.Align();
                    Text = reader.ReadString16();
                    break;

                case PropertyUpdateKind.Position:
                    Position = reader.ReadPosition();
                    break;

                // Read with its number.
                case PropertyUpdateKind.Skill:
                    break;

                case PropertyUpdateKind.Attribute:
                    Attribute = AttributeState.Read(ref reader);
                    break;

                case PropertyUpdateKind.Vital:
                    Vital = VitalState.Read(ref reader);
                    break;

                default:
                    Integer = reader.ReadUInt32();
                    break;
            }
        }
    }
}
