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
                entries.Add(new DropdownEntry(filters[i].Name, string.Empty, i, filters[i].Mask == Vendor.ActiveCategoryMask));

            OpenDropdown(new ActiveDropdownState
            {
                Anchor = vendorCategoryMenuEl,
                Entries = entries,
                OnSelected = idx =>
                {
                    if (idx < 0 || idx >= filters.Count)
                        return;
                    Vendor.SetCategoryFilter(filters[idx].Mask, filters[idx].Name);
                    vendorStockScroll = 0;
                    SelectFirstVendorStock();
                },
                RowHeight = 18,
                MaxVisibleRows = 6,
                RowBgTextureId = 0x060012B3u,
                RowSelectedBgTextureId = 0x060012B4u,
                BgColor = new UiColor(20, 42, 22, 245),
                HoverBgColor = new UiColor(44, 88, 48, 245),
                BorderColor = new UiColor(156, 138, 86, 255),
                TextColor = UiColor.White,
                OutlineColor = UiColor.Black,
                FontId = vendorCategoryLabelEl?.FontId is > 0 ? vendorCategoryLabelEl.FontId : DefaultFontId
            });
        }

        private static bool TryHitTradeListItem(UiElement listEl, IReadOnlyList<HudItemEntry> items, int x, int y, out HudItemEntry hit)
        {
            hit = null;
            if (listEl == null || !listEl.Visible || !listEl.Bounds.Contains(x, y) || items == null || items.Count == 0)
                return false;

            if (listEl.Children.Count > 0)
            {
                for (var i = 0; i < listEl.Children.Count && i < items.Count; i++)
                    if (listEl.Children[i].Visible && listEl.Children[i].Bounds.Contains(x, y))
                    {
                        hit = items[i];
                        return true;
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
                return slot.Visible && rect.Contains(x, y);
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
                vendorStockListEl.Scrolled = (_, delta) => ScrollVendorStock(delta);
            }
            vendorStockScrollEl = page.FindById(VendorStockScrollId);
            BindHorizScrollbarArrows(vendorStockScrollEl, () => ScrollVendorStock(1), () => ScrollVendorStock(-1));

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
                vendorBuyListEl.Scrolled = (_, delta) => ScrollVendorBuy(delta);
            }
            vendorBuyScrollEl = page.FindById(VendorBuyScrollId);
            BindHorizScrollbarArrows(vendorBuyScrollEl, () => ScrollVendorBuy(1), () => ScrollVendorBuy(-1));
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
                vendorSellListEl.Scrolled = (_, delta) => ScrollVendorSell(delta);
            }
            vendorSellScrollEl = page.FindById(VendorSellScrollId);
            BindHorizScrollbarArrows(vendorSellScrollEl, () => ScrollVendorSell(1), () => ScrollVendorSell(-1));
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

        private static void BindHorizScrollbarArrows(UiElement scrollEl, Action scrollLeft, Action scrollRight)
        {
            if (scrollEl == null)
                return;

            var decId = scrollEl.ScrollbarDecButtonId != 0 ? scrollEl.ScrollbarDecButtonId : HorizScrollLeftBtnId;
            var incId = scrollEl.ScrollbarIncButtonId != 0 ? scrollEl.ScrollbarIncButtonId : HorizScrollRightBtnId;
            var leftBtn = scrollEl.FindById(decId);
            if (leftBtn != null)
                leftBtn.Clicked = _ => scrollLeft();
            var rightBtn = scrollEl.FindById(incId);
            if (rightBtn != null)
                rightBtn.Clicked = _ => scrollRight();
        }

        private void ScrollVendorStock(int delta)
        {
            var count = Vendor.GetFilteredStockItems().Count;
            var visible = vendorStockListEl != null && vendorStockListEl.Children.Count > 0 ? vendorStockListEl.Children.Count : 1;
            vendorStockScroll = Math.Clamp(vendorStockScroll - delta, 0, Math.Max(0, count - visible));
        }

        private void ScrollVendorBuy(int delta)
        {
            var visible = vendorBuyListEl != null && vendorBuyListEl.Children.Count > 0 ? vendorBuyListEl.Children.Count : 1;
            vendorBuyScroll = Math.Clamp(vendorBuyScroll - delta, 0, Math.Max(0, BuyListIcons().Count - visible));
        }

        private void ScrollVendorSell(int delta)
        {
            var visible = vendorSellListEl != null && vendorSellListEl.Children.Count > 0 ? vendorSellListEl.Children.Count : 1;
            vendorSellScroll = Math.Clamp(vendorSellScroll - delta, 0, Math.Max(0, Vendor.SellBasket.Count - visible));
        }

        private void BindTradeElements(UiElement trade)
        {
            tradePartnerListEl = trade.FindById(TradePartnerListId);
            if (tradePartnerListEl != null && tradePartnerListEl.Children.Count == 0)
                tradePartnerListEl.CustomDraw = (el, list, clip) => DrawItemStrip(Trade.PartnerItems, el, list, clip);
            tradeSelfListEl = trade.FindById(TradeSelfListId);
            if (tradeSelfListEl != null && tradeSelfListEl.Children.Count == 0)
                tradeSelfListEl.CustomDraw = (el, list, clip) => DrawItemStrip(Trade.SelfItems, el, list, clip);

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
                return;

            var partnerName = tradePanel.FindById(TradePartnerNameId);
            if (partnerName != null)
                partnerName.Text = Trade.PartnerName;
            var partnerTotal = tradePanel.FindById(TradePartnerTotalId);
            if (partnerTotal != null)
                partnerTotal.Text = $"Total Items: {Trade.PartnerItems.Count}";
            var selfTotal = tradePanel.FindById(TradeSelfTotalId);
            if (selfTotal != null)
                selfTotal.Text = $"Total Items: {Trade.SelfItems.Count}";
            var acceptBtn = tradePanel.FindById(TradeAcceptButtonId);
            if (acceptBtn != null && !ReferenceEquals(pressedElement, acceptBtn))
                acceptBtn.SetState(Trade.TradeButtonState);
            tradePanel.FindById(TradePartnerIndicatorId)?.SetState(Trade.PartnerIndicatorState);

            PopulateTradeSlots(tradePartnerListEl, Trade.PartnerItems, isSelfList: false);
            PopulateTradeSlots(tradeSelfListEl, Trade.SelfItems, isSelfList: true);
        }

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

        private void PopulateTradeSlots(UiElement listEl, List<HudItemEntry> items, bool isSelfList)
        {
            if (listEl == null || listEl.Children.Count == 0)
                return;

            var draggingOverSelf = isSelfList && activeItemDrag.HasValue && listEl.Visible && listEl.Bounds.Contains(lastMouseX, lastMouseY);
            var dragState = draggingOverSelf
                ? (IsDraggedItemAcceptableForTrade(activeItemDrag.Value) ? UiElement.DragAcceptStateAccept : UiElement.DragAcceptStateRefuse)
                : 0u;

            for (var s = 0; s < listEl.Children.Count; s++)
            {
                var slot = listEl.Children[s];
                var hoverSlot = draggingOverSelf && slot.Visible && slot.Bounds.Contains(lastMouseX, lastMouseY);
                if (s < items.Count)
                {
                    var item = items[s];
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
                Vendor.SetCategoryFilter(0u, "All Items");
                vendorStockScroll = 0;
                vendorBuyScroll = 0;
                vendorSellScroll = 0;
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
                vendorCategoryLabelEl.Text = Vendor.ActiveCategoryName;

            var currencyLabel = Vendor.UsesAlternateCurrency && !string.IsNullOrEmpty(Vendor.CurrencyName) ? Vendor.CurrencyName : "pyreals";
            var filteredStock = Vendor.GetFilteredStockItems();
            if (vendorStockListEl != null && vendorStockListEl.Children.Count > 0)
            {
                var slotCount = vendorStockListEl.Children.Count;
                vendorStockScroll = Math.Clamp(vendorStockScroll, 0, Math.Max(0, filteredStock.Count - slotCount));
                for (var s = 0; s < slotCount; s++)
                {
                    var slot = vendorStockListEl.Children[s];
                    var idx = vendorStockScroll + s;
                    if (idx < filteredStock.Count)
                    {
                        var (item, stockIdx) = filteredStock[idx];
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(item.Icon),
                            selected: stockIdx == Vendor.SelectedStockIndex,
                            stackCount: item.StockAmount > 1 ? item.StockAmount : 0,
                            tooltip: item.Name);
                        if (Vendor.ActiveTab == 0)
                            visibleVendorStockSlots.Add((slot, default, stockIdx));
                    }
                    else
                        UiElement.ResetItemSlotEmpty(slot);
                }
                SyncHorizScrollbar(vendorStockScrollEl, vendorStockScroll, slotCount, filteredStock.Count);
            }

            if (vendorBuyListEl != null && vendorBuyListEl.Children.Count > 0)
            {
                var slotCount = vendorBuyListEl.Children.Count;
                var icons = BuyListIcons();
                vendorBuyScroll = Math.Clamp(vendorBuyScroll, 0, Math.Max(0, icons.Count - slotCount));
                for (var s = 0; s < slotCount; s++)
                {
                    var slot = vendorBuyListEl.Children[s];
                    var idx = vendorBuyScroll + s;
                    if (idx < icons.Count)
                    {
                        var entry = icons[idx];
                        var entryIndex = Vendor.BuyBasket.IndexOf(entry);
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(entry.Icon),
                            selected: entryIndex == Vendor.SelectedBuyIndex,
                            stackCount: entry.IsStackable ? entry.Count : 0,
                            tooltip: entry.IsStackable && entry.Count > 1 ? $"{entry.Name} ({entry.Count})" : entry.Name);
                        if (Vendor.ActiveTab == 1)
                            visibleVendorBuySlots.Add((slot, default, entryIndex));
                    }
                    else
                        UiElement.ResetItemSlotEmpty(slot);
                }
                SyncHorizScrollbar(vendorBuyScrollEl, vendorBuyScroll, slotCount, icons.Count);
            }

            if (vendorSellListEl != null && vendorSellListEl.Children.Count > 0)
            {
                var slotCount = vendorSellListEl.Children.Count;
                vendorSellScroll = Math.Clamp(vendorSellScroll, 0, Math.Max(0, Vendor.SellBasket.Count - slotCount));
                var draggingOverSell = Vendor.ActiveTab == 2 && activeItemDrag.HasValue && vendorSellListEl.Visible && vendorSellListEl.Bounds.Contains(lastMouseX, lastMouseY);
                var sellDragState = draggingOverSell
                    ? (IsDraggedItemAcceptableForVendorSell(activeItemDrag.Value) ? UiElement.DragAcceptStateAccept : UiElement.DragAcceptStateRefuse)
                    : 0u;
                for (var s = 0; s < slotCount; s++)
                {
                    var slot = vendorSellListEl.Children[s];
                    var idx = vendorSellScroll + s;
                    var hoverSlot = draggingOverSell && slot.Visible && slot.Bounds.Contains(lastMouseX, lastMouseY);
                    if (idx < Vendor.SellBasket.Count)
                    {
                        var entry = Vendor.SellBasket[idx];
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(entry.Icon),
                            selected: idx == Vendor.SelectedSellIndex,
                            stackCount: entry.Count,
                            dragAcceptState: hoverSlot ? sellDragState : 0u,
                            tooltip: entry.Count > 1 ? $"{entry.Name} ({entry.Count})" : entry.Name);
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
                SyncHorizScrollbar(vendorSellScrollEl, vendorSellScroll, slotCount, Vendor.SellBasket.Count);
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

        private static void SyncHorizScrollbar(UiElement scrollEl, int scrollOffset, int visibleCount, int totalCount)
        {
            if (scrollEl == null)
                return;

            var overflow = totalCount > visibleCount && visibleCount > 0;
            scrollEl.Visible = overflow;
            if (!overflow)
                return;

            var thumb = scrollEl.FindById(ScrollThumbId);
            if (thumb == null)
                return;

            var decId = scrollEl.ScrollbarDecButtonId != 0 ? scrollEl.ScrollbarDecButtonId : HorizScrollLeftBtnId;
            var incId = scrollEl.ScrollbarIncButtonId != 0 ? scrollEl.ScrollbarIncButtonId : HorizScrollRightBtnId;
            var leftBtn = scrollEl.FindById(decId);
            var rightBtn = scrollEl.FindById(incId);
            var leftW = leftBtn?.AuthoredWidth ?? 16;
            var rightW = rightBtn?.AuthoredWidth ?? 16;
            var trackW = Math.Max(0, scrollEl.AuthoredWidth - leftW - rightW);
            if (trackW <= 0)
            {
                thumb.Visible = false;
                return;
            }
            thumb.Visible = true;
            var minThumb = Math.Min(16, trackW);
            var thumbW = Math.Clamp((int)MathF.Round(trackW * (visibleCount / (float)totalCount)), minThumb, trackW);
            var maxScroll = Math.Max(1, totalCount - visibleCount);
            var frac = Math.Clamp(scrollOffset / (float)maxScroll, 0f, 1f);
            thumb.ResizeAuthored(thumbW, thumb.AuthoredHeight);
            thumb.AuthoredX = leftW + (int)MathF.Round((trackW - thumbW) * frac);
        }

        private void DrawVendorStockListFallback(UiElement el, UiDrawList list, UiRect clip)
        {
            const int Slot = 32;
            const int Step = 34;
            var filtered = Vendor.GetFilteredStockItems();
            var start = Math.Clamp(vendorStockScroll, 0, Math.Max(0, filtered.Count - 1));
            var x = el.Bounds.X + 2;
            var y = el.Bounds.Y + Math.Max(0, (el.Bounds.Height - Slot) / 2);
            var font = currentFontResolver?.Invoke(DefaultFontId);
            for (var i = start; i < filtered.Count; i++)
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
            DrawVendorBasketListFallback(Vendor.BuyBasket, BuyListIcons(), Vendor.SelectedBuyIndex, vendorBuyScroll, visibleVendorBuySlots, el, list, clip);

        private void DrawVendorSellListFallback(UiElement el, UiDrawList list, UiRect clip) =>
            DrawVendorBasketListFallback(Vendor.SellBasket, Vendor.SellBasket, Vendor.SelectedSellIndex, vendorSellScroll, visibleVendorSellSlots, el, list, clip);

        private void DrawVendorBasketListFallback(
            List<VendorBasketEntry> basket,
            List<VendorBasketEntry> icons,
            int selectedIndex,
            int scroll,
            List<(UiElement Slot, UiRect FallbackRect, int Index)> hits,
            UiElement el,
            UiDrawList list,
            UiRect clip)
        {
            const int Slot = 32;
            const int Step = 34;
            var start = Math.Clamp(scroll, 0, Math.Max(0, icons.Count - 1));
            var x = el.Bounds.X + 2;
            var y = el.Bounds.Y + Math.Max(0, (el.Bounds.Height - Slot) / 2);
            var font = currentFontResolver?.Invoke(DefaultFontId);
            for (var i = start; i < icons.Count; i++)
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
    }
}
