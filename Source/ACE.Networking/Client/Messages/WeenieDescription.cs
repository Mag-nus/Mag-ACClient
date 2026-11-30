using System;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// What an object is, as far as every client near it is told: its name, kind, icon, and what can be done with it.
    /// <see cref="Flags"/> and <see cref="Flags2"/> say which of the values after <see cref="ObjectFlags"/> the server sent.
    /// The rest are zero.
    /// retail: PublicWeenieDesc
    /// </summary>
    public sealed class WeenieDescription
    {
        private WeenieDescription()
        {
        }

        public WeenieHeaderFlag Flags { get; private set; }

        public WeenieHeaderFlag2 Flags2 { get; private set; }

        public string Name { get; private set; }

        public uint ClassId { get; private set; }

        public uint IconId { get; private set; }

        public ItemType Type { get; private set; }

        public ObjectDescriptionFlag ObjectFlags { get; private set; }

        public string PluralName { get; private set; }

        public byte ItemsCapacity { get; private set; }

        public byte ContainersCapacity { get; private set; }

        public AmmoType AmmoType { get; private set; }

        public uint Value { get; private set; }

        public Usable Usable { get; private set; }

        public float UseRadius { get; private set; }

        public ItemType TargetType { get; private set; }

        public UiEffects UiEffects { get; private set; }

        public CombatUse CombatUse { get; private set; }

        public ushort Structure { get; private set; }

        public ushort MaxStructure { get; private set; }

        public ushort StackSize { get; private set; }

        public ushort MaxStackSize { get; private set; }

        /// <summary>
        /// The pack or character that holds the object, or 0.
        /// </summary>
        public uint ContainerId { get; private set; }

        /// <summary>
        /// The character that wears or wields the object, or 0.
        /// </summary>
        public uint WielderId { get; private set; }

        public EquipMask ValidLocations { get; private set; }

        public EquipMask CurrentLocation { get; private set; }

        public CoverageMask Priority { get; private set; }

        public RadarColor RadarColor { get; private set; }

        public RadarBehavior RadarBehavior { get; private set; }

        public ushort Script { get; private set; }

        public float Workmanship { get; private set; }

        public ushort Burden { get; private set; }

        public ushort SpellId { get; private set; }

        public uint HouseOwnerId { get; private set; }

        /// <summary>
        /// Null unless <see cref="Flags"/> has <see cref="WeenieHeaderFlag.HouseRestrictions"/>.
        /// </summary>
        public HouseRestrictions HouseRestrictions { get; private set; }

        public ItemType HookItemTypes { get; private set; }

        public uint MonarchId { get; private set; }

        public HookType HookType { get; private set; }

        public uint IconOverlayId { get; private set; }

        public uint IconUnderlayId { get; private set; }

        public MaterialType Material { get; private set; }

        public uint CooldownId { get; private set; }

        public double CooldownDuration { get; private set; }

        public uint PetOwnerId { get; private set; }

        /// <summary>
        /// The order of the values is the retail client's, and isn't the order of the flags.
        /// retail: PublicWeenieDesc::UnPack
        /// </summary>
        internal static WeenieDescription Read(ref MessageReader reader)
        {
            var flags = (WeenieHeaderFlag)reader.ReadUInt32();
            var weenie = new WeenieDescription { Flags = flags };

            weenie.Name = reader.ReadString16();
            weenie.ClassId = reader.ReadPackedClassId();
            weenie.IconId = reader.ReadPackedDataId(0x06000000);
            weenie.Type = (ItemType)reader.ReadUInt32();
            weenie.ObjectFlags = (ObjectDescriptionFlag)reader.ReadUInt32();
            reader.Align();

            if ((weenie.ObjectFlags & ObjectDescriptionFlag.IncludesSecondHeader) != 0)
                weenie.Flags2 = (WeenieHeaderFlag2)reader.ReadUInt32();

            if ((flags & WeenieHeaderFlag.PluralName) != 0)
                weenie.PluralName = reader.ReadString16();

            if ((flags & WeenieHeaderFlag.ItemsCapacity) != 0)
                weenie.ItemsCapacity = reader.ReadByte();

            if ((flags & WeenieHeaderFlag.ContainersCapacity) != 0)
                weenie.ContainersCapacity = reader.ReadByte();

            if ((flags & WeenieHeaderFlag.AmmoType) != 0)
                weenie.AmmoType = (AmmoType)reader.ReadUInt16();

            if ((flags & WeenieHeaderFlag.Value) != 0)
                weenie.Value = reader.ReadUInt32();

            if ((flags & WeenieHeaderFlag.Usable) != 0)
                weenie.Usable = (Usable)reader.ReadUInt32();

            if ((flags & WeenieHeaderFlag.UseRadius) != 0)
                weenie.UseRadius = reader.ReadSingle();

            if ((flags & WeenieHeaderFlag.TargetType) != 0)
                weenie.TargetType = (ItemType)reader.ReadUInt32();

            if ((flags & WeenieHeaderFlag.UiEffects) != 0)
                weenie.UiEffects = (UiEffects)reader.ReadUInt32();

            if ((flags & WeenieHeaderFlag.CombatUse) != 0)
                weenie.CombatUse = (CombatUse)reader.ReadByte();

            if ((flags & WeenieHeaderFlag.Structure) != 0)
                weenie.Structure = reader.ReadUInt16();

            if ((flags & WeenieHeaderFlag.MaxStructure) != 0)
                weenie.MaxStructure = reader.ReadUInt16();

            if ((flags & WeenieHeaderFlag.StackSize) != 0)
                weenie.StackSize = reader.ReadUInt16();

            if ((flags & WeenieHeaderFlag.MaxStackSize) != 0)
                weenie.MaxStackSize = reader.ReadUInt16();

            if ((flags & WeenieHeaderFlag.Container) != 0)
                weenie.ContainerId = reader.ReadUInt32();

            if ((flags & WeenieHeaderFlag.Wielder) != 0)
                weenie.WielderId = reader.ReadUInt32();

            if ((flags & WeenieHeaderFlag.ValidLocations) != 0)
                weenie.ValidLocations = (EquipMask)reader.ReadUInt32();

            if ((flags & WeenieHeaderFlag.CurrentlyWieldedLocation) != 0)
                weenie.CurrentLocation = (EquipMask)reader.ReadUInt32();

            if ((flags & WeenieHeaderFlag.Priority) != 0)
                weenie.Priority = (CoverageMask)reader.ReadUInt32();

            if ((flags & WeenieHeaderFlag.RadarBlipColor) != 0)
                weenie.RadarColor = (RadarColor)reader.ReadByte();

            if ((flags & WeenieHeaderFlag.RadarBehavior) != 0)
                weenie.RadarBehavior = (RadarBehavior)reader.ReadByte();

            if ((flags & WeenieHeaderFlag.PScript) != 0)
                weenie.Script = reader.ReadUInt16();

            if ((flags & WeenieHeaderFlag.Workmanship) != 0)
                weenie.Workmanship = reader.ReadSingle();

            if ((flags & WeenieHeaderFlag.Burden) != 0)
                weenie.Burden = reader.ReadUInt16();

            if ((flags & WeenieHeaderFlag.Spell) != 0)
                weenie.SpellId = reader.ReadUInt16();

            if ((flags & WeenieHeaderFlag.HouseOwner) != 0)
                weenie.HouseOwnerId = reader.ReadUInt32();

            if ((flags & WeenieHeaderFlag.HouseRestrictions) != 0)
                weenie.HouseRestrictions = HouseRestrictions.Read(ref reader);

            if ((flags & WeenieHeaderFlag.HookItemTypes) != 0)
                weenie.HookItemTypes = (ItemType)reader.ReadUInt32();

            if ((flags & WeenieHeaderFlag.Monarch) != 0)
                weenie.MonarchId = reader.ReadUInt32();

            if ((flags & WeenieHeaderFlag.HookType) != 0)
                weenie.HookType = (HookType)reader.ReadUInt16();

            if ((flags & WeenieHeaderFlag.IconOverlay) != 0)
                weenie.IconOverlayId = reader.ReadPackedDataId(0x06000000);

            if ((weenie.Flags2 & WeenieHeaderFlag2.IconUnderlay) != 0)
                weenie.IconUnderlayId = reader.ReadPackedDataId(0x06000000);

            if ((flags & WeenieHeaderFlag.MaterialType) != 0)
                weenie.Material = (MaterialType)reader.ReadUInt32();

            if ((weenie.Flags2 & WeenieHeaderFlag2.Cooldown) != 0)
                weenie.CooldownId = reader.ReadUInt32();

            if ((weenie.Flags2 & WeenieHeaderFlag2.CooldownDuration) != 0)
                weenie.CooldownDuration = reader.ReadDouble();

            if ((weenie.Flags2 & WeenieHeaderFlag2.PetOwner) != 0)
                weenie.PetOwnerId = reader.ReadUInt32();

            reader.Align();
            return weenie;
        }
    }
}
