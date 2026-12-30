using System;
using System.Collections.Generic;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        private const uint ToolbarRootId = 0x10000603u;
        private const uint TargetNameId = 0x1000019Fu;
        private const uint TargetHealthId = 0x100001A1u;
        private const uint TargetItemManaId = 0x100001A2u;
        private const uint TargetStackEntryId = 0x100001A3u;
        private const uint TargetStackSliderId = 0x100001A4u;
        private const uint TabSocialId = 0x10000197u;
        private const uint TabMagicId = 0x10000198u;
        private const uint TabCharId = 0x10000199u;
        private const uint TabJournalId = 0x1000055Au;
        private const uint TabMapId = 0x1000019Au;
        private const uint TabOptionsId = 0x1000019Bu;
        private const uint TabInventoryId = 0x100001B1u;
        private const uint ToolbarInvDragOverlayId = 0x1000046Cu;
        private const uint ToolbarInvDragAcceptState = 0x10000046u;
        private const uint ToolbarSelFieldId = 0x1000019Eu;
        private const uint ToolbarSelFieldHealthState = 0x1000000Bu;
        private const uint ToolbarSelFieldStackState = 0x1000000Cu;
        private const uint ToolbarUseBtnId = 0x1000019Du;
        private const uint ToolbarExamineBtnId = 0x100001A5u;
        private const uint ToolbarStancePeaceId = 0x10000192u;
        private const uint ToolbarStanceMeleeId = 0x10000193u;
        private const uint ToolbarStanceMissileId = 0x10000194u;
        private const uint ToolbarStanceMagicId = 0x10000195u;

        private static readonly uint[] ToolbarShortcutSlotIds =
        {
            0x100001A7u, 0x100001A8u, 0x100001A9u, 0x100001AAu, 0x100001ABu,
            0x100001ACu, 0x100001ADu, 0x100001AEu, 0x100001AFu,
            0x100006B7u, 0x100006B8u, 0x100006B9u, 0x100006BAu, 0x100006BBu,
            0x100006BCu, 0x100006BDu, 0x100006BEu, 0x100006BFu
        };

        private readonly HudShortcutEntry[] toolbarShortcuts = new HudShortcutEntry[18];

        private UiElement toolbarPanel;
        private UiElement toolbarSelFieldEl;
        private (bool HasTarget, uint ObjectId, bool IsStack) toolbarSelFieldShown;
        private UiElement toolbarUseBtn;
        private UiElement toolbarInvDragOverlayEl;
        private UiElement targetNameEl;
        private UiElement targetHealthEl;
        private UiElement targetItemManaEl;
        private UiElement targetStackEntryEl;
        private UiElement targetStackSliderEl;

        private readonly UiElement[] toolbarShortcutEls = new UiElement[18];

        private readonly Dictionary<HudPanelTab, UiElement> toolbarTabButtons = new Dictionary<HudPanelTab, UiElement>();

        private bool draggingStackSlider;

        public string TargetName { get; set; }

        /// <summary>
        /// The selected object's name without a count, which the cast button's tooltip has.
        /// </summary>
        public string TargetAppropriateName { get; set; }
        public float TargetHealthFraction { get; set; } = 1f;

        public TargetIndicatorState TargetIndicator { get; set; }

        public Action ExamineTargetRequested { get; set; }
        public Action UseSelectedRequested { get; set; }

        public bool SelectedTargetUseable { get; set; } = true;
        public bool TargetHasHealthBar { get; set; }

        /// <summary>A quick slot was chosen: its item is used, or only selected.</summary>
        public Action<int, bool> ShortcutActivated { get; set; }

        public Action<int> ShortcutRemoved { get; set; }

        public Action<HudItemDragPayload, int> ItemDroppedOnShortcut { get; set; }

        public IReadOnlyList<HudShortcutEntry> ToolbarShortcuts => toolbarShortcuts;

        public float? TargetItemManaFraction { get; set; }
        public int SelectedItemStackCount { get; private set; }
        public int SelectedStackSplitAmount { get; set; } = 1;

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
            var dragHoverEl = activeItemDrag.HasValue && TryFindItemSlotAt(lastMouseX, lastMouseY, out var hoverHit) ? hoverHit.SlotElement : null;
            var draggedId = activeItemDrag?.Item.ObjectId ?? 0u;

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
                        // retail: UIElement_UIItem::UIItem_Update, a shortcut shows what its item shows anywhere else
                        selected: entry.ObjectId == selectedItemObjectId,
                        capacityFraction: entry.CapacityFraction,
                        structureFraction: entry.StructureFraction,
                        ghosted: entry.ObjectId == draggedId || entry.ObjectId == WaitingItemId,
                        shortcutNumeral: i + 1,
                        dragAcceptState: dragAccept,
                        tooltip: entry.StackCount > 1 ? $"{entry.StackCount} {entry.Name}" : entry.Name,
                        cooldownPhase: CooldownPhaseOf(entry.ObjectId),
                        useAltNumeral: CurrentCombatMode == CombatMode.Magic,
                        forSale: IsStagedForSale(entry.ObjectId),
                        forTrade: IsStagedForTrade(entry.ObjectId));
                }
                else
                {
                    UiElement.ResetItemSlotEmpty(slot);
                    if (ReferenceEquals(slot, dragHoverEl))
                        ShowEmptySlotDragAccept(slot, UiElement.DragAcceptStateAccept);
                }
            }
        }

        private void UpdateStackSplitFromSlider()
        {
            if (targetStackSliderEl == null || SelectedItemStackCount < 2 || targetStackSliderEl.Bounds.Width <= 0)
                return;

            var frac = sliderDrag.Fraction(targetStackSliderEl, lastMouseX, lastMouseY);
            SelectedStackSplitAmount = Math.Min(1 + (int)(frac * SelectedItemStackCount), SelectedItemStackCount);
        }

        public void FocusStackSplitEntry()
        {
            if (SelectedItemStackCount < 2)
                return;

            FocusTextField(HudTextField.StackSplit);
            fieldEditor.SelectAll();
        }

        private void MountToolbar(UiElement toolbar)
        {
            // Toolbar 0x21000070 (310x100, bottom-right, clipped to row 1 at height 100).
            if (toolbar != null)
            {
                toolbarPanel = toolbar;
                toolbar.ClipChildren = true;
                toolbar.Draggable = true;
                toolbar.ApplyFloatyLockState(LockUi);
                toolbar.PopulateItemListSlots();

                toolbarSelFieldEl = toolbar.FindById(ToolbarSelFieldId);
                toolbarInvDragOverlayEl = toolbar.FindById(ToolbarInvDragOverlayId);
                if (toolbarInvDragOverlayEl != null)
                    toolbarInvDragOverlayEl.Visible = false;
                targetNameEl = toolbar.FindById(TargetNameId);
                targetHealthEl = toolbar.FindById(TargetHealthId);
                targetItemManaEl = toolbar.FindById(TargetItemManaId);
                targetStackEntryEl = toolbar.FindById(TargetStackEntryId);
                targetStackSliderEl = toolbar.FindById(TargetStackSliderId);
                if (targetItemManaEl != null)
                    targetItemManaEl.Visible = false;
                if (targetStackEntryEl != null)
                {
                    targetStackEntryEl.Visible = false;
                }
                if (targetStackSliderEl != null)
                    targetStackSliderEl.Visible = false;

                for (var i = 0; i < ToolbarShortcutSlotIds.Length; i++)
                    toolbarShortcutEls[i] = toolbar.FindById(ToolbarShortcutSlotIds[i]);

                stancePeaceEl = BindStanceIcon(toolbar, ToolbarStancePeaceId);
                stanceMeleeEl = BindStanceIcon(toolbar, ToolbarStanceMeleeId);
                stanceMissileEl = BindStanceIcon(toolbar, ToolbarStanceMissileId);
                stanceMagicEl = BindStanceIcon(toolbar, ToolbarStanceMagicId);

                BindTabClick(toolbar, TabInventoryId, HudPanelTab.Inventory);
                BindTabClick(toolbar, TabCharId, HudPanelTab.Paperdoll);
                BindTabClick(toolbar, TabMagicId, HudPanelTab.Spellbook);
                BindTabClick(toolbar, TabJournalId, HudPanelTab.Journal);
                BindTabClick(toolbar, TabMapId, HudPanelTab.Map);
                BindTabClick(toolbar, TabOptionsId, HudPanelTab.Options);
                BindTabClick(toolbar, TabSocialId, HudPanelTab.Social);
                toolbarUseBtn = toolbar.FindById(ToolbarUseBtnId);
                if (toolbarUseBtn != null)
                    toolbarUseBtn.Clicked = _ => UseSelectedRequested?.Invoke();
                var examineBtn = toolbar.FindById(ToolbarExamineBtnId);
                if (examineBtn != null)
                    examineBtn.Clicked = _ => ExamineTargetRequested?.Invoke();
                root.AddChild(toolbar);
            }
        }

        private void SyncToolbarElements()
        {
            var hasTarget = !string.IsNullOrEmpty(TargetName);
            if (targetNameEl != null)
                targetNameEl.Text = hasTarget ? TargetName : string.Empty;

            var showSplitter = hasTarget && SelectedItemStackCount >= 2;
            var showItemMana = hasTarget && !showSplitter && TargetItemManaFraction.HasValue;
            if (targetHealthEl != null)
            {
                // Retail gmToolbarUI hides the target health meter for non-attackable/non-creature items.
                targetHealthEl.Visible = hasTarget && !showSplitter && !showItemMana && (TargetHasHealthBar || TargetHealthFraction > 0f);
                targetHealthEl.SetMeterTarget(Math.Clamp(TargetHealthFraction, 0f, 1f));
            }
            if (targetItemManaEl != null)
            {
                targetItemManaEl.Visible = showItemMana;
                if (showItemMana)
                    targetItemManaEl.SetMeterTarget(Math.Clamp(TargetItemManaFraction.Value, 0f, 1f));
            }
            if (targetStackEntryEl != null)
            {
                targetStackEntryEl.Visible = showSplitter;
                if (showSplitter)
                    SyncTextField(HudTextField.StackSplit, Math.Clamp(SelectedStackSplitAmount, 1, SelectedItemStackCount).ToString());
            }
            if (targetStackSliderEl != null)
            {
                targetStackSliderEl.Visible = showSplitter;
                if (showSplitter && SelectedItemStackCount > 1)
                {
                    var frac = Math.Clamp(SelectedStackSplitAmount, 1, SelectedItemStackCount) / (float)SelectedItemStackCount;
                    var thumb = targetStackSliderEl.ScrollbarThumb;
                    if (thumb != null)
                    {
                        var trackW = Math.Max(0, targetStackSliderEl.AuthoredWidth - thumb.AuthoredWidth);
                        thumb.AuthoredX = (int)MathF.Round(frac * trackW);
                        targetStackSliderEl.FillFraction = 1f;
                    }
                    else
                        targetStackSliderEl.FillFraction = frac;
                }
            }

            if (toolbarUseBtn != null)
            {
                var canUse = !hasTarget || SelectedTargetUseable;
                toolbarUseBtn.SyncButtonState(canUse, IsHovered(toolbarUseBtn), ReferenceEquals(pressedElement, toolbarUseBtn));
            }
            // retail: gmToolbarUI::HandleSelectionChanged, where the state flashes the frame and then moves on by itself
            if (toolbarSelFieldEl != null && toolbarSelFieldShown != (hasTarget, selectedItemObjectId, showSplitter))
            {
                toolbarSelFieldShown = (hasTarget, selectedItemObjectId, showSplitter);
                toolbarSelFieldEl.SetState(0u);
                if (hasTarget)
                    toolbarSelFieldEl.SetState(showSplitter ? ToolbarSelFieldStackState : ToolbarSelFieldHealthState);
            }
            if (toolbarInvDragOverlayEl != null)
            {
                var hoverInvTab = activeItemDrag.HasValue
                    && activeItemDrag.Value.Source != HudItemDragSource.ToolbarShortcut
                    && toolbarTabButtons.TryGetValue(HudPanelTab.Inventory, out var invTabBtn)
                    && invTabBtn != null && invTabBtn.Visible && invTabBtn.Bounds.Contains(lastMouseX, lastMouseY);
                toolbarInvDragOverlayEl.Visible = hoverInvTab;
                if (hoverInvTab && toolbarInvDragOverlayEl.HasState(ToolbarInvDragAcceptState) && toolbarInvDragOverlayEl.StateId != ToolbarInvDragAcceptState)
                    toolbarInvDragOverlayEl.SetState(ToolbarInvDragAcceptState);
            }

            SyncToolbarShortcuts();
        }

        private bool HandleStackSliderMouseDown(int x, int y)
        {
            // Stack splitter slider interaction when a stack >= 2 is selected.
            if (targetStackSliderEl != null && targetStackSliderEl.Visible && SelectedItemStackCount >= 2 && targetStackSliderEl.Bounds.Contains(x, y))
            {
                BlurTextInputs();
                draggingStackSlider = true;
                if (!sliderDrag.Press(targetStackSliderEl, x, y))
                    UpdateStackSplitFromSlider();
                return true;
            }
            return false;
        }
    }
}
