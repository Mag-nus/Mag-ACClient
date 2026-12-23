using System;
using System.Collections.Generic;

using ACE.Entity.Enum;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        public void SetInventoryItems(IEnumerable<HudItemEntry> items)
        {
            inventoryItems.Clear();
            inventoryItems.AddRange(items);
            invScrollRow = ClampGridScrollRow(invScrollRow, GetActiveInventoryItems().Count, invItemGridEl);
        }

        public void SetInventoryContents(
            uint mainPackId,
            IEnumerable<HudItemEntry> mainItems,
            IEnumerable<HudItemEntry> packs,
            IReadOnlyDictionary<uint, IReadOnlyList<HudItemEntry>> packContents)
        {
            MainPackId = mainPackId;
            inventoryItems.Clear();
            if (mainItems != null)
                inventoryItems.AddRange(mainItems);

            sidePacks.Clear();
            if (packs != null)
                sidePacks.AddRange(packs);

            sidePackContents.Clear();
            if (packContents != null)
                foreach (var (packId, list) in packContents)
                    sidePackContents[packId] = new List<HudItemEntry>(list);

            if (ActiveInventoryContainerId != 0 && ActiveInventoryContainerId != MainPackId && !sidePackContents.ContainsKey(ActiveInventoryContainerId))
                ActiveInventoryContainerId = MainPackId;

            invScrollRow = ClampGridScrollRow(invScrollRow, GetActiveInventoryItems().Count, invItemGridEl);
        }

        public void SelectInventoryContainer(uint containerId)
        {
            if (containerId == 0 || containerId == MainPackId)
                ActiveInventoryContainerId = MainPackId;
            else if (sidePackContents.ContainsKey(containerId) || sidePacks.Exists(p => p.ObjectId == containerId))
                ActiveInventoryContainerId = containerId;
            else
                return;

            invScrollRow = 0;
        }

        public void SetEquippedItems(IEnumerable<HudItemEntry> items)
        {
            equippedItems.Clear();
            equippedItemList.Clear();
            foreach (var item in items)
                if (item != null && item.EquipSlot != EquipMask.None)
                {
                    equippedItemList.Add(item);
                    equippedItems[item.EquipSlot] = item;
                }
        }

        public void SetGroundContainer(
            uint rootContainerId,
            HudItemEntry rootItem,
            uint activeContainerId,
            IEnumerable<HudItemEntry> subContainers,
            IEnumerable<HudItemEntry> items)
        {
            var changedContainer = GroundContainer.RootContainerId != rootContainerId || GroundContainer.ActiveContainerId != activeContainerId;
            GroundContainer.RootContainerId = rootContainerId;
            GroundContainer.RootContainer = rootItem;
            GroundContainer.ActiveContainerId = activeContainerId != 0 ? activeContainerId : rootContainerId;
            GroundContainer.SubContainers.Clear();
            if (subContainers != null)
                GroundContainer.SubContainers.AddRange(subContainers);
            GroundContainer.Items.Clear();
            if (items != null)
                GroundContainer.Items.AddRange(items);
            if (changedContainer)
                groundScrollRow = 0;
            else
                groundScrollRow = ClampGridScrollRow(groundScrollRow, GroundContainer.Items.Count, groundItemsEl);
        }

        public void CloseGroundContainer(bool notify = false)
        {
            var closedId = GroundContainer.RootContainerId;
            GroundContainer.Clear();
            groundScrollRow = 0;
            if (envPanel != null)
                envPanel.Visible = false;
            if (notify && closedId != 0)
                GroundContainerClosed?.Invoke(closedId);
        }

        public void SetToolbarShortcuts(IEnumerable<HudShortcutEntry> shortcuts)
        {
            Array.Clear(toolbarShortcuts);
            if (shortcuts == null)
                return;

            foreach (var entry in shortcuts)
                if (entry != null && entry.SlotIndex >= 0 && entry.SlotIndex < toolbarShortcuts.Length)
                    toolbarShortcuts[entry.SlotIndex] = entry;
        }

        public void ActivateShortcut(int slotIndex, bool use = true)
        {
            if (slotIndex < 0 || slotIndex >= toolbarShortcuts.Length)
                return;
            if (toolbarShortcuts[slotIndex] != null)
                ShortcutActivated?.Invoke(slotIndex, use);
            else
                // retail: gmToolbarUI::UseShortcut ends the target mode on an empty slot too
                CancelUseTargetMode();
        }

        public void SetSelectedItemDetails(uint objectId, int stackCount, float? manaFraction = null, bool updateManaFraction = true)
        {
            var changedItem = selectedItemObjectId != objectId;
            var clampedCount = Math.Max(0, stackCount);
            var changedStack = SelectedItemStackCount != clampedCount;
            selectedItemObjectId = objectId;
            SelectedItemStackCount = clampedCount;
            if (updateManaFraction || changedItem)
                TargetItemManaFraction = manaFraction;
            if (SelectedItemStackCount < 2)
            {
                SelectedStackSplitAmount = 1;
                StackSplitFocused = false;
            }
            else if (changedItem || changedStack || SelectedStackSplitAmount < 1 || SelectedStackSplitAmount > SelectedItemStackCount)
            {
                SelectedStackSplitAmount = SelectedItemStackCount;
                if (changedItem)
                    StackSplitFocused = false;
            }
        }

        public void BeginWorldItemDrag(HudItemEntry item, int splitAmount = 0)
        {
            if (item == null || HasActiveConfirmation)
                return;

            useTargetState = null;
            pendingSpellDrag = null;
            activeSpellDrag = null;
            pendingItemDrag = null;
            activeItemDrag = new HudItemDragPayload(
                item,
                HudItemDragSource.World,
                item.ContainerId,
                -1,
                EquipMask.None,
                splitAmount > 0 ? splitAmount : item.StackCount);
        }

        /// <summary>
        /// Which of the ten cooldown overlays an item shows, or 0.
        /// </summary>
        public Func<uint, int> ItemCooldownPhase { get; set; }

        public void BeginUseTargetMode(uint sourceObjectId)
        {
            pendingItemDrag = null;
            activeItemDrag = null;
            useTargetState = new HudUseTargetState(sourceObjectId);
        }

        public void BeginActionTargetMode(HudTargetCursorMode mode)
        {
            if (mode == HudTargetCursorMode.ItemUse)
                return;
            pendingItemDrag = null;
            activeItemDrag = null;
            useTargetState = new HudUseTargetState(0, mode);
        }

        internal void DispatchUseTargetSelection(uint targetObjectId)
        {
            if (!useTargetState.HasValue)
                return;
            var mode = useTargetState.Value.Mode;
            switch (mode)
            {
                case HudTargetCursorMode.UseObject:
                    ActionTargetUseSelected?.Invoke(targetObjectId);
                    break;
                case HudTargetCursorMode.ExamineObject:
                    ActionTargetExamineSelected?.Invoke(targetObjectId);
                    break;
                default:
                    UseTargetSelected?.Invoke(targetObjectId);
                    break;
            }
            CancelUseTargetMode();
        }

        public void CancelUseTargetMode()
        {
            useTargetState = null;
        }

        public void CancelItemDrag()
        {
            pendingItemDrag = null;
            activeItemDrag = null;
            pendingSpellDrag = null;
            activeSpellDrag = null;
            draggingStackSlider = false;
        }

        public void SetShowPaperdollBodySlots(bool show)
        {
            ShowPaperdollBodySlots = show;
            ApplyPaperdollSlotVisibility();
        }

        private void ApplyPaperdollSlotVisibility()
        {
            if (paperdollPanelEl == null)
                return;

            if (paperdollViewportEl != null)
                paperdollViewportEl.Visible = !ShowPaperdollBodySlots;
            if (paperdollDragMaskEl != null)
                paperdollDragMaskEl.Visible = !ShowPaperdollBodySlots;

            foreach (var bodySlotId in PaperdollBodySlotIds)
            {
                var slotEl = paperdollPanelEl.FindById(bodySlotId);
                if (slotEl != null)
                    slotEl.Visible = ShowPaperdollBodySlots;
            }

            for (var i = 0; i < PaperdollAetheriaSlotIds.Length; i++)
            {
                var slotEl = paperdollPanelEl.FindById(PaperdollAetheriaSlotIds[i]);
                if (slotEl != null)
                    slotEl.Visible = (AetheriaSlotsMask & (1 << i)) != 0;
            }

            if (paperdollSlotsCheckboxEl != null)
            {
                var state = ShowPaperdollBodySlots ? UiElement.StateSelected : UiElement.StateNormal;
                if (paperdollSlotsCheckboxEl.HasState(state))
                    paperdollSlotsCheckboxEl.SetState(state);
            }
        }

        public IReadOnlyList<HudItemEntry> GetActiveInventoryItems()
        {
            if (ActiveInventoryContainerId != 0 && ActiveInventoryContainerId != MainPackId && sidePackContents.TryGetValue(ActiveInventoryContainerId, out var packItems))
                return packItems;
            return inventoryItems;
        }

        private void SyncPaperdollDragOverlay()
        {
            if (paperdollDragOverlayEl == null)
                return;

            var show = false;
            var state = PaperdollDragLegalState;
            if (activeItemDrag.HasValue
                && activeItemDrag.Value.Source != HudItemDragSource.ToolbarShortcut
                && activeItemDrag.Value.Item != null
                && paperdollDragMaskEl != null
                && paperdollDragMaskEl.Visible
                && paperdollDragMaskEl.Bounds.Contains(lastMouseX, lastMouseY))
            {
                var payload = activeItemDrag.Value;
                var alreadyWorn = payload.Source == HudItemDragSource.Paperdoll
                    && (payload.SourceEquipMask & PaperdollBodyWearMask) != 0;
                if (!alreadyWorn)
                {
                    show = true;
                    state = (payload.Item.ValidLocations & PaperdollBodyWearMask) != 0
                        ? PaperdollDragLegalState
                        : PaperdollDragIllegalState;
                }
            }

            paperdollDragOverlayEl.Visible = show;
            if (show && paperdollDragOverlayEl.HasState(state) && paperdollDragOverlayEl.StateId != state)
                paperdollDragOverlayEl.SetState(state);
        }

        private int GetActiveInventorySlotCapacity(int itemCount)
        {
            var viewingSidePack = ActiveInventoryContainerId != 0 && ActiveInventoryContainerId != MainPackId;
            if (!viewingSidePack)
                return Math.Max(itemCount, 102);
            var activePack = sidePacks.Find(p => p.ObjectId == ActiveInventoryContainerId);
            var packCap = activePack != null && activePack.ItemsCapacity > 0 ? activePack.ItemsCapacity : 24;
            return Math.Max(itemCount, packCap);
        }

        private const uint PaperdollClickMapAssetEnum = 0x1000000Cu;
        private const EquipMask ArmorOuterLayerMask = EquipMask.ChestArmor | EquipMask.AbdomenArmor | EquipMask.UpperArmArmor | EquipMask.LowerArmArmor | EquipMask.UpperLegArmor | EquipMask.LowerLegArmor;

        private bool paperdollClickMapLoaded;
        private int paperdollClickMapWidth;
        private int paperdollClickMapHeight;
        private byte[] paperdollClickMapRgba;

        private void EnsurePaperdollClickMapLoaded()
        {
            if (paperdollClickMapLoaded)
                return;
            paperdollClickMapLoaded = true;

            var texId = ItemIconComposite.ResolveUiAssetId(PaperdollClickMapAssetEnum);
            if (texId == 0 || ACE.DatLoader.DatManager.PortalDat == null)
                return;

            var tex = TerrainBuilder.ReadTexture(texId);
            if (tex == null || tex.Width <= 0 || tex.Height <= 0 || tex.SourceData == null || tex.SourceData.Length == 0)
                return;

            paperdollClickMapRgba = TextureDecoder.ToRgba(tex);
            paperdollClickMapWidth = tex.Width;
            paperdollClickMapHeight = tex.Height;
        }

        private HudItemEntry PlayerEntry() => MainPackId != 0
            ? new HudItemEntry
            {
                ObjectId = MainPackId,
                Name = string.IsNullOrEmpty(CharacterName) ? "Backpack" : CharacterName,
                Icon = new ItemIconSpec(0, IsPlayer: true),
                IsContainer = true
            }
            : null;

        /// <summary>
        /// Retail gmPaperDollUI::GetPaperDollItemUnderMouse (0x4A4920): samples the clickmap texture (0x25000000 cat 7 key 0x1000000C)
        /// and resolves the outermost worn item covering that body region.
        /// </summary>
        public bool TryPickPaperdollModelItem(int screenX, int screenY, out HudItemEntry item, out EquipMask coverageMask)
        {
            item = null;
            coverageMask = EquipMask.None;
            if (!IsPaperdollViewportActive)
                return false;

            var hitBounds = paperdollDragMaskEl != null && paperdollDragMaskEl.Bounds.Width > 0 && paperdollDragMaskEl.Bounds.Height > 0
                ? paperdollDragMaskEl.Bounds
                : PaperdollViewportRect;
            if (!hitBounds.Contains(screenX, screenY))
                return false;

            EnsurePaperdollClickMapLoaded();
            if (paperdollClickMapRgba == null || paperdollClickMapWidth <= 0 || paperdollClickMapHeight <= 0)
                return false;

            var px = Math.Clamp((int)((screenX - hitBounds.X) * (long)paperdollClickMapWidth / Math.Max(1, hitBounds.Width)), 0, paperdollClickMapWidth - 1);
            var py = Math.Clamp((int)((screenY - hitBounds.Y) * (long)paperdollClickMapHeight / Math.Max(1, hitBounds.Height)), 0, paperdollClickMapHeight - 1);
            var off = (py * paperdollClickMapWidth + px) * 4;
            if (off + 3 >= paperdollClickMapRgba.Length)
                return false;

            coverageMask = MapClickMapColorToCoverage(paperdollClickMapRgba[off], paperdollClickMapRgba[off + 1], paperdollClickMapRgba[off + 2]);
            if (coverageMask == EquipMask.None)
                return false;

            // retail: gmPaperDollUI::GetUpperInvObj gives the player where nothing is worn
            item = FindUpperEquippedForCoverage(coverageMask) ?? PlayerEntry();
            return item != null;
        }

        public static EquipMask MapClickMapColorToCoverage(byte r, byte g, byte b)
        {
            static bool Match(byte cr, byte cg, byte cb, byte tr, byte tg, byte tb) =>
                Math.Abs(cr - tr) <= 16 && Math.Abs(cg - tg) <= 16 && Math.Abs(cb - tb) <= 16;

            if (Match(r, g, b, 0, 0, 255))
                return EquipMask.HeadWear;
            if (Match(r, g, b, 0, 255, 0))
                return EquipMask.ChestWear | EquipMask.ChestArmor;
            if (Match(r, g, b, 255, 0, 0))
                return EquipMask.AbdomenWear | EquipMask.AbdomenArmor;
            if (Match(r, g, b, 0, 255, 255))
                return EquipMask.UpperArmWear | EquipMask.UpperArmArmor;
            if (Match(r, g, b, 255, 0, 255))
                return EquipMask.LowerArmWear | EquipMask.LowerArmArmor;
            if (Match(r, g, b, 255, 255, 0))
                return EquipMask.UpperLegWear | EquipMask.UpperLegArmor;
            if (Match(r, g, b, 0, 0, 128))
                return EquipMask.LowerLegWear | EquipMask.LowerLegArmor;
            if (Match(r, g, b, 0, 128, 0))
                return EquipMask.HandWear;
            if (Match(r, g, b, 128, 0, 0))
                return EquipMask.FootWear;
            return EquipMask.None;
        }

        private HudItemEntry FindUpperEquippedForCoverage(EquipMask coverageMask)
        {
            HudItemEntry best = null;
            var bestIsArmor = false;
            foreach (var worn in equippedItems.Values)
            {
                if ((worn.EquipSlot & coverageMask) == 0)
                    continue;
                var isArmor = (worn.EquipSlot & coverageMask & ArmorOuterLayerMask) != 0;
                if (best == null || (isArmor && !bestIsArmor))
                {
                    best = worn;
                    bestIsArmor = isArmor;
                }
            }
            return best;
        }

        private void ScrollInventoryGrid(int delta)
        {
            var items = GetActiveInventoryItems();
            invScrollRow = ClampGridScrollRow(invScrollRow - delta, GetActiveInventorySlotCapacity(items.Count), invItemGridEl);
        }

        private void ScrollGroundGrid(int delta)
        {
            groundScrollRow = ClampGridScrollRow(groundScrollRow - delta, GroundContainer.Items.Count, groundItemsEl);
        }

        private static int GetGridColumns(UiElement grid)
        {
            if (grid == null)
                return 6;
            if (grid.ItemListSlotCount > 0 && grid.ItemListColumns > 0)
                return grid.ItemListColumns;
            if (grid.Children.Count > 0 && grid.Children[0].AuthoredWidth > 0)
                return Math.Max(1, grid.AuthoredWidth / grid.Children[0].AuthoredWidth);
            if (grid.ItemListColumns > 0)
                return grid.ItemListColumns;
            return 6;
        }

        private static int ClampGridScrollRow(int row, int slotCount, UiElement grid)
        {
            if (grid == null || grid.Children.Count == 0)
                return 0;

            var cols = GetGridColumns(grid);
            var visibleRows = Math.Max(1, grid.Children.Count / cols);
            var totalRows = Math.Max(1, (slotCount + cols - 1) / cols);
            var maxScroll = Math.Max(0, totalRows - visibleRows);
            return Math.Clamp(row, 0, maxScroll);
        }

        private void SyncInventoryElements()
        {
            ApplyPaperdollSlotVisibility();

            if (invTitleEl != null)
                invTitleEl.Text = $"Inventory of {CharacterName}";

            var viewingSidePack = ActiveInventoryContainerId != 0 && ActiveInventoryContainerId != MainPackId;
            var activePack = viewingSidePack ? sidePacks.Find(p => p.ObjectId == ActiveInventoryContainerId) : null;
            if (invContentsEl != null)
                invContentsEl.Text = activePack != null ? $"Contents of {activePack.Name}" : "Contents of Backpack";
            if (invBurdenTextEl != null)
                invBurdenTextEl.Text = $"{Math.Clamp(BurdenPercent, 0, 300)}%";
            if (invBurdenMeterEl != null)
                invBurdenMeterEl.FillFraction = Math.Clamp(BurdenPercent / 300f, 0f, 1f);

            var draggedId = activeItemDrag?.Item.ObjectId ?? 0u;
            var dragHoverEl = activeItemDrag.HasValue && TryFindItemSlotAt(lastMouseX, lastMouseY, out var hoverHit) ? hoverHit.SlotElement : null;

            SyncPaperdollDragOverlay();

            if (invTopContainerEl != null && invTopContainerEl.Children.Count > 0)
            {
                var mainSlot = invTopContainerEl.Children[0];
                var mainPackIcon = ResolveIcon(new ItemIconSpec(0, IsPlayer: true));
                var dragAccept = ReferenceEquals(mainSlot, dragHoverEl) ? PackDragState(inventoryItems.Count, MainPackCapacity) : 0u;
                UiElement.SetItemSlotContent(
                    mainSlot,
                    mainPackIcon,
                    selected: !viewingSidePack,
                    openContainer: !viewingSidePack,
                    capacityFraction: inventoryItems.Count > 0 ? Math.Clamp(inventoryItems.Count / 102f, 0f, 1f) : null,
                    dragAcceptState: dragAccept,
                    tooltip: "Main Backpack");
            }

            var magicAltNumeral = CurrentCombatMode == CombatMode.Magic;
            if (invSidePacksEl != null && invSidePacksEl.Children.Count > 0)
            {
                for (var i = 0; i < invSidePacksEl.Children.Count; i++)
                {
                    var slot = invSidePacksEl.Children[i];
                    if (i < sidePacks.Count)
                    {
                        var pack = sidePacks[i];
                        var isOpen = pack.ObjectId == ActiveInventoryContainerId;
                        var dragAccept = ReferenceEquals(slot, dragHoverEl) && pack.ObjectId != draggedId ? PackDragState(pack.ItemCount, pack.ItemsCapacity) : 0u;
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(pack.Icon),
                            selected: pack.Selected || isOpen,
                            openContainer: isOpen,
                            capacityFraction: pack.CapacityFraction,
                            ghosted: pack.ObjectId == draggedId || IsItemStagedInVendorOrTrade(pack.ObjectId),
                            shortcutNumeral: FindShortcutNumeralForItem(pack.ObjectId),
                            dragAcceptState: dragAccept,
                            tooltip: pack.Name,
                            useAltNumeral: magicAltNumeral);
                    }
                    else
                    {
                        UiElement.ResetItemSlotEmpty(slot);
                        if (ReferenceEquals(slot, dragHoverEl) && activeItemDrag.HasValue)
                            ShowEmptySlotDragAccept(slot, activeItemDrag.Value.Item.IsContainer ? UiElement.DragAcceptStateAccept : UiElement.DragAcceptStateRefuse);
                    }
                }
            }

            var activeItems = GetActiveInventoryItems();
            if (invItemGridEl != null && invItemGridEl.Children.Count > 0)
            {
                var cols = GetGridColumns(invItemGridEl);
                var visibleRows = Math.Max(1, invItemGridEl.Children.Count / cols);
                var slotCapacity = GetActiveInventorySlotCapacity(activeItems.Count);
                var totalRows = Math.Max(1, (slotCapacity + cols - 1) / cols);
                var maxScroll = Math.Max(0, totalRows - visibleRows);
                invScrollRow = Math.Clamp(invScrollRow, 0, maxScroll);
                UiElement.SyncVerticalScrollbarThumb(invGridScrollEl, invScrollRow, maxScroll, visibleRows);
                var startIndex = invScrollRow * cols;
                for (var i = 0; i < invItemGridEl.Children.Count; i++)
                {
                    var slot = invItemGridEl.Children[i];
                    var itemIdx = startIndex + i;
                    if (itemIdx < activeItems.Count)
                    {
                        var item = activeItems[itemIdx];
                        var dragAccept = ReferenceEquals(slot, dragHoverEl) && item.ObjectId != draggedId
                            ? GridDragState(item.IsContainer ? UiElement.DragAcceptStateIntoContainer : UiElement.DragAcceptStateAccept)
                            : 0u;
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(item.Icon),
                            selected: item.Selected,
                            openContainer: false,
                            capacityFraction: item.CapacityFraction,
                            structureFraction: item.StructureFraction,
                            ghosted: item.ObjectId == draggedId || IsItemStagedInVendorOrTrade(item.ObjectId),
                            shortcutNumeral: FindShortcutNumeralForItem(item.ObjectId),
                            dragAcceptState: dragAccept,
                            tooltip: FormatItemTooltip(item),
                            cooldownPhase: CooldownPhaseOf(item.ObjectId),
                            useAltNumeral: magicAltNumeral);
                    }
                    else
                    {
                        UiElement.ResetItemSlotEmpty(slot);
                        if (ReferenceEquals(slot, dragHoverEl))
                            ShowEmptySlotDragAccept(slot, GridDragState(UiElement.DragAcceptStateAccept));
                    }
                }
            }

            foreach (var (slotList, mask, label) in paperdollSlots)
            {
                if (!slotList.Visible || slotList.Children.Count == 0)
                    continue;

                var slot = slotList.Children[0];
                var worn = FindEquippedForSlot(mask);
                if (worn != null)
                {
                    var dragAccept = ReferenceEquals(slot, dragHoverEl) && worn.ObjectId != draggedId ? UiElement.DragAcceptStateAccept : 0u;
                    UiElement.SetItemSlotContent(
                        slot,
                        ResolveIcon(worn.Icon),
                        selected: worn.Selected,
                        structureFraction: worn.StructureFraction,
                        ghosted: worn.ObjectId == draggedId || IsItemStagedInVendorOrTrade(worn.ObjectId),
                        shortcutNumeral: FindShortcutNumeralForItem(worn.ObjectId),
                        dragAcceptState: dragAccept,
                        tooltip: FormatItemTooltip(worn),
                        cooldownPhase: CooldownPhaseOf(worn.ObjectId),
                        useAltNumeral: magicAltNumeral);
                }
                else
                {
                    UiElement.ResetItemSlotEmpty(slot);
                    slot.TooltipText = label;
                    if (ReferenceEquals(slot, dragHoverEl))
                        ShowEmptySlotDragAccept(slot, UiElement.DragAcceptStateAccept);
                }
            }
        }

        private bool IsItemStagedInVendorOrTrade(uint objectId)
        {
            if (objectId == 0)
                return false;
            if (Vendor.IsOpen && Vendor.SellBasket.Exists(b => b.ObjectId == objectId))
                return true;
            if (Trade.Visible && Trade.SelfItems.Exists(t => t.ObjectId == objectId))
                return true;
            return false;
        }

        private void SyncGroundContainerElements()
        {
            if (!salvageHostedInEnvPanel && salvagePage != null)
            {
                salvagePage.Visible = Salvage.IsOpen;
                if (Salvage.IsOpen)
                    SyncSalvageElements();
            }
            if (!slumlordHostedInEnvPanel && slumlordPage != null)
            {
                slumlordPage.Visible = Slumlord.IsOpen;
                if (Slumlord.IsOpen)
                    SyncSlumlordElements();
            }

            if (envPanel == null)
                return;

            // Retail gmEnvPanelUI enforces mutual exclusion by closing previously open env panels instead of masking them underneath.
            var activeEnv = 0;
            if (tradeHostedInEnvPanel && Trade.Visible)
                activeEnv = 1;
            else if (slumlordHostedInEnvPanel && Slumlord.IsOpen && slumlordPage != null)
                activeEnv = 2;
            else if (salvageHostedInEnvPanel && Salvage.IsOpen && salvagePage != null)
                activeEnv = 3;
            else if (Vendor.IsOpen && vendorPage != null)
                activeEnv = 4;
            else if (GroundContainer.IsOpen && groundContainerPage != null)
                activeEnv = 5;

            if (activeEnv != 0 && activeEnv != lastActiveEnvPanel)
            {
                if (activeEnv != 2 && Slumlord.IsOpen)
                    CloseSlumlordPanel(notify: true);
                if (activeEnv != 3 && Salvage.IsOpen)
                    CloseSalvagePanel(notify: true);
                if (activeEnv != 4 && Vendor.IsOpen)
                    CloseVendor(confirmIfBasketsNonEmpty: false);
                if (activeEnv != 5 && GroundContainer.IsOpen)
                    CloseGroundContainer(notify: true);
            }
            lastActiveEnvPanel = activeEnv;

            var showTrade = activeEnv == 1;
            var showSlumlord = activeEnv == 2;
            var showSalvage = activeEnv == 3;
            var showVendor = activeEnv == 4;
            var showGround = activeEnv == 5;
            envPanel.Visible = activeEnv != 0;

            if (groundContainerPage != null)
                groundContainerPage.Visible = showGround;
            if (vendorPage != null)
                vendorPage.Visible = showVendor;
            if (tradeHostedInEnvPanel && tradePanel != null)
                tradePanel.Visible = showTrade;
            if (salvageHostedInEnvPanel && salvagePage != null)
                salvagePage.Visible = showSalvage;
            if (slumlordHostedInEnvPanel && slumlordPage != null)
                slumlordPage.Visible = showSlumlord;

            if (showSlumlord)
            {
                SyncSlumlordElements();
                return;
            }
            if (showSalvage)
            {
                SyncSalvageElements();
                return;
            }
            if (showVendor)
            {
                SyncVendorElements();
                return;
            }
            if (activeDropdown != null && ReferenceEquals(activeDropdown.Anchor, vendorCategoryMenuEl))
                CloseDropdown();
            if (!showGround)
                return;
            var draggedId = activeItemDrag?.Item.ObjectId ?? 0u;
            var dragHoverEl = activeItemDrag.HasValue && TryFindItemSlotAt(lastMouseX, lastMouseY, out var hoverHit) ? hoverHit.SlotElement : null;

            if (groundTopEl != null && groundTopEl.Children.Count > 0)
            {
                var topSlot = groundTopEl.Children[0];
                var rootItem = GroundContainer.RootContainer;
                var isRootOpen = GroundContainer.ActiveContainerId == GroundContainer.RootContainerId;
                var dragAccept = ReferenceEquals(topSlot, dragHoverEl) ? UiElement.DragAcceptStateIntoContainer : 0u;
                if (rootItem != null)
                    UiElement.SetItemSlotContent(
                        topSlot,
                        ResolveIcon(rootItem.Icon),
                        selected: isRootOpen,
                        openContainer: isRootOpen,
                        capacityFraction: rootItem.CapacityFraction,
                        dragAcceptState: dragAccept,
                        tooltip: rootItem.Name);
                else
                    UiElement.SetItemSlotContent(topSlot, 0, selected: isRootOpen, openContainer: isRootOpen, dragAcceptState: dragAccept, tooltip: "Container");
            }

            if (groundSubPacksEl != null && groundSubPacksEl.Children.Count > 0)
            {
                for (var i = 0; i < groundSubPacksEl.Children.Count; i++)
                {
                    var slot = groundSubPacksEl.Children[i];
                    if (i < GroundContainer.SubContainers.Count)
                    {
                        var sub = GroundContainer.SubContainers[i];
                        var isOpen = sub.ObjectId == GroundContainer.ActiveContainerId;
                        var dragAccept = ReferenceEquals(slot, dragHoverEl) && sub.ObjectId != draggedId ? UiElement.DragAcceptStateIntoContainer : 0u;
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(sub.Icon),
                            selected: sub.Selected || isOpen,
                            openContainer: isOpen,
                            capacityFraction: sub.CapacityFraction,
                            ghosted: sub.ObjectId == draggedId,
                            dragAcceptState: dragAccept,
                            tooltip: sub.Name);
                    }
                    else
                        UiElement.ResetItemSlotEmpty(slot);
                }
            }

            if (groundItemsEl != null && groundItemsEl.Children.Count > 0)
            {
                var cols = GetGridColumns(groundItemsEl);
                var visibleRows = Math.Max(1, groundItemsEl.Children.Count / cols);
                var totalRows = Math.Max(1, (GroundContainer.Items.Count + cols - 1) / cols);
                var maxScroll = Math.Max(0, totalRows - visibleRows);
                groundScrollRow = Math.Clamp(groundScrollRow, 0, maxScroll);
                if (groundItemsScrollEl != null)
                {
                    groundItemsScrollEl.Visible = maxScroll > 0;
                    if (maxScroll > 0)
                        UiElement.SyncHorizontalScrollbarThumb(groundItemsScrollEl, groundScrollRow, maxScroll, visibleRows);
                }

                var startIndex = groundScrollRow * cols;
                for (var i = 0; i < groundItemsEl.Children.Count; i++)
                {
                    var slot = groundItemsEl.Children[i];
                    var itemIdx = startIndex + i;
                    if (itemIdx < GroundContainer.Items.Count)
                    {
                        var item = GroundContainer.Items[itemIdx];
                        var dragAccept = ReferenceEquals(slot, dragHoverEl) && item.ObjectId != draggedId ? UiElement.DragAcceptStateAccept : 0u;
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(item.Icon),
                            selected: item.Selected,
                            capacityFraction: item.CapacityFraction,
                            structureFraction: item.StructureFraction,
                            ghosted: item.ObjectId == draggedId,
                            dragAcceptState: dragAccept,
                            tooltip: FormatItemTooltip(item),
                            cooldownPhase: CooldownPhaseOf(item.ObjectId));
                    }
                    else
                    {
                        UiElement.ResetItemSlotEmpty(slot);
                        if (ReferenceEquals(slot, dragHoverEl))
                            ShowEmptySlotDragAccept(slot, UiElement.DragAcceptStateAccept);
                    }
                }
            }
        }

        private int FindShortcutNumeralForItem(uint objectId)
        {
            if (objectId == 0)
                return 0;
            for (var i = 0; i < toolbarShortcuts.Length; i++)
                if (toolbarShortcuts[i] != null && toolbarShortcuts[i].ObjectId == objectId)
                    return i + 1;
            return 0;
        }

        private void SyncToolbarShortcuts()
        {
            var draggedId = activeItemDrag?.Item.ObjectId ?? 0u;
            var dragHoverEl = activeItemDrag.HasValue && TryFindItemSlotAt(lastMouseX, lastMouseY, out var hoverHit) ? hoverHit.SlotElement : null;

            for (var i = 0; i < toolbarShortcutEls.Length; i++)
            {
                var host = toolbarShortcutEls[i];
                if (host == null || host.Children.Count == 0)
                    continue;

                var slot = host.Children[0];
                var entry = toolbarShortcuts[i];
                if (entry != null)
                {
                    var dragAccept = ReferenceEquals(slot, dragHoverEl) ? UiElement.DragAcceptStateAccept : 0u;
                    UiElement.SetItemSlotContent(
                        slot,
                        ResolveIcon(entry.Icon),
                        ghosted: activeItemDrag.HasValue && activeItemDrag.Value.Source == HudItemDragSource.ToolbarShortcut && activeItemDrag.Value.SourceSlotIndex == i && entry.ObjectId == draggedId,
                        shortcutNumeral: i + 1,
                        dragAcceptState: dragAccept,
                        tooltip: entry.StackCount > 1 ? $"{entry.StackCount} {entry.Name}" : entry.Name,
                        cooldownPhase: CooldownPhaseOf(entry.ObjectId),
                        useAltNumeral: CurrentCombatMode == CombatMode.Magic);
                }
                else
                {
                    UiElement.ResetItemSlotEmpty(slot);
                    if (ReferenceEquals(slot, dragHoverEl))
                        ShowEmptySlotDragAccept(slot, UiElement.DragAcceptStateAccept);
                }
            }
        }

        private const int MainPackCapacity = 102;

        // A container over an item list is refused.
        private uint GridDragState(uint accept)
        {
            return activeItemDrag?.Item.IsContainer == true ? UiElement.DragAcceptStateRefuse : accept;
        }

        // Over a pack: a container reorders the packs, and an item needs a free slot in that one.
        private uint PackDragState(int count, int capacity)
        {
            if (activeItemDrag?.Item.IsContainer == true)
                return UiElement.DragAcceptStateAccept;

            return capacity > 0 && count >= capacity ? UiElement.DragAcceptStateRefuse : UiElement.DragAcceptStateIntoContainer;
        }

        private int CooldownPhaseOf(uint objectId)
        {
            return ItemCooldownPhase?.Invoke(objectId) ?? 0;
        }

        private static void ShowEmptySlotDragAccept(UiElement slot, uint state)
        {
            var dragEl = slot.FindById(UiElement.ItemSlotDragAcceptId);
            if (dragEl == null)
                return;

            UiElement.MarkItemSlotDirty(slot);
            dragEl.Visible = true;
            if (dragEl.HasState(state))
                dragEl.SetState(state);
        }

        private static string FormatItemTooltip(HudItemEntry item)
        {
            if (item == null)
                return null;
            return item.StackCount > 1 ? $"{item.StackCount} {item.PluralName ?? item.Name}" : item.Name;
        }

        private HudItemEntry FindEquippedForSlot(EquipMask slotMask)
        {
            foreach (var item in equippedItemList)
                if ((item.EquipSlot & slotMask) != 0)
                    return item;
            return null;
        }

        private void UpdateStackSplitFromSliderX(int x)
        {
            if (targetStackSliderEl == null || SelectedItemStackCount < 2 || targetStackSliderEl.Bounds.Width <= 0)
                return;

            var frac = Math.Clamp((x - targetStackSliderEl.Bounds.X) / (float)targetStackSliderEl.Bounds.Width, 0f, 1f);
            SelectedStackSplitAmount = Math.Min(1 + (int)(frac * SelectedItemStackCount), SelectedItemStackCount);
        }

        private void SelectHudItem(HudItemEntry selected)
        {
            var targetId = selected?.ObjectId ?? 0u;
            foreach (var item in inventoryItems)
                item.Selected = item.ObjectId == targetId;
            foreach (var pack in sidePacks)
                pack.Selected = pack.ObjectId == targetId;
            foreach (var list in sidePackContents.Values)
                foreach (var item in list)
                    item.Selected = item.ObjectId == targetId;
            foreach (var item in equippedItemList)
                item.Selected = item.ObjectId == targetId;
            foreach (var item in GroundContainer.Items)
                item.Selected = item.ObjectId == targetId;
            foreach (var sub in GroundContainer.SubContainers)
                sub.Selected = sub.ObjectId == targetId;

            if (selected != null)
                SetSelectedItemDetails(selected.ObjectId, selected.StackCount, selected.ManaFraction);
        }

        private void HandleItemSlotClick(HudItemDragPayload clicked)
        {
            var item = clicked.Item;
            if (item == null)
                return;

            if (clicked.Source == HudItemDragSource.VendorSell)
                return;

            if (clicked.Source == HudItemDragSource.Salvage)
            {
                // retail: gmSalvageUI::ListenToElementMessage, a double-click takes the item off the list
                if (lastItemClickObjectId == item.ObjectId && hudElapsedSeconds - lastItemClickTime <= 0.35)
                    Salvage.RemoveItem(item.ObjectId);
                lastItemClickObjectId = item.ObjectId;
                lastItemClickTime = hudElapsedSeconds;
                return;
            }

            if (clicked.Source == HudItemDragSource.ToolbarShortcut)
            {
                // Retail toolbar shortcuts select on single-click and activate on double-click (spells still cast on double-click or hotkey).
                var isDoubleShortcut = item.ObjectId == lastItemClickObjectId
                    && (hudElapsedSeconds - lastItemClickTime) <= 0.35;
                lastItemClickObjectId = item.ObjectId;
                lastItemClickTime = isDoubleShortcut ? -10.0 : hudElapsedSeconds;
                if (item.SpellId != 0 || isDoubleShortcut)
                    ShortcutActivated?.Invoke(clicked.SourceSlotIndex, true);
                else
                {
                    SelectHudItem(item);
                    InventoryItemClicked?.Invoke(item);
                }
                return;
            }

            if (clicked.Source == HudItemDragSource.SidePack)
            {
                SelectInventoryContainer(item.ObjectId);
                SelectHudItem(item);
                InventoryItemClicked?.Invoke(item);
                return;
            }

            if (clicked.Source == HudItemDragSource.GroundSubPack)
            {
                GroundContainerSubPackSelected?.Invoke(item.ObjectId);
                SelectHudItem(item);
                InventoryItemClicked?.Invoke(item);
                return;
            }

            var onDollModel = clicked.Source == HudItemDragSource.Paperdoll && clicked.SourceSlotIndex == -1;
            var isDouble = !onDollModel && hudElapsedSeconds - lastItemClickTime <= 0.35 && lastItemClickObjectId == item.ObjectId;
            lastItemClickTime = isDouble ? -10.0 : hudElapsedSeconds;
            lastItemClickObjectId = item.ObjectId;

            SelectHudItem(item);
            if (isDouble)
                ItemActivated?.Invoke(item);
            else
                InventoryItemClicked?.Invoke(item);
        }

        private void ShowTransientNotice(string text)
        {
            AddChatMessage(text, null, (ChatMessageType)ChatManager.TransientNoticeChannel);
        }

        private void ResolveItemDrop(HudItemDragPayload payload, int x, int y)
        {
            if (payload.Source == HudItemDragSource.VendorSell)
            {
                if (payload.Item != null && (vendorPage == null || !vendorPage.Visible || !vendorPage.Bounds.Contains(x, y)))
                {
                    var idx = Vendor.SellBasket.FindIndex(s => s.ObjectId == payload.Item.ObjectId);
                    if (idx >= 0)
                    {
                        var removed = Vendor.SellBasket[idx];
                        Vendor.SellBasket.RemoveAt(idx);
                        if (Vendor.SelectedSellIndex >= Vendor.SellBasket.Count)
                            Vendor.SelectedSellIndex = Vendor.SellBasket.Count - 1;
                        AddChatMessage($"Removing {removed.Name} from shopping list", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                    }
                }
                return;
            }

            if (payload.Source == HudItemDragSource.Salvage)
            {
                if (payload.Item != null && (salvagePage == null || !salvagePage.Visible || !salvagePage.Bounds.Contains(x, y)))
                    Salvage.RemoveItem(payload.Item.ObjectId);
                return;
            }

            var isMainPackDrag = payload.Item != null && MainPackId != 0 && payload.Item.ObjectId == MainPackId;
            if (TryFindItemSlotAt(x, y, out var target))
            {
                if (target.Source == HudItemDragSource.ToolbarShortcut)
                {
                    ItemDroppedOnShortcut?.Invoke(payload, target.SlotIndex);
                    return;
                }
                if (isMainPackDrag && payload.Source != HudItemDragSource.ToolbarShortcut)
                    return;

                switch (target.Source)
                {
                    case HudItemDragSource.Paperdoll:
                        ItemDroppedOnPaperdoll?.Invoke(payload, target.EquipMask);
                        return;

                    case HudItemDragSource.SidePack:
                        // A place of -1 is a container's own icon, which also takes the item onto a stack it holds.
                        if (target.SlotIndex == -1)
                            ItemDroppedOnContainer?.Invoke(payload, MainPackId, -1);
                        else if (payload.Item.IsContainer)
                            ItemDroppedOnContainer?.Invoke(payload, MainPackId, Math.Max(0, target.SlotIndex));
                        else if (target.Item == null)
                            ShowTransientNotice("Cannot place item in container list");
                        else if (target.Item.ObjectId != payload.Item.ObjectId)
                            ItemDroppedOnContainer?.Invoke(payload, target.Item.ObjectId, -1);
                        return;

                    case HudItemDragSource.GroundSubPack:
                        var groundDest = target.SlotIndex == -1
                            ? GroundContainer.RootContainerId
                            : target.Item != null ? target.Item.ObjectId : GroundContainer.RootContainerId;
                        if (groundDest != 0)
                            ItemDroppedOnContainer?.Invoke(payload, groundDest, -1);
                        return;

                    case HudItemDragSource.InventoryGrid:
                    case HudItemDragSource.GroundContainer:
                        if (payload.Item.IsContainer)
                        {
                            ShowTransientNotice("Cannot place container in item list");
                            return;
                        }
                        if (target.Item != null && target.Item.ObjectId != payload.Item.ObjectId)
                        {
                            if (target.Item.IsContainer)
                                ItemDroppedOnContainer?.Invoke(payload, target.Item.ObjectId, -1);
                            else
                                ItemDroppedOnItem?.Invoke(payload, target.Item);
                        }
                        else if (target.ContainerId != 0)
                            ItemDroppedOnContainer?.Invoke(payload, target.ContainerId, Math.Max(0, target.SlotIndex));
                        return;
                }
            }

            if (isMainPackDrag && payload.Source != HudItemDragSource.ToolbarShortcut)
                return;

            // Retail gmToolbarUI::HandleDropRelease: dropping a non-shortcut item onto the toolbar Inventory tab stows it in the backpack.
            if (payload.Source != HudItemDragSource.ToolbarShortcut
                && toolbarTabButtons.TryGetValue(HudPanelTab.Inventory, out var invBtn)
                && invBtn != null && invBtn.Visible && invBtn.Bounds.Contains(x, y) && MainPackId != 0)
            {
                ItemDroppedOnContainer?.Invoke(payload, MainPackId, -1);
                return;
            }

            if (!ContainsPoint(x, y))
            {
                if (payload.Source == HudItemDragSource.ToolbarShortcut)
                    ShortcutRemoved?.Invoke(payload.SourceSlotIndex);
                else
                    ItemDroppedOnWorld?.Invoke(payload, x, y);
                return;
            }

            if (Trade.Visible && tradeSelfListEl != null && tradeSelfListEl.Bounds.Contains(x, y))
            {
                ItemDroppedOnTrade?.Invoke(payload);
                return;
            }

            if (Vendor.IsOpen && vendorPage != null && vendorPage.Visible && vendorPage.Bounds.Contains(x, y))
            {
                ItemDroppedOnVendor?.Invoke(payload);
                return;
            }

            if (Salvage.IsOpen && salvagePage != null && salvagePage.Visible && salvagePage.Bounds.Contains(x, y))
            {
                ItemDroppedOnSalvage?.Invoke(payload);
                return;
            }

            if (Slumlord.IsOpen && slumlordPage != null && slumlordPage.Visible && slumlordPage.Bounds.Contains(x, y))
            {
                ItemDroppedOnSlumlord?.Invoke(payload);
                return;
            }

            if (payload.Source == HudItemDragSource.ToolbarShortcut)
                ShortcutRemoved?.Invoke(payload.SourceSlotIndex);
        }

        private bool TryFindItemSlotAt(int x, int y, out ItemSlotHit hit)
        {
            hit = default;

            // 1. Toolbar shortcut slots (always visible on top).
            if (toolbarPanel != null && toolbarPanel.Visible && toolbarPanel.Bounds.Contains(x, y))
            {
                for (var i = 0; i < toolbarShortcutEls.Length; i++)
                {
                    var host = toolbarShortcutEls[i];
                    if (host == null || !host.Visible || host.Children.Count == 0)
                        continue;
                    var slot = host.Children[0];
                    if (!slot.Bounds.Contains(x, y))
                        continue;

                    var sc = toolbarShortcuts[i];
                    var item = sc != null
                        ? new HudItemEntry { ObjectId = sc.ObjectId, Name = sc.Name, Icon = sc.Icon, StackCount = sc.StackCount }
                        : null;
                    hit = new ItemSlotHit(HudItemDragSource.ToolbarShortcut, slot, item, 0, i, EquipMask.None);
                    return true;
                }
            }

            // 2. Ground container (<ENVP> -> 0x1000005D).
            if (envPanel != null && envPanel.Visible && GroundContainer.IsOpen && envPanel.Bounds.Contains(x, y))
            {
                if (groundTopEl != null && groundTopEl.Visible && groundTopEl.Children.Count > 0 && groundTopEl.Children[0].Bounds.Contains(x, y))
                {
                    hit = new ItemSlotHit(HudItemDragSource.GroundSubPack, groundTopEl.Children[0], GroundContainer.RootContainer, GroundContainer.RootContainerId, -1, EquipMask.None);
                    return true;
                }
                if (groundSubPacksEl != null && groundSubPacksEl.Visible)
                {
                    for (var i = 0; i < groundSubPacksEl.Children.Count; i++)
                    {
                        var slot = groundSubPacksEl.Children[i];
                        if (!slot.Bounds.Contains(x, y))
                            continue;
                        var sub = i < GroundContainer.SubContainers.Count ? GroundContainer.SubContainers[i] : null;
                        hit = new ItemSlotHit(HudItemDragSource.GroundSubPack, slot, sub, GroundContainer.RootContainerId, i, EquipMask.None);
                        return true;
                    }
                }
                if (groundItemsEl != null && groundItemsEl.Visible)
                {
                    var cols = GetGridColumns(groundItemsEl);
                    var startIndex = groundScrollRow * cols;
                    for (var i = 0; i < groundItemsEl.Children.Count; i++)
                    {
                        var slot = groundItemsEl.Children[i];
                        if (!slot.Bounds.Contains(x, y))
                            continue;
                        var itemIdx = startIndex + i;
                        var item = itemIdx < GroundContainer.Items.Count ? GroundContainer.Items[itemIdx] : null;
                        hit = new ItemSlotHit(HudItemDragSource.GroundContainer, slot, item, GroundContainer.ActiveContainerId, itemIdx, EquipMask.None);
                        return true;
                    }
                }
            }

            // 3. Dock inventory + side packs + 24 paperdoll slots (only when Inventory page is open).
            if (dockPanel != null && dockPanel.Visible && dockContent != null && dockContent.Visible && dockPanel.Bounds.Contains(x, y))
            {
                if (invTopContainerEl != null && invTopContainerEl.Visible && invTopContainerEl.Children.Count > 0 && invTopContainerEl.Children[0].Bounds.Contains(x, y))
                {
                    hit = new ItemSlotHit(HudItemDragSource.SidePack, invTopContainerEl.Children[0], PlayerEntry(), MainPackId, -1, EquipMask.None);
                    return true;
                }

                if (invSidePacksEl != null && invSidePacksEl.Visible)
                {
                    for (var i = 0; i < invSidePacksEl.Children.Count; i++)
                    {
                        var slot = invSidePacksEl.Children[i];
                        if (!slot.Bounds.Contains(x, y))
                            continue;
                        var pack = i < sidePacks.Count ? sidePacks[i] : null;
                        hit = new ItemSlotHit(HudItemDragSource.SidePack, slot, pack, MainPackId, i, EquipMask.None);
                        return true;
                    }
                }

                if (invItemGridEl != null && invItemGridEl.Visible)
                {
                    var activeItems = GetActiveInventoryItems();
                    var activeContainer = ActiveInventoryContainerId != 0 ? ActiveInventoryContainerId : MainPackId;
                    var cols = GetGridColumns(invItemGridEl);
                    var startIndex = invScrollRow * cols;
                    for (var i = 0; i < invItemGridEl.Children.Count; i++)
                    {
                        var slot = invItemGridEl.Children[i];
                        if (!slot.Bounds.Contains(x, y))
                            continue;
                        var itemIdx = startIndex + i;
                        var item = itemIdx < activeItems.Count ? activeItems[itemIdx] : null;
                        hit = new ItemSlotHit(HudItemDragSource.InventoryGrid, slot, item, activeContainer, itemIdx, EquipMask.None);
                        return true;
                    }
                }

                foreach (var (slotList, mask, _) in paperdollSlots)
                {
                    if (!slotList.Visible || slotList.Children.Count == 0)
                        continue;
                    var slot = slotList.Children[0];
                    if (!slot.Bounds.Contains(x, y))
                        continue;
                    hit = new ItemSlotHit(HudItemDragSource.Paperdoll, slot, FindEquippedForSlot(mask), 0, 0, mask);
                    return true;
                }

                if (paperdollDragMaskEl != null && paperdollDragMaskEl.Visible && paperdollDragMaskEl.Bounds.Contains(x, y))
                {
                    hit = new ItemSlotHit(HudItemDragSource.Paperdoll, paperdollDragMaskEl, null, 0, 0, EquipMask.None, IsDropOnlyMask: true);
                    return true;
                }
            }

            return false;
        }

        private void DrawActiveDockPanel(UiElement el, UiDrawList list, UiRect clip)
        {
            switch (ActiveTab)
            {
                case HudPanelTab.Inventory:
                case HudPanelTab.Paperdoll:
                    if (invItemGridEl == null || invItemGridEl.Children.Count == 0)
                        DrawItemGrid(ActiveTab == HudPanelTab.Paperdoll ? equippedItems.Values : inventoryItems, el, list, clip);
                    break;
                case HudPanelTab.Spellbook:
                    DrawSpellbookList(el, list, clip);
                    break;
                case HudPanelTab.Vendor:
                    DrawItemGrid(Vendor.BuyItems, el, list, clip);
                    break;
                case HudPanelTab.Trade:
                    DrawItemStrip(Trade.SelfItems, el, list, clip);
                    break;
            }
        }

        private void DrawItemGrid(IEnumerable<HudItemEntry> items, UiElement el, UiDrawList list, UiRect clip)
        {
            const int cell = 36;
            var cols = Math.Max(1, (el.Bounds.Width - 8) / cell);
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var idx = 0;
            foreach (var item in items)
            {
                var col = idx % cols;
                var row = idx / cols;
                var x = el.Bounds.X + 4 + col * cell;
                var y = el.Bounds.Y + 4 + row * cell;
                if (y >= el.Bounds.Bottom)
                    break;

                DrawItemCell(item, x, y, font, list, clip);
                idx++;
            }
        }

        private void DrawItemStrip(IEnumerable<HudItemEntry> items, UiElement el, UiDrawList list, UiRect clip)
        {
            const int cell = 34;
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var x = el.Bounds.X + 2;
            var y = el.Bounds.Y + 2;
            foreach (var item in items)
            {
                if (x + 32 > el.Bounds.Right)
                    break;

                DrawItemCell(item, x, y, font, list, clip);
                x += cell;
            }
        }

        private void DrawItemCell(HudItemEntry item, int x, int y, UiFont font, UiDrawList list, UiRect clip)
        {
            var dest = new UiRect(x, y, ItemIconComposite.IconSize, ItemIconComposite.IconSize);
            var texId = ResolveIcon(item.Icon);
            if (texId != 0)
                list.AddImage(texId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
            else
                list.AddSolid(dest, new UiColor(42, 46, 56, 220), clip);

            if (item.Selected)
                list.AddImage(SelectionBorderTextureId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
        }
    }
}
