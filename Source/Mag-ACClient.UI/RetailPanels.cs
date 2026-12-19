using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

using ACE.DatLoader;
using ACE.Entity.Enum;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public sealed class HudItemEntry
    {
        public uint ObjectId { get; init; }
        public string Name { get; init; } = string.Empty;
        public ItemIconSpec Icon { get; init; }
        public int StackCount { get; set; } = 1;
        public int MaxStackSize { get; init; }
        public uint WeenieClassId { get; init; }
        public int Burden { get; init; }
        public int Value { get; init; }
        public EquipMask EquipSlot { get; init; }
        public EquipMask ValidLocations { get; init; }
        public bool IsContainer { get; init; }
        public int ItemsCapacity { get; init; }
        public int ItemCount { get; init; }
        public float StructureFraction { get; init; } = 1f;
        public float? ManaFraction { get; init; }
        public uint ContainerId { get; init; }
        public int SlotIndex { get; init; }
        public uint SpellId { get; init; }
        public bool Selected { get; set; }

        public float? CapacityFraction => IsContainer && ItemsCapacity > 0
            ? Math.Clamp(ItemCount / (float)ItemsCapacity, 0f, 1f)
            : null;
    }

    public sealed class HudShortcutEntry
    {
        public int SlotIndex { get; init; }
        public uint ObjectId { get; init; }
        public uint SpellId { get; init; }
        public string Name { get; init; } = string.Empty;
        public ItemIconSpec Icon { get; init; }
        public int StackCount { get; init; } = 1;
    }

    public sealed class HudGroundContainerState
    {
        public uint RootContainerId { get; set; }
        public HudItemEntry RootContainer { get; set; }
        public uint ActiveContainerId { get; set; }
        public List<HudItemEntry> SubContainers { get; } = new List<HudItemEntry>();
        public List<HudItemEntry> Items { get; } = new List<HudItemEntry>();
        public bool IsOpen => RootContainerId != 0;

        public void Clear()
        {
            RootContainerId = 0;
            RootContainer = null;
            ActiveContainerId = 0;
            SubContainers.Clear();
            Items.Clear();
        }
    }

    public enum HudItemDragSource
    {
        InventoryGrid = 0,
        SidePack = 1,
        Paperdoll = 2,
        GroundContainer = 3,
        GroundSubPack = 4,
        ToolbarShortcut = 5
    }

    public readonly record struct HudItemDragPayload(
        HudItemEntry Item,
        HudItemDragSource Source,
        uint SourceContainerId,
        int SourceSlotIndex,
        EquipMask SourceEquipMask,
        int SplitAmount);

    public readonly record struct HudUseTargetState(
        uint SourceObjectId,
        string SourceName,
        ItemIconSpec SourceIcon);

    public sealed class SpellbookEntry
    {
        public uint SpellId { get; init; }
        public string Name { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public MagicSchool School { get; init; }
        public uint Level { get; init; } = 1;
        public uint IconId { get; init; }
        public uint ManaCost { get; init; }
        public uint DisplayOrder { get; init; }
        public uint Bitfield { get; init; }
        public ItemType TargetType { get; init; }
        public bool IsBeneficial => (Bitfield & SpellFormulaResolver.SpellFlagBeneficial) != 0;
        public bool IsSelfTargeted => (Bitfield & SpellFormulaResolver.SpellFlagSelfTargeted) != 0;
    }

    public sealed class SpellComponentEntry
    {
        public uint WeenieClassId { get; init; }
        public string Name { get; init; } = string.Empty;
        public uint Category { get; init; }
        public ItemIconSpec Icon { get; init; }
        public int OwnedCount { get; init; }
        public int DesiredCount { get; set; }
        public uint SampleObjectId { get; init; }
    }

    public sealed class HudEnchantmentEntry
    {
        public uint SpellId { get; init; }
        public ushort Layer { get; init; }
        public string Name { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public uint IconId { get; init; }
        public double? RemainingSeconds { get; init; }
        public bool IsBeneficial { get; init; }
        public bool IsPermanent => !RemainingSeconds.HasValue;
    }

    public readonly record struct HudEndowmentInfo(
        uint ItemObjectId,
        string ItemName,
        uint SpellId,
        string SpellName,
        uint SpellIconId,
        ItemIconSpec ItemIcon,
        ItemType TargetType,
        bool IsSelfTargeted);

    public readonly record struct HudSpellDragPayload(
        uint SpellId,
        string Name,
        uint IconId,
        bool FromSpellbar,
        int SourceBarIndex,
        int SourceSlotIndex);

    public sealed class VendorState
    {
        public string VendorName { get; set; } = string.Empty;
        public List<HudItemEntry> BuyItems { get; } = new List<HudItemEntry>();
        public List<HudItemEntry> SellItems { get; } = new List<HudItemEntry>();
        public int SelectedBuyIndex { get; set; } = -1;
        public int SelectedSellIndex { get; set; } = -1;
    }

    /// <summary>
    /// Retail gmSecureTradeUI (layout 0x2100000D) state and button-state machine.
    /// </summary>
    public sealed class SecureTradeState
    {
        public string PartnerName { get; set; } = "...";
        public List<HudItemEntry> PartnerItems { get; } = new List<HudItemEntry>();
        public List<HudItemEntry> SelfItems { get; } = new List<HudItemEntry>();
        public bool SelfAccepted { get; set; }
        public bool PartnerAccepted { get; set; }
        public bool Visible { get; set; }

        public uint TradeButtonState =>
            SelfItems.Count + PartnerItems.Count == 0
                ? UiElement.StateDisabled
                : SelfAccepted ? UiElement.StateSelected : UiElement.StateNormal;

        public uint PartnerIndicatorState => PartnerAccepted ? UiElement.StateSelected : UiElement.StateDisabled;

        public void AddSelfItem(HudItemEntry item)
        {
            if (item == null)
                return;

            SelfItems.Add(item);
            SelfAccepted = false;
            PartnerAccepted = false;
        }

        public void AddPartnerItem(HudItemEntry item)
        {
            if (item == null)
                return;

            PartnerItems.Add(item);
            SelfAccepted = false;
            PartnerAccepted = false;
        }

        public void Reset()
        {
            PartnerItems.Clear();
            SelfItems.Clear();
            SelfAccepted = false;
            PartnerAccepted = false;
        }
    }

    /// <summary>
    /// CustomDM Treasure Map tab payload (GameEvent 0x400, ACE.ClientPatcher treasure-map-tab).
    /// </summary>
    public sealed class TreasureMapState
    {
        public const uint GameEventId = 0x400u;
        public const int TileSize = 256;

        public bool HasMap { get; init; }
        public uint[] TileTextureIds { get; init; } = Array.Empty<uint>();
        public int TilesX { get; init; }
        public int TilesY { get; init; }
        public int MarkX { get; init; }
        public int MarkY { get; init; }
        public string Name { get; init; } = string.Empty;

        public static TreasureMapState Empty => new TreasureMapState { HasMap = false };

        /// <summary>
        /// Decodes ClassicACE GameEventTreasureMap (0x400) payload: int32 hasMap, 4x uint32 tiles, int32 tilesX/Y, int32 markX/Y, null-terminated UTF-16 name.
        /// </summary>
        public static TreasureMapState ParseGameEventPayload(ReadOnlySpan<byte> payload)
        {
            if (payload.Length < 4)
                return Empty;

            var hasMap = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(0, 4)) != 0;
            if (!hasMap || payload.Length < 36)
                return Empty;

            var tiles = new uint[4];
            for (var i = 0; i < 4; i++)
                tiles[i] = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(4 + i * 4, 4));

            var tilesX = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(20, 4));
            var tilesY = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(24, 4));
            var markX = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(28, 4));
            var markY = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(32, 4));

            var name = string.Empty;
            if (payload.Length > 36)
            {
                var nameSpan = payload.Slice(36);
                var charBytes = nameSpan.Length & ~1;
                name = Encoding.Unicode.GetString(nameSpan.Slice(0, charBytes));
                var nul = name.IndexOf('\0');
                if (nul >= 0)
                    name = name.Substring(0, nul);
            }

            return new TreasureMapState
            {
                HasMap = true,
                TileTextureIds = tiles,
                TilesX = tilesX,
                TilesY = tilesY,
                MarkX = markX,
                MarkY = markY,
                Name = name
            };
        }
    }

    /// <summary>
    /// Equipment-slot validation helpers enforcing retail blocks vs CustomDM interface flags.
    /// </summary>
    public static class PaperdollRules
    {
        public static bool CanEquipShield(bool wieldingTwoHandedOrMissile, ClientFeatureFlags flags = null)
        {
            flags ??= ClientFeatureFlags.CreateRetail();
            return !wieldingTwoHandedOrMissile || flags.AllowShieldWithAnyWeapon;
        }

        public static bool CanAutoWieldTrinket(bool trinketAlreadyEquipped, ClientFeatureFlags flags = null)
        {
            flags ??= ClientFeatureFlags.CreateRetail();
            return !trinketAlreadyEquipped || flags.AllowTrinketSwitching;
        }

        public static List<uint> ResolveSpellComponents(uint spellId, string accountName, ClientFeatureFlags flags = null)
        {
            flags ??= ClientFeatureFlags.CreateRetail();
            if (DatManager.PortalDat?.SpellTable == null)
                return new List<uint>();

            return SpellFormulaResolver.Resolve(DatManager.PortalDat.SpellTable, spellId, accountName, flags.EnableSpellFormulaV4);
        }
    }
}
