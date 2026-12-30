using System;
using System.Collections.Generic;

using ACE.Entity.Enum;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public sealed class VendorStockItem
    {
        public uint ObjectId { get; init; }
        public string Name { get; init; } = string.Empty;
        public string PluralName { get; init; } = string.Empty;
        public bool IsContainer { get; init; }
        public ItemIconSpec Icon { get; init; }
        public int UnitValue { get; init; }
        public int StockAmount { get; init; } = -1;
        public int StackSize { get; init; } = 1;
        public int MaxStackSize { get; init; } = 1;
        public ItemType ItemType { get; init; }
        public uint WeenieClassId { get; init; }
        public bool IsTradeNote => (ItemType & ItemType.PromissoryNote) != 0;
    }

    /// <summary>
    /// Why a vendor won't take an item. retail: VendorProfile::InqAcceptability
    /// </summary>
    public enum VendorAcceptability
    {
        Accepted,
        NotTraded,
        NoValue,
        TooCheap,
        TooValuable
    }

    public sealed class VendorBasketEntry
    {
        public uint ObjectId { get; init; }
        public string Name { get; init; } = string.Empty;
        public string PluralName { get; init; } = string.Empty;
        public ItemIconSpec Icon { get; init; }
        public int UnitValue { get; init; }
        public int Count { get; set; } = 1;

        /// <summary>
        /// The name, plural when the entry is of more than one.
        /// </summary>
        public string AppropriateName => Count > 1 && !string.IsNullOrEmpty(PluralName) ? PluralName : Name;
        public bool IsStackable { get; init; }
        public bool IsContainer { get; init; }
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
        // What the last purchase cost in another currency, until the vendor says how much is left. retail: m_last_sale
        public int LastSale { get; set; }
        // Room in the main pack, where the retail client looks before it buys.
        public int FreeItemSlots { get; set; } = int.MaxValue;
        public int FreeContainerSlots { get; set; } = int.MaxValue;
        public int ActiveTab { get; set; }
        public List<VendorStockItem> StockItems { get; } = new List<VendorStockItem>();
        public List<VendorBasketEntry> BuyBasket { get; } = new List<VendorBasketEntry>();
        public List<VendorBasketEntry> SellBasket { get; } = new List<VendorBasketEntry>();
        public int SelectedStockIndex { get; set; } = -1;
        public List<HudItemEntry> BuyItems { get; } = new List<HudItemEntry>();
        public List<HudItemEntry> SellItems { get; } = new List<HudItemEntry>();
        // The category menu's selected row, the first again for another shop. retail: VendorItemsUI::OpenVendor, VendorItemsUI::CloseVendor
        public int CategoryIndex { get; set; }

        // Retail VendorItemsUI::OpenVendor category filter masks & labels, in the order it adds them.
        private static readonly (string Name, uint Mask)[] RetailCategoryFilters =
        {
            ("Armor", 0x00000002u),
            ("Books, Paper", 0x00002000u),
            ("Clothing", 0x00000004u),
            ("Containers", 0x00000200u),
            ("Food", 0x00000020u),
            ("Gems", 0x00000800u),
            ("Jewelry", 0x00000008u),
            ("Keys, Tools", 0x20004000u),
            ("Miscellaneous", 0x00000490u),
            ("Services", 0x00100000u),
            ("Spell Components", 0x00001000u),
            ("Trade Notes", 0x00040000u),
            ("Weapons", 0x00000101u),
            ("Mana Stones", 0x00080000u),
            ("Magic Items", 0x00008000u),
            ("Alchemical Items", 0x04800000u),
            ("Cooking Items", 0x00400000u),
            ("Fletching Items", 0x09000000u)
        };

        public List<(string Name, uint Mask)> GetAvailableCategoryFilters()
        {
            var result = new List<(string Name, uint Mask)>();
            uint presentMask = 0;
            foreach (var item in StockItems)
                presentMask |= (uint)item.ItemType;
            foreach (var entry in RetailCategoryFilters)
                if ((presentMask & entry.Mask) != 0)
                    result.Add(entry);
            return result;
        }

        public (string Name, uint Mask) ActiveCategory
        {
            get
            {
                var filters = GetAvailableCategoryFilters();
                return filters.Count == 0 ? (string.Empty, 0u) : filters[Math.Clamp(CategoryIndex, 0, filters.Count - 1)];
            }
        }

        public List<(VendorStockItem Item, int StockIndex)> GetFilteredStockItems()
        {
            var mask = ActiveCategory.Mask;
            var result = new List<(VendorStockItem, int)>(StockItems.Count);
            for (var i = 0; i < StockItems.Count; i++)
            {
                var item = StockItems[i];
                if (item.StockAmount > 0 && item.StockAmount <= AmountInBuyBasket(item.ObjectId))
                    continue;
                if (((uint)item.ItemType & mask) != 0)
                    result.Add((item, i));
            }
            return result;
        }

        public bool UsesAlternateCurrency => CurrencyClassId != 0;

        public long AvailableMoney => UsesAlternateCurrency ? (long)CurrencyAmount - LastSale : PlayerPyreals;

        public VendorStockItem FindStock(uint objectId) => StockItems.Find(s => s.ObjectId == objectId);

        public VendorStockItem SelectedStock => SelectedStockIndex >= 0 && SelectedStockIndex < StockItems.Count ? StockItems[SelectedStockIndex] : null;

        public int AmountInBuyBasket(uint objectId) => BuyBasket.Find(b => b.ObjectId == objectId)?.Count ?? 0;

        /// <summary>
        /// The stack the shop shows of an item: a full one, or what is left of a limited stock. retail: VendorItemsUI::UpdateItemsList
        /// </summary>
        public int StockStackSize(VendorStockItem item)
        {
            var max = Math.Max(1, item.MaxStackSize);
            return item.StockAmount > 0 ? Math.Clamp(item.StockAmount - AmountInBuyBasket(item.ObjectId), 1, max) : max;
        }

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

        // retail: VendorBuyUI::UpdateTransactionValue prices each icon of the list, and what doesn't stack has one for each piece
        public int GetBuyBasketTotal()
        {
            long total = 0;
            foreach (var entry in BuyBasket)
                total += (entry.IsStackable ? 1L : entry.Count)
                    * Math.Max(0, ComputeVendorSellPrice(SellRate, entry.UnitValue, entry.IsStackable ? entry.Count : 1, entry.IsTradeNote));
            return (int)Math.Min(total, int.MaxValue);
        }

        public int GetSellBasketTotal()
        {
            long total = 0;
            foreach (var entry in SellBasket)
                total += Math.Max(0, ComputeVendorBuyPrice(BuyRate, entry.UnitValue, entry.Count, entry.IsTradeNote));
            return (int)Math.Min(total, int.MaxValue);
        }

        /// <summary>
        /// Whether the vendor takes an item, and if not, why. retail: VendorProfile::InqAcceptability
        /// </summary>
        public VendorAcceptability InqAcceptability(ItemType itemType, int unitValue, bool isRetained)
        {
            if ((Categories & itemType) == 0 || isRetained)
                return VendorAcceptability.NotTraded;
            if (unitValue <= 0)
                return VendorAcceptability.NoValue;
            if (MaxValue != -1 && unitValue > MaxValue)
                return (itemType & ItemType.PromissoryNote) != 0 ? VendorAcceptability.Accepted : VendorAcceptability.TooValuable;
            if (MinValue != -1 && unitValue < MinValue)
                return VendorAcceptability.TooCheap;
            return VendorAcceptability.Accepted;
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
            LastSale = 0;
            CategoryIndex = 0;
        }
    }
}
