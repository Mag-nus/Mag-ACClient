using System;
using System.Collections.Generic;
using System.Globalization;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        public void ToggleVendorCategoryDropdown()
        {
            if (vendorCategoryMenuEl == null || !Vendor.IsOpen)
                return;

            if (activeDropdown != null && ReferenceEquals(activeDropdown.Anchor, vendorCategoryMenuEl))
            {
                CloseDropdown();
                return;
            }

            var filters = Vendor.GetAvailableCategoryFilters();
            var entries = new List<DropdownEntry>(filters.Count);
            for (var i = 0; i < filters.Count; i++)
                entries.Add(new DropdownEntry(filters[i].Name, string.Empty, i, filters[i].Mask == Vendor.ActiveCategory.Mask));

            OpenDropdown(new ActiveDropdownState
            {
                Anchor = vendorCategoryMenuEl,
                Entries = entries,
                OnSelected = idx =>
                {
                    if (idx < 0 || idx >= filters.Count)
                        return;
                    Vendor.CategoryIndex = idx;
                    vendorStockScroll.Offset = 0;
                    SelectFirstVendorStock();
                }
            });
        }

        private static bool TryHitTradeListItem(UiElement listEl, IReadOnlyList<HudItemEntry> items, int x, int y, out HudItemEntry hit)
        {
            hit = null;
            if (listEl == null || !listEl.Visible || !listEl.Bounds.Contains(x, y) || items == null || items.Count == 0)
                return false;

            if (listEl.Children.Count > 0)
            {
                for (var i = 0; i < listEl.Children.Count; i++)
                {
                    var itemIdx = listEl.ItemListFirstIndex + i;
                    if (itemIdx < items.Count && listEl.Children[i].Visible && listEl.Children[i].Bounds.Contains(x, y))
                    {
                        hit = items[itemIdx];
                        return true;
                    }
                }
                return false;
            }

            var idx = (x - listEl.Bounds.X) / 34;
            if (idx >= 0 && idx < items.Count)
            {
                hit = items[idx];
                return true;
            }
            return false;
        }

        private static bool HitSlotOrRect(UiElement slot, UiRect fallbackRect, int x, int y, out UiRect rect)
        {
            if (slot != null)
            {
                rect = slot.Bounds;
                return slot.Visible && rect.Contains(x, y) && (slot.Parent == null || slot.Parent.Bounds.Contains(x, y));
            }
            rect = fallbackRect;
            return !rect.IsEmpty && rect.Contains(x, y);
        }

        public void SelectVendorTab(int tabIndex)
        {
            CloseDropdown();
            Vendor.ActiveTab = Math.Clamp(tabIndex, 0, 2);
        }

        public void CloseVendor(bool confirmIfBasketsNonEmpty = true)
        {
            if (!Vendor.IsOpen)
                return;

            CloseDropdown();
            if (confirmIfBasketsNonEmpty && (Vendor.BuyBasket.Count > 0 || Vendor.SellBasket.Count > 0))
            {
                ShowLocalConfirmation("You have not completed all transactions. Are you sure you want to leave this vendor?", accepted =>
                {
                    if (accepted)
                        CloseVendor(confirmIfBasketsNonEmpty: false);
                });
                return;
            }

            Vendor.Close();
            lastVendorId = 0;
            VendorClosed?.Invoke();
        }

        private void BindVendorElements(UiElement page)
        {
            vendorTabItemsBtn = page.FindById(VendorTabItemsId);
            vendorTabBuyingBtn = page.FindById(VendorTabBuyingId);
            vendorTabSellingBtn = page.FindById(VendorTabSellingId);
            vendorPageItems = page.FindById(VendorPageItemsId);
            vendorPageBuying = page.FindById(VendorPageBuyingId);
            vendorPageSelling = page.FindById(VendorPageSellingId);

            if (vendorTabItemsBtn != null)
                vendorTabItemsBtn.Clicked = _ => SelectVendorTab(0);
            if (vendorTabBuyingBtn != null)
                vendorTabBuyingBtn.Clicked = _ => SelectVendorTab(1);
            if (vendorTabSellingBtn != null)
                vendorTabSellingBtn.Clicked = _ => SelectVendorTab(2);

            vendorStockListEl = page.FindById(VendorStockListId);
            if (vendorStockListEl != null)
            {
                vendorStockListEl.ClipChildren = true;
                if (vendorStockListEl.Children.Count == 0)
                    vendorStockListEl.CustomDraw = DrawVendorStockListFallback;
            }
            vendorStockScrollEl = page.FindById(VendorStockScrollId);
            BindScroll(vendorStockListEl, vendorStockScrollEl, vendorStockScroll);

            vendorCategoryMenuEl = page.FindById(VendorCategoryMenuId);
            vendorCategoryLabelEl = vendorCategoryMenuEl?.FindById(VendorCategoryDisplayId);
            if (vendorCategoryMenuEl != null)
                vendorCategoryMenuEl.Clicked = _ => ToggleVendorCategoryDropdown();

            vendorSelectedNameEl = page.FindById(VendorSelectedNameId);
            vendorSelectedCostEl = page.FindById(VendorSelectedCostId);
            vendorBuyNowBtn = page.FindById(VendorBuyNowBtnId);
            if (vendorBuyNowBtn != null)
                vendorBuyNowBtn.Clicked = _ => ExecuteVendorBuySelectedStock();
            vendorAddToBuyBtn = page.FindById(VendorAddToBuyBtnId);
            if (vendorAddToBuyBtn != null)
                vendorAddToBuyBtn.Clicked = _ => AddSelectedStockToBuyBasket();

            vendorBuyListEl = page.FindById(VendorBuyListId);
            if (vendorBuyListEl != null)
            {
                vendorBuyListEl.ClipChildren = true;
                if (vendorBuyListEl.Children.Count == 0)
                    vendorBuyListEl.CustomDraw = DrawVendorBuyListFallback;
            }
            vendorBuyScrollEl = page.FindById(VendorBuyScrollId);
            BindScroll(vendorBuyListEl, vendorBuyScrollEl, vendorBuyScroll);
            vendorBuyTotalEl = page.FindById(VendorBuyTotalId);
            vendorBuyPurseEl = page.FindById(VendorBuyPurseId);

            vendorBuyItemBtn = BindClick(page, VendorBuyItemBtnId, ExecuteVendorBuySelectedBasketItem);
            vendorBuyAllBtn = BindClick(page, VendorBuyAllBtnId, ExecuteVendorBuyAll);
            vendorBuyClearItemBtn = BindClick(page, VendorBuyClearItemBtnId, ClearSelectedBuyBasketItem);
            vendorBuyClearListBtn = BindClick(page, VendorBuyClearListBtnId, () =>
            {
                Vendor.BuyBasket.Clear();
                Vendor.SelectedBuyIndex = -1;
            });

            vendorSellListEl = page.FindById(VendorSellListId);
            if (vendorSellListEl != null)
            {
                vendorSellListEl.ClipChildren = true;
                if (vendorSellListEl.Children.Count == 0)
                    vendorSellListEl.CustomDraw = DrawVendorSellListFallback;
            }
            vendorSellScrollEl = page.FindById(VendorSellScrollId);
            BindScroll(vendorSellListEl, vendorSellScrollEl, vendorSellScroll);
            vendorSellTotalEl = page.FindById(VendorSellTotalId);
            vendorSellPurseEl = page.FindById(VendorSellPurseId);

            vendorSellItemBtn = BindClick(page, VendorSellItemBtnId, ExecuteVendorSellSelectedBasketItem);
            vendorSellAllBtn = BindClick(page, VendorSellAllBtnId, ExecuteVendorSellAll);
            vendorSellClearItemBtn = BindClick(page, VendorSellClearItemBtnId, ClearSelectedSellBasketItem);
            vendorSellClearListBtn = BindClick(page, VendorSellClearListBtnId, () =>
            {
                Vendor.SellBasket.Clear();
                Vendor.SelectedSellIndex = -1;
            });
            BindClick(page, VendorCloseBtnId, () => CloseVendor(confirmIfBasketsNonEmpty: true));
        }

        private void BindTradeElements(UiElement trade)
        {
            tradePartnerListEl = trade.FindById(TradePartnerListId);
            if (tradePartnerListEl != null && tradePartnerListEl.Children.Count == 0)
                tradePartnerListEl.CustomDraw = (el, list, clip) => DrawItemStrip(Trade.PartnerItems, el, list, clip);
            BindScroll(tradePartnerListEl, trade.FindById(TradePartnerScrollId), tradePartnerScroll);
            tradeSelfListEl = trade.FindById(TradeSelfListId);
            if (tradeSelfListEl != null && tradeSelfListEl.Children.Count == 0)
                tradeSelfListEl.CustomDraw = (el, list, clip) => DrawItemStrip(Trade.SelfItems, el, list, clip);
            BindScroll(tradeSelfListEl, trade.FindById(TradeSelfScrollId), tradeSelfScroll);

            var acceptBtn = trade.FindById(TradeAcceptButtonId);
            if (acceptBtn != null)
                acceptBtn.Clicked = _ =>
                {
                    if (Trade.TradeButtonState == UiElement.StateDisabled)
                        return;
                    if (TradeAcceptToggled != null)
                        TradeAcceptToggled(!Trade.SelfAccepted);
                    else
                        Trade.SelfAccepted = !Trade.SelfAccepted;
                };
            var clearBtn = trade.FindById(TradeClearAllId);
            if (clearBtn != null)
                clearBtn.Clicked = _ =>
                {
                    if (TradeResetRequested != null)
                        TradeResetRequested();
                    else
                        Trade.Reset();
                };
            var closeBtn = trade.FindById(TradeCloseId);
            if (closeBtn != null)
                closeBtn.Clicked = _ =>
                {
                    if (TradeCloseRequested != null)
                        TradeCloseRequested();
                    else
                        Trade.Visible = false;
                };
        }

        // retail: the shop list's items are objects, and clicking one selects it
        private void SelectVendorStock(int index)
        {
            Vendor.SelectedStockIndex = index;
            var stock = Vendor.SelectedStock;
            // retail: selecting what is already selected changes nothing, the slider included
            if (stock == null || stock.ObjectId == selectedItemObjectId)
                return;

            var entry = new HudItemEntry
            {
                ObjectId = stock.ObjectId,
                Name = stock.Name,
                PluralName = stock.PluralName,
                Icon = stock.Icon,
                StackCount = Vendor.StockStackSize(stock),
                MaxStackSize = stock.MaxStackSize
            };
            SetSelectedItemDetails(entry.ObjectId, entry.StackCount);
            InventoryItemClicked?.Invoke(entry);
            // retail: the slider starts at 1 on the open vendor's goods
            SelectedStackSplitAmount = 1;
        }

        private void SelectFirstVendorStock()
        {
            var filtered = Vendor.GetFilteredStockItems();
            SelectVendorStock(filtered.Count > 0 ? filtered[0].StockIndex : -1);
        }

        // What a buy takes of the selected stock. retail: ItemHolder::GetObjectSplitSize
        private int VendorBuyAmount(VendorStockItem stock)
        {
            if (stock.MaxStackSize <= 1)
                return 1;
            return stock.ObjectId == selectedItemObjectId ? SelectedStackSplitAmount : Vendor.StockStackSize(stock);
        }

        // retail: PStringBase::InsertCommas, whatever the machine's own format
        private static string WithCommas(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

        private bool CanAfford(int cost)
        {
            if (cost <= Vendor.AvailableMoney)
                return true;
            ShowTransientNotice("You don't have enough money");
            return false;
        }

        // retail: gmVendorUI::InqListSlotCount against the main pack
        private bool HasRoomFor(int itemSlots, int containerSlots)
        {
            if (itemSlots <= Vendor.FreeItemSlots && containerSlots <= Vendor.FreeContainerSlots)
                return true;
            ShowTransientNotice("You must empty some slots in your backpack first");
            return false;
        }

        private bool BuyFromVendorStock(VendorStockItem stock, int amount)
        {
            var cost = VendorState.ComputeVendorSellPrice(Vendor.SellRate, stock.UnitValue, amount, stock.IsTradeNote);
            if (!CanAfford(cost) || !HasRoomFor(stock.IsContainer ? 0 : 1, stock.IsContainer ? 1 : 0))
                return false;

            if (Vendor.UsesAlternateCurrency)
                Vendor.LastSale = cost;
            VendorBuyRequested?.Invoke(Vendor.VendorId, new[] { (stock.ObjectId, amount) });
            return true;
        }

        private void ExecuteVendorBuySelectedStock()
        {
            if (Vendor.IsOpen && Vendor.SelectedStock is { } stock)
                BuyFromVendorStock(stock, VendorBuyAmount(stock));
        }

        private void AddSelectedStockToBuyBasket()
        {
            if (Vendor.IsOpen && Vendor.SelectedStock is { } stock)
                TryAddToBuyBasket(stock, VendorBuyAmount(stock));
        }

        /// <summary>
        /// retail: VendorItemsUI::AddToBuyList
        /// </summary>
        public bool TryAddToBuyBasket(VendorStockItem stock, int amount)
        {
            var existing = Vendor.BuyBasket.Find(b => b.ObjectId == stock.ObjectId);
            if (existing == null)
            {
                Vendor.BuyBasket.Add(new VendorBasketEntry
                {
                    ObjectId = stock.ObjectId,
                    Name = stock.Name,
                    PluralName = stock.PluralName,
                    Icon = stock.Icon,
                    UnitValue = stock.UnitValue,
                    Count = amount,
                    IsStackable = stock.MaxStackSize > 1,
                    IsContainer = stock.IsContainer,
                    IsTradeNote = stock.IsTradeNote
                });
                return true;
            }

            if (existing.Count + amount > 5000)
            {
                ShowTransientNotice("I can't possibly sell you that much! Please be a little more reasonable.");
                return false;
            }

            existing.Count += amount;
            return true;
        }

        private VendorBasketEntry SelectedBuyEntry =>
            Vendor.SelectedBuyIndex >= 0 && Vendor.SelectedBuyIndex < Vendor.BuyBasket.Count ? Vendor.BuyBasket[Vendor.SelectedBuyIndex] : null;

        private void ExecuteVendorBuySelectedBasketItem()
        {
            if (!Vendor.IsOpen || SelectedBuyEntry is not { } item || Vendor.FindStock(item.ObjectId) is not { } stock)
                return;
            if (BuyFromVendorStock(stock, item.IsStackable ? item.Count : 1))
                ClearSelectedBuyBasketItem();
        }

        private void ExecuteVendorBuyAll()
        {
            if (!Vendor.IsOpen || Vendor.BuyBasket.Count == 0)
                return;

            var total = Vendor.GetBuyBasketTotal();
            var itemSlots = 0;
            var containerSlots = 0;
            var batch = new List<(uint, int)>(Vendor.BuyBasket.Count);
            foreach (var item in Vendor.BuyBasket)
            {
                var slots = item.IsStackable ? 1 : item.Count;
                if (item.IsContainer)
                    containerSlots += slots;
                else
                    itemSlots += slots;
                batch.Add((item.ObjectId, item.Count));
            }
            if (!CanAfford(total) || !HasRoomFor(itemSlots, containerSlots))
                return;

            if (Vendor.UsesAlternateCurrency)
                Vendor.LastSale = total;
            Vendor.BuyBasket.Clear();
            Vendor.SelectedBuyIndex = -1;
            VendorBuyRequested?.Invoke(Vendor.VendorId, batch);
        }

        // The whole of a stack, or one piece of what doesn't stack.
        private void ClearSelectedBuyBasketItem()
        {
            if (SelectedBuyEntry is not { } item)
                return;

            if (!item.IsStackable && item.Count > 1)
            {
                item.Count--;
                return;
            }

            Vendor.BuyBasket.RemoveAt(Vendor.SelectedBuyIndex);
            Vendor.SelectedBuyIndex = Math.Min(Vendor.SelectedBuyIndex, Vendor.BuyBasket.Count - 1);
        }

        // retail: the buy list has an icon for each piece of what doesn't stack
        private List<VendorBasketEntry> BuyListIcons()
        {
            var icons = new List<VendorBasketEntry>();
            foreach (var entry in Vendor.BuyBasket)
                for (var i = 0; i < (entry.IsStackable ? 1 : entry.Count); i++)
                    icons.Add(entry);
            return icons;
        }

        private void ExecuteVendorSellSelectedBasketItem()
        {
            if (!Vendor.IsOpen || Vendor.SelectedSellIndex < 0 || Vendor.SelectedSellIndex >= Vendor.SellBasket.Count)
                return;
            var item = Vendor.SellBasket[Vendor.SelectedSellIndex];

            // retail: gmVendorUI::SellSingleItem
            if (sidePackContents.TryGetValue(item.ObjectId, out var contents) && contents.Count > 0)
            {
                ShowTransientNotice("Cannot sell container that isn't empty");
                return;
            }
            if (item.IsStackable && item.ObjectId == selectedItemObjectId && SelectedStackSplitAmount < SelectedItemStackCount)
            {
                ShowTransientNotice("Cannot sell part of a stack");
                return;
            }

            Vendor.SellBasket.RemoveAt(Vendor.SelectedSellIndex);
            Vendor.SelectedSellIndex = Math.Min(Vendor.SelectedSellIndex, Vendor.SellBasket.Count - 1);
            Vendor.LastSale = 0;
            VendorSellRequested?.Invoke(Vendor.VendorId, new[] { (item.ObjectId, 1) });
        }

        private void ExecuteVendorSellAll()
        {
            if (!Vendor.IsOpen || Vendor.SellBasket.Count == 0)
                return;
            var batch = new List<(uint, int)>(Vendor.SellBasket.Count);
            foreach (var item in Vendor.SellBasket)
                batch.Add((item.ObjectId, item.Count));
            Vendor.SellBasket.Clear();
            Vendor.SelectedSellIndex = -1;
            Vendor.LastSale = 0;
            VendorSellRequested?.Invoke(Vendor.VendorId, batch);
        }

        private void ClearSelectedSellBasketItem()
        {
            if (Vendor.SelectedSellIndex >= 0 && Vendor.SelectedSellIndex < Vendor.SellBasket.Count)
            {
                Vendor.SellBasket.RemoveAt(Vendor.SelectedSellIndex);
                Vendor.SelectedSellIndex = Math.Min(Vendor.SelectedSellIndex, Vendor.SellBasket.Count - 1);
            }
        }

        private void SyncTradeElements()
        {
            if (tradePanel == null)
                return;

            tradePanel.Visible = Trade.Visible;
            if (!Trade.Visible)
            {
                tradePartnerScroll.Offset = 0;
                tradeSelfScroll.Offset = 0;
                return;
            }

            var partnerName = tradePanel.FindById(TradePartnerNameId);
            if (partnerName != null)
                partnerName.Text = Trade.PartnerName;
            var partnerTotal = tradePanel.FindById(TradePartnerTotalId);
            if (partnerTotal != null)
                partnerTotal.Text = TotalItemsText(Trade.PartnerItems.Count);
            var selfTotal = tradePanel.FindById(TradeSelfTotalId);
            if (selfTotal != null)
                selfTotal.Text = TotalItemsText(Trade.SelfItems.Count);
            var acceptBtn = tradePanel.FindById(TradeAcceptButtonId);
            if (acceptBtn != null && !ReferenceEquals(pressedElement, acceptBtn))
                acceptBtn.SetState(Trade.TradeButtonState);
            tradePanel.FindById(TradePartnerIndicatorId)?.SetState(Trade.PartnerIndicatorState);

            PopulateTradeSlots(tradePartnerListEl, tradePanel.FindById(TradePartnerScrollId), tradePartnerScroll, Trade.PartnerItems, isSelfList: false);
            PopulateTradeSlots(tradeSelfListEl, tradePanel.FindById(TradeSelfScrollId), tradeSelfScroll, Trade.SelfItems, isSelfList: true);
        }

        // retail: ID_SecureTrade_TotalItemsLabel
        private static string TotalItemsText(int count) =>
            UiElement.FormatStringTableText(ChatStringTableId, 0x07B8DB4Cu, count.ToString(), $"Total Items: {count}");

        private bool IsDraggedItemAcceptableForVendorSell(HudItemDragPayload drag)
        {
            if (drag.Item == null || drag.Source == HudItemDragSource.Paperdoll || drag.Source == HudItemDragSource.GroundContainer || drag.Source == HudItemDragSource.ToolbarShortcut)
                return false;
            return !Vendor.SellBasket.Exists(b => b.ObjectId == drag.Item.ObjectId);
        }

        private bool IsDraggedItemAcceptableForTrade(HudItemDragPayload drag)
        {
            if (drag.Item == null || drag.Source == HudItemDragSource.Paperdoll || drag.Source == HudItemDragSource.GroundContainer || drag.Source == HudItemDragSource.ToolbarShortcut)
                return false;
            return !Trade.SelfItems.Exists(t => t.ObjectId == drag.Item.ObjectId);
        }

        private void PopulateTradeSlots(UiElement listEl, UiElement scrollEl, ScrollState scroll, List<HudItemEntry> items, bool isSelfList)
        {
            if (listEl == null || listEl.Children.Count == 0)
                return;

            listEl.ScrollItemListSlots(scroll, items.Count);
            scrollEl?.SyncScrollbar(scroll);

            var draggingOverSelf = isSelfList && activeItemDrag.HasValue && listEl.Visible && listEl.Bounds.Contains(lastMouseX, lastMouseY);
            var dragState = draggingOverSelf
                ? (IsDraggedItemAcceptableForTrade(activeItemDrag.Value) ? UiElement.DragAcceptStateAccept : UiElement.DragAcceptStateRefuse)
                : 0u;

            for (var s = 0; s < listEl.Children.Count; s++)
            {
                var slot = listEl.Children[s];
                var hoverSlot = draggingOverSelf && slot.Visible && slot.Bounds.Contains(lastMouseX, lastMouseY);
                var itemIdx = listEl.ItemListFirstIndex + s;
                if (itemIdx < items.Count)
                {
                    var item = items[itemIdx];
                    UiElement.SetItemSlotContent(
                        slot,
                        ResolveIcon(item.Icon),
                        dragAcceptState: hoverSlot ? dragState : 0u,
                        tooltip: FormatItemTooltip(item));
                }
                else
                {
                    UiElement.ResetItemSlotEmpty(slot);
                    if (hoverSlot && dragState != 0u)
                        ShowEmptySlotDragAccept(slot, dragState);
                }
            }
        }

        private void SyncVendorElements()
        {
            if (!Vendor.IsOpen)
            {
                if (activeDropdown != null && ReferenceEquals(activeDropdown.Anchor, vendorCategoryMenuEl))
                    CloseDropdown();
                return;
            }

            if (lastVendorId != Vendor.VendorId)
            {
                if (activeDropdown != null && ReferenceEquals(activeDropdown.Anchor, vendorCategoryMenuEl))
                    CloseDropdown();
                lastVendorId = Vendor.VendorId;
                Vendor.CategoryIndex = Math.Clamp(Vendor.CategoryIndex, 0, Math.Max(0, Vendor.GetAvailableCategoryFilters().Count - 1));
                vendorStockScroll.Offset = 0;
                vendorBuyScroll.Offset = 0;
                vendorSellScroll.Offset = 0;
                SelectFirstVendorStock();
            }

            // A limited stock shrinks as it goes on the buy list, and is gone when all of it is there.
            if (Vendor.SelectedStock is { } selected && selected.ObjectId == selectedItemObjectId)
            {
                if (selected.StockAmount > 0 && selected.StockAmount <= Vendor.AmountInBuyBasket(selected.ObjectId))
                    SelectVendorStock(-1);
                else if (Vendor.StockStackSize(selected) != SelectedItemStackCount)
                {
                    SetSelectedItemDetails(selected.ObjectId, Vendor.StockStackSize(selected));
                    SelectedStackSplitAmount = 1;
                }
            }

            if (vendorPageItems != null)
                vendorPageItems.Visible = Vendor.ActiveTab == 0;
            if (vendorPageBuying != null)
                vendorPageBuying.Visible = Vendor.ActiveTab == 1;
            if (vendorPageSelling != null)
                vendorPageSelling.Visible = Vendor.ActiveTab == 2;

            SyncButtonSelected(vendorTabItemsBtn, Vendor.ActiveTab == 0);
            SyncButtonSelected(vendorTabBuyingBtn, Vendor.ActiveTab == 1);
            SyncButtonSelected(vendorTabSellingBtn, Vendor.ActiveTab == 2);

            if (vendorCategoryLabelEl != null)
                vendorCategoryLabelEl.Text = Vendor.ActiveCategory.Name;

            var currencyLabel = Vendor.UsesAlternateCurrency && !string.IsNullOrEmpty(Vendor.CurrencyName) ? Vendor.CurrencyName : "pyreals";
            var filteredStock = Vendor.GetFilteredStockItems();
            if (vendorStockListEl != null && vendorStockListEl.Children.Count > 0)
            {
                vendorStockListEl.ScrollItemListSlots(vendorStockScroll, filteredStock.Count);
                for (var s = 0; s < vendorStockListEl.Children.Count; s++)
                {
                    var slot = vendorStockListEl.Children[s];
                    var idx = vendorStockListEl.ItemListFirstIndex + s;
                    if (idx < filteredStock.Count)
                    {
                        var (item, stockIdx) = filteredStock[idx];
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(item.Icon),
                            selected: stockIdx == Vendor.SelectedStockIndex,
                            stackCount: stockIdx == Vendor.SelectedStockIndex && item.StockAmount > 0 ? item.StockAmount : -1,
                            tooltip: FormatStackName(Vendor.StockStackSize(item), item.Name, item.PluralName));
                        if (Vendor.ActiveTab == 0)
                            visibleVendorStockSlots.Add((slot, default, stockIdx));
                    }
                    else
                        UiElement.ResetItemSlotEmpty(slot);
                }
                vendorStockScrollEl?.SyncScrollbar(vendorStockScroll);
            }

            if (vendorBuyListEl != null && vendorBuyListEl.Children.Count > 0)
            {
                var icons = BuyListIcons();
                vendorBuyListEl.ScrollItemListSlots(vendorBuyScroll, icons.Count);
                for (var s = 0; s < vendorBuyListEl.Children.Count; s++)
                {
                    var slot = vendorBuyListEl.Children[s];
                    var idx = vendorBuyListEl.ItemListFirstIndex + s;
                    if (idx < icons.Count)
                    {
                        var entry = icons[idx];
                        var entryIndex = Vendor.BuyBasket.IndexOf(entry);
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(entry.Icon),
                            selected: entryIndex == Vendor.SelectedBuyIndex,
                            tooltip: FormatStackName(entry.IsStackable ? entry.Count : 1, entry.Name, entry.PluralName));
                        if (Vendor.ActiveTab == 1)
                            visibleVendorBuySlots.Add((slot, default, entryIndex));
                    }
                    else
                        UiElement.ResetItemSlotEmpty(slot);
                }
                vendorBuyScrollEl?.SyncScrollbar(vendorBuyScroll);
            }

            if (vendorSellListEl != null && vendorSellListEl.Children.Count > 0)
            {
                vendorSellListEl.ScrollItemListSlots(vendorSellScroll, Vendor.SellBasket.Count);
                var draggingOverSell = Vendor.ActiveTab == 2 && activeItemDrag.HasValue && vendorSellListEl.Visible && vendorSellListEl.Bounds.Contains(lastMouseX, lastMouseY);
                var sellDragState = draggingOverSell
                    ? (IsDraggedItemAcceptableForVendorSell(activeItemDrag.Value) ? UiElement.DragAcceptStateAccept : UiElement.DragAcceptStateRefuse)
                    : 0u;
                for (var s = 0; s < vendorSellListEl.Children.Count; s++)
                {
                    var slot = vendorSellListEl.Children[s];
                    var idx = vendorSellListEl.ItemListFirstIndex + s;
                    var hoverSlot = draggingOverSell && slot.Visible && slot.Bounds.Contains(lastMouseX, lastMouseY);
                    if (idx < Vendor.SellBasket.Count)
                    {
                        var entry = Vendor.SellBasket[idx];
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(entry.Icon),
                            selected: idx == Vendor.SelectedSellIndex,
                            dragAcceptState: hoverSlot ? sellDragState : 0u,
                            tooltip: FormatStackName(entry.Count, entry.Name, entry.PluralName));
                        if (Vendor.ActiveTab == 2)
                            visibleVendorSellSlots.Add((slot, default, idx));
                    }
                    else
                    {
                        UiElement.ResetItemSlotEmpty(slot);
                        if (hoverSlot && sellDragState != 0u)
                            ShowEmptySlotDragAccept(slot, sellDragState);
                    }
                }
                vendorSellScrollEl?.SyncScrollbar(vendorSellScroll);
            }

            // retail: VendorItemsUI::UpdateItemsUI shows the selected object only while it is in the list
            var selStock = Vendor.SelectedStock;
            if (selStock != null && (selStock.ObjectId != selectedItemObjectId || !filteredStock.Exists(f => f.StockIndex == Vendor.SelectedStockIndex)))
                selStock = null;
            var amount = selStock != null ? VendorBuyAmount(selStock) : 0;
            var cost = selStock != null ? VendorState.ComputeVendorSellPrice(Vendor.SellRate, selStock.UnitValue, amount, selStock.IsTradeNote) : 0;
            if (vendorSelectedNameEl != null)
                vendorSelectedNameEl.Text = selStock == null ? string.Empty : amount > 1 ? $"{amount} {selStock.PluralName}" : selStock.Name;
            if (vendorSelectedCostEl != null)
                vendorSelectedCostEl.Text = selStock == null ? string.Empty
                    : Vendor.UsesAlternateCurrency
                        ? $"This item costs {cost} {currencyLabel}. You have {Vendor.AvailableMoney} {currencyLabel}."
                        : $"{(amount <= 1 ? "costs" : "cost")} {WithCommas(cost)}p (you have {WithCommas(Vendor.PlayerPyreals)}p)";
            SyncButtonEnabled(vendorBuyNowBtn, selStock != null);
            SyncButtonEnabled(vendorAddToBuyBtn, selStock != null);

            var hasSelBuy = SelectedBuyEntry != null;
            SyncButtonEnabled(vendorBuyItemBtn, hasSelBuy);
            SyncButtonEnabled(vendorBuyAllBtn, Vendor.BuyBasket.Count > 0);
            SyncButtonEnabled(vendorBuyClearItemBtn, hasSelBuy);
            SyncButtonEnabled(vendorBuyClearListBtn, Vendor.BuyBasket.Count > 0);

            var hasSelSell = Vendor.SelectedSellIndex >= 0 && Vendor.SelectedSellIndex < Vendor.SellBasket.Count;
            SyncButtonEnabled(vendorSellItemBtn, hasSelSell);
            SyncButtonEnabled(vendorSellAllBtn, Vendor.SellBasket.Count > 0);
            SyncButtonEnabled(vendorSellClearItemBtn, hasSelSell);
            SyncButtonEnabled(vendorSellClearListBtn, Vendor.SellBasket.Count > 0);

            var buyCount = 0;
            foreach (var b in Vendor.BuyBasket)
                buyCount += b.Count;
            var buyTotal = Vendor.GetBuyBasketTotal();
            var items = buyCount == 1 ? "item" : "items";
            if (vendorBuyTotalEl != null)
                vendorBuyTotalEl.Text = Vendor.UsesAlternateCurrency
                    ? $"Buying {buyCount} {items} worth {buyTotal} {currencyLabel}."
                    : $"Buying {buyCount} {items} worth {WithCommas(buyTotal)}p";
            if (vendorBuyPurseEl != null)
                vendorBuyPurseEl.Text = Vendor.UsesAlternateCurrency
                    ? $"You have {Vendor.AvailableMoney} {currencyLabel}."
                    : $"You have {WithCommas(Vendor.PlayerPyreals)}p";

            var sellCount = 0;
            foreach (var s in Vendor.SellBasket)
                sellCount += s.Count;
            var sellTotal = Vendor.GetSellBasketTotal();
            if (vendorSellTotalEl != null)
                vendorSellTotalEl.Text = $"Selling {sellCount} {(sellCount == 1 ? "item" : "items")} worth {WithCommas(sellTotal)}p";
            if (vendorSellPurseEl != null)
                vendorSellPurseEl.Text = $"You have {WithCommas(Vendor.PlayerPyreals)}p";
        }

        private void DrawVendorStockListFallback(UiElement el, UiDrawList list, UiRect clip)
        {
            const int Slot = 32;
            const int Step = 34;
            var filtered = Vendor.GetFilteredStockItems();
            var x = el.Bounds.X + 2;
            var y = el.Bounds.Y + Math.Max(0, (el.Bounds.Height - Slot) / 2);
            var font = currentFontResolver?.Invoke(DefaultFontId);
            for (var i = 0; i < filtered.Count; i++)
            {
                if (x + Slot > el.Bounds.Right)
                    break;
                var (item, stockIdx) = filtered[i];
                var dest = new UiRect(x, y, Slot, Slot);
                var texId = ResolveIcon(item.Icon);
                if (texId != 0)
                    list.AddImage(texId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                else
                    list.AddSolid(dest, new UiColor(42, 46, 56, 220), clip);
                if (item.StockAmount > 1 && font != null)
                    font.EmitText(list, item.StockAmount.ToString(), dest.X + 2, dest.Bottom - font.LineHeight, Slot, UiColor.White, UiColor.Black, clip, oneLine: true);
                if (stockIdx == Vendor.SelectedStockIndex)
                    list.AddImage(SelectionBorderTextureId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                var clipped = dest.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleVendorStockSlots.Add((null, clipped, stockIdx));
                x += Step;
            }
        }

        private void DrawVendorBuyListFallback(UiElement el, UiDrawList list, UiRect clip) =>
            DrawVendorBasketListFallback(Vendor.BuyBasket, BuyListIcons(), Vendor.SelectedBuyIndex, visibleVendorBuySlots, el, list, clip);

        private void DrawVendorSellListFallback(UiElement el, UiDrawList list, UiRect clip) =>
            DrawVendorBasketListFallback(Vendor.SellBasket, Vendor.SellBasket, Vendor.SelectedSellIndex, visibleVendorSellSlots, el, list, clip);

        private void DrawVendorBasketListFallback(
            List<VendorBasketEntry> basket,
            List<VendorBasketEntry> icons,
            int selectedIndex,
            List<(UiElement Slot, UiRect FallbackRect, int Index)> hits,
            UiElement el,
            UiDrawList list,
            UiRect clip)
        {
            const int Slot = 32;
            const int Step = 34;
            var x = el.Bounds.X + 2;
            var y = el.Bounds.Y + Math.Max(0, (el.Bounds.Height - Slot) / 2);
            var font = currentFontResolver?.Invoke(DefaultFontId);
            for (var i = 0; i < icons.Count; i++)
            {
                if (x + Slot > el.Bounds.Right)
                    break;
                var item = icons[i];
                var index = basket.IndexOf(item);
                var dest = new UiRect(x, y, Slot, Slot);
                var texId = ResolveIcon(item.Icon);
                if (texId != 0)
                    list.AddImage(texId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                else
                    list.AddSolid(dest, new UiColor(42, 46, 56, 220), clip);
                if (item.Count > 1 && font != null && (item.IsStackable || icons == basket))
                    font.EmitText(list, item.Count.ToString(), dest.X + 2, dest.Bottom - font.LineHeight, Slot, UiColor.White, UiColor.Black, clip, oneLine: true);
                if (index == selectedIndex)
                    list.AddImage(SelectionBorderTextureId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                var clipped = dest.Intersect(clip);
                if (!clipped.IsEmpty)
                    hits.Add((null, clipped, index));
                x += Step;
            }
        }

        // Retail Vendor panel (<ENVP> -> 0x10000062).
        private const uint VendorPageId = 0x10000062u;

        private const uint VendorTabItemsId = 0x100000B9u;
        private const uint VendorTabBuyingId = 0x100000BAu;
        private const uint VendorTabSellingId = 0x100000BBu;
        private const uint VendorPageItemsId = 0x100000BCu;
        private const uint VendorStockListId = 0x100000BDu;
        private const uint VendorStockScrollId = 0x100000BEu;
        private const uint VendorCategoryMenuId = 0x100000BFu;
        private const uint VendorCategoryDisplayId = 0x1000034Du;
        private const uint VendorSelectedNameId = 0x100000C0u;
        private const uint VendorSelectedCostId = 0x100000C1u;
        private const uint VendorBuyNowBtnId = 0x100000C2u;
        private const uint VendorAddToBuyBtnId = 0x100000C3u;
        private const uint VendorPageBuyingId = 0x100000C4u;
        private const uint VendorBuyListId = 0x100000C5u;
        private const uint VendorBuyScrollId = 0x100000C6u;
        private const uint VendorBuyTotalId = 0x100000C7u;
        private const uint VendorBuyPurseId = 0x100000C8u;
        private const uint VendorBuyItemBtnId = 0x100000C9u;
        private const uint VendorBuyAllBtnId = 0x100000CAu;
        private const uint VendorBuyClearItemBtnId = 0x100000CBu;
        private const uint VendorBuyClearListBtnId = 0x100000CCu;
        private const uint VendorPageSellingId = 0x100000CDu;
        private const uint VendorSellListId = 0x100000CEu;
        private const uint VendorSellScrollId = 0x100000CFu;
        private const uint VendorSellTotalId = 0x100000D0u;
        private const uint VendorSellPurseId = 0x100000D1u;
        private const uint VendorSellItemBtnId = 0x100000D2u;
        private const uint VendorSellAllBtnId = 0x100000D3u;
        private const uint VendorSellClearItemBtnId = 0x100000D4u;
        private const uint VendorSellClearListBtnId = 0x100000D5u;
        private const uint VendorCloseBtnId = 0x100000D6u;

        // Retail Secure Trade (<ENVP> -> 0x1000005F / standalone 0x2100000D root 0x1000007A).
        private const uint SecureTradePageId = 0x1000005Fu;

        private const uint TradeRootId = 0x1000007Au;
        private const uint TradePartnerNameId = 0x1000007Eu;
        private const uint TradePartnerIndicatorId = 0x1000007Fu;
        private const uint TradePartnerTotalId = 0x10000080u;
        private const uint TradePartnerListId = 0x10000081u;
        private const uint TradePartnerScrollId = 0x10000082u;
        private const uint TradeAcceptButtonId = 0x10000086u;
        private const uint TradeSelfTotalId = 0x10000087u;
        private const uint TradeSelfListId = 0x10000088u;
        private const uint TradeSelfScrollId = 0x10000089u;
        private const uint TradeClearAllId = 0x1000008Au;
        private const uint TradeCloseId = 0x1000008Bu;

        private readonly List<(UiElement Slot, UiRect FallbackRect, int Index)> visibleVendorStockSlots = new List<(UiElement, UiRect, int)>();
        private readonly List<(UiElement Slot, UiRect FallbackRect, int Index)> visibleVendorBuySlots = new List<(UiElement, UiRect, int)>();
        private readonly List<(UiElement Slot, UiRect FallbackRect, int Index)> visibleVendorSellSlots = new List<(UiElement, UiRect, int)>();

        private UiElement vendorPage;
        private UiElement vendorTabItemsBtn;
        private UiElement vendorTabBuyingBtn;
        private UiElement vendorTabSellingBtn;
        private UiElement vendorPageItems;
        private UiElement vendorPageBuying;
        private UiElement vendorPageSelling;
        private UiElement vendorStockListEl;
        private UiElement vendorStockScrollEl;
        private UiElement vendorCategoryMenuEl;
        private UiElement vendorCategoryLabelEl;
        private UiElement vendorSelectedNameEl;
        private UiElement vendorSelectedCostEl;
        private UiElement vendorBuyNowBtn;
        private UiElement vendorAddToBuyBtn;
        private UiElement vendorBuyListEl;
        private UiElement vendorBuyScrollEl;
        private UiElement vendorBuyTotalEl;
        private UiElement vendorBuyPurseEl;
        private UiElement vendorBuyItemBtn;
        private UiElement vendorBuyAllBtn;
        private UiElement vendorBuyClearItemBtn;
        private UiElement vendorBuyClearListBtn;
        private UiElement vendorSellListEl;
        private UiElement vendorSellScrollEl;
        private UiElement vendorSellTotalEl;
        private UiElement vendorSellPurseEl;
        private UiElement vendorSellItemBtn;
        private UiElement vendorSellAllBtn;
        private UiElement vendorSellClearItemBtn;
        private UiElement vendorSellClearListBtn;
        private readonly ScrollState vendorStockScroll = new ScrollState();
        private readonly ScrollState vendorBuyScroll = new ScrollState();
        private readonly ScrollState vendorSellScroll = new ScrollState();
        private uint lastVendorId;
        private UiElement tradePartnerListEl;
        private UiElement tradeSelfListEl;
        private readonly ScrollState tradePartnerScroll = new ScrollState();
        private readonly ScrollState tradeSelfScroll = new ScrollState();

        private UiElement tradePanel;

        private double lastVendorStockClickTime = -10.0;
        private uint lastVendorStockClickId;
        private double lastVendorBuyClickTime = -10.0;
        private uint lastVendorBuyClickId;
        private double lastVendorSellClickTime = -10.0;
        private uint lastVendorSellClickId;

        public VendorState Vendor { get; } = new VendorState();
        public SecureTradeState Trade { get; } = new SecureTradeState();

        public Action<uint, IReadOnlyList<(uint ObjectId, int Count)>> VendorBuyRequested { get; set; }
        public Action<uint, IReadOnlyList<(uint ObjectId, int Count)>> VendorSellRequested { get; set; }
        public Action VendorClosed { get; set; }

        public Action<bool> TradeAcceptToggled { get; set; }
        public Action TradeResetRequested { get; set; }
        public Action TradeCloseRequested { get; set; }

        private void MountStandaloneTrade()
        {
            // Fallback standalone Secure Trade panel 0x2100000D (root 0x1000007A) when <ENVP> did not provide 0x1000005F.
            if (tradePanel == null)
            {
                var trade = UiElement.FromLayoutElement(LayoutSecureTrade, TradeRootId);
                if (trade != null)
                {
                    tradePanel = trade;
                    trade.AuthoredX = 180;
                    trade.AuthoredY = 120;
                    trade.LeftEdge = 3;
                    trade.TopEdge = 3;
                    trade.RightEdge = 3;
                    trade.BottomEdge = 3;
                    trade.ZLevel = 5;
                    trade.Draggable = true;
                    trade.Visible = Trade.Visible;
                    BindTradeElements(trade);
                    root.AddChild(trade);
                }
            }
        }

        private bool HandleVendorListMouseDown(int x, int y)
        {
            // Vendor stock / buy / sell list clicks & retail double-click buy/remove inside <ENVP> -> 0x10000062.
            if (envPanel != null && envPanel.Visible && vendorPage != null && vendorPage.Visible && envPanel.Bounds.Contains(x, y))
            {
                if (Vendor.ActiveTab == 0)
                    foreach (var (slot, fallbackRect, idx) in visibleVendorStockSlots)
                        if (HitSlotOrRect(slot, fallbackRect, x, y, out _))
                        {
                            BlurTextInputs();
                            SelectVendorStock(idx);
                            if (idx >= 0 && idx < Vendor.StockItems.Count)
                            {
                                var stockId = Vendor.StockItems[idx].ObjectId;
                                var isDouble = hudElapsedSeconds - lastVendorStockClickTime <= InputSettings.DoubleClickSeconds && lastVendorStockClickId == stockId;
                                lastVendorStockClickTime = isDouble ? -10.0 : hudElapsedSeconds;
                                lastVendorStockClickId = stockId;
                                if (isDouble)
                                    ExecuteVendorBuySelectedStock();
                            }
                            return true;
                        }
                if (Vendor.ActiveTab == 1)
                    foreach (var (slot, fallbackRect, idx) in visibleVendorBuySlots)
                        if (HitSlotOrRect(slot, fallbackRect, x, y, out _))
                        {
                            BlurTextInputs();
                            Vendor.SelectedBuyIndex = idx;
                            if (idx >= 0 && idx < Vendor.BuyBasket.Count)
                            {
                                var entry = Vendor.BuyBasket[idx];
                                var isDouble = hudElapsedSeconds - lastVendorBuyClickTime <= InputSettings.DoubleClickSeconds && lastVendorBuyClickId == entry.ObjectId;
                                lastVendorBuyClickTime = isDouble ? -10.0 : hudElapsedSeconds;
                                lastVendorBuyClickId = entry.ObjectId;
                                if (isDouble)
                                {
                                    if (entry.Count > 1)
                                        entry.Count--;
                                    else
                                        ClearSelectedBuyBasketItem();
                                    AddChatMessage($"Removing {entry.Name} from shopping list", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                                }
                            }
                            return true;
                        }
                if (Vendor.ActiveTab == 2)
                    foreach (var (slot, fallbackRect, idx) in visibleVendorSellSlots)
                        if (HitSlotOrRect(slot, fallbackRect, x, y, out _))
                        {
                            BlurTextInputs();
                            Vendor.SelectedSellIndex = idx;
                            if (idx >= 0 && idx < Vendor.SellBasket.Count)
                            {
                                var entry = Vendor.SellBasket[idx];
                                var isDouble = hudElapsedSeconds - lastVendorSellClickTime <= InputSettings.DoubleClickSeconds && lastVendorSellClickId == entry.ObjectId;
                                lastVendorSellClickTime = isDouble ? -10.0 : hudElapsedSeconds;
                                lastVendorSellClickId = entry.ObjectId;
                                if (isDouble)
                                {
                                    ClearSelectedSellBasketItem();
                                    AddChatMessage($"Removing {entry.Name} from shopping list", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                                }
                                else
                                {
                                    var dragItem = new HudItemEntry { ObjectId = entry.ObjectId, Name = entry.Name, Icon = entry.Icon, StackCount = entry.Count };
                                    pendingItemDrag = new PendingItemDrag(
                                        new HudItemDragPayload(dragItem, HudItemDragSource.VendorSell, 0, idx, EquipMask.None, 0),
                                        x,
                                        y);
                                }
                            }
                            return true;
                        }
            }
            return false;
        }

        private bool HandleVendorListRightClick(int x, int y)
        {
            if (Vendor.IsOpen && vendorPage != null && vendorPage.Visible && vendorPage.Bounds.Contains(x, y))
            {
                if (Vendor.ActiveTab == 0)
                    foreach (var (slot, fallbackRect, idx) in visibleVendorStockSlots)
                        if (HitSlotOrRect(slot, fallbackRect, x, y, out _) && idx >= 0 && idx < Vendor.StockItems.Count)
                        {
                            var st = Vendor.StockItems[idx];
                            ItemRightClicked?.Invoke(new HudItemEntry { ObjectId = st.ObjectId, Name = st.Name, Icon = st.Icon, StackCount = st.StackSize });
                            return true;
                        }
                if (Vendor.ActiveTab == 1)
                    foreach (var (slot, fallbackRect, idx) in visibleVendorBuySlots)
                        if (HitSlotOrRect(slot, fallbackRect, x, y, out _) && idx >= 0 && idx < Vendor.BuyBasket.Count)
                        {
                            var b = Vendor.BuyBasket[idx];
                            ItemRightClicked?.Invoke(new HudItemEntry { ObjectId = b.ObjectId, Name = b.Name, Icon = b.Icon, StackCount = b.Count });
                            return true;
                        }
                if (Vendor.ActiveTab == 2)
                    foreach (var (slot, fallbackRect, idx) in visibleVendorSellSlots)
                        if (HitSlotOrRect(slot, fallbackRect, x, y, out _) && idx >= 0 && idx < Vendor.SellBasket.Count)
                        {
                            var s = Vendor.SellBasket[idx];
                            ItemRightClicked?.Invoke(new HudItemEntry { ObjectId = s.ObjectId, Name = s.Name, Icon = s.Icon, StackCount = s.Count });
                            return true;
                        }
            }
            return false;
        }

        private bool HandleTradeListRightClick(int x, int y)
        {
            if (Trade.Visible && tradePanel != null && tradePanel.Visible && tradePanel.Bounds.Contains(x, y))
            {
                if (TryHitTradeListItem(tradePartnerListEl, Trade.PartnerItems, x, y, out var partnerItem))
                {
                    ItemRightClicked?.Invoke(partnerItem);
                    return true;
                }
                if (TryHitTradeListItem(tradeSelfListEl, Trade.SelfItems, x, y, out var selfItem))
                {
                    ItemRightClicked?.Invoke(selfItem);
                    return true;
                }
            }
            return false;
        }
    }
}
