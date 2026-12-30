using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// An object the server has told the client about, as it was when it was read from an <see cref="ObjectTable"/>.
    /// It doesn't change: when the object moves, the table holds a new one.
    /// </summary>
    public sealed class KnownObject
    {
        // One for each time the object is made, which every later version of it shares.
        private readonly object making = new object();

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
        /// The object's linear velocity in metres per second, as last set by creation or VectorUpdate (0xF74E).
        /// </summary>
        public Vector3 Velocity { get; private set; }

        /// <summary>
        /// The object's angular velocity in radians per second, as last set by creation or VectorUpdate (0xF74E).
        /// </summary>
        public Vector3 AngularVelocity { get; private set; }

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
        /// The object's current static placement frame (from creation, position update, or parent attachment), or null.
        /// </summary>
        public Placement? Placement { get; private set; }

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
        private const uint MaterialNamesFile = 0x27000000;
        private static Dictionary<uint, string> materialNames;

        public uint StackSize { get; private set; }

        /// <summary>
        /// What the object, or the whole stack, is worth now.
        /// </summary>
        public uint Value { get; private set; }

        public string Name => NameOf(Weenie, 1);

        /// <summary>
        /// The name, plural when the stack holds more than one. retail: NAME_APPROPRIATE
        /// </summary>
        public string AppropriateName => NameOf(Weenie, StackSize);

        /// <summary>
        /// The name of more than one. retail: NAME_PLURAL
        /// </summary>
        public string PluralName => NameOf(Weenie, 2);

        /// <summary>
        /// What the retail client calls a thing: its material in front, and its plural for a count above one.
        /// retail: ACCWeenieObject::GetObjectName
        /// </summary>
        public static string NameOf(WeenieDescription weenie, uint count)
        {
            var name = weenie.Name ?? string.Empty;
            if (count > 1)
            {
                if (!string.IsNullOrEmpty(weenie.PluralName))
                    name = weenie.PluralName;
                else if (name.Length > 0)
                    name += name[^1] == 's' ? "es" : "s";
            }

            // The name is trimmed only when the material was in it.
            if (weenie.Material is MaterialType material && material != MaterialType.Unknown && MaterialName(material) is { } materialName)
                name = $"{materialName} {(name.Contains(materialName, StringComparison.Ordinal) ? name.Replace(materialName, string.Empty, StringComparison.Ordinal).Trim() : name)}";

            // retail: ACCWeenieObject::GetObjectName leaves off an admin's '+' while the admin is hidden.
            if ((weenie.ObjectFlags & ObjectDescriptionFlag.HiddenAdmin) != 0 && name.StartsWith('+'))
                name = name.Substring(1);

            return name;
        }

        /// <summary>
        /// A material as the client's text has it, such as "Green Garnet", or null when the text has no name for it.
        /// </summary>
        public static string MaterialName(MaterialType material)
        {
            // retail: MaterialTypeEnumMapper::MaterialTypeToString. The enum's own names serve a run without the dat files.
            if (materialNames == null && DatManager.PortalDat?.AllFiles.ContainsKey(MaterialNamesFile) == true)
                materialNames = DatManager.PortalDat.ReadFromDat<DualDidMapper>(MaterialNamesFile).ClientEnumToName;
            if (materialNames != null)
                return materialNames.TryGetValue((uint)material, out var stored) ? stored.Replace('_', ' ') : null;

            var raw = material.ToString();
            var name = new StringBuilder(raw.Length + 2);
            for (var i = 0; i < raw.Length; i++)
            {
                if (i > 0 && char.IsUpper(raw[i]) && !char.IsUpper(raw[i - 1]))
                    name.Append(' ');
                name.Append(raw[i]);
            }
            return name.ToString();
        }

        /// <summary>
        /// Whether the object can hold others: a pack, a chest, a corpse, and a player too.
        /// retail: ACCWeenieObject::IsContainer
        /// </summary>
        public bool IsContainer => TakesPackSlot(Weenie);

        // retail: ACCWeenieObject::IsHook
        public static bool IsHook(WeenieDescription? weenie) =>
            (weenie?.HookType ?? HookType.Undef) != HookType.Undef && (weenie?.HookItemTypes ?? ItemType.None) != ItemType.None;

        /// <summary>
        /// <see cref="IsContainer"/> for a description that no object is known by, as a shop's stock is.
        /// </summary>
        public static bool TakesPackSlot(in WeenieDescription weenie) =>
            (weenie.ObjectFlags & ObjectDescriptionFlag.RequiresPackSlot) != 0 || (weenie.ItemsCapacity ?? 0) != 0 || (weenie.ContainersCapacity ?? 0) != 0;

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

        internal ushort StateSequence { get; private set; }

        internal ushort MovementSequence { get; private set; }

        internal ushort ServerControlSequence { get; private set; }

        internal ushort AppearanceSequence { get; private set; }

        internal ushort VectorSequence { get; private set; }

        /// <summary>
        /// Whether the object is still what it was before, but for where it is, how it moves and how it looks.
        /// </summary>
        internal bool IsAsBefore(KnownObject before)
        {
            return StackSize == before.StackSize && Value == before.Value && ContainerId == before.ContainerId && WielderId == before.WielderId
                && WieldLocation == before.WieldLocation && IsOpen == before.IsOpen && IsLocked == before.IsLocked
                && Weenie.Name == before.Weenie.Name && Weenie.Structure == before.Weenie.Structure && Weenie.HouseOwnerId == before.Weenie.HouseOwnerId;
        }

        /// <summary>
        /// Whether both come from the same making of the object. An update of the object makes it anew without a new <see cref="InstanceSequence"/>.
        /// </summary>
        internal bool IsSameMaking(KnownObject other)
        {
            return ReferenceEquals(making, other.making);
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
                Velocity = ClampVelocity(created.Physics.Velocity ?? Vector3.Zero),
                AngularVelocity = created.Physics.AngularVelocity ?? Vector3.Zero,
                State = created.Physics.State,
                Motion = created.Physics.Movement,
                ParentId = parentId,
                ParentLocation = created.Physics.ParentLocation,
                Placement = created.Physics.Placement,
                StateSequence = created.Physics.Sequences.State,
                MovementSequence = created.Physics.Sequences.Movement,
                ServerControlSequence = created.Physics.Sequences.ServerControl,
                AppearanceSequence = created.Physics.Sequences.Appearance,
                VectorSequence = created.Physics.Sequences.Vector,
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
        internal KnownObject MovedTo(WorldPosition position, ushort positionSequence, ushort teleportSequence, Placement? placement = null)
        {
            var moved = (KnownObject)MemberwiseClone();
            moved.Position = position;
            moved.PositionSequence = positionSequence;
            moved.TeleportSequence = teleportSequence;
            moved.ParentId = 0;
            moved.ParentLocation = ParentLocation.None;
            if (placement.HasValue)
                moved.Placement = placement;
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
        internal KnownObject AttachedTo(uint parentId, ParentLocation location, ushort positionSequence, Placement? placement = null)
        {
            var attached = (KnownObject)MemberwiseClone();
            attached.ParentId = parentId;
            attached.ParentLocation = location;
            if (placement.HasValue)
                attached.Placement = placement;
            attached.Position = default;
            attached.PositionSequence = positionSequence;
            return attached;
        }

        /// <summary>
        /// The same object with one of the properties of its description changed, or this one unchanged if the property isn't part of it.
        /// The container and the wielder are not among them.
        /// retail: ACCWeenieObject::OnStatUpdated, one overload for each kind of value
        /// </summary>
        internal KnownObject WithStat(PropertyUpdate update, bool isHeldByPlayer)
        {
            var changed = (KnownObject)MemberwiseClone();
            var weenie = Weenie;
            var value = (int)update.Integer;
            var id = (uint)update.Integer;

            switch (update.Kind)
            {
                case PropertyUpdateKind.Int:
                    switch ((PropertyInt)update.Property)
                    {
                        case PropertyInt.ItemType:
                            weenie = weenie with { Type = (ItemType)value };
                            break;
                        case PropertyInt.ClothingPriority:
                            weenie = weenie with { Priority = (CoverageMask)value };
                            break;
                        case PropertyInt.ItemsCapacity:
                            weenie = weenie with { ItemsCapacity = (byte)value };
                            break;
                        case PropertyInt.ContainersCapacity:
                            weenie = weenie with { ContainersCapacity = (byte)value };
                            break;
                        case PropertyInt.ValidLocations:
                            weenie = weenie with { ValidLocations = (EquipMask)value };
                            break;
                        // For what the player holds the client goes by the item moves alone.
                        case PropertyInt.CurrentWieldedLocation when !isHeldByPlayer:
                            changed.WieldLocation = (EquipMask)value;
                            break;
                        case PropertyInt.MaxStackSize:
                            weenie = weenie with { MaxStackSize = (ushort)value };
                            break;
                        case PropertyInt.StackSize:
                            changed.StackSize = (uint)value;
                            break;
                        case PropertyInt.ItemUseable:
                            weenie = weenie with { Usable = (Usable)value };
                            break;
                        case PropertyInt.UiEffects:
                            weenie = weenie with { UiEffects = (UiEffects)value };
                            break;
                        case PropertyInt.Value:
                            changed.Value = (uint)value;
                            break;
                        case PropertyInt.AmmoType:
                            weenie = weenie with { AmmoType = (AmmoType)value };
                            break;
                        case PropertyInt.CombatUse:
                            weenie = weenie with { CombatUse = (CombatUse)value };
                            break;
                        case PropertyInt.MaxStructure:
                            weenie = weenie with { MaxStructure = (ushort)Math.Clamp(value, 0, ushort.MaxValue) };
                            break;
                        case PropertyInt.Structure:
                            weenie = weenie with { Structure = (ushort)Math.Clamp(value, 0, ushort.MaxValue) };
                            break;
                        case PropertyInt.RadarBlipColor:
                            weenie = weenie with { RadarColor = (RadarColor)value };
                            break;
                        case PropertyInt.ShowableOnRadar:
                            weenie = weenie with { RadarBehavior = (RadarBehavior)value };
                            break;
                        case PropertyInt.HookType:
                            weenie = weenie with { HookType = (HookType)value };
                            break;
                        case PropertyInt.HookItemType:
                            weenie = weenie with { HookItemTypes = (ItemType)value };
                            break;
                        default:
                            return this;
                    }
                    break;

                case PropertyUpdateKind.Bool:
                    var (flag, isSet) = (PropertyBool)update.Property switch
                    {
                        PropertyBool.Stuck => (ObjectDescriptionFlag.Stuck, value != 0),
                        PropertyBool.Inscribable => (ObjectDescriptionFlag.Inscribable, value != 0),
                        PropertyBool.UiHidden => (ObjectDescriptionFlag.UiHidden, value != 0),
                        PropertyBool.IgnoreHouseBarriers => (ObjectDescriptionFlag.ImmuneCellRestrictions, value != 0),
                        PropertyBool.HiddenAdmin => (ObjectDescriptionFlag.HiddenAdmin, value != 0),
                        _ => (ObjectDescriptionFlag.None, false),
                    };

                    if (flag == ObjectDescriptionFlag.None)
                        return this;

                    weenie = weenie with { ObjectFlags = isSet ? weenie.ObjectFlags | flag : weenie.ObjectFlags & ~flag };
                    break;

                case PropertyUpdateKind.DataId:
                    switch ((PropertyDataId)update.Property)
                    {
                        case PropertyDataId.Icon:
                            weenie = weenie with { IconId = id };
                            break;
                        case PropertyDataId.IconOverlay:
                            weenie = weenie with { IconOverlayId = id };
                            break;
                        case PropertyDataId.IconUnderlay:
                            weenie = weenie with { IconUnderlayId = id };
                            break;
                        case PropertyDataId.RestrictionEffect:
                            weenie = weenie with { Script = (ushort)id };
                            break;
                        default:
                            return this;
                    }
                    break;

                case PropertyUpdateKind.InstanceId:
                    switch ((PropertyInstanceId)update.Property)
                    {
                        case PropertyInstanceId.Monarch:
                            weenie = weenie with { MonarchId = id };
                            break;
                        case PropertyInstanceId.HouseOwner:
                            weenie = weenie with { HouseOwnerId = id };
                            break;
                        case PropertyInstanceId.PetOwner:
                            weenie = weenie with { PetOwnerId = id };
                            break;
                        default:
                            return this;
                    }
                    break;

                default:
                    return this;
            }

            changed.Weenie = weenie;
            return changed;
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
        /// The model, the scale and what else has no update of its own stay as they were.
        /// retail: SmartBox::HandleCreateObject
        /// </summary>
        internal KnownObject DescribedAgain(in GameMessageObjectCreate created, bool isPlayer)
        {
            var physics = created.Physics;
            var sequences = physics.Sequences;
            var place = physics.Position ?? default;

            var again = (KnownObject)MemberwiseClone();
            again.Weenie = created.Weenie;
            again.ContainerId = created.Weenie.ContainerId ?? 0;
            again.WielderId = created.Weenie.WielderId ?? 0;
            again.WieldLocation = created.Weenie.CurrentLocation ?? EquipMask.None;
            again.StackSize = created.Weenie.StackSize ?? 0;
            again.Value = created.Weenie.Value ?? 0;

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
                if (physics.Placement.HasValue)
                    again.Placement = physics.Placement;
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

            if (ObjectSequences.IsNewer(VectorSequence, sequences.Vector))
            {
                again.VectorSequence = sequences.Vector;
                if (!isPlayer)
                {
                    again.Velocity = ClampVelocity(physics.Velocity ?? Vector3.Zero);
                    again.AngularVelocity = physics.AngularVelocity ?? Vector3.Zero;
                }
            }

            return again;
        }

        internal KnownObject WithVectors(Vector3 velocity, Vector3 angularVelocity, ushort sequence, bool isPlayer)
        {
            var changed = (KnownObject)MemberwiseClone();
            changed.VectorSequence = sequence;
            if (!isPlayer)
            {
                changed.Velocity = ClampVelocity(velocity);
                changed.AngularVelocity = angularVelocity;
            }
            return changed;
        }

        private static Vector3 ClampVelocity(Vector3 velocity)
        {
            const float MaxSpeed = 50f;
            var lenSq = velocity.LengthSquared();
            return lenSq > MaxSpeed * MaxSpeed ? velocity * (MaxSpeed / MathF.Sqrt(lenSq)) : velocity;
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

        internal KnownObject WithContainer(uint containerId)
        {
            var held = (KnownObject)MemberwiseClone();
            held.ContainerId = containerId;
            return held;
        }

        internal KnownObject WithHouseOwner(uint ownerId)
        {
            var owned = (KnownObject)MemberwiseClone();
            owned.Weenie = Weenie with { HouseOwnerId = ownerId };
            return owned;
        }

        internal KnownObject WithWielder(uint wielderId)
        {
            var held = (KnownObject)MemberwiseClone();
            held.WielderId = wielderId;
            return held;
        }

        /// <summary>
        /// The same object, locked or not.
        /// retail: ACCWeenieObject::SetOpenable
        /// </summary>
        internal KnownObject WithLock(bool isLocked)
        {
            var flags = Weenie.ObjectFlags & ~ObjectDescriptionFlag.Openable;

            var changed = (KnownObject)MemberwiseClone();
            changed.Weenie = Weenie with { ObjectFlags = isLocked ? flags : flags | ObjectDescriptionFlag.Openable };
            return changed;
        }

        /// <summary>
        /// The same object, a player killer or not.
        /// </summary>
        internal KnownObject WithKillerStatus(PlayerKillerStatus status)
        {
            var changed = (KnownObject)MemberwiseClone();
            changed.Weenie = Weenie with { ObjectFlags = CombatRules.WithKillerStatus(Weenie.ObjectFlags, status) };
            return changed;
        }

        /// <summary>
        /// The same stack, with a new size and value.
        /// </summary>
        internal KnownObject WithStack(uint stackSize, uint value)
        {
            var stack = (KnownObject)MemberwiseClone();
            stack.StackSize = stackSize;
            stack.Value = value;
            return stack;
        }
    }
}
