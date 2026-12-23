using System;
using System.Collections.Generic;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        public bool ContainsPoint(int x, int y)
        {
            if (Keyboard.IsOpen || FindDialogAt(x, y) != null)
                return true;

            var hit = root.HitTest(x, y);
            return hit != null && hit != root;
        }

        public bool HandleMouseDown(int x, int y)
        {
            lastMouseX = x;
            lastMouseY = y;
            hoverIdleSeconds = 0.0;
            ActiveTooltipText = null;

            pressedDialog = FindDialogAt(x, y);
            if (pressedDialog != null)
            {
                pressedDialog.Host.HandleMouseDown(x, y, ShiftHeld);
                return true;
            }

            if (Keyboard.IsOpen)
            {
                foreach (var (rect, entry, slot) in visibleKeybindCells)
                    if (rect.Contains(x, y))
                    {
                        Keyboard.AwaitingEntry = entry;
                        Keyboard.AwaitingSlot = slot;
                        return true;
                    }
                foreach (var (rect, entry) in visibleKeybindClearButtons)
                    if (rect.Contains(x, y))
                    {
                        Keyboard.ClearEntry(entry);
                        return true;
                    }

                var kbHit = keyboardModalPanel?.HitTest(x, y);
                for (var cur = kbHit; cur != null; cur = cur.Parent)
                    if (cur.Clicked != null)
                    {
                        if (cur.Enabled && cur.StateId != UiElement.StateDisabled)
                            cur.Clicked(cur);
                        return true;
                    }
                return true;
            }

            if (Barber.IsOpen)
            {
                if (barberShadeScrollEl != null && barberShadeScrollEl.Visible && barberShadeScrollEl.Bounds.Contains(x, y))
                {
                    draggingBarberShade = true;
                    UpdateBarberShadeFromY(y);
                    return true;
                }
                if (barberRotateCwBtn != null && barberRotateCwBtn.Visible && barberRotateCwBtn.Bounds.Contains(x, y))
                {
                    barberRotateDir = 1;
                    Barber.HeadingDegrees = (Barber.HeadingDegrees + 15f) % 360f;
                    return true;
                }
                if (barberRotateCcwBtn != null && barberRotateCcwBtn.Visible && barberRotateCcwBtn.Bounds.Contains(x, y))
                {
                    barberRotateDir = -1;
                    Barber.HeadingDegrees = (Barber.HeadingDegrees - 15f + 360f) % 360f;
                    return true;
                }

                var barberHit = barberModalPanel?.HitTest(x, y);
                for (var cur = barberHit; cur != null; cur = cur.Parent)
                    if (cur.Clicked != null)
                    {
                        if (cur.Enabled && cur.StateId != UiElement.StateDisabled)
                            cur.Clicked(cur);
                        return true;
                    }
                return true;
            }

            if (activeDropdown != null)
            {
                if (activeDropdown.Popup.Bounds.Contains(x, y))
                {
                    HandleDropdownMouseDown(x, y);
                    return true;
                }

                var clickedSameAnchor = (activeDropdown.AnchorRect ?? activeDropdown.Anchor.Bounds).Contains(x, y);
                CloseDropdown();
                if (clickedSameAnchor)
                    return true;
            }

            // Stack splitter slider interaction when a stack >= 2 is selected.
            if (targetStackSliderEl != null && targetStackSliderEl.Visible && SelectedItemStackCount >= 2 && targetStackSliderEl.Bounds.Contains(x, y))
            {
                BlurTextInputs();
                draggingStackSlider = true;
                if (!BeginSliderDrag(targetStackSliderEl, x, y))
                    UpdateStackSplitFromSlider();
                return true;
            }

            // Combat panel desired-power slider & hold-to-charge High/Mid/Low buttons (<COMB> -> 0x1000005C).
            if (combPanel != null && combPanel.Visible && combatWindowPage != null && combatWindowPage.Visible && combPanel.Bounds.Contains(x, y))
            {
                if (combatDesiredPowerEl != null && combatDesiredPowerEl.Visible && combatDesiredPowerEl.Bounds.Contains(x, y))
                {
                    draggingPowerSlider = true;
                    if (!BeginSliderDrag(combatDesiredPowerEl, x, y))
                        UpdateDesiredPowerFromSlider();
                    return true;
                }
                if (combatHighBtn != null && combatHighBtn.Visible && combatHighBtn.Bounds.Contains(x, y))
                {
                    PressAttackButton(combatHighBtn, AttackHeight.High);
                    return true;
                }
                if (combatMedBtn != null && combatMedBtn.Visible && combatMedBtn.Bounds.Contains(x, y))
                {
                    PressAttackButton(combatMedBtn, AttackHeight.Medium);
                    return true;
                }
                if (combatLowBtn != null && combatLowBtn.Visible && combatLowBtn.Bounds.Contains(x, y))
                {
                    PressAttackButton(combatLowBtn, AttackHeight.Low);
                    return true;
                }
            }

            // Salvage item list drag-out removal (<ENVP> -> 0x10000496).
            if (Salvage.IsOpen && salvageItemsListEl != null && salvageItemsListEl.Visible && salvageItemsListEl.Bounds.Contains(x, y))
            {
                for (var i = 0; i < salvageItemsListEl.Children.Count; i++)
                {
                    var slot = salvageItemsListEl.Children[i];
                    if (!slot.Bounds.Contains(x, y))
                        continue;
                    var itemIdx = salvageItemsListEl.ItemListFirstIndex + i;
                    if (itemIdx >= 0 && itemIdx < Salvage.Items.Count)
                    {
                        BlurTextInputs();
                        var entry = Salvage.Items[itemIdx];
                        pendingItemDrag = new PendingItemDrag(
                            new HudItemDragPayload(entry, HudItemDragSource.Salvage, 0, itemIdx, EquipMask.None, 0),
                            x,
                            y);
                        return true;
                    }
                }
            }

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

            // Spellbar slot clicks / drags (<COMB> -> 0x10000061 -> 0x100000B6).
            if (combPanel != null && combPanel.Visible && spellcastingPage != null && spellcastingPage.Visible)
            {
                foreach (var (slot, fallbackRect, spellId, slotIdx) in visibleSpellbarSlots)
                {
                    if (!HitSlotOrRect(slot, fallbackRect, x, y, out _))
                        continue;

                    ChatFocused = false;
                    var entry = spellbookById.GetValueOrDefault(spellId & 0xFFFFu);
                    var payload = new HudSpellDragPayload(spellId, entry?.Name ?? $"Spell {spellId}", entry?.IconId ?? 0u, FromSpellbar: true, ActiveSpellBarIndex);
                    pendingSpellDrag = new PendingSpellDrag(payload, x, y);
                    return true;
                }
            }

            // Spellbook rows, Component desired-level buttons, and Effects panel rows inside dock panel.
            if (dockPanel != null && dockPanel.Visible && dockPanel.Bounds.Contains(x, y))
            {
                if (ActiveTab == HudPanelTab.Spellbook)
                {
                    foreach (var (rect, spellId) in visibleSpellbookRows)
                    {
                        if (!rect.Contains(x, y))
                            continue;

                        ChatFocused = false;
                        var entry = spellbookById.GetValueOrDefault(spellId & 0xFFFFu);
                        var payload = new HudSpellDragPayload(spellId, entry?.Name ?? $"Spell {spellId}", entry?.IconId ?? 0u, FromSpellbar: false, -1);
                        pendingSpellDrag = new PendingSpellDrag(payload, x, y);
                        return true;
                    }

                    foreach (var (rowRect, _, desiredRect, _, wcid, desired, sampleObjectId) in visibleComponentRows)
                    {
                        if (!rowRect.Contains(x, y))
                            continue;

                        if (desiredRect.Contains(x, y))
                        {
                            FocusComponentKeepEntry(wcid, desired);
                            return true;
                        }
                        BlurTextInputs();
                        if (sampleObjectId != 0)
                            ComponentRowClicked?.Invoke(sampleObjectId);
                        return true;
                    }
                }
                else if (ActiveTab == HudPanelTab.Buffs || ActiveTab == HudPanelTab.Debuffs)
                {
                    foreach (var (rect, spellId, isBeneficial) in visibleEffectRows)
                    {
                        if (!rect.Contains(x, y))
                            continue;

                        ChatFocused = false;
                        if (isBeneficial)
                            selectedBuffSpellId = selectedBuffSpellId == spellId ? 0u : spellId;
                        else
                            selectedDebuffSpellId = selectedDebuffSpellId == spellId ? 0u : spellId;
                        return true;
                    }

                    // retail: a click on the list's empty space deselects.
                    var effectsList = ActiveTab == HudPanelTab.Buffs ? buffsListEl : debuffsListEl;
                    if (effectsList != null && effectsList.Bounds.Contains(x, y))
                    {
                        if (ActiveTab == HudPanelTab.Buffs)
                            selectedBuffSpellId = 0;
                        else
                            selectedDebuffSpellId = 0;
                        return true;
                    }
                }
                else if (ActiveTab == HudPanelTab.Paperdoll)
                {
                    if (TrySelectCharacterRow(x, y))
                        return true;
                }
                else if (ActiveTab == HudPanelTab.Social)
                {
                    if (socialAllegiancePageEl != null && socialAllegiancePageEl.Visible)
                        foreach (var (rect, vassalId) in visibleSocialVassalRows)
                            if (rect.Contains(x, y))
                            {
                                BlurTextInputs();
                                Social.SelectedVassalId = vassalId;
                                return true;
                            }
                    if (socialFellowshipPageEl != null && socialFellowshipPageEl.Visible)
                        foreach (var (rect, fellowId) in visibleSocialFellowRows)
                            if (rect.Contains(x, y))
                            {
                                BlurTextInputs();
                                // Retail gmFellowshipUI.c:1735-1748: clicking a fellow while in UseTargetMode executes target-use on that fellow.
                                if (IsUseTargetMode)
                                {
                                    DispatchUseTargetSelection(fellowId);
                                    return true;
                                }
                                Social.SelectedFellowId = fellowId;
                                SelectWorldObjectRequested?.Invoke(fellowId);
                                return true;
                            }
                    if (socialFriendsPageEl != null && socialFriendsPageEl.Visible)
                        foreach (var (rect, friendId) in visibleSocialFriendRows)
                            if (rect.Contains(x, y))
                            {
                                BlurTextInputs();
                                Social.SelectedFriendId = friendId;
                                return true;
                            }
                    if (socialSquelchPageEl != null && socialSquelchPageEl.Visible)
                        foreach (var (rect, sqIdx) in visibleSocialSquelchRows)
                            if (rect.Contains(x, y))
                            {
                                BlurTextInputs();
                                Social.SelectedSquelchIndex = sqIdx;
                                return true;
                            }
                }
                else if (ActiveTab == HudPanelTab.Journal)
                {
                    if (questContractsPageEl != null && questContractsPageEl.Visible)
                        foreach (var (rect, contractId) in visibleContractRows)
                            if (rect.Contains(x, y))
                            {
                                BlurTextInputs();
                                Contracts.SelectedContractId = contractId;
                                return true;
                            }
                    if (questPageListPageEl != null && questPageListPageEl.Visible)
                        foreach (var (rect, pageNum) in visibleJournalListRows)
                            if (rect.Contains(x, y))
                            {
                                BlurTextInputs();
                                Journal.SelectedListPageNumber = pageNum;
                                var isDouble = hudElapsedSeconds - lastPageListClickTime <= 1.0 && lastPageListClickNum == pageNum;
                                lastPageListClickTime = isDouble ? -10.0 : hudElapsedSeconds;
                                lastPageListClickNum = pageNum;
                                if (isDouble)
                                    OpenJournalPageInEditor(pageNum);
                                return true;
                            }
                }
                else if (ActiveTab == HudPanelTab.Options && HandleOptionsListClick(x, y))
                    return true;
            }

            if (IsExamineCreatureViewportActive && ExamineCreatureViewportRect.Contains(x, y))
            {
                BlurTextInputs();
                draggingExaminePortrait = true;
                portraitDragLastX = x;
                return true;
            }

            if (IsPaperdollViewportActive && PaperdollViewportRect.Contains(x, y) && (!TryFindItemSlotAt(x, y, out var pdSlot) || pdSlot.IsDropOnlyMask))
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

            if (TryFindRadarBlipAt(x, y, out var radarHitId, out _))
            {
                BlurTextInputs();
                SelectWorldObjectRequested?.Invoke(radarHitId);
                return true;
            }

            // Item slots (inventory grid, main/side packs, 24 paperdoll slots, ground container, toolbar shortcuts).
            if (TryFindItemSlotAt(x, y, out var slotHit) && !slotHit.IsDropOnlyMask)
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

            var hit = root.HitTest(x, y);
            if (hit == null || hit == root)
            {
                BlurTextInputs();
                return false;
            }

            if (IsChatLogElement(hit) && TryHitChatLogChar(x, y, out var selTab, out var selLine, out var selChar))
            {
                var wasChatFocused = ChatFocused;
                BlurTextInputs();
                ActiveChatWindowIndex = selTab;
                selectingChatLog = true;
                chatLogClickAllowTell = !wasChatFocused;
                chatLogSelTab = selTab;
                chatLogSelAnchorLine = selLine;
                chatLogSelAnchorChar = selChar;
                chatLogSelFocusLine = selLine;
                chatLogSelFocusChar = selChar;
                return true;
            }
            if (HasChatLogSelection)
                ClearChatLogSelection();

            PickChatEntry(hit);
            var hitField = FindTextField(hit);
            if (hitField == HudTextField.Chat)
                ActiveChatWindowIndex = Chat.InputWindow;
            if (hitField != focusedField)
                BlurTextInputs();

            BringFloatyPanelToFront(hit);

            foreach (var (tableOrWaveId, soundType) in hit.GetPressSounds())
                UiSoundTriggered?.Invoke(tableOrWaveId, soundType);

            if (TryBeginFieldSelection(hitField, x, y))
                return true;

            // Retail UIElement_Scrollbar thumb drag (relative delta + >100px snap-back) and track page-click + hold-repeat across all HUD scrollbars.
            if (TryBeginHudScrollbarInteraction(hit, x, y))
                return true;

            // Retail UIElement_ResizeBar (Type 9): unlocked border/corner handles resize parent panel clamped to 0x3C..0x3F.
            if (!LockUi && TryBeginHudResize(hit, x, y))
                return true;

            for (var cur = hit; cur != null; cur = cur.Parent)
                if (cur.Clicked != null)
                {
                    if (!cur.Enabled || (cur.StateId == UiElement.StateDisabled && !cur.ButtonClickWhenDisabled && cur != linkLampEl && cur != buffsLampEl && cur != debuffsLampEl && cur != vitaeLampEl))
                        return true;
                    if (cur.ButtonHotClick)
                    {
                        cur.Clicked(cur);
                        StartHudRepeat(cur, () => cur.Clicked?.Invoke(cur), cur.ButtonHotClickDelay, cur.ButtonHotClickRepeat);
                    }
                    else if ((cur.HasPressedState || cur.Type == UiElement.ButtonElementType) && FindTextField(cur) == HudTextField.None && cur.Type != UiElement.MenuElementType)
                    {
                        RestoreHoverState();
                        pressedElement = cur;
                        pressedSavedState = cur.StateId;
                        var pressedState = cur.StateId >= UiElement.StateSelected && cur.StateId <= UiElement.StateSelectedPressed
                            ? UiElement.StateSelectedPressed
                            : UiElement.StatePressed;
                        // retail: UIElement_Button::UpdateState_, a disabled button that takes clicks still looks disabled
                        if (pressedSavedState != UiElement.StateDisabled && cur.HasState(pressedState))
                            cur.SetState(pressedState);
                    }
                    else
                        cur.Clicked(cur);
                    break;
                }

            if (!LockUi && pressedElement == null && hudRepeatAction == null)
            {
                var dragbar = FindAncestorByType(hit, UiElement.DragbarElementType);
                UiElement dragTarget = null;
                if (dragbar != null)
                {
                    // Retail UIElement_Dragbar::StartMouseMoving moves its owning top-level panel.
                    for (var cur = dragbar.Parent; cur != null && cur != root; cur = cur.Parent)
                    {
                        if (cur.Draggable || cur.Parent == root)
                        {
                            dragTarget = cur;
                            break;
                        }
                    }
                }
                else
                {
                    for (var cur = hit; cur != null; cur = cur.Parent)
                        if (cur.Draggable)
                        {
                            dragTarget = cur;
                            break;
                        }
                }

                if (dragTarget != null)
                {
                    draggingElement = dragTarget;
                    draggedThisGesture = false;
                    dragOffsetX = x - dragTarget.Bounds.X;
                    dragOffsetY = y - dragTarget.Bounds.Y;
                    draggingDragbar = dragbar;
                    if (draggingDragbar != null && draggingDragbar.HasState(UiElement.StatePressed))
                        draggingDragbar.SetState(UiElement.StatePressed);
                }
            }
            return true;
        }

        // retail: the statistics lists select with either button.
        private bool TrySelectCharacterRow(int x, int y)
        {
            if (charAttrPageEl != null && charAttrPageEl.Visible)
                foreach (var (rect, attrIdx) in visibleCharAttrRows)
                    if (rect.Contains(x, y))
                    {
                        ChatFocused = false;
                        CharacterSheet.SelectedAttributeIndex = CharacterSheet.SelectedAttributeIndex == attrIdx ? -1 : attrIdx;
                        return true;
                    }
            if (charSkillPageEl != null && charSkillPageEl.Visible)
                foreach (var (rect, skillId) in visibleCharSkillRows)
                    if (rect.Contains(x, y))
                    {
                        ChatFocused = false;
                        CharacterSheet.SelectedSkillId = CharacterSheet.SelectedSkillId == skillId ? 0u : skillId;
                        return true;
                    }
            if (charTitlePageEl != null && charTitlePageEl.Visible)
                foreach (var (rect, titleId) in visibleCharTitleRows)
                    if (rect.Contains(x, y))
                    {
                        ChatFocused = false;
                        CharacterSheet.SelectedTitleId = titleId;
                        return true;
                    }
            return false;
        }

        public bool HandleRightClick(int x, int y)
        {
            lastMouseX = x;
            lastMouseY = y;
            if (FindDialogAt(x, y) != null)
                return true;
            if (Keyboard.IsOpen)
            {
                // Retail UIOption_ActionKeyMap::ListenToElementMessage (msg 25): right-click erases a single binding slot.
                foreach (var (rect, entry, slot) in visibleKeybindCells)
                    if (rect.Contains(x, y))
                    {
                        entry.Binds[slot] = string.Empty;
                        if (ReferenceEquals(Keyboard.AwaitingEntry, entry) && Keyboard.AwaitingSlot == slot)
                        {
                            Keyboard.AwaitingEntry = null;
                            Keyboard.AwaitingSlot = -1;
                        }
                        return true;
                    }
                return true;
            }
            if (activeDropdown != null)
            {
                CloseDropdown();
                return true;
            }
            if (IsUseTargetMode)
            {
                CancelUseTargetMode();
                return true;
            }
            if (activeItemDrag.HasValue || pendingItemDrag.HasValue || activeSpellDrag.HasValue || pendingSpellDrag.HasValue)
            {
                activeItemDrag = null;
                pendingItemDrag = null;
                activeSpellDrag = null;
                pendingSpellDrag = null;
                return true;
            }

            if (ActiveTab == HudPanelTab.Paperdoll && TrySelectCharacterRow(x, y))
                return true;

            if (combPanel != null && combPanel.Visible && spellcastingPage != null && spellcastingPage.Visible)
            {
                if (spellcastingEndowmentEl != null && spellcastingEndowmentEl.Visible && spellcastingEndowmentEl.Bounds.Contains(x, y) && CurrentEndowment.HasValue)
                {
                    if (EndowmentRightClicked != null)
                        EndowmentRightClicked(CurrentEndowment.Value.ItemObjectId);
                    else
                        SpellRightClicked?.Invoke(CurrentEndowment.Value.SpellId);
                    return true;
                }
                foreach (var (slot, fallbackRect, spellId, _) in visibleSpellbarSlots)
                    if (HitSlotOrRect(slot, fallbackRect, x, y, out _))
                    {
                        SpellRightClicked?.Invoke(spellId);
                        return true;
                    }
            }

            if (dockPanel != null && dockPanel.Visible && ActiveTab == HudPanelTab.Spellbook)
            {
                foreach (var (rect, spellId) in visibleSpellbookRows)
                    if (rect.Contains(x, y))
                    {
                        SelectedSpellbookSpellId = spellId;
                        ScrollSpellbookToSelection();
                        SpellRightClicked?.Invoke(spellId);
                        return true;
                    }
            }

            if (Salvage.IsOpen && salvageItemsListEl != null && salvageItemsListEl.Visible && salvageItemsListEl.Bounds.Contains(x, y))
            {
                for (var i = 0; i < salvageItemsListEl.Children.Count; i++)
                {
                    var slot = salvageItemsListEl.Children[i];
                    if (!slot.Bounds.Contains(x, y))
                        continue;
                    var itemIdx = salvageItemsListEl.ItemListFirstIndex + i;
                    if (itemIdx >= 0 && itemIdx < Salvage.Items.Count)
                    {
                        SelectHudItem(Salvage.Items[itemIdx]);
                        ItemRightClicked?.Invoke(Salvage.Items[itemIdx]);
                    }
                    return true;
                }
            }

            if (Slumlord.IsOpen && slumlordPage != null && slumlordPage.Visible && slumlordPage.Bounds.Contains(x, y))
            {
                var listEl = Slumlord.ActiveTab == 0 ? slumlordBuyListEl : slumlordMaintListEl;
                var staged = Slumlord.ActiveStagedItems;
                if (listEl != null && listEl.Visible && listEl.Bounds.Contains(x, y))
                    for (var i = 0; i < listEl.Children.Count; i++)
                    {
                        var slot = listEl.Children[i];
                        if (!slot.Bounds.Contains(x, y))
                            continue;
                        var itemIdx = listEl.ItemListFirstIndex + i;
                        if (itemIdx >= 0 && itemIdx < staged.Count)
                            Slumlord.RemoveStagedItem(staged[itemIdx].ObjectId);
                        return true;
                    }
            }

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

            if (IsPaperdollViewportActive && PaperdollViewportRect.Contains(x, y) && (!TryFindItemSlotAt(x, y, out var pdRightSlot) || pdRightSlot.IsDropOnlyMask)
                && TryPickPaperdollModelItem(x, y, out var rightModelItem, out _))
            {
                SelectHudItem(rightModelItem);
                if (ItemRightClicked != null)
                    ItemRightClicked(rightModelItem);
                else
                    InventoryItemClicked?.Invoke(rightModelItem);
                return true;
            }

            if (TryFindItemSlotAt(x, y, out var slotHit) && slotHit.Item != null)
            {
                SelectHudItem(slotHit.Item);
                if (ItemRightClicked != null)
                    ItemRightClicked(slotHit.Item);
                else
                    InventoryItemClicked?.Invoke(slotHit.Item);
                return true;
            }

            var activeVitals = sideVitalsPanel != null && sideVitalsPanel.Visible ? sideVitalsPanel : vitalsPanel;
            if (activeVitals != null && activeVitals.Visible && activeVitals.Bounds.Contains(x, y))
            {
                ToggleVitalsDisplayState();
                return true;
            }

            return ContainsPoint(x, y);
        }

        private void ToggleVitalsDisplayState()
        {
            var primary = sideVitalsPanel != null && sideVitalsPanel.Visible ? sideVitalsPanel : vitalsPanel;
            if (primary == null)
                return;
            const uint StateA = 0x10000006u;
            const uint StateB = 0x10000007u;
            var next = primary.StateId == StateB ? StateA : StateB;
            if (vitalsPanel != null && vitalsPanel.HasState(next))
                vitalsPanel.SetState(next);
            if (sideVitalsPanel != null && sideVitalsPanel.HasState(next))
                sideVitalsPanel.SetState(next);
        }

        private void BringFloatyPanelToFront(UiElement hit)
        {
            if (hit == null || root == null)
                return;
            var panel = hit;
            while (panel.Parent != null && panel.Parent != root)
                panel = panel.Parent;
            if (panel.Parent != root || !panel.Draggable)
                return;

            // retail: UIRegion::BringToFront only reorders within the panel's own z-level
            panel.UiReadOrder = ++nextFloatyFrontOrder;
        }

        public void HandleMouseUp()
        {
            draggingStackSlider = false;
            draggingPowerSlider = false;
            draggingBarberShade = false;
            draggingExaminePortrait = false;
            hudScrollbarDrag.End();
            hudRepeatAction = null;
            hudRepeatElement = null;
            if (pressedDialog != null)
            {
                var dialog = pressedDialog;
                pressedDialog = null;
                dialog.Host.HandleMouseUp(lastMouseX, lastMouseY);
                return;
            }

            selectingFieldText = false;
            if (selectingChatLog)
            {
                selectingChatLog = false;
                var allowTell = chatLogClickAllowTell;
                chatLogClickAllowTell = false;
                // Retail UIElement_Text fires <Tell:> clicks on mouse-up only on the tagged name span; skip if the user dragged a selection.
                if (allowTell && !HasChatLogSelection)
                {
                    foreach (var (linkRect, linkId, tellTarget) in visibleTellLinks)
                        if (linkRect.Contains(lastMouseX, lastMouseY))
                        {
                            ClearChatLogSelection();
                            if (ChatLinkClicked != null && ChatLinkClicked(linkId, tellTarget, CurrentKeyModifiers))
                                break;
                            Chat.BeginTell(tellTarget);
                            ChatFocused = true;
                            break;
                        }
                }
                return;
            }

            barberRotateDir = 0;

            if (resizingHandle != null)
            {
                if (resizingHandle.HasState(UiElement.StateNormal))
                    resizingHandle.SetState(UiElement.StateNormal);
                var finishedResize = resizedThisGesture;
                resizingHandle = null;
                resizingPanel = null;
                resizedThisGesture = false;
                if (finishedResize)
                    LayoutChanged?.Invoke();
                return;
            }

            if (pressedAttackButton != null)
            {
                // retail: only a click ends the request, so away from the button the attack stays held
                if (pressedAttackButton.Bounds.Contains(lastMouseX, lastMouseY))
                    AttackButtonChanged?.Invoke(pressedAttackHeight, false);
                pressedAttackButton = null;
                return;
            }

            if (activeSpellDrag.HasValue)
            {
                var spellPayload = activeSpellDrag.Value;
                activeSpellDrag = null;
                pendingSpellDrag = null;
                ResolveSpellDrop(spellPayload, lastMouseX, lastMouseY);
                return;
            }

            if (pendingSpellDrag.HasValue)
            {
                var clickedSpell = pendingSpellDrag.Value.Payload;
                pendingSpellDrag = null;
                HandleSpellClick(clickedSpell);
                return;
            }

            if (activeItemDrag.HasValue)
            {
                var payload = activeItemDrag.Value;
                activeItemDrag = null;
                pendingItemDrag = null;
                ResolveItemDrop(payload, lastMouseX, lastMouseY);
                return;
            }

            if (pendingItemDrag.HasValue)
            {
                var clicked = pendingItemDrag.Value.Payload;
                pendingItemDrag = null;
                HandleItemSlotClick(clicked);
                return;
            }

            var dragEl = draggingElement;
            var finishedDrag = dragEl != null && draggedThisGesture;
            if (draggingDragbar != null && draggingDragbar.HasState(UiElement.StateNormal))
                draggingDragbar.SetState(UiElement.StateNormal);
            draggingDragbar = null;
            draggingElement = null;
            draggedThisGesture = false;
            var activeVitalsAtUp = sideVitalsPanel != null && sideVitalsPanel.Visible ? sideVitalsPanel : vitalsPanel;
            if (finishedDrag)
                LayoutChanged?.Invoke();
            else if (pressedElement == null && activeVitalsAtUp != null && activeVitalsAtUp.Visible && activeVitalsAtUp.Bounds.Contains(lastMouseX, lastMouseY) && (dragEl == activeVitalsAtUp || LockUi))
            {
                var hitAtUp = root?.HitTest(lastMouseX, lastMouseY);
                if (hitAtUp != null && UiAutomation.IsDescendantOrSelf(hitAtUp, activeVitalsAtUp))
                    ToggleVitalsDisplayState();
            }

            if (pressedElement == null)
                return;

            var target = pressedElement;
            var savedState = pressedSavedState;
            pressedElement = null;
            target.SetState(savedState);
            if (target.Visible && target.Enabled && target.Bounds.Contains(lastMouseX, lastMouseY))
            {
                if (target.ButtonIsCheckBox)
                {
                    var toggled = savedState >= UiElement.StateSelected && savedState <= UiElement.StateSelectedPressed
                        ? UiElement.StateNormal
                        : UiElement.StateSelected;
                    if (target.HasState(toggled))
                        target.SetState(toggled);
                }
                target.Clicked?.Invoke(target);
            }
        }

        public void HandleMouseMove(int x, int y)
        {
            // Retail UIElementManager keeps UI-element tooltips alive while moving inside the same hovered element; 3D world hover resets on >=2px movement.
            if (hoveredElement == null && (Math.Abs(x - lastMouseX) >= 2 || Math.Abs(y - lastMouseY) >= 2))
            {
                hoverIdleSeconds = 0.0;
                ActiveTooltipText = null;
            }
            lastMouseX = x;
            lastMouseY = y;

            if (hudScrollbarDrag.IsActive)
            {
                hudScrollbarDrag.Move(x, y);
                return;
            }

            if (resizingPanel != null && resizingHandle != null)
            {
                ApplyHudResize(x, y);
                return;
            }

            if (draggingStackSlider)
            {
                UpdateStackSplitFromSlider();
                return;
            }
            if (draggingPowerSlider)
            {
                UpdateDesiredPowerFromSlider();
                return;
            }
            if (draggingBarberShade)
            {
                UpdateBarberShadeFromY(y);
                return;
            }

            // Retail UIElementManager::StartDragandDrop uses 4px drag threshold (dx^2 + dy^2 >= 0x10).
            if (pendingSpellDrag.HasValue && !activeSpellDrag.HasValue)
            {
                var dx = x - pendingSpellDrag.Value.StartX;
                var dy = y - pendingSpellDrag.Value.StartY;
                if (dx * dx + dy * dy >= 16)
                {
                    var payload = pendingSpellDrag.Value.Payload;
                    activeSpellDrag = payload;
                    // retail: gmSpellcastingUI::RecvNotice_ItemListBeginDrag
                    if (payload.FromSpellbar)
                        RemoveSpellFromBar(payload.SpellId, payload.SourceBarIndex);
                }
            }

            if (activeSpellDrag.HasValue)
                return;

            if (pendingItemDrag.HasValue && !activeItemDrag.HasValue)
            {
                var dx = x - pendingItemDrag.Value.StartX;
                var dy = y - pendingItemDrag.Value.StartY;
                if (dx * dx + dy * dy >= 16)
                    activeItemDrag = pendingItemDrag.Value.Payload;
            }

            if (activeItemDrag.HasValue)
            {
                // Retail gmVendorUI::UpdateDragOver auto-switches to the Selling tab when dragging an item over the vendor panel.
                if (Vendor.IsOpen && Vendor.ActiveTab != 2 && envPanel != null && envPanel.Visible && vendorPage != null && vendorPage.Visible && envPanel.Bounds.Contains(x, y))
                    SelectVendorTab(2);
                return;
            }

            if (draggingExaminePortrait)
            {
                var dx = x - portraitDragLastX;
                portraitDragLastX = x;
                ExamineCurrentHeading = (ExamineCurrentHeading + dx * 1.25f + 360f) % 360f;
                return;
            }

            if (selectingFieldText && GetFieldElement(focusedField) is UiElement fieldElement)
            {
                ActiveEditor.MoveCaret(fieldElement.GetTextIndexAt(x, y), extendSelection: true);
                RevealCaret();
                return;
            }

            if (selectingChatLog)
            {
                if (TryHitChatLogChar(x, y, out _, out var mLine, out var mChar, tabFilter: chatLogSelTab))
                {
                    chatLogSelFocusLine = mLine;
                    chatLogSelFocusChar = mChar;
                }
                return;
            }

            if (draggingElement != null)
            {
                var targetX = x - dragOffsetX;
                var targetY = y - dragOffsetY;
                var maxX = Math.Max(0, viewportWidth - draggingElement.Bounds.Width);
                var maxY = Math.Max(0, viewportHeight - draggingElement.Bounds.Height);
                targetX = Math.Clamp(targetX, 0, maxX);
                targetY = Math.Clamp(targetY, 0, maxY);
                // Retail UIElement::MouseMoveElement truncates Shift-snap to 10px multiples and skips Y snap at the bottom edge.
                if (ShiftHeld)
                {
                    targetX -= targetX % 10;
                    if (targetY < maxY)
                        targetY -= targetY % 10;
                }

                draggingElement.LeftEdge = 1;
                draggingElement.RightEdge = 0;
                draggingElement.TopEdge = 1;
                draggingElement.BottomEdge = 0;
                draggingElement.AuthoredX = targetX;
                draggingElement.AuthoredY = targetY;
                userMovedPanels.Add(draggingElement);
                draggedThisGesture = true;
                Layout(viewportWidth, viewportHeight);
                return;
            }

            if (pressedElement != null)
            {
                if (pressedSavedState == UiElement.StateDisabled)
                    return;

                var inside = pressedElement.Bounds.Contains(x, y);
                var isSelected = pressedSavedState >= UiElement.StateSelected && pressedSavedState <= UiElement.StateSelectedPressed;
                var targetState = inside
                    ? (isSelected ? UiElement.StateSelectedPressed : UiElement.StatePressed)
                    : (isSelected ? UiElement.StateSelectedHover : UiElement.StateHover);
                if (pressedElement.HasState(targetState))
                    pressedElement.SetState(targetState);
                else if (!inside)
                    pressedElement.SetState(pressedSavedState);
                return;
            }

            foreach (var dialog in openDialogs)
                dialog.Host.HandleMouseMove(x, y);
            if (pressedDialog != null || FindDialogAt(x, y) != null)
                return;

            if (activeDropdown != null && activeDropdown.Popup.Bounds.Contains(x, y))
                return;

            var hit = root.HitTest(x, y);
            if (hit == root)
                hit = null;
            // retail: UIElementManager::MouseMoveHandler starts the wait again on every move until the tooltip shows
            if (ActiveTooltipText == null)
                hoverIdleSeconds = 0.0;
            if (hit != mouseOverElement)
            {
                mouseOverElement = hit;
                hoverIdleSeconds = 0.0;
                ActiveTooltipText = null;
            }

            var hoverTarget = FindHoverTarget(hit);
            if (!ReferenceEquals(hoverTarget, hoveredElement))
            {
                RestoreHoverState();
                hoveredElement = hoverTarget;
                hoverIdleSeconds = 0.0;
                ActiveTooltipText = null;
                if (hoveredElement != null && hoveredElement.Enabled && hoveredElement.StateId != UiElement.StateDisabled && hoveredElement.Type != UiElement.TextElementType)
                {
                    var hoverState = hoveredElement.StateId >= UiElement.StateSelected && hoveredElement.StateId <= UiElement.StateSelectedPressed
                        ? UiElement.StateSelectedHover
                        : UiElement.StateHover;
                    if (hoveredElement.HasState(hoverState))
                    {
                        hoveredSavedState = hoveredElement.StateId;
                        hasHoveredSavedState = true;
                        hoveredElement.SetState(hoverState);
                    }
                    else
                        hasHoveredSavedState = false;
                }
                else
                    hasHoveredSavedState = false;
            }
        }

        private static UiElement FindHoverTarget(UiElement leaf)
        {
            for (var cur = leaf; cur != null; cur = cur.Parent)
                if (cur.HasState(UiElement.StateHover) || cur.HasState(UiElement.StateSelectedHover) || cur.Clicked != null)
                    return cur;
            return leaf;
        }

        private void RestoreHoverState()
        {
            if (hoveredElement != null && hasHoveredSavedState)
                hoveredElement.SetState(hoveredSavedState);
            hoveredElement = null;
            hoveredSavedState = 0;
            hasHoveredSavedState = false;
        }

        public bool HandleScroll(int x, int y, int delta)
        {
            var hit = root.HitTest(x, y);
            while (hit != null)
            {
                if (hit.Scrolled != null)
                {
                    hit.Scrolled(hit, delta);
                    return true;
                }
                hit = hit.Parent;
            }
            return false;
        }

        private void StartHudRepeat(UiElement target, Action action, double delay = 0.5, double interval = 0.125)
        {
            hudRepeatElement = target;
            hudRepeatAction = action;
            hudRepeatElapsed = 0.0;
            hudRepeatNextFire = delay;
            hudRepeatInterval = interval;
        }

        private static bool IsElementHierarchyVisible(UiElement el)
        {
            for (var cur = el; cur != null; cur = cur.Parent)
                if (!cur.Visible)
                    return false;
            return el != null;
        }

        private static UiElement FindAncestorByType(UiElement el, uint type)
        {
            for (var cur = el; cur != null; cur = cur.Parent)
                if (cur.Type == type)
                    return cur;
            return null;
        }

        /// <summary>
        /// Starts a drag of a slider without arrows. Returns whether the thumb was taken, which moves nothing by itself.
        /// </summary>
        private bool BeginSliderDrag(UiElement slider, int x, int y)
        {
            var thumb = slider.ScrollbarThumb;
            var onThumb = thumb != null && thumb.Bounds.Contains(x, y);
            sliderGrabOffset = onThumb ? x - thumb.Bounds.X : (thumb?.Bounds.Width ?? 0) / 2;
            sliderStartFraction = onThumb ? GetSliderFraction(slider) : -1f;
            return onThumb;
        }

        // retail: UIElement_Scrollbar::PointToPosition, and back to the start when a dragged thumb is left by over 100 pixels
        private float GetSliderFraction(UiElement slider)
        {
            if (sliderStartFraction >= 0f && Math.Abs(lastMouseY - slider.Bounds.Y) > 100)
                return sliderStartFraction;

            var last = slider.Bounds.Width - (slider.ScrollbarThumb?.Bounds.Width ?? 0) - 1;
            return last <= 0 ? 0f : Math.Clamp(lastMouseX - slider.Bounds.X - sliderGrabOffset, 0, last) / (float)last;
        }

        private bool TryBeginHudScrollbarInteraction(UiElement hit, int x, int y)
        {
            UiElement scrollEl = null;
            for (var cur = hit; cur != null; cur = cur.Parent)
                if (cur.ScrollbarTarget != null)
                {
                    scrollEl = cur;
                    break;
                }

            return hudScrollbarDrag.TryPress(scrollEl, x, y, () => (lastMouseX, lastMouseY), (el, page) => StartHudRepeat(el, page));
        }

        private bool TryBeginHudResize(UiElement hit, int x, int y)
        {
            var handle = FindAncestorByType(hit, UiElement.ResizeBarElementType);
            if (handle == null || handle.ResizeEdges == 0 || handle.Parent == null || handle.Parent == root)
                return false;

            resizingHandle = handle;
            resizingPanel = handle.Parent;
            resizeStartMouseX = x;
            resizeStartMouseY = y;
            resizeStartX = resizingPanel.Bounds.X;
            resizeStartY = resizingPanel.Bounds.Y;
            resizeStartW = resizingPanel.Bounds.Width;
            resizeStartH = resizingPanel.Bounds.Height;
            resizedThisGesture = false;
            if (handle.HasState(UiElement.StatePressed))
                handle.SetState(UiElement.StatePressed);
            return true;
        }

        private void ApplyHudResize(int x, int y)
        {
            var panel = resizingPanel;
            var edges = resizingHandle.ResizeEdges;
            var dx = x - resizeStartMouseX;
            var dy = y - resizeStartMouseY;

            var minW = Math.Max(1, panel.MinWidth);
            var minH = Math.Max(1, panel.MinHeight);
            var maxW = panel.MaxWidth > 0 ? Math.Min(panel.MaxWidth, viewportWidth) : viewportWidth;
            var maxH = panel.MaxHeight > 0 ? Math.Min(panel.MaxHeight, viewportHeight) : viewportHeight;

            var newX = resizeStartX;
            var newY = resizeStartY;
            var newW = resizeStartW;
            var newH = resizeStartH;

            if ((edges & UiElement.ResizeEdgeRight) != 0)
                newW = Math.Clamp(resizeStartW + dx, minW, Math.Min(maxW, viewportWidth - newX));
            else if ((edges & UiElement.ResizeEdgeLeft) != 0)
            {
                var rightEdge = resizeStartX + resizeStartW;
                newW = Math.Clamp(resizeStartW - dx, minW, Math.Min(maxW, rightEdge));
                newX = rightEdge - newW;
            }

            if ((edges & UiElement.ResizeEdgeBottom) != 0)
                newH = Math.Clamp(resizeStartH + dy, minH, Math.Min(maxH, viewportHeight - newY));
            else if ((edges & UiElement.ResizeEdgeTop) != 0)
            {
                var bottomEdge = resizeStartY + resizeStartH;
                newH = Math.Clamp(resizeStartH - dy, minH, Math.Min(maxH, bottomEdge));
                newY = bottomEdge - newH;
            }

            if (ShiftHeld)
            {
                newW = Math.Clamp(newW - newW % 10, minW, maxW);
                newH = Math.Clamp(newH - newH % 10, minH, maxH);
                if ((edges & UiElement.ResizeEdgeLeft) != 0)
                    newX = resizeStartX + resizeStartW - newW;
                if ((edges & UiElement.ResizeEdgeTop) != 0)
                    newY = resizeStartY + resizeStartH - newH;
            }

            panel.LeftEdge = 1;
            panel.RightEdge = 0;
            panel.TopEdge = 1;
            panel.BottomEdge = 0;
            panel.AuthoredX = Math.Clamp(newX, 0, Math.Max(0, viewportWidth - newW));
            panel.AuthoredY = Math.Clamp(newY, 0, Math.Max(0, viewportHeight - newH));
            panel.ResizeAuthored(newW, newH);
            userMovedPanels.Add(panel);
            resizedThisGesture = true;
            Layout(viewportWidth, viewportHeight);
        }
    }
}
