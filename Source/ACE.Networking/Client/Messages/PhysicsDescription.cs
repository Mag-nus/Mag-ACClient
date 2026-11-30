using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// Where an object is, what it is doing and how it behaves physically.
    /// <see cref="Flags"/> says which values the server sent.
    /// The rest are the retail client's defaults.
    /// retail: PhysicsDesc
    /// </summary>
    public sealed class PhysicsDescription
    {
        private PhysicsDescription()
        {
        }

        public PhysicsDescriptionFlag Flags { get; private set; }

        public PhysicsState State { get; private set; }

        /// <summary>
        /// The object's movement, still packed.
        /// It is empty unless <see cref="Flags"/> has <see cref="PhysicsDescriptionFlag.Movement"/>.
        /// </summary>
        public ReadOnlyMemory<byte> Movement { get; private set; }

        /// <summary>
        /// Whether the movement is the object's own, not one the server is steering.
        /// </summary>
        public bool IsMovementAutonomous { get; private set; }

        /// <summary>
        /// The frame of its animation an object without movement is shown in.
        /// </summary>
        public uint AnimationFrame { get; private set; }

        /// <summary>
        /// Cell 0 for an object that isn't in the world itself, such as one in a pack.
        /// </summary>
        public WorldPosition Position { get; private set; } = new WorldPosition(0, Vector3.Zero, Quaternion.Identity);

        public uint MotionTableId { get; private set; }

        public uint SoundTableId { get; private set; }

        public uint PhysicsScriptTableId { get; private set; }

        public uint SetupId { get; private set; }

        /// <summary>
        /// The object this one is attached to, or 0.
        /// </summary>
        public uint ParentId { get; private set; }

        public ParentLocation ParentLocation { get; private set; }

        public IReadOnlyList<ChildObject> Children { get; private set; } = Array.Empty<ChildObject>();

        public float Scale { get; private set; } = 1.0f;

        public float Friction { get; private set; } = 0.95f;

        public float Elasticity { get; private set; } = 0.05f;

        public float Translucency { get; private set; }

        public Vector3 Velocity { get; private set; }

        public Vector3 Acceleration { get; private set; }

        /// <summary>
        /// How fast the object turns, in radians a second about each axis.
        /// </summary>
        public Vector3 AngularVelocity { get; private set; }

        public PlayScript DefaultScript { get; private set; }

        public float DefaultScriptIntensity { get; private set; }

        public ObjectSequences Sequences { get; private set; }

        /// <summary>
        /// retail: PhysicsDesc::UnPack
        /// </summary>
        internal static PhysicsDescription Read(ref MessageReader reader)
        {
            var flags = (PhysicsDescriptionFlag)reader.ReadUInt32();
            var physics = new PhysicsDescription { Flags = flags, State = (PhysicsState)reader.ReadUInt32() };

            if ((flags & PhysicsDescriptionFlag.Movement) != 0)
            {
                // retail: the flag that follows the movement is only there when the movement isn't empty.
                var length = reader.ReadInt32();
                if (length != 0)
                {
                    physics.Movement = reader.ReadBytes(length);
                    physics.IsMovementAutonomous = reader.ReadUInt32() != 0;
                }
            }
            else if ((flags & PhysicsDescriptionFlag.AnimationFrame) != 0)
                physics.AnimationFrame = reader.ReadUInt32();

            if ((flags & PhysicsDescriptionFlag.Position) != 0)
                physics.Position = WorldPosition.Read(ref reader);

            if ((flags & PhysicsDescriptionFlag.MTable) != 0)
                physics.MotionTableId = reader.ReadUInt32();

            if ((flags & PhysicsDescriptionFlag.STable) != 0)
                physics.SoundTableId = reader.ReadUInt32();

            if ((flags & PhysicsDescriptionFlag.PeTable) != 0)
                physics.PhysicsScriptTableId = reader.ReadUInt32();

            if ((flags & PhysicsDescriptionFlag.CSetup) != 0)
                physics.SetupId = reader.ReadUInt32();

            if ((flags & PhysicsDescriptionFlag.Parent) != 0)
            {
                physics.ParentId = reader.ReadUInt32();
                physics.ParentLocation = (ParentLocation)reader.ReadUInt32();
            }

            if ((flags & PhysicsDescriptionFlag.Children) != 0)
            {
                var children = new ChildObject[reader.ReadCount(8)];
                for (var i = 0; i < children.Length; i++)
                {
                    var objectId = reader.ReadUInt32();
                    children[i] = new ChildObject(objectId, (ParentLocation)reader.ReadUInt32());
                }

                physics.Children = children;
            }

            if ((flags & PhysicsDescriptionFlag.ObjScale) != 0)
                physics.Scale = reader.ReadSingle();

            if ((flags & PhysicsDescriptionFlag.Friction) != 0)
                physics.Friction = reader.ReadSingle();

            if ((flags & PhysicsDescriptionFlag.Elasticity) != 0)
                physics.Elasticity = reader.ReadSingle();

            if ((flags & PhysicsDescriptionFlag.Translucency) != 0)
                physics.Translucency = reader.ReadSingle();

            if ((flags & PhysicsDescriptionFlag.Velocity) != 0)
                physics.Velocity = reader.ReadVector3();

            if ((flags & PhysicsDescriptionFlag.Acceleration) != 0)
                physics.Acceleration = reader.ReadVector3();

            if ((flags & PhysicsDescriptionFlag.Omega) != 0)
                physics.AngularVelocity = reader.ReadVector3();

            if ((flags & PhysicsDescriptionFlag.DefaultScript) != 0)
                physics.DefaultScript = (PlayScript)reader.ReadUInt32();

            if ((flags & PhysicsDescriptionFlag.DefaultScriptIntensity) != 0)
                physics.DefaultScriptIntensity = reader.ReadSingle();

            physics.Sequences = ObjectSequences.Read(ref reader);
            reader.Align();
            return physics;
        }
    }
}
