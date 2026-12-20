using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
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
}
