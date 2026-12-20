using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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

    public sealed class BookPageEntry
    {
        public uint AuthorId { get; init; }
        public string AuthorName { get; init; } = string.Empty;
        public bool IgnoreAuthor { get; init; }
        public string Text { get; set; }
        public bool Loaded { get; set; }
    }

    public sealed class BookState
    {
        public uint BookId { get; set; }
        public string Title { get; set; } = string.Empty;
        public int MaxPages { get; set; }
        public int MaxCharactersPerPage { get; set; } = 1000;
        public int CurrentPageIndex { get; set; }
        public List<BookPageEntry> Pages { get; } = new List<BookPageEntry>();
        public string EditText { get; set; } = string.Empty;
        public bool Dirty { get; set; }
        public uint PlayerId { get; set; }
        public bool IsOpen => BookId != 0;

        public BookPageEntry CurrentPage => CurrentPageIndex >= 0 && CurrentPageIndex < Pages.Count ? Pages[CurrentPageIndex] : null;

        public bool CanEditCurrentPage
        {
            get
            {
                var page = CurrentPage;
                return page != null && (page.IgnoreAuthor || (PlayerId != 0 && page.AuthorId == PlayerId));
            }
        }

        public bool CanAddPage => MaxPages > 0 && Pages.Count < MaxPages && (Pages.Count == 0 || (CanEditCurrentPage && !string.IsNullOrWhiteSpace(EditText)));

        public void Clear()
        {
            BookId = 0;
            Title = string.Empty;
            MaxPages = 0;
            CurrentPageIndex = 0;
            Pages.Clear();
            EditText = string.Empty;
            Dirty = false;
        }
    }

    public sealed class VendorStockItem
    {
        public uint ObjectId { get; init; }
        public string Name { get; init; } = string.Empty;
        public ItemIconSpec Icon { get; init; }
        public int UnitValue { get; init; }
        public int StockAmount { get; init; } = -1;
        public int StackSize { get; init; } = 1;
        public int MaxStackSize { get; init; } = 1;
        public ItemType ItemType { get; init; }
        public uint WeenieClassId { get; init; }
        public bool IsTradeNote => (ItemType & ItemType.PromissoryNote) != 0;
    }

    public sealed class VendorBasketEntry
    {
        public uint ObjectId { get; init; }
        public string Name { get; init; } = string.Empty;
        public ItemIconSpec Icon { get; init; }
        public int UnitValue { get; init; }
        public int Count { get; set; } = 1;
        public int MaxCount { get; init; } = 1;
        public bool IsTradeNote { get; init; }
    }

    public sealed class VendorState
    {
        public uint VendorId { get; set; }
        public string VendorName { get; set; } = string.Empty;
        public bool IsOpen => VendorId != 0;
        public ItemType Categories { get; set; }
        public int MinValue { get; set; } = -1;
        public int MaxValue { get; set; } = -1;
        public bool DealsMagic { get; set; }
        public float BuyRate { get; set; } = 0.8f;
        public float SellRate { get; set; } = 1.25f;
        public uint CurrencyClassId { get; set; }
        public uint CurrencyAmount { get; set; }
        public string CurrencyName { get; set; } = string.Empty;
        public int PlayerPyreals { get; set; }
        public int ActiveTab { get; set; }
        public List<VendorStockItem> StockItems { get; } = new List<VendorStockItem>();
        public List<VendorBasketEntry> BuyBasket { get; } = new List<VendorBasketEntry>();
        public List<VendorBasketEntry> SellBasket { get; } = new List<VendorBasketEntry>();
        public int SelectedStockIndex { get; set; } = -1;
        public List<HudItemEntry> BuyItems { get; } = new List<HudItemEntry>();
        public List<HudItemEntry> SellItems { get; } = new List<HudItemEntry>();
        public int SelectedBuyIndex { get; set; } = -1;
        public int SelectedSellIndex { get; set; } = -1;
        public uint ActiveCategoryMask { get; set; }
        public string ActiveCategoryName { get; set; } = "All Items";

        // Retail VendorItemsUI::OpenVendor category filter masks & labels.
        private static readonly (string Name, uint Mask)[] RetailCategoryFilters =
        {
            ("Alchemical Items", 0x04800000u),
            ("Armor", 0x00000002u),
            ("Books, Paper", 0x00002000u),
            ("Clothing", 0x00000004u),
            ("Containers", 0x00000200u),
            ("Cooking Items", 0x00400000u),
            ("Fletching Items", 0x09000000u),
            ("Food", 0x00000020u),
            ("Gems", 0x00000800u),
            ("Jewelry", 0x00000008u),
            ("Keys, Tools", 0x20004000u),
            ("Magic Items", 0x00008000u),
            ("Mana Stones", 0x00080000u),
            ("Miscellaneous", 0x00000490u),
            ("Services", 0x00100000u),
            ("Spell Components", 0x00001000u),
            ("Trade Notes", 0x00040000u),
            ("Weapons", 0x00000101u)
        };

        public List<(string Name, uint Mask)> GetAvailableCategoryFilters()
        {
            var result = new List<(string Name, uint Mask)> { ("All Items", 0u) };
            uint presentMask = 0;
            foreach (var item in StockItems)
                presentMask |= (uint)item.ItemType;
            foreach (var entry in RetailCategoryFilters)
                if ((presentMask & entry.Mask) != 0)
                    result.Add(entry);
            return result;
        }

        public List<(VendorStockItem Item, int StockIndex)> GetFilteredStockItems()
        {
            var result = new List<(VendorStockItem, int)>(StockItems.Count);
            for (var i = 0; i < StockItems.Count; i++)
            {
                var item = StockItems[i];
                if (ActiveCategoryMask == 0 || (((uint)item.ItemType) & ActiveCategoryMask) != 0)
                    result.Add((item, i));
            }
            return result;
        }

        public void SetCategoryFilter(uint mask, string name)
        {
            ActiveCategoryMask = mask;
            ActiveCategoryName = string.IsNullOrEmpty(name) ? "All Items" : name;
        }

        public bool UsesAlternateCurrency => CurrencyClassId != 0;

        /// <summary>
        /// Retail vendor sell price (what the player pays): ceil(rate * unit * count - 0.1), with trade notes fixed at 1.15.
        /// </summary>
        public static int ComputeVendorSellPrice(float sellRate, int unitValue, int count, bool isTradeNote)
        {
            if (unitValue <= 0 || count <= 0)
                return 0;
            var rate = isTradeNote ? 1.15 : (double)sellRate;
            var raw = Math.Ceiling(rate * unitValue * count - 0.1);
            if (raw < 1.0)
                return raw == 0.0 ? 1 : -1;
            return (int)Math.Min(raw, int.MaxValue);
        }

        /// <summary>
        /// Retail vendor buy price (what the vendor pays the player): floor(rate * unit * count + 0.1), with trade notes fixed at 1.0.
        /// </summary>
        public static int ComputeVendorBuyPrice(float buyRate, int unitValue, int count, bool isTradeNote)
        {
            if (unitValue <= 0 || count <= 0)
                return 0;
            var rate = isTradeNote ? 1.0 : (double)buyRate;
            var raw = Math.Floor(rate * unitValue * count + 0.1);
            if (raw < 0.0)
                return -1;
            return raw == 0.0 ? 1 : (int)Math.Min(raw, int.MaxValue);
        }

        public int GetStockUnitPrice(VendorStockItem item)
        {
            if (item == null)
                return 0;
            return ComputeVendorSellPrice(SellRate, item.UnitValue, 1, item.IsTradeNote);
        }

        public int GetBuyBasketTotal()
        {
            long total = 0;
            foreach (var entry in BuyBasket)
                total += Math.Max(0, ComputeVendorSellPrice(SellRate, entry.UnitValue, entry.Count, entry.IsTradeNote));
            return (int)Math.Min(total, int.MaxValue);
        }

        public int GetSellBasketTotal()
        {
            long total = 0;
            foreach (var entry in SellBasket)
                total += Math.Max(0, ComputeVendorBuyPrice(BuyRate, entry.UnitValue, entry.Count, entry.IsTradeNote));
            return (int)Math.Min(total, int.MaxValue);
        }

        public bool AcceptsItemForSale(ItemType itemType, int unitValue, bool hasMagic)
        {
            if (unitValue <= 0)
                return false;
            if ((Categories & itemType) == 0)
                return false;
            if ((MinValue >= 0 && unitValue < MinValue) || (MaxValue >= 0 && unitValue > MaxValue))
                return false;
            if (hasMagic && !DealsMagic)
                return false;
            return true;
        }

        public void Close()
        {
            VendorId = 0;
            VendorName = string.Empty;
            ActiveTab = 0;
            StockItems.Clear();
            BuyBasket.Clear();
            SellBasket.Clear();
            BuyItems.Clear();
            SellItems.Clear();
            SelectedStockIndex = -1;
            SelectedBuyIndex = -1;
            SelectedSellIndex = -1;
            ActiveCategoryMask = 0;
            ActiveCategoryName = "All Items";
        }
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

    public enum HudStatTone
    {
        Base = 0,
        Buffed = 1,
        Debuffed = 2,
        Vitae = 3
    }

    public readonly record struct HudAttributeEntry(
        uint Id,
        bool IsVital,
        string Name,
        uint IconId,
        int BaseValue,
        int EffectiveValue,
        int CurrentValue,
        int Ranks,
        uint XpSpent,
        uint CostPlus1,
        uint CostPlus10,
        int MaxRanks,
        HudStatTone Tone,
        string Description);

    public readonly record struct HudSkillEntry(
        uint SkillId,
        string Name,
        uint IconId,
        SkillAdvancementClass Advancement,
        int BaseValue,
        int EffectiveValue,
        int Ranks,
        uint XpSpent,
        uint CostPlus1,
        uint CostPlus10,
        int MaxRanks,
        int TrainCreditCost,
        float NextRankProgress,
        HudStatTone Tone,
        string FormulaText,
        string Description);

    public readonly record struct HudTitleEntry(uint TitleId, string Name);

    /// <summary>
    /// Snapshot of the player's Character panel (0x1000018E: Attributes, Skills, Titles) and Character Information page (0x10000183).
    /// </summary>
    public sealed class HudCharacterSheetState
    {
        public const uint AttributeIconDidMapperId = 0x25000006u;
        public const uint VitalIconDidMapperId = 0x25000007u;
        public const uint TitleEnumMapperId = 0x22000041u;
        public const uint TitleStringTableId = 0x2300000Eu;

        private static Dictionary<uint, uint> cachedAttrIcons;
        private static Dictionary<uint, uint> cachedVitalIcons;
        private static Dictionary<uint, string> cachedTitleEnumNames;

        public string Name { get; set; } = string.Empty;
        public string HeritageGenderText { get; set; } = string.Empty;
        public string DisplayTitleName { get; set; } = string.Empty;
        public uint DisplayTitleId { get; set; }
        public string PkStatusText { get; set; } = string.Empty;
        public int Level { get; set; } = 1;
        public ulong TotalExperience { get; set; }
        public ulong UnassignedExperience { get; set; }
        public int AvailableSkillCredits { get; set; }
        public ulong XpToNextLevel { get; set; }
        public bool IsMaxLevel { get; set; }
        public float LevelProgressFraction { get; set; }
        public long Luminance { get; set; }
        public long MaxLuminance { get; set; }
        public string InfoSummaryText { get; set; } = string.Empty;

        public List<HudAttributeEntry> Attributes { get; } = new List<HudAttributeEntry>();
        public List<HudSkillEntry> Skills { get; } = new List<HudSkillEntry>();
        public List<HudTitleEntry> Titles { get; } = new List<HudTitleEntry>();

        public int SelectedAttributeIndex { get; set; } = -1;
        public uint SelectedSkillId { get; set; }
        public uint SelectedTitleId { get; set; }

        public void Clear()
        {
            Name = string.Empty;
            HeritageGenderText = string.Empty;
            DisplayTitleName = string.Empty;
            DisplayTitleId = 0;
            PkStatusText = string.Empty;
            Level = 1;
            TotalExperience = 0;
            UnassignedExperience = 0;
            AvailableSkillCredits = 0;
            XpToNextLevel = 0;
            IsMaxLevel = false;
            LevelProgressFraction = 0f;
            Luminance = 0;
            MaxLuminance = 0;
            InfoSummaryText = string.Empty;
            Attributes.Clear();
            Skills.Clear();
            Titles.Clear();
            SelectedAttributeIndex = -1;
            SelectedSkillId = 0;
            SelectedTitleId = 0;
        }

        /// <summary>
        /// Retail gmStatManagementUI XP cost for raising a stat by <paramref name="delta"/> points (clamped to table max).
        /// </summary>
        public static uint ComputeXpCost(IReadOnlyList<uint> xpTable, int currentRanks, uint xpSpent, int delta, out int actualDelta)
        {
            actualDelta = 0;
            if (xpTable == null || xpTable.Count == 0 || delta <= 0)
                return 0;

            var maxRanks = xpTable.Count - 1;
            if (currentRanks < 0 || currentRanks >= maxRanks)
                return 0;

            var targetRank = Math.Min(maxRanks, currentRanks + delta);
            actualDelta = targetRank - currentRanks;
            if (actualDelta <= 0)
                return 0;

            var targetTotal = xpTable[targetRank];
            return targetTotal > xpSpent ? targetTotal - xpSpent : 0u;
        }

        /// <summary>
        /// Resolves a character title ID through retail EnumMapper 0x22000041 -> AC string hash -> StringTable 0x2300000E.
        /// </summary>
        public static string ResolveTitleName(uint titleId)
        {
            if (titleId == 0)
                return string.Empty;

            if (cachedTitleEnumNames == null && DatManager.PortalDat != null && DatManager.PortalDat.AllFiles.ContainsKey(TitleEnumMapperId))
                cachedTitleEnumNames = DatManager.PortalDat.ReadFromDat<ACE.DatLoader.FileTypes.EnumMapper>(TitleEnumMapperId)?.IdToStringMap;

            if (cachedTitleEnumNames != null && cachedTitleEnumNames.TryGetValue(titleId, out var token) && !string.IsNullOrEmpty(token))
            {
                var hash = ACE.DatLoader.FileTypes.SpellTable.ComputeHash(token);
                var resolved = UiElement.ResolveStringTableText(TitleStringTableId, hash, null);
                if (!string.IsNullOrWhiteSpace(resolved))
                    return resolved.Trim();
            }

            if (Enum.IsDefined(typeof(CharacterTitle), titleId))
                return ((CharacterTitle)titleId).ToString();

            return $"Title #{titleId}";
        }

        public static uint ResolveStatIcon(bool isVital, uint id)
        {
            var portal = DatManager.PortalDat;
            if (portal == null)
                return 0;

            if (isVital)
            {
                if (cachedVitalIcons == null && portal.AllFiles.ContainsKey(VitalIconDidMapperId))
                    cachedVitalIcons = portal.ReadFromDat<ACE.DatLoader.FileTypes.DidMapper>(VitalIconDidMapperId)?.ClientEnumToID;
                return cachedVitalIcons != null && cachedVitalIcons.TryGetValue(id, out var vIcon) ? vIcon : 0u;
            }

            if (cachedAttrIcons == null && portal.AllFiles.ContainsKey(AttributeIconDidMapperId))
                cachedAttrIcons = portal.ReadFromDat<ACE.DatLoader.FileTypes.DidMapper>(AttributeIconDidMapperId)?.ClientEnumToID;
            return cachedAttrIcons != null && cachedAttrIcons.TryGetValue(id, out var aIcon) ? aIcon : 0u;
        }
    }

    public readonly record struct HudFellowEntry(
        uint CharacterId,
        string Name,
        uint Level,
        int XpPercent,
        uint Health,
        uint MaxHealth,
        uint Stamina,
        uint MaxStamina,
        uint Mana,
        uint MaxMana);

    public readonly record struct HudAllegianceMember(
        uint CharacterId,
        string Name,
        string RankTitle,
        ushort Rank,
        uint CpTithed,
        bool IsOnline);

    public readonly record struct HudFriendEntry(uint CharacterId, string Name, bool IsOnline);

    public readonly record struct HudSquelchEntry(uint CharacterId, string Name, bool IsAccount);

    public sealed class HudSocialState
    {
        public const int MaxFriends = 50;
        public const int MaxSquelches = 50;
        public const int MaxFellows = 9;

        private static readonly int[] EvenSplitXpTable = { 100, 100, 75, 60, 55, 50, 45, 40, 35, 31, 28 };

        private static readonly string[] AluvianMaleTitles = { "Yeoman", "Baronet", "Baron", "Reeve", "Thane", "Ealdor", "Duke", "Aetheling", "King", "High King" };
        private static readonly string[] AluvianFemaleTitles = { "Yeoman", "Baronet", "Baroness", "Reeve", "Thane", "Ealdor", "Duchess", "Aetheling", "Queen", "High Queen" };
        private static readonly string[] GharundimMaleTitles = { "Sayyid", "Shayk", "Maulan", "Mu'allim", "Naquib", "Qadi", "Mushir", "Amir", "Malik", "Sultan" };
        private static readonly string[] GharundimFemaleTitles = { "Sayyida", "Shayka", "Maulana", "Mu'allima", "Naquiba", "Qadiya", "Mushira", "Amira", "Malika", "Sultana" };
        private static readonly string[] ShoMaleTitles = { "Jinin", "Jo-chueh", "Nan-chueh", "Shi-chueh", "Ta-chueh", "Kun-chueh", "Kou", "Taikou", "Ou", "Koutei" };
        private static readonly string[] ShoFemaleTitles = { "Jinin", "Jo-chueh", "Nan-chueh", "Shi-chueh", "Ta-chueh", "Kun-chueh", "Kou", "Taikou", "Jo-ou", "Koutei" };
        private static readonly string[] ViamontianMaleTitles = { "Squire", "Banner", "Baron", "Viscount", "Count", "Marquis", "Duke", "Grand Duke", "King", "High King" };
        private static readonly string[] ViamontianFemaleTitles = { "Dame", "Banner", "Baroness", "Viscountess", "Countess", "Marquise", "Duchess", "Grand Duchess", "Queen", "High Queen" };
        private static readonly string[] ShadowboundMaleTitles = { "Tenebrous", "Shade", "Squire", "Knight", "Void Knight", "Void Lord", "Duke", "Archduke", "Highborn", "King" };
        private static readonly string[] ShadowboundFemaleTitles = { "Tenebrous", "Shade", "Squire", "Knight", "Void Knight", "Void Lady", "Duchess", "Archduchess", "Highborn", "Queen" };
        private static readonly string[] GearKnightTitles = { "Tribunus", "Praefectus", "Optio", "Centurion", "Principes", "Legatus", "Consul", "Dux", "Secondus", "Primus" };
        private static readonly string[] TumerokTitles = { "Xutua", "Tuona", "Ona", "Nuona", "Turea", "Rea", "Nurea", "Kauh", "Sutah", "Tah" };
        private static readonly string[] LugianTitles = { "Laigus", "Raigus", "Amploth", "Arintoth", "Obeloth", "Lithos", "Kantos", "Gigas", "Extas", "Tiatus" };
        private static readonly string[] EmpyreanMaleTitles = { "Ensign", "Corporal", "Lieutenant", "Commander", "Captain", "Commodore", "Admiral", "Warlord", "Ipharsin", "Aulin" };
        private static readonly string[] EmpyreanFemaleTitles = { "Ensign", "Corporal", "Lieutenant", "Commander", "Captain", "Commodore", "Admiral", "Warlord", "Ipharsia", "Aulia" };
        private static readonly string[] UndeadMaleTitles = { "Neophyte", "Acolyte", "Adept", "Esquire", "Squire", "Knight", "Count", "Viscount", "Highness", "Annointed" };
        private static readonly string[] UndeadFemaleTitles = { "Neophyte", "Acolyte", "Adept", "Esquire", "Squire", "Knight", "Countess", "Viscountess", "Highness", "Annointed" };

        public uint SelfId { get; set; }
        public uint WorldTargetId { get; set; }
        public string WorldTargetName { get; set; } = string.Empty;
        public bool IsWorldTargetPlayer { get; set; }

        public bool InFellowship { get; set; }
        public string FellowshipName { get; set; } = string.Empty;
        public uint FellowshipLeaderId { get; set; }
        public bool FellowshipShareXp { get; set; }
        public bool FellowshipEvenShare { get; set; }
        public bool FellowshipIsOpen { get; set; }
        public bool FellowshipIsLocked { get; set; }
        public List<HudFellowEntry> Fellows { get; } = new List<HudFellowEntry>();
        public uint SelectedFellowId { get; set; }
        public string FellowshipNameInput { get; set; } = string.Empty;
        public bool IgnoreFellowshipRequests { get; set; }
        public bool AutoAcceptFellowship { get; set; }
        public bool ShareFellowshipXpOption { get; set; } = true;
        public bool ShareFellowshipLootOption { get; set; }

        public bool HasAllegiance { get; set; }
        public string AllegianceName { get; set; } = string.Empty;
        public uint TotalMembers { get; set; }
        public uint TotalVassals { get; set; }
        public ushort PlayerRank { get; set; }
        public ushort PlayerBuffedRank { get; set; }
        public string PlayerRankTitle { get; set; } = string.Empty;
        public uint PlayerCpTithed { get; set; }
        public HudAllegianceMember? Monarch { get; set; }
        public HudAllegianceMember? Patron { get; set; }
        public List<HudAllegianceMember> Vassals { get; } = new List<HudAllegianceMember>();
        public uint SelectedVassalId { get; set; }
        public bool IgnoreAllegianceRequests { get; set; }
        public bool WorldTargetInAllegiance { get; set; }

        public List<HudFriendEntry> Friends { get; } = new List<HudFriendEntry>();
        public uint SelectedFriendId { get; set; }
        public string FriendNameInput { get; set; } = string.Empty;
        public bool AppearOffline { get; set; }

        public List<HudSquelchEntry> Squelches { get; } = new List<HudSquelchEntry>();
        public int SelectedSquelchIndex { get; set; } = -1;
        public string SquelchNameInput { get; set; } = string.Empty;

        public static int ComputeEvenSplitXpPercent(int fellowCount)
        {
            if (fellowCount <= 0)
                return 0;
            return fellowCount < EvenSplitXpTable.Length ? EvenSplitXpTable[fellowCount] : EvenSplitXpTable[^1];
        }

        public static string ResolveAllegianceRankTitle(HeritageGroup heritage, Gender gender, ushort rank)
        {
            if (rank < 1 || rank > 10)
                return string.Empty;

            var female = gender == Gender.Female;
            var table = heritage switch
            {
                HeritageGroup.Aluvian => female ? AluvianFemaleTitles : AluvianMaleTitles,
                HeritageGroup.Gharundim => female ? GharundimFemaleTitles : GharundimMaleTitles,
                HeritageGroup.Sho => female ? ShoFemaleTitles : ShoMaleTitles,
                HeritageGroup.Viamontian => female ? ViamontianFemaleTitles : ViamontianMaleTitles,
                HeritageGroup.Shadowbound or HeritageGroup.Penumbraen => female ? ShadowboundFemaleTitles : ShadowboundMaleTitles,
                HeritageGroup.Gearknight => GearKnightTitles,
                HeritageGroup.Tumerok => TumerokTitles,
                HeritageGroup.Lugian => LugianTitles,
                HeritageGroup.Empyrean => female ? EmpyreanFemaleTitles : EmpyreanMaleTitles,
                HeritageGroup.Undead => female ? UndeadFemaleTitles : UndeadMaleTitles,
                _ => null
            };
            return table != null ? table[rank - 1] : string.Empty;
        }
    }

    public readonly record struct HudMapLocation(int X, int Y, int Width, int Height, string Name);

    public sealed class HudMapState
    {
        public const int MapBoxX0 = 6;
        public const int MapBoxX1 = 247;
        public const int MapBoxY0 = 8;
        public const int MapBoxY1 = 258;

        public static readonly HudMapLocation[] Locations =
        {
            new(178, 20, 11, 12, "Aerlinthe Island"),
            new(18, 74, 5, 5, "Ahurenga"),
            new(141, 166, 7, 6, "Al-Arqas"),
            new(129, 121, 7, 6, "Al-Jalima"),
            new(190, 88, 9, 8, "Arwic"),
            new(19, 201, 7, 6, "Ayan Baqur"),
            new(200, 190, 7, 6, "Baishi"),
            new(184, 53, 5, 5, "Bandit Castle"),
            new(34, 84, 5, 5, "Bluespire"),
            new(44, 235, 5, 5, "Candeth Keep"),
            new(180, 97, 9, 8, "Cragstone"),
            new(91, 102, 5, 5, "Danby's Outpost"),
            new(211, 138, 9, 8, "Dryreach"),
            new(199, 106, 9, 8, "Eastham"),
            new(56, 13, 5, 5, "Fiun Outpost"),
            new(37, 127, 9, 8, "Fort Tethana"),
            new(156, 94, 9, 8, "Glenden Wood"),
            new(43, 79, 5, 5, "Greenspire"),
            new(224, 177, 7, 6, "Hebian-to"),
            new(164, 77, 9, 8, "Holtburg"),
            new(182, 230, 7, 6, "Kara"),
            new(155, 185, 7, 6, "Khayyaban"),
            new(224, 218, 7, 6, "Kryst"),
            new(212, 195, 7, 6, "Lin"),
            new(159, 224, 5, 5, "Linvak Tukal"),
            new(185, 126, 9, 8, "Lytelthorpe"),
            new(235, 220, 7, 6, "MacNiall's Freehold"),
            new(223, 203, 7, 6, "Mayoi"),
            new(141, 53, 5, 5, "Mt Esper-Crater Village"),
            new(224, 191, 7, 6, "Nanto"),
            new(142, 46, 5, 5, "Neydisa"),
            new(240, 128, 5, 5, "Oolutanga's Refuge"),
            new(74, 79, 5, 5, "Plateau Village"),
            new(148, 218, 7, 6, "Qalaba'r"),
            new(26, 83, 5, 5, "Redspire"),
            new(193, 114, 9, 8, "Rithwic"),
            new(146, 133, 7, 6, "Samsur"),
            new(50, 42, 5, 5, "Sanamar"),
            new(195, 163, 7, 6, "Sawato"),
            new(213, 171, 7, 6, "Shoushi"),
            new(41, 25, 5, 5, "Silyun"),
            new(6, 239, 15, 16, "Singularity Caul Island"),
            new(100, 48, 5, 5, "Stonehold"),
            new(32, 76, 5, 5, "Timaru"),
            new(239, 163, 7, 6, "Tou-Tou"),
            new(131, 148, 7, 6, "Tufa"),
            new(112, 244, 5, 5, "Ulgrim's Island"),
            new(159, 160, 7, 6, "Uziz"),
            new(63, 203, 7, 6, "Wai Jhou"),
            new(144, 181, 7, 6, "Xarabydun"),
            new(175, 145, 7, 6, "Yanshi"),
            new(121, 156, 7, 6, "Yaraq"),
            new(123, 112, 7, 6, "Zaikhal")
        };

        public string DateTimeText { get; set; } = string.Empty;
        public bool IsIndoors { get; set; }
        public bool HasPlayerPosition { get; set; }
        public double PlayerCoordX { get; set; }
        public double PlayerCoordY { get; set; }
        public bool HasHousePosition { get; set; }
        public double HouseCoordX { get; set; }
        public double HouseCoordY { get; set; }

        public static bool TryCellIdToCoords(uint cellId, out double coordX, out double coordY)
        {
            var localCell = cellId & 0xFFFFu;
            if (localCell < 1u || localCell > 64u)
            {
                coordX = 0.0;
                coordY = 0.0;
                return false;
            }

            var lx = ((cellId >> 24) & 0xFFu) * 8u + ((localCell - 1u) >> 3);
            var ly = ((cellId >> 16) & 0xFFu) * 8u + ((localCell - 1u) & 7u);
            coordX = ((int)lx - 1024) * 0.1 + 0.5;
            coordY = ((int)ly - 1024) * 0.1 + 0.5;
            return true;
        }

        public static string FormatCoordinates(double coordX, double coordY, bool spaceAfterComma = true)
        {
            var ns = coordY > 0.05 ? "N" : coordY < -0.05 ? "S" : string.Empty;
            var ew = coordX > 0.05 ? "E" : coordX < -0.05 ? "W" : string.Empty;
            var sep = spaceAfterComma ? ", " : ",";
            return string.Create(CultureInfo.InvariantCulture, $"{Math.Abs(coordY):0.0}{ns}{sep}{Math.Abs(coordX):0.0}{ew}");
        }

        public static (int X, int Y) ComputeMarkerPixel(double coordX, double coordY, int markerW, int markerH)
        {
            var px = MapBoxX0 - (markerW / 2) + (int)((MapBoxX1 - MapBoxX0 + 1) * (coordX * 10.0 + 1024.0) / 2048.0);
            var py = MapBoxY0 - (markerH / 2) + (int)((MapBoxY1 - MapBoxY0 + 1) * (2047.0 - (coordY * 10.0 + 1024.0)) / 2048.0);
            return (px, py);
        }

        public static string FindTownAt(int mapLocalX, int mapLocalY)
        {
            for (var i = 0; i < Locations.Length; i++)
            {
                var loc = Locations[i];
                if (mapLocalX >= loc.X && mapLocalX < loc.X + loc.Width && mapLocalY >= loc.Y && mapLocalY < loc.Y + loc.Height)
                    return loc.Name;
            }
            return null;
        }
    }

    public readonly record struct HudContractEntry(
        uint ContractId,
        string Name,
        uint Stage,
        double TimeWhenDone,
        double TimeWhenRepeats,
        double ReceivedAtSeconds,
        string Description,
        string DescriptionProgress,
        string ContactName,
        string ContactLocationText,
        string AreaLocationText,
        bool HasTimerFlag,
        bool HasRepeatFlag);

    public sealed class HudContractsState
    {
        public List<HudContractEntry> Contracts { get; } = new List<HudContractEntry>();
        public uint SelectedContractId { get; set; }
        public int SortMode { get; set; }
        public bool SortDescending { get; set; }
        public double CurrentClockSeconds { get; set; }

        public static string FormatDeltaTime(double totalSeconds)
        {
            var secs = (long)Math.Max(0.0, Math.Floor(totalSeconds));
            var months = secs / 2592000L;
            secs %= 2592000L;
            var days = secs / 86400L;
            secs %= 86400L;
            var hours = secs / 3600L;
            secs %= 3600L;
            var minutes = secs / 60L;
            secs %= 60L;

            var parts = new List<string>(5);
            if (months > 0)
                parts.Add($"{months}mo");
            if (days > 0)
                parts.Add($"{days}d");
            if (hours > 0)
                parts.Add($"{hours}h");
            if (minutes > 0)
                parts.Add($"{minutes}m");
            if (secs > 0 || parts.Count == 0)
                parts.Add($"{secs}s");
            return string.Join(' ', parts);
        }

        public string FormatStatus(HudContractEntry entry)
        {
            if (entry.Stage == 1u)
                return "Available";
            if (entry.Stage == 2u)
                return "In Progress";
            if (entry.Stage == 3u)
            {
                if (entry.TimeWhenRepeats <= 0.0)
                    return entry.HasRepeatFlag ? "Available" : "Done";

                var elapsed = Math.Max(0.0, CurrentClockSeconds - entry.ReceivedAtSeconds);
                var remaining = entry.TimeWhenRepeats - elapsed;
                return remaining <= 0.0 ? "Available" : $"Done ({FormatDeltaTime(remaining)} to Repeat)";
            }
            if (entry.Stage >= 4u)
            {
                if (string.IsNullOrEmpty(entry.DescriptionProgress))
                    return "In Progress";
                var count = (int)(entry.Stage - 4u);
                return entry.DescriptionProgress.Replace("%d", count.ToString(CultureInfo.InvariantCulture));
            }
            return "Unknown";
        }

        public string FormatTimer(HudContractEntry entry)
        {
            if (!entry.HasTimerFlag)
                return "None";
            if (entry.TimeWhenDone <= 0.0)
                return "Finished";

            var elapsed = Math.Max(0.0, CurrentClockSeconds - entry.ReceivedAtSeconds);
            var remaining = entry.TimeWhenDone - elapsed;
            return remaining <= 0.0 ? "Finished" : FormatDeltaTime(remaining);
        }

        public List<HudContractEntry> GetSortedContracts()
        {
            var sorted = new List<HudContractEntry>(Contracts);
            sorted.Sort((a, b) =>
            {
                var cmp = SortMode == 1
                    ? string.Compare(FormatStatus(a), FormatStatus(b), StringComparison.OrdinalIgnoreCase)
                    : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                if (cmp == 0)
                    cmp = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                return SortDescending ? -cmp : cmp;
            });
            return sorted;
        }
    }

    public sealed class HudJournalPage
    {
        public int PageNumber { get; set; }
        public string Label { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Notes { get; set; } = string.Empty;
        public int Days { get; set; }
        public int Hours { get; set; }
        public int Minutes { get; set; }
        public bool HasLocation { get; set; }
        public double LocX { get; set; }
        public double LocY { get; set; }
        public bool TimerRunning { get; set; }
        public double TimerEndUnixSeconds { get; set; }

        public string FormatTimerStatus(double nowUnixSeconds)
        {
            if (!TimerRunning)
                return "None";
            var remaining = TimerEndUnixSeconds - nowUnixSeconds;
            return remaining <= 0.0 ? "Ready" : HudContractsState.FormatDeltaTime(remaining);
        }
    }

    public sealed class HudJournalState
    {
        public List<HudJournalPage> Pages { get; } = new List<HudJournalPage> { new HudJournalPage { PageNumber = 1 } };
        public int CurrentPageIndex { get; set; }
        public int SelectedListPageNumber { get; set; }
        public string SearchQuery { get; set; } = string.Empty;
        public string AppliedSearchFilter { get; set; } = string.Empty;
        public int SortColumn { get; set; }
        public bool SortDescending { get; set; }
        public string FilePath { get; set; }
        public bool Dirty { get; set; }

        public HudJournalPage CurrentPage
        {
            get
            {
                if (Pages.Count == 0)
                    Pages.Add(new HudJournalPage { PageNumber = 1 });
                CurrentPageIndex = Math.Clamp(CurrentPageIndex, 0, Pages.Count - 1);
                return Pages[CurrentPageIndex];
            }
        }

        public HudJournalPage AddNewPage()
        {
            var page = new HudJournalPage { PageNumber = Pages.Count + 1 };
            Pages.Add(page);
            CurrentPageIndex = Pages.Count - 1;
            Dirty = true;
            return page;
        }

        public bool DeletePageByNumber(int pageNumber)
        {
            var idx = Pages.FindIndex(p => p.PageNumber == pageNumber);
            if (idx < 0)
                return false;

            Pages.RemoveAt(idx);
            if (Pages.Count == 0)
                Pages.Add(new HudJournalPage { PageNumber = 1 });
            for (var i = 0; i < Pages.Count; i++)
                Pages[i].PageNumber = i + 1;
            CurrentPageIndex = Math.Clamp(CurrentPageIndex, 0, Pages.Count - 1);
            SelectedListPageNumber = 0;
            Dirty = true;
            return true;
        }

        public List<HudJournalPage> GetFilteredSortedPages(double nowUnixSeconds)
        {
            var result = new List<HudJournalPage>(Pages.Count);
            var q = AppliedSearchFilter;
            for (var i = 0; i < Pages.Count; i++)
            {
                var p = Pages[i];
                if (!string.IsNullOrEmpty(q)
                    && p.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                    && p.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                    && p.Notes.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                result.Add(p);
            }

            result.Sort((a, b) =>
            {
                int cmp;
                if (SortColumn == 2)
                {
                    if (a.TimerRunning != b.TimerRunning)
                        cmp = a.TimerRunning ? -1 : 1;
                    else if (a.TimerRunning)
                        cmp = a.TimerEndUnixSeconds.CompareTo(b.TimerEndUnixSeconds);
                    else
                        cmp = a.PageNumber.CompareTo(b.PageNumber);
                }
                else
                {
                    cmp = SortColumn switch
                    {
                        1 => string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase),
                        3 => string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase),
                        _ => a.PageNumber.CompareTo(b.PageNumber)
                    };
                }
                if (cmp == 0)
                    cmp = a.PageNumber.CompareTo(b.PageNumber);
                return SortDescending ? -cmp : cmp;
            });
            return result;
        }

        public void LoadFromFile(string path)
        {
            FilePath = path;
            Pages.Clear();
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                HudJournalPage cur = null;
                foreach (var rawLine in File.ReadAllLines(path))
                {
                    if (rawLine.StartsWith("<NEWP>", StringComparison.Ordinal))
                    {
                        cur = new HudJournalPage { PageNumber = Pages.Count + 1 };
                        Pages.Add(cur);
                        continue;
                    }
                    if (cur == null || rawLine.Length < 6)
                        continue;

                    var tag = rawLine.Substring(0, 6);
                    var val = rawLine.Substring(6);
                    if (val.Length > 0 && val[0] == ' ')
                        val = val.Substring(1);
                    switch (tag)
                    {
                        case "<LABE>": cur.Label = val; break;
                        case "<TITL>": cur.Title = val; break;
                        case "<NOTE>": cur.Notes = val.Replace('\t', '\n'); break;
                        case "<DAYS>": if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d)) cur.Days = Math.Clamp(d, 0, 99); break;
                        case "<HOUR>": if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var h)) cur.Hours = Math.Clamp(h, 0, 99); break;
                        case "<MINU>": if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var m)) cur.Minutes = Math.Clamp(m, 0, 99); break;
                        case "<LOC?>": cur.HasLocation = string.Equals(val.Trim(), "TRUE", StringComparison.OrdinalIgnoreCase); break;
                        case "<LOCX>": if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var lx)) cur.LocX = lx; break;
                        case "<LOCY>": if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var ly)) cur.LocY = ly; break;
                        case "<TIM?>": cur.TimerRunning = string.Equals(val.Trim(), "TRUE", StringComparison.OrdinalIgnoreCase); break;
                        case "<TIME>": if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var ts)) cur.TimerEndUnixSeconds = ts; break;
                    }
                }
            }

            if (Pages.Count == 0)
                Pages.Add(new HudJournalPage { PageNumber = 1 });
            CurrentPageIndex = 0;
            Dirty = false;
        }

        public void SaveToFile()
        {
            if (string.IsNullOrEmpty(FilePath))
                return;

            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var lines = new List<string>(Pages.Count * 13);
            for (var i = 0; i < Pages.Count; i++)
            {
                var p = Pages[i];
                if (i > 0)
                    lines.Add(string.Empty);
                lines.Add("<NEWP>");
                lines.Add($"<LABE> {p.Label}");
                lines.Add($"<TITL> {p.Title}");
                lines.Add($"<NOTE> {p.Notes.Replace("\r", string.Empty).Replace('\n', '\t')}");
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"<DAYS> {p.Days}"));
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"<HOUR> {p.Hours}"));
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"<MINU> {p.Minutes}"));
                lines.Add(p.HasLocation ? "<LOC?> TRUE" : "<LOC?> FALSE");
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"<LOCX> {p.LocX:F6}"));
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"<LOCY> {p.LocY:F6}"));
                lines.Add(p.TimerRunning ? "<TIM?> TRUE" : "<TIM?> FALSE");
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"<TIME> {p.TimerEndUnixSeconds:F6}"));
            }
            File.WriteAllLines(FilePath, lines);
            Dirty = false;
        }
    }

    public readonly record struct HudCharOptionRow(bool IsHeader, string Label, CharacterOption Option = default);

    public enum HudConfigOptionKind
    {
        Header = 0,
        Bool = 1,
        FloatSlider = 2,
        BoolSlider = 3,
        Choice = 4
    }

    public readonly record struct HudConfigOptionRow(
        HudConfigOptionKind Kind,
        string Key,
        string Label,
        float Min = 0f,
        float Max = 1f,
        string[] Choices = null);

    public readonly record struct HudChatOptionRow(bool IsHeader, bool IsSlider, int WindowIndex, int ChannelBit, string Label);

    public sealed class HudOptionsState
    {
        public static readonly CharacterOptions1 DefaultCharacterOptions1 = (CharacterOptions1)1355064650;
        public static readonly CharacterOptions2 DefaultCharacterOptions2 = (CharacterOptions2)9733888;

        // Retail gmCharacterSettingsUI::InitOptions — all 49 toggles grouped in their exact 6 sections.
        public static readonly HudCharOptionRow[] CharacterOptionRows =
        {
            new(true, "UI Behavior"),
            new(false, "Keep Combat Targets in View", CharacterOption.KeepCombatTargetsInView),
            new(false, "Salvage Multiple Materials at Once", CharacterOption.SalvageMultipleMaterialsAtOnce),
            new(false, "Use Main Pack as Default for Picking Up Items", CharacterOption.UseMainPackAsDefaultForPickingUpItems),

            new(true, "UI Display"),
            new(false, "Vivid Targeting Indicator", CharacterOption.VividTargetingIndicator),
            new(false, "Display 3D Tooltips", CharacterOption.Display3dTooltips),
            new(false, "Show Coordinates by the Radar", CharacterOption.ShowCoordinatesByTheRadar),
            new(false, "Side-by-Side Vitals", CharacterOption.SideBySideVitals),
            new(false, "Display Spell Durations", CharacterOption.DisplaySpellDurations),
            new(false, "Disable Most Weather Effects", CharacterOption.DisableMostWeatherEffects),
            new(false, "Disable Distance Fog", CharacterOption.DisableDistanceFog),
            new(false, "Always Daylight Outdoors", CharacterOption.AlwaysDaylightOutdoors),
            new(false, "Disable House Restriction Effects", CharacterOption.DisableHouseRestrictionEffects),
            new(false, "Use Crafting Chance of Success Dialog", CharacterOption.UseCraftingChanceOfSuccessDialog),
            new(false, "Confirm Use of Rare Gems", CharacterOption.ConfirmUseOfRareGems),
            new(false, "Display Timestamps", CharacterOption.DisplayTimestamps),
            new(false, "Filter Language", CharacterOption.FilterLanguage),
            new(false, "Show Your Helm or Head Gear", CharacterOption.ShowYourHelmOrHeadGear),
            new(false, "Show Your Cloak", CharacterOption.ShowYourCloak),

            new(true, "Grouping"),
            new(false, "Ignore Allegiance Requests", CharacterOption.IgnoreAllegianceRequests),
            new(false, "Ignore Fellowship Requests", CharacterOption.IgnoreFellowshipRequests),
            new(false, "Show Allegiance Logons", CharacterOption.ShowAllegianceLogons),
            new(false, "Share Fellowship Exp and Luminance", CharacterOption.ShareFellowshipExpAndLuminance),
            new(false, "Share Fellowship Loot", CharacterOption.ShareFellowshipLoot),
            new(false, "Automatically Accept Fellowship Requests", CharacterOption.AutomaticallyAcceptFellowshipRequests),

            new(true, "Other Players"),
            new(false, "Accept Corpse Looting Permissions", CharacterOption.AcceptCorpseLootingPermissions),
            new(false, "Attempt to Deceive Other Players", CharacterOption.AttemptToDeceiveOtherPlayers),
            new(false, "Let Other Players Give You Items", CharacterOption.LetOtherPlayersGiveYouItems),
            new(false, "Ignore All Trade Requests", CharacterOption.IgnoreAllTradeRequests),
            new(false, "Drag Item to Player Opens Trade", CharacterOption.DragItemToPlayerOpensTrade),
            new(false, "Allow Others to See Your Date of Birth", CharacterOption.AllowOthersToSeeYourDateOfBirth),
            new(false, "Allow Others to See Your Age", CharacterOption.AllowOthersToSeeYourAge),
            new(false, "Allow Others to See Your Chess Rank", CharacterOption.AllowOthersToSeeYourChessRank),
            new(false, "Allow Others to See Your Fishing Skill", CharacterOption.AllowOthersToSeeYourFishingSkill),
            new(false, "Allow Others to See Your Number of Deaths", CharacterOption.AllowOthersToSeeYourNumberOfDeaths),
            new(false, "Allow Others to See Your Number of Titles", CharacterOption.AllowOthersToSeeYourNumberOfTitles),

            new(true, "Character Behavior"),
            new(false, "Run as Default Movement", CharacterOption.RunAsDefaultMovement),
            new(false, "Advanced Combat Interface", CharacterOption.AdvancedCombatInterface),
            new(false, "Auto-Target", CharacterOption.AutoTarget),
            new(false, "Auto-Repeat Attacks", CharacterOption.AutoRepeatAttacks),
            new(false, "Use Charge Attack", CharacterOption.UseChargeAttack),
            new(false, "Lead Missile Targets", CharacterOption.LeadMissileTargets),
            new(false, "Use Fast Missiles", CharacterOption.UseFastMissiles),

            new(true, "Chat"),
            new(false, "Stay in Chat Mode After Sending Message", CharacterOption.StayInChatModeAfterSendingMessage),
            new(false, "Listen to Allegiance Chat", CharacterOption.ListenToAllegianceChat),
            new(false, "Listen to General Chat", CharacterOption.ListenToGeneralChat),
            new(false, "Listen to Trade Chat", CharacterOption.ListenToTradeChat),
            new(false, "Listen to LFG Chat", CharacterOption.ListenToLFGChat),
            new(false, "Listen to Roleplay Chat", CharacterOption.ListenToRoleplayChat),
            new(false, "Listen to Society Chat", CharacterOption.ListenToSocietyChat)
        };

        public static readonly string[] TextureFilterChoices = { "Bilinear", "Trilinear", "Sharp", "Anisotropic" };
        public static readonly string[] DrawDistanceChoices = { "2", "4", "6", "8", "10", "12" };

        public static readonly HudConfigOptionRow[] ConfigOptionRows =
        {
            new(HudConfigOptionKind.Header, "", "Sound"),
            new(HudConfigOptionKind.Bool, "StereoSound", "Stereo Sound"),
            new(HudConfigOptionKind.BoolSlider, "EffectSound", "Sound Effects", 0f, 1f),
            new(HudConfigOptionKind.BoolSlider, "AmbientSound", "Ambient Sounds", 0f, 1f),
            new(HudConfigOptionKind.BoolSlider, "InterfaceSound", "Interface Sounds", 0f, 1f),
            new(HudConfigOptionKind.Bool, "PlaySoundOnlyWhenActive", "Play Sound Only When Active"),

            new(HudConfigOptionKind.Header, "", "Camera"),
            new(HudConfigOptionKind.FloatSlider, "CameraStiffness", "Camera Stiffness", 0f, 1f),
            new(HudConfigOptionKind.FloatSlider, "CameraAdjustmentSpeed", "Camera Adjust Speed", 5f, 100f),
            new(HudConfigOptionKind.Bool, "AlignCameraToSlope", "Align Camera to Slope"),

            new(HudConfigOptionKind.Header, "", "Graphics"),
            new(HudConfigOptionKind.FloatSlider, "FieldOfView", "Field of View", 50f, 120f),
            new(HudConfigOptionKind.Choice, "LandscapeDrawDistance", "Landscape Draw Distance", Choices: DrawDistanceChoices),
            new(HudConfigOptionKind.Choice, "TextureFiltering", "Texture Filtering", Choices: TextureFilterChoices),
            new(HudConfigOptionKind.Bool, "LandscapeDetailTextures", "Landscape Detail Textures"),
            new(HudConfigOptionKind.Bool, "BuildingDetailTextures", "Building Detail Textures"),
            new(HudConfigOptionKind.Bool, "BorderlessWindow", "Borderless Window"),

            new(HudConfigOptionKind.Header, "", "Input & Interface"),
            new(HudConfigOptionKind.Bool, "TurnWithTheMouse", "Use Mouse Turning"),
            new(HudConfigOptionKind.Bool, "InvertMouseY", "Invert Mouse Look Y Axis"),
            new(HudConfigOptionKind.FloatSlider, "MouseLookSensitivity", "Mouse Look Sensitivity", 0.05f, 2f),
            new(HudConfigOptionKind.Bool, "ShowTooltips", "Show UI Tooltips"),
            new(HudConfigOptionKind.FloatSlider, "TooltipDelay", "Tooltip Delay", 0f, 3f)
        };

        public static readonly HudChatOptionRow[] ChatOptionRows = BuildChatOptionRows();

        private static HudChatOptionRow[] BuildChatOptionRows()
        {
            var rows = new List<HudChatOptionRow>
            {
                new(true, false, -1, -1, "Chat Window Opacity"),
                new(false, true, 0, 0, "Inactive Opacity"),
                new(false, true, 0, 1, "Active Opacity")
            };
            string[] windowNames = { "Main Chat Window", "Chat Window 1", "Chat Window 2", "Chat Window 3", "Chat Window 4" };
            (int Bit, string Name)[] channels =
            {
                (0, "General / Speech"),
                (1, "Combat"),
                (2, "Tells"),
                (3, "Allegiance"),
                (4, "Fellowship"),
                (5, "Magic"),
                (6, "Trade"),
                (7, "LFG"),
                (8, "System / Broadcast")
            };
            for (var w = 0; w < windowNames.Length; w++)
            {
                rows.Add(new(true, false, w, -1, windowNames[w]));
                for (var c = 0; c < channels.Length; c++)
                    rows.Add(new(false, false, w, channels[c].Bit, channels[c].Name));
            }
            return rows.ToArray();
        }

        // Character Settings tab (saved vs pending).
        public CharacterOptions1 SavedOptions1 { get; set; } = DefaultCharacterOptions1;
        public CharacterOptions2 SavedOptions2 { get; set; } = DefaultCharacterOptions2;
        public CharacterOptions1 PendingOptions1 { get; set; } = DefaultCharacterOptions1;
        public CharacterOptions2 PendingOptions2 { get; set; } = DefaultCharacterOptions2;
        public bool CharacterDirty => PendingOptions1 != SavedOptions1 || PendingOptions2 != SavedOptions2;

        // Chat tab (saved vs pending).
        public float SavedChatInactiveOpacity { get; set; } = 0.45f;
        public float SavedChatActiveOpacity { get; set; } = 0.85f;
        public float PendingChatInactiveOpacity { get; set; } = 0.45f;
        public float PendingChatActiveOpacity { get; set; } = 0.85f;
        public ulong[] SavedChatFilters { get; } = { 0x1FFul, 0x002ul, 0x004ul, 0x008ul, 0x0D0ul };
        public ulong[] PendingChatFilters { get; } = { 0x1FFul, 0x002ul, 0x004ul, 0x008ul, 0x0D0ul };
        public bool ChatDirty { get; set; }

        // Config tab (backed by ClientPreferencesStore snapshot).
        public ClientPreferencesStore SavedPreferences { get; private set; } = new ClientPreferencesStore();
        public ClientPreferencesStore PendingPreferences { get; private set; } = new ClientPreferencesStore();
        public bool ConfigDirty { get; set; }

        public bool GetPendingCharacterOption(CharacterOption option)
        {
            var a1 = option.GetCharacterOptions1Attribute();
            if (a1 != null)
                return (PendingOptions1 & a1.Option) == a1.Option;
            var a2 = option.GetCharacterOptions2Attribute();
            return a2 != null && (PendingOptions2 & a2.Option) == a2.Option;
        }

        public void SetPendingCharacterOption(CharacterOption option, bool value)
        {
            var a1 = option.GetCharacterOptions1Attribute();
            if (a1 != null)
                PendingOptions1 = value ? PendingOptions1 | a1.Option : PendingOptions1 & ~a1.Option;
            var a2 = option.GetCharacterOptions2Attribute();
            if (a2 != null)
                PendingOptions2 = value ? PendingOptions2 | a2.Option : PendingOptions2 & ~a2.Option;
        }

        public void SyncSavedCharacterOptions(CharacterOptions1 opt1, CharacterOptions2 opt2)
        {
            var wasDirty = CharacterDirty;
            SavedOptions1 = opt1;
            SavedOptions2 = opt2;
            if (!wasDirty)
            {
                PendingOptions1 = opt1;
                PendingOptions2 = opt2;
            }
        }

        public void ResetCharacterOptions()
        {
            PendingOptions1 = SavedOptions1;
            PendingOptions2 = SavedOptions2;
        }

        public void RestoreCharacterDefaults()
        {
            PendingOptions1 = DefaultCharacterOptions1;
            PendingOptions2 = DefaultCharacterOptions2;
        }

        public void LoadPreferences(ClientPreferencesStore store)
        {
            SavedPreferences = store ?? new ClientPreferencesStore();
            PendingPreferences = ClientPreferencesStore.Parse(SavedPreferences.Serialize().Split('\n'));
            ConfigDirty = false;

            SavedChatInactiveOpacity = SavedPreferences.ChatInactiveOpacity;
            SavedChatActiveOpacity = Math.Max(SavedChatInactiveOpacity, SavedPreferences.ChatActiveOpacity);
            PendingChatInactiveOpacity = SavedChatInactiveOpacity;
            PendingChatActiveOpacity = SavedChatActiveOpacity;
            for (var i = 0; i < 5; i++)
            {
                SavedChatFilters[i] = SavedPreferences.GetChatWindowFilter(i, SavedChatFilters[i]);
                PendingChatFilters[i] = SavedChatFilters[i];
            }
            ChatDirty = false;
        }

        public void SetPendingChatInactiveOpacity(float val)
        {
            PendingChatInactiveOpacity = Math.Clamp(val, 0f, 1f);
            if (PendingChatActiveOpacity < PendingChatInactiveOpacity)
                PendingChatActiveOpacity = PendingChatInactiveOpacity;
            ChatDirty = true;
        }

        public void SetPendingChatActiveOpacity(float val)
        {
            PendingChatActiveOpacity = Math.Clamp(val, 0f, 1f);
            if (PendingChatInactiveOpacity > PendingChatActiveOpacity)
                PendingChatInactiveOpacity = PendingChatActiveOpacity;
            ChatDirty = true;
        }

        public void ApplyChatToPreferences()
        {
            SavedChatInactiveOpacity = PendingChatInactiveOpacity;
            SavedChatActiveOpacity = PendingChatActiveOpacity;
            SavedPreferences.ChatInactiveOpacity = SavedChatInactiveOpacity;
            SavedPreferences.ChatActiveOpacity = SavedChatActiveOpacity;
            PendingPreferences.ChatInactiveOpacity = SavedChatInactiveOpacity;
            PendingPreferences.ChatActiveOpacity = SavedChatActiveOpacity;
            for (var i = 0; i < 5; i++)
            {
                SavedChatFilters[i] = PendingChatFilters[i];
                SavedPreferences.SetChatWindowFilter(i, SavedChatFilters[i]);
                PendingPreferences.SetChatWindowFilter(i, SavedChatFilters[i]);
            }
            ChatDirty = false;
        }

        public void ResetChatOptions()
        {
            PendingChatInactiveOpacity = SavedChatInactiveOpacity;
            PendingChatActiveOpacity = SavedChatActiveOpacity;
            for (var i = 0; i < 5; i++)
                PendingChatFilters[i] = SavedChatFilters[i];
            ChatDirty = false;
        }

        public void RestoreChatDefaults()
        {
            PendingChatInactiveOpacity = 0.45f;
            PendingChatActiveOpacity = 0.85f;
            ulong[] defaults = { 0x1FFul, 0x002ul, 0x004ul, 0x008ul, 0x0D0ul };
            for (var i = 0; i < 5; i++)
                PendingChatFilters[i] = defaults[i];
            ChatDirty = true;
        }

        public void ApplyConfigToPreferences()
        {
            SavedPreferences.StereoSound = PendingPreferences.StereoSound;
            SavedPreferences.EffectSoundEnabled = PendingPreferences.EffectSoundEnabled;
            SavedPreferences.EffectSoundVolume = PendingPreferences.EffectSoundVolume;
            SavedPreferences.AmbientSoundEnabled = PendingPreferences.AmbientSoundEnabled;
            SavedPreferences.AmbientSoundVolume = PendingPreferences.AmbientSoundVolume;
            SavedPreferences.InterfaceSoundEnabled = PendingPreferences.InterfaceSoundEnabled;
            SavedPreferences.InterfaceSoundVolume = PendingPreferences.InterfaceSoundVolume;
            SavedPreferences.PlaySoundOnlyWhenActive = PendingPreferences.PlaySoundOnlyWhenActive;
            SavedPreferences.CameraStiffness = PendingPreferences.CameraStiffness;
            SavedPreferences.CameraAdjustmentSpeed = PendingPreferences.CameraAdjustmentSpeed;
            SavedPreferences.AlignCameraToSlope = PendingPreferences.AlignCameraToSlope;
            SavedPreferences.FieldOfView = PendingPreferences.FieldOfView;
            SavedPreferences.LandscapeDrawDistance = PendingPreferences.LandscapeDrawDistance;
            SavedPreferences.TextureFiltering = PendingPreferences.TextureFiltering;
            SavedPreferences.LandscapeDetailTextures = PendingPreferences.LandscapeDetailTextures;
            SavedPreferences.BuildingDetailTextures = PendingPreferences.BuildingDetailTextures;
            SavedPreferences.BorderlessWindow = PendingPreferences.BorderlessWindow;
            SavedPreferences.TurnWithTheMouse = PendingPreferences.TurnWithTheMouse;
            SavedPreferences.InvertMouseY = PendingPreferences.InvertMouseY;
            SavedPreferences.MouseLookSensitivity = PendingPreferences.MouseLookSensitivity;
            SavedPreferences.ShowTooltips = PendingPreferences.ShowTooltips;
            SavedPreferences.TooltipDelay = PendingPreferences.TooltipDelay;
            ConfigDirty = false;
        }

        public void ResetConfigOptions()
        {
            PendingPreferences = ClientPreferencesStore.Parse(SavedPreferences.Serialize().Split('\n'));
            ConfigDirty = false;
        }

        public void RestoreConfigDefaults()
        {
            PendingPreferences.ResetConfigDefaults();
            ConfigDirty = true;
        }
    }

    public sealed class HudKeyBindingEntry
    {
        public int Category { get; init; }
        public string ActionKey { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
        public string DefaultBind1 { get; init; } = string.Empty;
        public string DefaultBind2 { get; init; } = string.Empty;
        public string DefaultBind3 { get; init; } = string.Empty;
        public string[] Binds { get; } = new string[3];
        public string[] SavedBinds { get; } = new string[3];
    }

    public sealed class HudKeyboardState
    {
        public bool IsOpen { get; set; }
        public int ActiveCategory { get; set; }
        public string KeymapFile { get; set; } = "ac.keymap";
        public HudKeyBindingEntry AwaitingEntry { get; set; }
        public int AwaitingSlot { get; set; } = -1;
        public List<HudKeyBindingEntry> Entries { get; } = BuildDefaultEntries();

        private static List<HudKeyBindingEntry> BuildDefaultEntries()
        {
            static HudKeyBindingEntry Make(int cat, string key, string label, string b1, string b2 = "", string b3 = "")
            {
                var e = new HudKeyBindingEntry { Category = cat, ActionKey = key, Label = label, DefaultBind1 = b1, DefaultBind2 = b2, DefaultBind3 = b3 };
                e.Binds[0] = e.SavedBinds[0] = b1;
                e.Binds[1] = e.SavedBinds[1] = b2;
                e.Binds[2] = e.SavedBinds[2] = b3;
                return e;
            }

            return new List<HudKeyBindingEntry>
            {
                // 0: Movement
                Make(0, "MoveForward", "Move Forward", "W", "Up"),
                Make(0, "MoveBackward", "Move Backward", "S", "Down"),
                Make(0, "TurnLeft", "Turn Left", "A", "Left"),
                Make(0, "TurnRight", "Turn Right", "D", "Right"),
                Make(0, "SidestepLeft", "Sidestep Left", "Z", "Q"),
                Make(0, "SidestepRight", "Sidestep Right", "C", "E"),
                Make(0, "Jump", "Jump", "Space"),
                Make(0, "ToggleRun", "Walk / Run", "Shift"),
                Make(0, "AutoRun", "Auto-Run", "NumLock"),
                // 1: Camera
                Make(1, "CameraZoomIn", "Zoom In", "Num8"),
                Make(1, "CameraZoomOut", "Zoom Out", "Num2"),
                Make(1, "CameraLeft", "Rotate Camera Left", "Num4"),
                Make(1, "CameraRight", "Rotate Camera Right", "Num6"),
                Make(1, "CameraFirstPerson", "First-Person View", "Num5"),
                Make(1, "CameraCenter", "Reset Camera", "Num0"),
                // 2: Combat
                Make(2, "ToggleCombat", "Toggle Combat Mode", "`"),
                Make(2, "AttackHigh", "High Attack", "1"),
                Make(2, "AttackMedium", "Medium Attack", "2"),
                Make(2, "AttackLow", "Low Attack", "3"),
                Make(2, "NextEnemy", "Select Next Enemy", "Tab"),
                Make(2, "ClosestEnemy", "Select Closest Enemy", "Backspace"),
                // 3: UI
                Make(3, "ToggleInventory", "Inventory Panel", "I"),
                Make(3, "ToggleCharacter", "Character Panel", "P"),
                Make(3, "ToggleSpellbook", "Spellbook Panel", "B"),
                Make(3, "ToggleMap", "World Map Panel", "M"),
                Make(3, "ToggleQuest", "Quest / Journal Panel", "J"),
                Make(3, "ToggleSocial", "Social Panel", "L"),
                Make(3, "ToggleOptions", "Options Panel", "O"),
                Make(3, "Examine", "Examine Selection", "E"),
                Make(3, "Screenshot", "Take Screenshot", "PrintScreen"),
                // 4: Character
                Make(4, "UseSelection", "Use Selected Item", "U"),
                Make(4, "CastSpell", "Cast Selected Spell", "R"),
                Make(4, "TargetSelf", "Select Self", "F1"),
                // 5: Emotes
                Make(5, "EmoteWave", "Wave", "/wave"),
                Make(5, "EmoteBow", "Bow", "/bow"),
                Make(5, "EmoteCheer", "Cheer", "/cheer"),
                Make(5, "EmoteLaugh", "Laugh", "/laugh"),
                Make(5, "EmoteSit", "Sit", "/sit"),
                Make(5, "EmoteSalute", "Salute", "/salute")
            };
        }

        public void LoadFromPreferences(ClientPreferencesStore prefs)
        {
            if (prefs == null)
                return;
            KeymapFile = prefs.KeymapFile;
            for (var i = 0; i < Entries.Count; i++)
            {
                var e = Entries[i];
                e.SavedBinds[0] = e.Binds[0] = prefs.GetKeyBinding(e.ActionKey, 0, e.DefaultBind1);
                e.SavedBinds[1] = e.Binds[1] = prefs.GetKeyBinding(e.ActionKey, 1, e.DefaultBind2);
                e.SavedBinds[2] = e.Binds[2] = prefs.GetKeyBinding(e.ActionKey, 2, e.DefaultBind3);
            }
            AwaitingEntry = null;
            AwaitingSlot = -1;
        }

        public void SaveToPreferences(ClientPreferencesStore prefs)
        {
            if (prefs == null)
                return;
            prefs.KeymapFile = KeymapFile;
            for (var i = 0; i < Entries.Count; i++)
            {
                var e = Entries[i];
                for (var s = 0; s < 3; s++)
                {
                    e.SavedBinds[s] = e.Binds[s];
                    prefs.SetKeyBinding(e.ActionKey, s, e.Binds[s]);
                }
            }
            AwaitingEntry = null;
            AwaitingSlot = -1;
        }

        public void Revert()
        {
            for (var i = 0; i < Entries.Count; i++)
                for (var s = 0; s < 3; s++)
                    Entries[i].Binds[s] = Entries[i].SavedBinds[s];
            AwaitingEntry = null;
            AwaitingSlot = -1;
        }

        public void RestoreDefaults()
        {
            for (var i = 0; i < Entries.Count; i++)
            {
                var e = Entries[i];
                e.Binds[0] = e.DefaultBind1;
                e.Binds[1] = e.DefaultBind2;
                e.Binds[2] = e.DefaultBind3;
            }
            AwaitingEntry = null;
            AwaitingSlot = -1;
        }

        public List<HudKeyBindingEntry> GetCategoryEntries(int category)
        {
            var result = new List<HudKeyBindingEntry>();
            for (var i = 0; i < Entries.Count; i++)
                if (Entries[i].Category == category)
                    result.Add(Entries[i]);
            return result;
        }
    }
}
