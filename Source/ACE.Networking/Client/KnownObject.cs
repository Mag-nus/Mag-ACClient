using System;

using ACE.Networking.Client.Messages;

namespace ACE.Networking.Client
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

        public string Name => Weenie.Name;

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
    }
}
