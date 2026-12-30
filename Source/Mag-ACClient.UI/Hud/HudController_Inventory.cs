using System;
using System.Collections.Generic;

using ACE.Entity.Enum;
using Mag_ACClient.Assets;
using System.Linq;
using System.Numerics;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        public void SetInventoryItems(IEnumerable<HudItemEntry> items)
        {
            inventoryItems.Clear();
            inventoryItems.AddRange(items);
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
        }

        public void SelectInventoryContainer(uint containerId)
        {
            if (containerId == 0 || containerId == MainPackId)
                ActiveInventoryContainerId = MainPackId;
            else if (sidePackContents.ContainsKey(containerId) || sidePacks.Exists(p => p.ObjectId == containerId))
                ActiveInventoryContainerId = containerId;
            else
                return;

            invScroll.Offset = 0;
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
                groundScroll.Offset = 0;
        }

        public void CloseGroundContainer(bool notify = false)
        {
            var closedId = GroundContainer.RootContainerId;
            GroundContainer.Clear();
            groundScroll.Offset = 0;
            if (envPanel != null)
                envPanel.Visible = false;
            if (notify && closedId != 0)
                GroundContainerClosed?.Invoke(closedId);
        }

        public void BeginWorldItemDrag(HudItemEntry item, int splitAmount = 0)
        {
            if (item == null)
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

        /// <summary>
        /// Whether the character may wear or wield an item as things stand.
        /// </summary>
        public Func<uint, bool> IsWieldLegal { get; set; }

        /// <summary>
        /// Whether an item can be put on over what the character wears.
        /// </summary>
        public Func<uint, bool> IsWearLegal { get; set; }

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

        public void DispatchUseTargetSelection(uint targetObjectId)
        {
            if (!useTargetState.HasValue)
                return;
            var dispatched = useTargetState;
            switch (dispatched.Value.Mode)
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
            // Using an item can start a target mode of its own, which stays.
            if (useTargetState == dispatched)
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
            var shown = ActiveInventoryContainerId != 0 ? ActiveInventoryContainerId : MainPackId;
            var items = shown != MainPackId && sidePackContents.TryGetValue(shown, out var packItems) ? packItems : inventoryItems;
            return WithPendingItem(items, shown, packs: false);
        }

        private IReadOnlyList<HudItemEntry> ShownSidePacks => WithPendingItem(sidePacks, MainPackId, packs: true);
        private IReadOnlyList<HudItemEntry> ShownGroundSubPacks => WithPendingItem(GroundContainer.SubContainers, GroundContainer.RootContainerId, packs: true);
        private IReadOnlyList<HudItemEntry> ShownGroundItems => WithPendingItem(GroundContainer.Items, GroundContainer.ActiveContainerId, packs: false);

        /// <summary>
        /// Puts a greyed copy of an item in the list it was sent to, until the server answers.
        /// retail: UIElement_ItemList::AcceptDragObject, gmInventoryUI::RecvNotice_ShowPendingInPlayer
        /// </summary>
        public void ShowPendingItem(uint containerId, int index, HudItemEntry item, string name)
        {
            PendingPlacement = (containerId, index, item, name);
            WaitingItemId = item.ObjectId;
        }

        public void ShowWaiting(uint itemId) => WaitingItemId = itemId;

        public void EndWaiting()
        {
            PendingPlacement = null;
            WaitingItemId = 0;
        }

        private IReadOnlyList<HudItemEntry> WithPendingItem(IReadOnlyList<HudItemEntry> items, uint containerId, bool packs)
        {
            if (PendingPlacement is not { } pending || pending.ContainerId != containerId || pending.Item.IsContainer != packs)
                return items;

            var list = new List<HudItemEntry>(items);
            list.Insert(Math.Clamp(pending.Index, 0, list.Count), pending.Item);
            return list;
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
                    state = (payload.Item.ValidLocations & PaperdollBodyWearMask) != 0 && IsWearLegal?.Invoke(payload.Item.ObjectId) != false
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
            var capacity = viewingSidePack
                ? sidePacks.Find(p => p.ObjectId == ActiveInventoryContainerId)?.ItemsCapacity ?? 0
                : MainPackItemsCapacity;
            return Math.Max(itemCount, capacity);
        }

        private const uint PaperdollClickMapAssetEnum = 0x1000000Cu;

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

            if (!TextureDecoder.TryReadRgba(texId, out var rgba, out var width, out var height, out _))
                return;

            paperdollClickMapRgba = rgba;
            paperdollClickMapWidth = width;
            paperdollClickMapHeight = height;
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

        // Which of the body's parts stand for a place on the doll. retail: gmPaperDollUI::ApplyPartSelectionLighting
        private static readonly (EquipMask Covering, uint Parts)[] DollParts =
        {
            (EquipMask.HeadWear, 1u << 16),
            (EquipMask.ChestWear | EquipMask.ChestArmor, 1u << 9),
            (EquipMask.AbdomenWear | EquipMask.AbdomenArmor, 1u),
            (EquipMask.UpperArmWear | EquipMask.UpperArmArmor, 1u << 10 | 1u << 13),
            (EquipMask.LowerArmWear | EquipMask.LowerArmArmor, 1u << 11 | 1u << 14),
            (EquipMask.HandWear, 1u << 12 | 1u << 15),
            (EquipMask.UpperLegWear | EquipMask.UpperLegArmor, 1u << 1 | 1u << 5),
            (EquipMask.LowerLegWear | EquipMask.LowerLegArmor, 1u << 2 | 1u << 6),
            (EquipMask.FootWear, 1u << 3 | 1u << 4 | 1u << 7 | 1u << 8)
        };

        /// <summary>
        /// The parts of the doll that selecting a thing lights up: all of them for the character, else where it is the outermost thing worn.
        /// retail: gmPaperDollUI::GetSelectionMaskFromObject
        /// </summary>
        public uint DollPartsOf(uint objectId)
        {
            if (objectId == 0)
                return 0;
            if (objectId == PlayerEntry()?.ObjectId)
                return uint.MaxValue;

            var parts = 0u;
            foreach (var (covering, covered) in DollParts)
                if (FindUpperEquippedForCoverage(covering)?.ObjectId == objectId)
                    parts |= covered;
            return parts;
        }

        // retail: gmPaperDollUI::GetUpperInvObj, InventoryPlacement::DetermineHigherPriority
        private HudItemEntry FindUpperEquippedForCoverage(EquipMask coverageMask)
        {
            HudItemEntry best = null;
            var bestPriority = 0u;
            foreach (var worn in equippedItemList)
            {
                var covered = (uint)(worn.EquipSlot & coverageMask);
                if (covered == 0)
                    continue;

                // armor that states no priority counts as 127
                var priority = worn.Priority == 0 && covered >= 0x200 && covered <= 0x4000 ? 127u : worn.Priority;
                if (priority >= bestPriority)
                {
                    best = worn;
                    bestPriority = priority;
                }
            }
            return best;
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
                var dragAccept = ReferenceEquals(mainSlot, dragHoverEl) ? PackDragState(inventoryItems.Count, MainPackItemsCapacity) : 0u;
                UiElement.SetItemSlotContent(
                    mainSlot,
                    mainPackIcon,
                    selected: MainPackId != 0 && selectedItemObjectId == MainPackId,
                    openContainer: !viewingSidePack,
                    capacityFraction: MainPackItemsCapacity > 0 ? Math.Clamp(inventoryItems.Count / (float)MainPackItemsCapacity, 0f, 1f) : null,
                    dragAcceptState: dragAccept,
                    tooltip: CharacterName);
            }

            var magicAltNumeral = CurrentCombatMode == CombatMode.Magic;
            if (invSidePacksEl != null && invSidePacksEl.Children.Count > 0)
            {
                // retail: UIElement_ItemList::ItemList_UpdateContainerListSize, a slot for each pack the character can carry
                var shownPacks = ShownSidePacks;
                var packSlots = Math.Max(MainPackContainersCapacity, shownPacks.Count);
                invSidePacksEl.ScrollItemListSlots(packScroll, packSlots);
                invPackScrollEl?.SyncScrollbar(packScroll);
                for (var i = 0; i < invSidePacksEl.Children.Count; i++)
                {
                    var slot = invSidePacksEl.Children[i];
                    var packIdx = invSidePacksEl.ItemListFirstIndex + i;
                    slot.Visible = packIdx < packSlots;
                    if (packIdx < shownPacks.Count)
                    {
                        var pack = shownPacks[packIdx];
                        var isOpen = pack.ObjectId == ActiveInventoryContainerId;
                        var dragAccept = ReferenceEquals(slot, dragHoverEl) && pack.ObjectId != draggedId ? PackDragState(pack.ItemCount, pack.ItemsCapacity) : 0u;
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(pack.Icon),
                            selected: pack.Selected,
                            openContainer: isOpen,
                            capacityFraction: pack.CapacityFraction,
                            ghosted: pack.ObjectId == draggedId || pack.ObjectId == WaitingItemId,
                            forSale: IsStagedForSale(pack.ObjectId),
                            forTrade: IsStagedForTrade(pack.ObjectId),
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
                // retail: UIElement_ItemList::UpdateFixedSlots, as many slots as the pack holds
                var capacity = GetActiveInventorySlotCapacity(activeItems.Count);
                invItemGridEl.ScrollItemListSlots(invScroll, capacity);
                invGridScrollEl?.SyncScrollbar(invScroll);
                var startIndex = invItemGridEl.ItemListFirstIndex;
                for (var i = 0; i < invItemGridEl.Children.Count; i++)
                {
                    var slot = invItemGridEl.Children[i];
                    var itemIdx = startIndex + i;
                    slot.Visible = itemIdx < capacity;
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
                            ghosted: item.ObjectId == draggedId || item.ObjectId == WaitingItemId,
                            forSale: IsStagedForSale(item.ObjectId),
                            forTrade: IsStagedForTrade(item.ObjectId),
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

            foreach (var (slotList, mask, emptyTooltip) in paperdollSlots)
            {
                if (!slotList.Visible || slotList.Children.Count == 0)
                    continue;

                var slot = slotList.Children[0];
                var worn = FindEquippedForSlot(mask);
                if (worn != null)
                {
                    var dragAccept = ReferenceEquals(slot, dragHoverEl) && worn.ObjectId != draggedId ? PaperdollSlotDragState(mask) : 0u;
                    UiElement.SetItemSlotContent(
                        slot,
                        ResolveIcon(worn.Icon),
                        selected: worn.Selected,
                        structureFraction: worn.StructureFraction,
                        ghosted: worn.ObjectId == draggedId || worn.ObjectId == WaitingItemId,
                        forSale: IsStagedForSale(worn.ObjectId),
                        forTrade: IsStagedForTrade(worn.ObjectId),
                        shortcutNumeral: FindShortcutNumeralForItem(worn.ObjectId),
                        dragAcceptState: dragAccept,
                        tooltip: FormatWornTooltip(worn, mask),
                        cooldownPhase: CooldownPhaseOf(worn.ObjectId),
                        useAltNumeral: magicAltNumeral);
                }
                else
                {
                    UiElement.ResetItemSlotEmpty(slot);
                    slot.TooltipText = emptyTooltip;
                    if (ReferenceEquals(slot, dragHoverEl))
                        ShowEmptySlotDragAccept(slot, PaperdollSlotDragState(mask));
                }
            }
        }

        private bool IsStagedForSale(uint objectId) => Vendor.IsOpen && Vendor.SellBasket.Exists(b => b.ObjectId == objectId);

        // retail: the trade, salvage and housing panels set the same state on what is on their lists
        public bool IsStagedForTrade(uint objectId) =>
            Trade.Visible && Trade.SelfItems.Exists(t => t.ObjectId == objectId)
            || Salvage.IsOpen && Salvage.Contains(objectId)
            || Slumlord.IsOpen && (Slumlord.BuyStagedItems.Exists(t => t.ObjectId == objectId) || Slumlord.RentStagedItems.Exists(t => t.ObjectId == objectId));

        public uint[] GetListedItems()
        {
            if (!Salvage.IsOpen && !Slumlord.IsOpen)
                return [];

            var listed = new List<uint>();

            if (Salvage.IsOpen)
                listed.AddRange(Salvage.Items.Select(t => t.ObjectId));
            if (Slumlord.IsOpen)
                listed.AddRange(Slumlord.BuyStagedItems.Concat(Slumlord.RentStagedItems).Select(t => t.ObjectId));

            return listed.ToArray();
        }

        private int[] envPageHeights;

        // retail: gmEnvPanelUI is as high as the panel it shows
        private void FitEnvPanel(int shown)
        {
            // as authored, since a page anchored to both edges follows the panel
            envPageHeights ??= new[] { null, tradePanel, slumlordPage, salvagePage, vendorPage, groundContainerPage }
                .Select(page => page?.AuthoredHeight ?? 0).ToArray();
            var hosted = shown switch { 1 => tradeHostedInEnvPanel, 2 => slumlordHostedInEnvPanel, 3 => salvageHostedInEnvPanel, _ => true };
            if (hosted && envPageHeights[shown] > 0)
                envPanel.ResizeAuthored(envPanel.AuthoredWidth, envPageHeights[shown]);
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

            // retail: gmEnvPanelUI::RecvNotice_SetPanelVisibility shows the panel opened last and closes the one it takes the place of.
            var open = 0;
            if (tradeHostedInEnvPanel && Trade.Visible)
                open |= 1 << 1;
            if (slumlordHostedInEnvPanel && Slumlord.IsOpen && slumlordPage != null)
                open |= 1 << 2;
            if (salvageHostedInEnvPanel && Salvage.IsOpen && salvagePage != null)
                open |= 1 << 3;
            if (Vendor.IsOpen && vendorPage != null)
                open |= 1 << 4;
            if (GroundContainer.IsOpen && groundContainerPage != null)
                open |= 1 << 5;

            var opened = open & ~lastOpenEnvPanels;
            lastOpenEnvPanels = open;
            // Without a new one the shown panel stays, and when it has closed any other still open takes over.
            var activeEnv = opened != 0 ? BitOperations.TrailingZeroCount(opened)
                : (open & (1 << lastActiveEnvPanel)) != 0 ? lastActiveEnvPanel
                : open != 0 ? BitOperations.TrailingZeroCount(open)
                : 0;

            if (activeEnv != lastActiveEnvPanel && activeEnv != 0)
            {
                if (activeEnv != 1 && (open & (1 << 1)) != 0)
                    CloseTradePanel();
                if (activeEnv != 2 && Slumlord.IsOpen)
                    CloseSlumlordPanel(notify: true);
                if (activeEnv != 3 && Salvage.IsOpen)
                    CloseSalvagePanel(notify: true);
                if (activeEnv != 4 && Vendor.IsOpen)
                    CloseVendor(confirmIfBasketsNonEmpty: false);
                if (activeEnv != 5 && GroundContainer.IsOpen)
                    CloseGroundContainer(notify: true);
            }
            if (activeEnv != lastActiveEnvPanel && activeEnv != 0)
                FitEnvPanel(activeEnv);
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
                var isRootSelected = rootItem != null && rootItem.ObjectId == selectedItemObjectId;
                var dragAccept = !ReferenceEquals(topSlot, dragHoverEl) ? 0u
                    : rootItem != null ? PackDragState(rootItem.ItemCount, rootItem.ItemsCapacity)
                    : UiElement.DragAcceptStateIntoContainer;
                if (rootItem != null)
                    UiElement.SetItemSlotContent(
                        topSlot,
                        ResolveIcon(rootItem.Icon),
                        selected: isRootSelected,
                        openContainer: isRootOpen,
                        capacityFraction: rootItem.CapacityFraction,
                        dragAcceptState: dragAccept,
                        tooltip: rootItem.Name);
                else
                    UiElement.SetItemSlotContent(topSlot, 0, openContainer: isRootOpen, dragAcceptState: dragAccept, tooltip: "Container");
            }

            if (groundSubPacksEl != null && groundSubPacksEl.Children.Count > 0)
            {
                // retail: UIElement_ItemList::ItemList_UpdateContainerListSize, a slot for each pack the container can hold
                var shownSubPacks = ShownGroundSubPacks;
                var packSlots = Math.Max(GroundContainer.RootContainer?.ContainersCapacity ?? 0, shownSubPacks.Count);
                for (var i = 0; i < groundSubPacksEl.Children.Count; i++)
                {
                    var slot = groundSubPacksEl.Children[i];
                    slot.Visible = i < packSlots;
                    if (i < shownSubPacks.Count)
                    {
                        var sub = shownSubPacks[i];
                        var isOpen = sub.ObjectId == GroundContainer.ActiveContainerId;
                        var dragAccept = ReferenceEquals(slot, dragHoverEl) && sub.ObjectId != draggedId ? PackDragState(sub.ItemCount, sub.ItemsCapacity) : 0u;
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(sub.Icon),
                            selected: sub.Selected,
                            openContainer: isOpen,
                            capacityFraction: sub.CapacityFraction,
                            ghosted: sub.ObjectId == draggedId || sub.ObjectId == WaitingItemId,
                            dragAcceptState: dragAccept,
                            tooltip: sub.Name);
                    }
                    else
                    {
                        UiElement.ResetItemSlotEmpty(slot);
                        if (ReferenceEquals(slot, dragHoverEl))
                            ShowEmptySlotDragAccept(slot, activeItemDrag.Value.Item.IsContainer ? UiElement.DragAcceptStateAccept : UiElement.DragAcceptStateRefuse);
                    }
                }
            }

            if (groundItemsEl != null && groundItemsEl.Children.Count > 0)
            {
                var shownItems = ShownGroundItems;
                var openContainer = GroundContainer.ActiveContainerId == GroundContainer.RootContainerId ? GroundContainer.RootContainer
                    : GroundContainer.SubContainers.Find(p => p.ObjectId == GroundContainer.ActiveContainerId);
                var capacity = Math.Max(shownItems.Count, openContainer?.ItemsCapacity ?? 0);
                groundItemsEl.ScrollItemListSlots(groundScroll, capacity);
                groundItemsScrollEl?.SyncScrollbar(groundScroll);
                var startIndex = groundItemsEl.ItemListFirstIndex;
                // retail: gmExternalContainerUI::OnItemListDragOver answers for this list alone, going by what a hook takes
                var stripState = draggedId != 0 && GroundAccepts?.Invoke(draggedId) == false ? UiElement.DragAcceptStateRefuse : UiElement.DragAcceptStateAccept;
                for (var i = 0; i < groundItemsEl.Children.Count; i++)
                {
                    var slot = groundItemsEl.Children[i];
                    var itemIdx = startIndex + i;
                    slot.Visible = itemIdx < capacity;
                    if (itemIdx < shownItems.Count)
                    {
                        var item = shownItems[itemIdx];
                        var dragAccept = ReferenceEquals(slot, dragHoverEl) && item.ObjectId != draggedId ? stripState : 0u;
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveIcon(item.Icon),
                            selected: item.Selected,
                            capacityFraction: item.CapacityFraction,
                            structureFraction: item.StructureFraction,
                            ghosted: item.ObjectId == draggedId || item.ObjectId == WaitingItemId,
                            dragAcceptState: dragAccept,
                            tooltip: FormatItemTooltip(item),
                            cooldownPhase: CooldownPhaseOf(item.ObjectId));
                    }
                    else
                    {
                        UiElement.ResetItemSlotEmpty(slot);
                        if (ReferenceEquals(slot, dragHoverEl))
                            ShowEmptySlotDragAccept(slot, stripState);
                    }
                }
            }
        }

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

        // retail: gmPaperDollUI::OnItemListDragOver
        private uint PaperdollSlotDragState(EquipMask slot)
        {
            var payload = activeItemDrag.Value;
            if (payload.Source == HudItemDragSource.ToolbarShortcut)
                return 0u;

            var valid = payload.Item.ValidLocations;
            if (slot == EquipMask.Shield && (valid & EquipMask.MeleeWeapon) != 0)
                valid |= slot;

            return (valid & slot) != 0 && IsWieldLegal?.Invoke(payload.Item.ObjectId) != false
                ? UiElement.DragAcceptStateAccept
                : UiElement.DragAcceptStateRefuse;
        }

        // retail: gmPaperDollUI::UpdateItemSlotTooltip
        private static string FormatWornTooltip(HudItemEntry item, EquipMask slot)
        {
            var name = item.AppropriateName;
            return (slot & WieldedSlotMask) != 0
                ? $"{name} (wielded)\nDouble-click to unwield"
                : $"{name} (worn)\nDouble-click to take off";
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
            return FormatStackName(item.StackCount, item.Name, item.PluralName);
        }

        // retail: UIElement_UIItem::UpdateTooltip
        private static string FormatStackName(int count, string name, string pluralName) =>
            count > 1 ? $"{count} {(string.IsNullOrEmpty(pluralName) ? name : pluralName)}" : name;

        private HudItemEntry FindEquippedForSlot(EquipMask slotMask)
        {
            foreach (var item in equippedItemList)
                if ((item.EquipSlot & slotMask) != 0)
                    return item;
            return null;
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
                if (lastItemClickObjectId == item.ObjectId && hudElapsedSeconds - lastItemClickTime <= InputSettings.DoubleClickSeconds)
                    Salvage.RemoveItem(item.ObjectId);
                else
                    SelectListedItem(item);
                lastItemClickObjectId = item.ObjectId;
                lastItemClickTime = hudElapsedSeconds;
                return;
            }

            if (clicked.Source == HudItemDragSource.Slumlord)
            {
                SelectListedItem(item);
                return;
            }

            if (clicked.Source == HudItemDragSource.ToolbarShortcut)
            {
                // Retail toolbar shortcuts select on single-click and activate on double-click (spells still cast on double-click or hotkey).
                var isDoubleShortcut = item.ObjectId == lastItemClickObjectId
                    && (hudElapsedSeconds - lastItemClickTime) <= InputSettings.DoubleClickSeconds;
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
            var isDouble = !onDollModel && hudElapsedSeconds - lastItemClickTime <= InputSettings.DoubleClickSeconds && lastItemClickObjectId == item.ObjectId;
            lastItemClickTime = isDouble ? -10.0 : hudElapsedSeconds;
            lastItemClickObjectId = item.ObjectId;

            SelectHudItem(item);
            if (isDouble)
                ItemActivated?.Invoke(item);
            else
                InventoryItemClicked?.Invoke(item);
        }

        // retail: UIElement_ItemList selects the thing of a list that is clicked
        private void SelectListedItem(HudItemEntry item)
        {
            SelectHudItem(item);
            InventoryItemClicked?.Invoke(item);
        }

        private void ShowTransientNotice(string text)
        {
            AddChatMessage(text, null, (ChatMessageType)ChatManager.TransientNoticeChannel);
        }

        private void ResolveItemDrop(HudItemDragPayload payload, int x, int y)
        {
            var isMainPackDrag = payload.Item != null && MainPackId != 0 && payload.Item.ObjectId == MainPackId;
            var onSlot = TryFindItemSlotAt(x, y, out var target);
            if (onSlot && target.Source == HudItemDragSource.ToolbarShortcut)
            {
                ItemDroppedOnShortcut?.Invoke(payload, target.SlotIndex);
                return;
            }

            // retail: everything but the toolbar's slots refuses a shortcut (drop flag 4), which left the bar when the drag began
            if (payload.Source == HudItemDragSource.ToolbarShortcut)
                return;

            if (isMainPackDrag)
                return;

            if (onSlot)
            {
                // retail: UIElement_ItemList::AcceptDragObject takes nothing more for a list with a pending item
                var (listId, packList) = target.Source switch
                {
                    HudItemDragSource.InventoryGrid or HudItemDragSource.GroundContainer => (target.ContainerId, false),
                    HudItemDragSource.SidePack when target.SlotIndex >= 0 => (MainPackId, true),
                    HudItemDragSource.GroundSubPack when target.SlotIndex >= 0 => (GroundContainer.RootContainerId, true),
                    _ => (0u, false)
                };
                if (PendingPlacement is { } pending && pending.ContainerId == listId && pending.Item.IsContainer == packList && (packList || !payload.Item.IsContainer))
                {
                    ShowTransientNotice($"Already attempting to place {pending.Name} here");
                    return;
                }
                if (WaitingItemId == 0)
                    WaitingItemId = payload.Item.ObjectId;

                switch (target.Source)
                {
                    case HudItemDragSource.Paperdoll:
                        ItemDroppedOnPaperdoll?.Invoke(payload, target.EquipMask);
                        return;

                    case HudItemDragSource.SidePack:
                    case HudItemDragSource.GroundSubPack:
                        // retail: UIElement_ItemList::AcceptDragObject treats the packs of an open container as it does the character's
                        var packsOf = target.Source == HudItemDragSource.SidePack ? MainPackId : GroundContainer.RootContainerId;
                        if (packsOf == 0)
                            return;

                        // A place of -1 is a container's own icon, which also takes the item onto a stack it holds.
                        if (target.SlotIndex == -1)
                            ItemDroppedOnContainer?.Invoke(payload, packsOf, -1);
                        else if (payload.Item.IsContainer)
                            ItemDroppedOnContainer?.Invoke(payload, packsOf, Math.Max(0, target.SlotIndex));
                        else if (target.Item == null)
                            ShowTransientNotice("Cannot place item in container list");
                        else if (target.Item.ObjectId != payload.Item.ObjectId)
                            ItemDroppedOnContainer?.Invoke(payload, target.Item.ObjectId, -1);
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

            // Retail gmToolbarUI::HandleDropRelease: dropping a non-shortcut item onto the toolbar Inventory tab stows it in the backpack.
            if (toolbarTabButtons.TryGetValue(HudPanelTab.Inventory, out var invBtn)
                && invBtn != null && invBtn.Visible && invBtn.Bounds.Contains(x, y) && MainPackId != 0)
            {
                ItemStowed?.Invoke(payload.Item.ObjectId);
                return;
            }

            if (!ContainsPoint(x, y))
            {
                if (WaitingItemId == 0 && payload.Item != null)
                    WaitingItemId = payload.Item.ObjectId;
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
        }

        /// <summary>
        /// The item of the icon under the pointer, 0 for an empty slot, or null when the pointer is on no item slot.
        /// retail: UIElement_SmartBoxWrapper::FindObject, which looks in the world only when the element under the pointer holds no item.
        /// </summary>
        public uint? ItemUnderPointer
        {
            get
            {
                var x = lastMouseX;
                var y = lastMouseY;
                if (TryFindItemSlotAt(x, y, out var slotHit) && !slotHit.IsDropOnlyMask)
                    return slotHit.Item?.ObjectId ?? 0;

                if (Vendor.IsOpen && vendorPage != null && vendorPage.Visible && vendorPage.Bounds.Contains(x, y))
                {
                    if (Vendor.ActiveTab == 0)
                        foreach (var (slot, fallbackRect, idx) in visibleVendorStockSlots)
                            if (HitSlotOrRect(slot, fallbackRect, x, y, out _) && idx >= 0 && idx < Vendor.StockItems.Count)
                                return Vendor.StockItems[idx].ObjectId;
                    if (Vendor.ActiveTab == 1)
                        foreach (var (slot, fallbackRect, idx) in visibleVendorBuySlots)
                            if (HitSlotOrRect(slot, fallbackRect, x, y, out _) && idx >= 0 && idx < Vendor.BuyBasket.Count)
                                return Vendor.BuyBasket[idx].ObjectId;
                    if (Vendor.ActiveTab == 2)
                        foreach (var (slot, fallbackRect, idx) in visibleVendorSellSlots)
                            if (HitSlotOrRect(slot, fallbackRect, x, y, out _) && idx >= 0 && idx < Vendor.SellBasket.Count)
                                return Vendor.SellBasket[idx].ObjectId;
                }

                HudItemEntry listed = null;
                if (Trade.Visible && tradePanel != null && tradePanel.Visible && tradePanel.Bounds.Contains(x, y))
                {
                    if (!TryHitTradeListItem(tradePartnerListEl, Trade.PartnerItems, x, y, out listed))
                        TryHitTradeListItem(tradeSelfListEl, Trade.SelfItems, x, y, out listed);
                }
                else if (Salvage.IsOpen)
                    TryHitTradeListItem(salvageItemsListEl, Salvage.Items, x, y, out listed);

                if (listed == null && Slumlord.IsOpen && slumlordPage != null && slumlordPage.Visible)
                    TryHitTradeListItem(Slumlord.ActiveTab == 0 ? slumlordBuyListEl : slumlordMaintListEl, Slumlord.ActiveStagedItems, x, y, out listed);

                return listed?.ObjectId;
            }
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
            if (envPanel != null && envPanel.Visible && groundContainerPage?.Visible == true && GroundContainer.IsOpen && envPanel.Bounds.Contains(x, y))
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
                        var sub = i < ShownGroundSubPacks.Count ? ShownGroundSubPacks[i] : null;
                        hit = new ItemSlotHit(HudItemDragSource.GroundSubPack, slot, sub, GroundContainer.RootContainerId, i, EquipMask.None);
                        return true;
                    }
                }
                if (groundItemsEl != null && groundItemsEl.Visible && groundItemsEl.Bounds.Contains(x, y))
                {
                    var startIndex = groundItemsEl.ItemListFirstIndex;
                    for (var i = 0; i < groundItemsEl.Children.Count; i++)
                    {
                        var slot = groundItemsEl.Children[i];
                        if (!slot.Visible || !slot.Bounds.Contains(x, y))
                            continue;
                        var itemIdx = startIndex + i;
                        var item = itemIdx < ShownGroundItems.Count ? ShownGroundItems[itemIdx] : null;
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

                if (invSidePacksEl != null && invSidePacksEl.Visible && invSidePacksEl.Bounds.Contains(x, y))
                {
                    for (var i = 0; i < invSidePacksEl.Children.Count; i++)
                    {
                        var slot = invSidePacksEl.Children[i];
                        if (!slot.Visible || !slot.Bounds.Contains(x, y))
                            continue;
                        var packIdx = invSidePacksEl.ItemListFirstIndex + i;
                        var pack = packIdx < ShownSidePacks.Count ? ShownSidePacks[packIdx] : null;
                        hit = new ItemSlotHit(HudItemDragSource.SidePack, slot, pack, MainPackId, packIdx, EquipMask.None);
                        return true;
                    }
                }

                if (invItemGridEl != null && invItemGridEl.Visible && invItemGridEl.Bounds.Contains(x, y))
                {
                    var activeItems = GetActiveInventoryItems();
                    var activeContainer = ActiveInventoryContainerId != 0 ? ActiveInventoryContainerId : MainPackId;
                    var startIndex = invItemGridEl.ItemListFirstIndex;
                    for (var i = 0; i < invItemGridEl.Children.Count; i++)
                    {
                        var slot = invItemGridEl.Children[i];
                        if (!slot.Visible || !slot.Bounds.Contains(x, y))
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

        private const uint GroundContainerPageId = 0x1000005Du;
        private const uint GroundContainerTopId = 0x10000064u;
        private const uint GroundContainerSubPacksId = 0x10000067u;
        private const uint GroundContainerCloseBtnId = 0x10000068u;
        private const uint GroundContainerItemGridId = 0x1000006Au;

        private const uint InventoryTitleId = 0x100001D3u;
        private const uint InventoryContentsTitleId = 0x100001C5u;
        private const uint InventoryItemGridId = 0x100001C6u;
        private const uint InventoryTopContainerId = 0x100001C9u;
        private const uint InventorySidePacksId = 0x100001CAu;
        private const uint InventoryBurdenTextId = 0x100001D8u;
        private const uint InventoryBurdenMeterId = 0x100001D9u;
        public const uint PaperdollViewportElementId = PaperdollViewportId;
        public const float PaperdollHeadingDegrees = 191.3679f;

        private const uint PaperdollPanelId = 0x100001CDu;
        private const uint PaperdollViewportId = 0x100001D5u;
        private const uint PaperdollDragMaskId = 0x100001D6u;
        private const uint PaperdollDragOverlayId = 0x1000046Du;
        private const uint PaperdollDragLegalState = 0x10000040u;
        private const uint PaperdollDragIllegalState = 0x10000041u;
        private const EquipMask PaperdollBodyWearMask = (EquipMask)0x08007FFFu;
        private const uint PaperdollSlotsCheckboxId = 0x100005BEu;

        /// <summary>
        /// Retail gmPaperDollUI::UpdateForRace camera framing per heritage group (looking along +Y).
        /// </summary>
        public static Vector3 GetPaperdollCameraPosition(HeritageGroup heritage)
        {
            return heritage switch
            {
                HeritageGroup.Gearknight or HeritageGroup.Tumerok => new Vector3(0.12f, -3.00f, 0.88f),
                HeritageGroup.Lugian => new Vector3(0.12f, -3.40f, 1.00f),
                HeritageGroup.Empyrean or HeritageGroup.Olthoi or HeritageGroup.OlthoiAcid => new Vector3(0.12f, -3.40f, 0.88f),
                _ => new Vector3(0.12f, -2.40f, 0.88f)
            };
        }

        private const EquipMask WeaponReadySlotMask = EquipMask.MeleeWeapon | EquipMask.MissileWeapon | EquipMask.Held | EquipMask.TwoHanded;
        private const EquipMask WieldedSlotMask = WeaponReadySlotMask | EquipMask.MissileAmmo | EquipMask.Shield | EquipMask.TrinketOne
            | EquipMask.Cloak | EquipMask.SigilOne | EquipMask.SigilTwo | EquipMask.SigilThree;

        // Retail gmPaperDollUI 24 EquipMask slots.
        private static readonly (uint ElementId, EquipMask Mask, string EmptyTooltip)[] PaperdollSlotDefinitions =
        {
            (0x100001DAu, EquipMask.NeckWear, "Drag necklaces here to wear them"),
            (0x100001DBu, EquipMask.WristWearLeft, "Drag bracelets here to wear them"),
            (0x100001DCu, EquipMask.FingerWearLeft, "Drag rings here to wear them"),
            (0x100001DDu, EquipMask.WristWearRight, "Drag bracelets here to wear them"),
            (0x100001DEu, EquipMask.FingerWearRight, "Drag rings here to wear them"),
            (0x100001DFu, WeaponReadySlotMask, "Drag weapons here to wield them"),
            (0x100001E0u, EquipMask.MissileAmmo, "Drag missile ammunition here to wield it"),
            (0x100001E1u, EquipMask.Shield, "Drag shields here to wield them"),
            (0x100001E2u, EquipMask.ChestWear, "Drag clothing items here to wear them"),
            (0x100001E3u, EquipMask.UpperLegWear, "Drag clothing items here to wear them"),
            (0x1000058Eu, EquipMask.TrinketOne, "Drag trinkets here to activate them"),
            (0x10000595u, EquipMask.SigilOne, "Drag a Blue Aetheria sigil here to activate it"),
            (0x10000596u, EquipMask.SigilTwo, "Drag a Yellow Aetheria sigil here to activate it"),
            (0x10000597u, EquipMask.SigilThree, "Drag a Red Aetheria sigil here to activate it"),
            (0x100005ABu, EquipMask.HeadWear, "Drag head items here to wear them"),
            (0x100005ACu, EquipMask.ChestArmor, "Drag chest items here to wear them"),
            (0x100005ADu, EquipMask.AbdomenArmor, "Drag abdomen items here to wear them"),
            (0x100005AEu, EquipMask.UpperArmArmor, "Drag upper arm items here to wear them"),
            (0x100005AFu, EquipMask.LowerArmArmor, "Drag lower arm items here to wear them"),
            (0x100005B0u, EquipMask.HandWear, "Drag glove items here to wear them"),
            (0x100005B1u, EquipMask.UpperLegArmor, "Drag upper leg items here to wear them"),
            (0x100005B2u, EquipMask.LowerLegArmor, "Drag lower leg items here to wear them"),
            (0x100005B3u, EquipMask.FootWear, "Drag foot coverings here to wear them"),
            (0x100005E9u, EquipMask.Cloak, "Drag cloaks here to activate them")
        };

        private static readonly uint[] PaperdollBodySlotIds =
        {
            0x100005ABu, 0x100005ACu, 0x100005ADu, 0x100005AEu, 0x100005AFu, 0x100005B0u, 0x100005B1u, 0x100005B2u, 0x100005B3u
        };

        private static readonly uint[] PaperdollAetheriaSlotIds =
        {
            0x10000595u, 0x10000596u, 0x10000597u
        };

        // Retail gmPaperDollUI::PostInit hides the 9 body-armor slot overlays (toggled by the Slots checkbox) and 3 Aetheria sigil slots by default.
        private static readonly uint[] DefaultHiddenPaperDollSlots =
        {
            0x100005ABu, 0x100005ACu, 0x100005ADu, 0x100005AEu, 0x100005AFu, 0x100005B0u, 0x100005B1u, 0x100005B2u, 0x100005B3u,
            0x10000595u, 0x10000596u, 0x10000597u
        };

        private readonly List<HudItemEntry> inventoryItems = new List<HudItemEntry>();
        private readonly List<HudItemEntry> sidePacks = new List<HudItemEntry>();

        private readonly Dictionary<EquipMask, HudItemEntry> equippedItems = new Dictionary<EquipMask, HudItemEntry>();
        private readonly List<HudItemEntry> equippedItemList = new List<HudItemEntry>();

        private UiElement groundContainerPage;
        private UiElement groundTopEl;
        private UiElement groundSubPacksEl;
        private UiElement groundItemsEl;
        private UiElement groundItemsScrollEl;
        private readonly ScrollState groundScroll = new ScrollState();

        private UiElement invTitleEl;
        private UiElement invContentsEl;
        private UiElement invBurdenTextEl;
        private UiElement invBurdenMeterEl;
        private UiElement invTopContainerEl;
        private UiElement invSidePacksEl;
        private UiElement invPackScrollEl;
        private readonly ScrollState packScroll = new ScrollState();
        private UiElement invItemGridEl;
        private UiElement invGridScrollEl;
        private readonly ScrollState invScroll = new ScrollState();
        private UiElement paperdollPanelEl;
        private UiElement paperdollViewportEl;
        private UiElement paperdollDragMaskEl;
        private UiElement paperdollDragOverlayEl;
        private UiElement paperdollSlotsCheckboxEl;
        private readonly List<(UiElement SlotList, EquipMask Mask, string EmptyTooltip)> paperdollSlots = new List<(UiElement, EquipMask, string)>();

        private double lastItemClickTime = -10.0;
        private uint lastItemClickObjectId;

        private PendingItemDrag? pendingItemDrag;

        private (uint ContainerId, int Index, HudItemEntry Item, string Name)? PendingPlacement;

        // retail: ACCWeenieObject's waiting state, which greys the item wherever it shows
        public uint WaitingItemId { get; private set; }

        private HudUseTargetState? useTargetState;

        private readonly record struct ItemSlotHit(
            HudItemDragSource Source,
            UiElement SlotElement,
            HudItemEntry Item,
            uint ContainerId,
            int SlotIndex,
            EquipMask EquipMask,
            bool IsDropOnlyMask = false);

        public Action<HudItemDragPayload> ItemDroppedOnSalvage { get; set; }
        public Action<HudItemDragPayload> ItemDroppedOnSlumlord { get; set; }

        public Action<HudItemEntry> InventoryItemClicked { get; set; }
        public Action<HudItemEntry> ItemRightClicked { get; set; }
        public Action<HudItemEntry> ItemActivated { get; set; }
        public Action<uint> GroundContainerClosed { get; set; }
        public Action<uint> GroundContainerSubPackSelected { get; set; }
        public Action<HudItemDragPayload, uint, int> ItemDroppedOnContainer { get; set; }
        public Action<uint> ItemStowed { get; set; }
        public Action<HudItemDragPayload, HudItemEntry> ItemDroppedOnItem { get; set; }
        public Action<HudItemDragPayload, EquipMask> ItemDroppedOnPaperdoll { get; set; }
        public Action<HudItemDragPayload, int, int> ItemDroppedOnWorld { get; set; }
        public Action<uint> UseTargetSelected { get; set; }
        public Action<uint> ActionTargetUseSelected { get; set; }
        public Action<HudItemDragPayload> ItemDroppedOnVendor { get; set; }
        public Action<HudItemDragPayload> ItemDroppedOnTrade { get; set; }

        public uint MainPackId { get; private set; }
        public int MainPackItemsCapacity { get; set; }
        public int MainPackContainersCapacity { get; set; }
        public uint ActiveInventoryContainerId { get; set; }
        public IReadOnlyList<HudItemEntry> InventoryItems => inventoryItems;
        public IReadOnlyList<HudItemEntry> SidePacks => sidePacks;
        public IReadOnlyDictionary<EquipMask, HudItemEntry> EquippedItems => equippedItems;
        public HudGroundContainerState GroundContainer { get; } = new HudGroundContainerState();
        public bool ShowPaperdollBodySlots { get; set; }
        public bool IsPaperdollViewportActive => ShowPanelsDock && ActiveTab == HudPanelTab.Inventory && !ShowPaperdollBodySlots && paperdollViewportEl != null && paperdollViewportEl.Visible;
        public UiRect PaperdollViewportRect => IsPaperdollViewportActive ? paperdollViewportEl.Bounds : default;

        // The Slots checkbox lies over the doll's viewport and keeps its own presses.
        private bool IsOnPaperdollModel(int x, int y) => IsPaperdollViewportActive && PaperdollViewportRect.Contains(x, y)
            && paperdollSlotsCheckboxEl?.Bounds.Contains(x, y) != true;

        public int AetheriaSlotsMask { get; set; }
        public HudUseTargetState? UseTarget => useTargetState;
        public bool IsUseTargetMode => useTargetState.HasValue;
        public bool IsDraggingItem => activeItemDrag.HasValue;
        public HudItemDragPayload? ActiveItemDrag => activeItemDrag;

        private void BindInventoryPanelElements(UiElement body)
        {
            dockContent = body.FindById(PanelsInventorySlotId) ?? body;
            dockContent.ClipChildren = true;
            dockContent.PopulateItemListSlots();

            foreach (var hiddenSlot in DefaultHiddenPaperDollSlots)
                HideById(dockContent, hiddenSlot);

            invTitleEl = dockContent.FindById(InventoryTitleId);
            invContentsEl = dockContent.FindById(InventoryContentsTitleId);
            invBurdenTextEl = dockContent.FindById(InventoryBurdenTextId);
            invBurdenMeterEl = dockContent.FindById(InventoryBurdenMeterId);
            invTopContainerEl = dockContent.FindById(InventoryTopContainerId);
            invSidePacksEl = dockContent.FindById(InventorySidePacksId);
            invItemGridEl = dockContent.FindById(InventoryItemGridId);
            invGridScrollEl = dockContent.ScrollbarOf(invItemGridEl);
            ShowScrollbar(invGridScrollEl);
            if (invItemGridEl != null)
                BindScroll(invItemGridEl, invGridScrollEl, invScroll);
            invPackScrollEl = dockContent.ScrollbarOf(invSidePacksEl);
            ShowScrollbar(invPackScrollEl);
            BindScroll(invSidePacksEl, invPackScrollEl, packScroll);

            paperdollPanelEl = dockContent.FindById(PaperdollPanelId) ?? dockContent;
            paperdollViewportEl = paperdollPanelEl.FindById(PaperdollViewportId);
            if (paperdollViewportEl != null)
                paperdollViewportEl.CustomDraw = (el, list, clip) =>
                {
                    if (IsPaperdollViewportActive && !el.Bounds.IsEmpty)
                        list.AddViewport(PaperdollViewportElementId, el.Bounds, clip);
                };
            paperdollDragMaskEl = paperdollPanelEl.FindById(PaperdollDragMaskId);
            paperdollDragOverlayEl = paperdollPanelEl.FindById(PaperdollDragOverlayId);
            if (paperdollDragOverlayEl != null)
                paperdollDragOverlayEl.Visible = false;
            paperdollSlotsCheckboxEl = paperdollPanelEl.FindById(PaperdollSlotsCheckboxId);
            if (paperdollSlotsCheckboxEl != null)
                paperdollSlotsCheckboxEl.Clicked = _ => SetShowPaperdollBodySlots(!ShowPaperdollBodySlots);
            paperdollSlots.Clear();
            foreach (var (slotId, mask, emptyTooltip) in PaperdollSlotDefinitions)
            {
                var slotList = paperdollPanelEl.FindById(slotId);
                if (slotList != null)
                    paperdollSlots.Add((slotList, mask, emptyTooltip));
            }
            ApplyPaperdollSlotVisibility();
        }

        private void BindGroundContainerElements()
        {
            // Hide sibling environment pages (vendor, salvage, slumlord) until their own slices mount them.
            var containerParent = groundContainerPage.Parent;
            if (containerParent != null)
                foreach (var sibling in containerParent.Children)
                    sibling.Visible = sibling == groundContainerPage;

            groundTopEl = groundContainerPage.FindById(GroundContainerTopId);
            groundSubPacksEl = groundContainerPage.FindById(GroundContainerSubPacksId);
            groundItemsEl = groundContainerPage.FindById(GroundContainerItemGridId);
            groundItemsScrollEl = groundContainerPage.ScrollbarOf(groundItemsEl);
            BindScroll(groundItemsEl, groundItemsScrollEl, groundScroll);
            var groundCloseBtn = groundContainerPage.FindById(GroundContainerCloseBtnId);
            if (groundCloseBtn != null)
                groundCloseBtn.Clicked = _ => CloseGroundContainer(notify: true);
        }

        private bool HandlePaperdollModelMouseDown(int x, int y)
        {
            if (IsOnPaperdollModel(x, y) && (!TryFindItemSlotAt(x, y, out var pdSlot) || pdSlot.IsDropOnlyMask))
            {
                BlurTextInputs();
                if (TryPickPaperdollModelItem(x, y, out var modelItem, out var modelMask))
                {
                    // retail: gmPaperDollUI::ListenToElementMessage, in target mode the whole doll is the player
                    if (IsUseTargetMode)
                        DispatchUseTargetSelection(MainPackId);
                    else
                        pendingItemDrag = new PendingItemDrag(new HudItemDragPayload(modelItem, HudItemDragSource.Paperdoll, 0, -1, modelMask, 0), x, y);
                }
                return true;
            }
            return false;
        }

        private bool HandleItemSlotMouseDown(int x, int y)
        {
            // Item slots (inventory grid, main/side packs, 24 paperdoll slots, ground container, toolbar shortcuts).
            if (TryFindItemSlotAt(x, y, out var slotHit) && !slotHit.IsDropOnlyMask && !IsCovered(slotHit.SlotElement, x, y))
            {
                BlurTextInputs();
                if (IsUseTargetMode && slotHit.Item != null)
                {
                    DispatchUseTargetSelection(slotHit.Item.ObjectId);
                    return true;
                }

                if (slotHit.Source == HudItemDragSource.SidePack && slotHit.SlotIndex == -1 && slotHit.Item == null)
                {
                    // Main pack icon clicked when MainPackId is unset: switch view back to main pack.
                    SelectInventoryContainer(MainPackId);
                    return true;
                }

                if (slotHit.Source == HudItemDragSource.GroundSubPack && slotHit.SlotIndex == -1 && GroundContainer.RootContainerId != 0)
                {
                    var rootId = GroundContainer.RootContainerId;
                    // retail: UIElement_ItemList::ListenToElementMessage, a double-click uses the container, which closes it
                    if (lastItemClickObjectId == rootId && hudElapsedSeconds - lastItemClickTime <= InputSettings.DoubleClickSeconds)
                        CloseGroundContainer(notify: true);
                    else
                        GroundContainerSubPackSelected?.Invoke(rootId);
                    lastItemClickObjectId = rootId;
                    lastItemClickTime = hudElapsedSeconds;
                    return true;
                }

                if (slotHit.Item != null)
                {
                    var split = 0;
                    if (slotHit.Item.StackCount >= 2)
                    {
                        if (slotHit.Item.ObjectId == selectedItemObjectId && SelectedItemStackCount >= 2 && SelectedStackSplitAmount >= 1 && SelectedStackSplitAmount < slotHit.Item.StackCount)
                            split = SelectedStackSplitAmount;
                    }
                    var payload = new HudItemDragPayload(
                        slotHit.Item,
                        slotHit.Source,
                        slotHit.ContainerId,
                        slotHit.SlotIndex,
                        slotHit.EquipMask,
                        split);
                    pendingItemDrag = new PendingItemDrag(payload, x, y);
                    return true;
                }
            }
            return false;
        }

        private bool HandlePaperdollModelRightClick(int x, int y)
        {
            if (IsOnPaperdollModel(x, y) && (!TryFindItemSlotAt(x, y, out var pdRightSlot) || pdRightSlot.IsDropOnlyMask)
                && TryPickPaperdollModelItem(x, y, out var rightModelItem, out _))
            {
                SelectHudItem(rightModelItem);
                if (ItemRightClicked != null)
                    ItemRightClicked(rightModelItem);
                else
                    InventoryItemClicked?.Invoke(rightModelItem);
                return true;
            }
            return false;
        }

        private bool HandleItemSlotRightClick(int x, int y)
        {
            if (TryFindItemSlotAt(x, y, out var slotHit) && slotHit.Item != null && !IsCovered(slotHit.SlotElement, x, y))
            {
                SelectHudItem(slotHit.Item);
                if (ItemRightClicked != null)
                    ItemRightClicked(slotHit.Item);
                else
                    InventoryItemClicked?.Invoke(slotHit.Item);
                return true;
            }
            return false;
        }
    }
}
