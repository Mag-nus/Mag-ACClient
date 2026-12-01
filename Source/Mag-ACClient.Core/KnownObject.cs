using System;

using ACE.Entity.Enum;
using ACE.Networking.Client.Messages;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// An object the server has told the client about, as it was when it was read from an <see cref="ObjectTable"/>.
    /// It doesn't change: when the object moves, the table holds a new one.
    /// </summary>
    public sealed class KnownObject
    {
        private KnownObject()
        {
        }

        public uint Id { get; private set; }

        public ObjectAppearance Appearance { get; private set; }

        /// <summary>
        /// The physics description the object was created with.
        /// Where the object is now is in <see cref="Position"/>.
        /// </summary>
        public PhysicsDescription Physics { get; private set; }

        public WeenieDescription Weenie { get; private set; }

        /// <summary>
        /// Where the server last said the object is.
        /// Its cell is 0 for an object that is carried, worn or in a pack.
        /// </summary>
        public WorldPosition Position { get; private set; }

        /// <summary>
        /// Which creation of the object this is.
        /// </summary>
        public ushort InstanceSequence { get; private set; }

        public ushort PositionSequence { get; private set; }

        public ushort TeleportSequence { get; private set; }

        /// <summary>
        /// The container the object is in now, or 0.
        /// <see cref="Weenie"/> has where it was when it was created.
        /// </summary>
        public uint ContainerId { get; private set; }

        /// <summary>
        /// Who wears or wields the object now, or 0.
        /// </summary>
        public uint WielderId { get; private set; }

        /// <summary>
        /// Where on its wielder the object is now, or none.
        /// </summary>
        public EquipMask WieldLocation { get; private set; }

        /// <summary>
        /// How many are in the stack now, or 0 for an object that doesn't stack.
        /// </summary>
        public uint StackSize { get; private set; }

        /// <summary>
        /// What the object, or the whole stack, is worth now.
        /// </summary>
        public uint Value { get; private set; }

        public string Name => Weenie.Name;

        // The last sequence applied to each of the values that have one, or null before the first.
        internal byte? ContainerSequence { get; private set; }

        internal byte? WielderSequence { get; private set; }

        internal byte? StackSequence { get; private set; }

        internal static KnownObject From(ObjectCreate created)
        {
            return new KnownObject
            {
                Id = created.ObjectId,
                Appearance = created.Appearance,
                Physics = created.Physics,
                Weenie = created.Weenie,
                Position = created.Physics.Position,
                InstanceSequence = created.Physics.Sequences.Instance,
                PositionSequence = created.Physics.Sequences.Position,
                TeleportSequence = created.Physics.Sequences.Teleport,
                ContainerId = created.Weenie.ContainerId,
                WielderId = created.Weenie.WielderId,
                WieldLocation = created.Weenie.CurrentLocation,
                StackSize = created.Weenie.StackSize,
                Value = created.Weenie.Value,
            };
        }

        /// <summary>
        /// The same object, where a position update puts it.
        /// </summary>
        internal KnownObject MovedTo(WorldPosition position, ushort positionSequence, ushort teleportSequence)
        {
            var moved = (KnownObject)MemberwiseClone();
            moved.Position = position;
            moved.PositionSequence = positionSequence;
            moved.TeleportSequence = teleportSequence;
            return moved;
        }

        /// <summary>
        /// The same object, in another container or on another wielder, or on none.
        /// </summary>
        internal KnownObject HeldBy(uint containerId, uint wielderId, EquipMask location)
        {
            var held = (KnownObject)MemberwiseClone();
            held.ContainerId = containerId;
            held.WielderId = wielderId;
            held.WieldLocation = location;
            return held;
        }

        internal KnownObject WithContainer(uint containerId, byte sequence)
        {
            var held = (KnownObject)MemberwiseClone();
            held.ContainerId = containerId;
            held.ContainerSequence = sequence;
            return held;
        }

        internal KnownObject WithWielder(uint wielderId, byte sequence)
        {
            var held = (KnownObject)MemberwiseClone();
            held.WielderId = wielderId;
            held.WielderSequence = sequence;
            return held;
        }

        /// <summary>
        /// The same stack, with its sequence noted and, if they are given, a new size and value.
        /// </summary>
        internal KnownObject WithStack(byte sequence, uint? stackSize, uint value)
        {
            var stack = (KnownObject)MemberwiseClone();
            stack.StackSequence = sequence;

            if (stackSize.HasValue)
            {
                stack.StackSize = stackSize.Value;
                stack.Value = value;
            }

            return stack;
        }
    }
}
