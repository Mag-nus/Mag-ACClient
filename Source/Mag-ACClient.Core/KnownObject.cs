using System;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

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
        /// The object's physics state now: whether it is hidden, ethereal and so on.
        /// </summary>
        public PhysicsState State { get; private set; }

        /// <summary>
        /// What the object is doing now: its stance, and its motion or the move it is making.
        /// Null for an object that was created with no motion and has been given none.
        /// </summary>
        public MovementData? Motion { get; private set; }

        /// <summary>
        /// The object this one is attached to now, as a weapon is to the hand that holds it, or 0.
        /// </summary>
        public uint ParentId { get; private set; }

        /// <summary>
        /// Where on its parent the object is attached.
        /// </summary>
        public ParentLocation ParentLocation { get; private set; }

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

        /// <summary>
        /// Whether the object can hold others: a pack, a chest, a corpse, and a player too.
        /// retail: ACCWeenieObject::IsContainer
        /// </summary>
        public bool IsContainer => (Weenie.ObjectFlags & ObjectDescriptionFlag.RequiresPackSlot) != 0 || (Weenie.ItemsCapacity ?? 0) != 0 ||
            (Weenie.ContainersCapacity ?? 0) != 0;

        /// <summary>
        /// Whether it is in the world by itself, and not carried, wielded or part of something else.
        /// </summary>
        public bool IsInWorld => ContainerId == 0 && WielderId == 0 && ParentId == 0;

        /// <summary>
        /// Whether a door stands open: a player can walk through it then.
        /// </summary>
        public bool IsOpen => (Weenie.ObjectFlags & ObjectDescriptionFlag.Door) != 0 && (State & PhysicsState.Ethereal) != 0;

        /// <summary>
        /// Whether a chest or another container in the world is locked, as far as the client is told. It isn't told of a door.
        /// </summary>
        public bool IsLocked => IsContainer && (Weenie.ObjectFlags & (ObjectDescriptionFlag.Openable | ObjectDescriptionFlag.Player)) == 0 && Weenie.Type != ItemType.Creature
            && ContainerId == 0 && WielderId == 0;

        // The last sequence applied to each of the values that have one, or null before the first.
        internal byte? ContainerSequence { get; private set; }

        internal byte? WielderSequence { get; private set; }

        internal byte? StackSequence { get; private set; }

        internal byte? LockSequence { get; private set; }

        internal byte? KillerStatusSequence { get; private set; }

        internal ushort StateSequence { get; private set; }

        internal ushort MovementSequence { get; private set; }

        internal ushort ServerControlSequence { get; private set; }

        internal ushort AppearanceSequence { get; private set; }

        /// <summary>
        /// Whether the object is still what it was before, but for where it is, how it moves and how it looks.
        /// </summary>
        internal bool IsAsBefore(KnownObject before)
        {
            return StackSize == before.StackSize && Value == before.Value && ContainerId == before.ContainerId && WielderId == before.WielderId
                && WieldLocation == before.WieldLocation && IsOpen == before.IsOpen && IsLocked == before.IsLocked
                && Weenie.Name == before.Weenie.Name && Weenie.Structure == before.Weenie.Structure && Weenie.HouseOwnerId == before.Weenie.HouseOwnerId;
        }

        internal static KnownObject From(in GameMessageObjectCreate created)
        {
            var parentId = created.Physics.ParentId ?? 0;

            return new KnownObject
            {
                Id = created.ObjectId,
                Appearance = created.Appearance,
                Physics = created.Physics,
                Weenie = created.Weenie,
                // An object attached to another has no place of its own.
                Position = parentId != 0 ? default : created.Physics.Position ?? default,
                InstanceSequence = created.Physics.Sequences.Instance,
                PositionSequence = created.Physics.Sequences.Position,
                TeleportSequence = created.Physics.Sequences.Teleport,
                State = created.Physics.State,
                Motion = created.Physics.Movement,
                ParentId = parentId,
                ParentLocation = created.Physics.ParentLocation,
                StateSequence = created.Physics.Sequences.State,
                MovementSequence = created.Physics.Sequences.Movement,
                ServerControlSequence = created.Physics.Sequences.ServerControl,
                AppearanceSequence = created.Physics.Sequences.Appearance,
                ContainerId = created.Weenie.ContainerId ?? 0,
                WielderId = created.Weenie.WielderId ?? 0,
                WieldLocation = created.Weenie.CurrentLocation ?? EquipMask.None,
                StackSize = created.Weenie.StackSize ?? 0,
                Value = created.Weenie.Value ?? 0,
            };
        }

        /// <summary>
        /// Something in a vendor's shop, which is told of in the vendor's list and has no place in the world.
        /// </summary>
        internal static KnownObject InShop(uint id, in WeenieDescription weenie, uint vendorId)
        {
            return new KnownObject
            {
                Id = id,
                Weenie = weenie,
                ContainerId = vendorId,
                StackSize = weenie.StackSize ?? 0,
                Value = weenie.Value ?? 0,
            };
        }

        /// <summary>
        /// The same object, where a position update puts it.
        /// An object that is given a place of its own is no longer attached to another.
        /// retail: CPhysicsObj::unset_parent, in SmartBox::HandleReceivedPosition and SmartBox::DoPickupEvent
        /// </summary>
        internal KnownObject MovedTo(WorldPosition position, ushort positionSequence, ushort teleportSequence)
        {
            var moved = (KnownObject)MemberwiseClone();
            moved.Position = position;
            moved.PositionSequence = positionSequence;
            moved.TeleportSequence = teleportSequence;
            moved.ParentId = 0;
            moved.ParentLocation = ParentLocation.None;
            return moved;
        }

        /// <summary>
        /// The same object, where the client has it.
        /// </summary>
        internal KnownObject At(WorldPosition position)
        {
            var moved = (KnownObject)MemberwiseClone();
            moved.Position = position;
            return moved;
        }

        /// <summary>
        /// The same object, attached to another and so with no place of its own.
        /// </summary>
        internal KnownObject AttachedTo(uint parentId, ParentLocation location, ushort positionSequence)
        {
            var attached = (KnownObject)MemberwiseClone();
            attached.ParentId = parentId;
            attached.ParentLocation = location;
            attached.Position = default;
            attached.PositionSequence = positionSequence;
            return attached;
        }

        internal KnownObject WithState(PhysicsState state, ushort sequence)
        {
            var changed = (KnownObject)MemberwiseClone();
            changed.State = state;
            changed.StateSequence = sequence;
            return changed;
        }

        /// <summary>
        /// The same object after a motion from the server, or this one unchanged if the motion isn't newer than the last.
        /// retail: CPhysics::SetObjectMovement
        /// </summary>
        /// <param name="isOwnDoing">The motion is one the player's own character made of itself, which is the client's to say and not the server's.</param>
        internal KnownObject AfterMotion(MovementData? motion, ushort movementSequence, ushort serverControlSequence, bool isOwnDoing)
        {
            if (!ObjectSequences.IsNewer(MovementSequence, movementSequence))
                return this;

            var changed = (KnownObject)MemberwiseClone();
            changed.MovementSequence = movementSequence;

            // One from before the server last moved the object leaves its number behind and nothing else.
            if (ObjectSequences.IsNewer(serverControlSequence, ServerControlSequence))
                return changed;

            changed.ServerControlSequence = serverControlSequence;

            if (!isOwnDoing && motion != null)
                changed.Motion = motion;

            return changed;
        }

        /// <summary>
        /// The same creation of the object, described again.
        /// What the description says of the item is taken as it is, and each of the rest as its own update would be: only if it is newer.
        /// retail: SmartBox::HandleCreateObject
        /// </summary>
        internal KnownObject DescribedAgain(in GameMessageObjectCreate created, bool isPlayer)
        {
            var physics = created.Physics;
            var sequences = physics.Sequences;
            var place = physics.Position ?? default;

            var again = (KnownObject)MemberwiseClone();
            again.Physics = physics;
            again.Weenie = created.Weenie;
            again.ContainerId = created.Weenie.ContainerId ?? 0;
            again.WielderId = created.Weenie.WielderId ?? 0;
            again.WieldLocation = created.Weenie.CurrentLocation ?? EquipMask.None;
            again.StackSize = created.Weenie.StackSize ?? 0;
            again.Value = created.Weenie.Value ?? 0;
            again.ContainerSequence = null;
            again.WielderSequence = null;
            again.StackSequence = null;
            again.LockSequence = null;
            again.KillerStatusSequence = null;

            // retail: SmartBox::UpdateVisualDesc
            if (ObjectSequences.IsNewer(AppearanceSequence, sequences.Appearance))
            {
                again.Appearance = created.Appearance;
                again.AppearanceSequence = sequences.Appearance;
            }

            // Attached to another, in a place of its own, or neither.
            // retail: SmartBox::DoParentEvent, SmartBox::HandleReceivedPosition, SmartBox::DoPickupEvent
            if (ObjectSequences.IsNewer(PositionSequence, sequences.Position))
            {
                if (physics.ParentId is uint parentId && parentId != 0)
                {
                    again.ParentId = parentId;
                    again.ParentLocation = physics.ParentLocation;
                    again.Position = default;
                    again.PositionSequence = sequences.Position;
                }
                else if (!place.IsInWorld)
                {
                    again.ParentId = 0;
                    again.ParentLocation = ParentLocation.None;
                    again.Position = default;
                    again.PositionSequence = sequences.Position;
                }
                else if (!ObjectSequences.IsNewer(sequences.Teleport, TeleportSequence))
                {
                    again.ParentId = 0;
                    again.ParentLocation = ParentLocation.None;
                    again.Position = place;
                    again.PositionSequence = sequences.Position;
                    again.TeleportSequence = sequences.Teleport;
                }
            }

            if (physics.Movement != null)
            {
                var moved = again.AfterMotion(physics.Movement, sequences.Movement, sequences.ServerControl, isPlayer && physics.IsMovementAutonomous);
                again.Motion = moved.Motion;
                again.MovementSequence = moved.MovementSequence;
                again.ServerControlSequence = moved.ServerControlSequence;
            }

            // retail: SmartBox::DoSetState
            if (ObjectSequences.IsNewer(StateSequence, sequences.State))
            {
                again.State = physics.State;
                again.StateSequence = sequences.State;
            }

            return again;
        }

        internal KnownObject WithAppearance(ObjectAppearance appearance, ushort sequence)
        {
            var changed = (KnownObject)MemberwiseClone();
            changed.Appearance = appearance;
            changed.AppearanceSequence = sequence;
            return changed;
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

        internal KnownObject WithHouseOwner(uint ownerId)
        {
            var owned = (KnownObject)MemberwiseClone();
            owned.Weenie = Weenie with { HouseOwnerId = ownerId };
            return owned;
        }

        internal KnownObject WithWielder(uint wielderId, byte sequence)
        {
            var held = (KnownObject)MemberwiseClone();
            held.WielderId = wielderId;
            held.WielderSequence = sequence;
            return held;
        }

        /// <summary>
        /// The same object, locked or not.
        /// retail: ACCWeenieObject::SetOpenable
        /// </summary>
        internal KnownObject WithLock(bool isLocked, byte sequence)
        {
            var flags = Weenie.ObjectFlags & ~ObjectDescriptionFlag.Openable;

            var changed = (KnownObject)MemberwiseClone();
            changed.Weenie = Weenie with { ObjectFlags = isLocked ? flags : flags | ObjectDescriptionFlag.Openable };
            changed.LockSequence = sequence;
            return changed;
        }

        /// <summary>
        /// The same object, a player killer or not.
        /// </summary>
        internal KnownObject WithKillerStatus(PlayerKillerStatus status, byte sequence)
        {
            var changed = (KnownObject)MemberwiseClone();
            changed.Weenie = Weenie with { ObjectFlags = CombatRules.WithKillerStatus(Weenie.ObjectFlags, status) };
            changed.KillerStatusSequence = sequence;
            return changed;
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
