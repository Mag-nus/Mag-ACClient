using System;
using System.Collections.Generic;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        public void FocusStackSplitEntry()
        {
            if (SelectedItemStackCount < 2)
                return;

            BlurTextInputs(keepStackSplit: true);
            stackSplitEditText = Math.Clamp(SelectedStackSplitAmount, 1, SelectedItemStackCount).ToString();
            stackSplitReplaceOnType = true;
            StackSplitFocused = true;
        }

        private void CommitStackSplitIfEditing()
        {
            if (!StackSplitFocused)
                return;

            StackSplitFocused = false;
            stackSplitReplaceOnType = false;
            if (SelectedItemStackCount < 2)
                return;

            if (int.TryParse(stackSplitEditText, out var parsed) && parsed >= 1)
                SelectedStackSplitAmount = Math.Clamp(parsed, 1, SelectedItemStackCount);
        }

        public void FocusComponentKeepEntry(uint wcid, int currentDesired)
        {
            BlurTextInputs(keepComponentKeep: true);
            componentKeepFocusedWcid = wcid;
            componentKeepEditText = Math.Clamp(currentDesired, 0, 5000).ToString();
            componentKeepReplaceOnType = true;
        }

        private void CommitComponentKeepIfEditing()
        {
            if (componentKeepFocusedWcid == 0)
                return;

            var wcid = componentKeepFocusedWcid;
            componentKeepFocusedWcid = 0;
            componentKeepReplaceOnType = false;
            var parsed = int.TryParse(componentKeepEditText, out var val) ? val : 0;
            // retail: gmSpellComponentUI puts the old number back and sends nothing for one outside 0..5000.
            if (parsed < 0 || parsed > 5000)
                return;
            UpdateLocalComponentDesired(wcid, parsed);
            DesiredComponentLevelChanged?.Invoke(wcid, (uint)parsed);
        }

        private void BlurTextInputs(bool keepChat = false, bool keepInscription = false, bool keepBook = false, bool keepStackSplit = false, bool keepComponentKeep = false, bool keepSocial = false, bool keepJournal = false)
        {
            if (!keepChat)
                ChatFocused = false;
            if (!keepInscription && InscriptionFocused)
            {
                CommitInscriptionIfChanged();
                InscriptionFocused = false;
            }
            if (!keepBook && BookEditFocused)
            {
                CommitBookPageIfDirty();
                BookEditFocused = false;
            }
            if (!keepStackSplit && StackSplitFocused)
                CommitStackSplitIfEditing();
            if (!keepComponentKeep && ComponentKeepFocused)
                CommitComponentKeepIfEditing();
            if (!keepSocial)
                socialFocusedInput = 0;
            if (!keepJournal && journalFocusedInput != 0)
            {
                journalFocusedInput = 0;
                if (Journal.Dirty)
                    JournalChanged?.Invoke();
            }
        }

        public bool ContainsPoint(int x, int y)
        {
            if (HasActiveConfirmation || Keyboard.IsOpen)
                return true;
            if (activeDropdown != null && ComputeDropdownRect(activeDropdown).Contains(x, y))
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

            if (HasActiveConfirmation)
            {
                SyncConfirmationDialog();
                confirmationDialog.HandleMouseDown(x, y);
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
                var popupRect = ComputeDropdownRect(activeDropdown);
                if (popupRect.Contains(x, y))
                {
                    if (TryGetDropdownRowAt(activeDropdown, popupRect, y, out var rowIdx))
                    {
                        var tag = activeDropdown.Entries[rowIdx].Tag;
                        var cb = activeDropdown.OnSelected;
                        CloseDropdown();
                        cb?.Invoke(tag);
                    }
                    return true;
                }

                var clickedSameAnchor = activeDropdown.Anchor != null && activeDropdown.Anchor.Bounds.Contains(x, y);
                CloseDropdown();
                if (clickedSameAnchor)
                    return true;
            }

            // Stack splitter slider interaction when a stack >= 2 is selected.
            if (targetStackSliderEl != null && targetStackSliderEl.Visible && SelectedItemStackCount >= 2 && targetStackSliderEl.Bounds.Contains(x, y))
            {
                BlurTextInputs();
                draggingStackSlider = true;
                UpdateStackSplitFromSliderX(x);
                return true;
            }

            // Combat panel desired-power slider & hold-to-charge High/Mid/Low buttons (<COMB> -> 0x1000005C).
            if (combPanel != null && combPanel.Visible && combatWindowPage != null && combatWindowPage.Visible && combPanel.Bounds.Contains(x, y))
            {
                if (combatDesiredPowerEl != null && combatDesiredPowerEl.Visible && combatDesiredPowerEl.Bounds.Contains(x, y))
                {
                    draggingPowerSlider = true;
                    UpdateDesiredPowerFromSliderX(x);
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
                    var itemIdx = Salvage.ScrollOffset + i;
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
                                var isDouble = hudElapsedSeconds - lastVendorStockClickTime <= 0.45 && lastVendorStockClickId == stockId;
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
                                var isDouble = hudElapsedSeconds - lastVendorBuyClickTime <= 0.45 && lastVendorBuyClickId == entry.ObjectId;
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
                                var isDouble = hudElapsedSeconds - lastVendorSellClickTime <= 0.45 && lastVendorSellClickId == entry.ObjectId;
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
                    if (lastItemClickObjectId == rootId && hudElapsedSeconds - lastItemClickTime <= 0.35)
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

            if (hit == chatInputBox)
                ActiveChatWindowIndex = 0;
            else
                ChatFocused = false;
            if (hit != examineInscriptionEl && InscriptionFocused)
                BlurTextInputs(keepChat: true, keepBook: true, keepStackSplit: true, keepSocial: true, keepJournal: true);
            if (hit != bookTextEl && BookEditFocused)
                BlurTextInputs(keepChat: true, keepInscription: true, keepStackSplit: true, keepSocial: true, keepJournal: true);
            if (hit != targetStackEntryEl && StackSplitFocused)
                BlurTextInputs(keepChat: true, keepInscription: true, keepBook: true, keepSocial: true, keepJournal: true);
            if (socialFocusedInput != 0 && hit != fellowNameEntryEl && hit != friendsNameEntryEl && hit != squelchNameEntryEl)
                socialFocusedInput = 0;
            if (journalFocusedInput != 0 && !IsJournalInputElement(hit))
                BlurTextInputs(keepChat: true, keepInscription: true, keepBook: true, keepStackSplit: true, keepSocial: true);

            BringFloatyPanelToFront(hit);

            foreach (var (tableOrWaveId, soundType) in hit.GetPressSounds())
                UiSoundTriggered?.Invoke(tableOrWaveId, soundType);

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
                    else if (cur.HasPressedState && !IsTextInputElement(cur) && cur.Type != UiElement.MenuElementType)
                    {
                        RestoreHoverState();
                        pressedElement = cur;
                        pressedSavedState = cur.StateId;
                        var pressedState = cur.StateId >= UiElement.StateSelected && cur.StateId <= UiElement.StateSelectedPressed
                            ? UiElement.StateSelectedPressed
                            : UiElement.StatePressed;
                        if (cur.HasState(pressedState))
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

        public bool HandleRightClick(int x, int y)
        {
            lastMouseX = x;
            lastMouseY = y;
            if (HasActiveConfirmation)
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
                    var itemIdx = Salvage.ScrollOffset + i;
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
                var scroll = Slumlord.ActiveTab == 0 ? Slumlord.BuyScrollOffset : Slumlord.RentScrollOffset;
                var staged = Slumlord.ActiveStagedItems;
                if (listEl != null && listEl.Visible && listEl.Bounds.Contains(x, y))
                    for (var i = 0; i < listEl.Children.Count; i++)
                    {
                        var slot = listEl.Children[i];
                        if (!slot.Bounds.Contains(x, y))
                            continue;
                        var itemIdx = scroll + i;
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

            var minFloatyZ = panel.ZLevel;
            for (var i = 0; i < root.Children.Count; i++)
            {
                var sib = root.Children[i];
                if (sib.Draggable && sib.ZLevel < minFloatyZ)
                    minFloatyZ = sib.ZLevel;
            }
            if (panel.ZLevel > minFloatyZ)
                panel.ZLevel = minFloatyZ;
            panel.UiReadOrder = ++nextFloatyFrontOrder;
        }

        public void HandleMouseUp()
        {
            draggingStackSlider = false;
            draggingPowerSlider = false;
            draggingBarberShade = false;
            draggingExaminePortrait = false;
            draggingHudScrollbar = null;
            hudRepeatAction = null;
            hudRepeatElement = null;
            if (HasActiveConfirmation)
            {
                confirmationDialog.HandleMouseUp(lastMouseX, lastMouseY);
                return;
            }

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

            if (draggingHudScrollbar != null)
            {
                DragHudScrollbar(x, y);
                return;
            }

            if (resizingPanel != null && resizingHandle != null)
            {
                ApplyHudResize(x, y);
                return;
            }

            if (draggingStackSlider)
            {
                UpdateStackSplitFromSliderX(x);
                return;
            }
            if (draggingPowerSlider)
            {
                UpdateDesiredPowerFromSliderX(x);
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

            if (HasActiveConfirmation)
            {
                confirmationDialog.HandleMouseMove(x, y);
                return;
            }

            if (activeDropdown != null)
            {
                var popupRect = ComputeDropdownRect(activeDropdown);
                if (popupRect.Contains(x, y))
                {
                    activeDropdown.HoveredIndex = TryGetDropdownRowAt(activeDropdown, popupRect, y, out var rowIdx) ? rowIdx : -1;
                    return;
                }
                activeDropdown.HoveredIndex = -1;
            }

            var hit = root.HitTest(x, y);
            if (hit == root)
                hit = null;
            var hoverTarget = FindHoverTarget(hit);
            if (!ReferenceEquals(hoverTarget, hoveredElement))
            {
                RestoreHoverState();
                hoveredElement = hoverTarget;
                hoverIdleSeconds = 0.0;
                ActiveTooltipText = null;
                if (hoveredElement != null && hoveredElement.Enabled && hoveredElement.StateId != UiElement.StateDisabled && !IsTextInputElement(hoveredElement))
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

        private bool IsTextInputElement(UiElement el) =>
            el != null && (el == examineInscriptionEl || el == bookTextEl || el == chatInputBox || el == targetStackEntryEl
                || el == fellowNameEntryEl || el == friendsNameEntryEl || el == squelchNameEntryEl || IsJournalInputElement(el));

        private bool IsJournalInputElement(UiElement el) =>
            el != null && (el == journalLabelEntryEl || el == journalTitleEntryEl || el == journalNotesEntryEl
                || el == journalDaysEntryEl || el == journalHoursEntryEl || el == journalMinutesEntryEl
                || el == pageListSearchEntryEl);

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
            if (activeDropdown != null)
            {
                var popupRect = ComputeDropdownRect(activeDropdown);
                if (popupRect.Contains(x, y))
                {
                    var maxScroll = Math.Max(0, activeDropdown.Entries.Count - activeDropdown.MaxVisibleRows);
                    activeDropdown.ScrollOffset = Math.Clamp(activeDropdown.ScrollOffset - delta, 0, maxScroll);
                    return true;
                }
            }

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

        public bool HandleChar(char c)
        {
            if (HasActiveConfirmation)
            {
                SyncConfirmationDialog();
                confirmationDialog.HandleChar(c);
                return true;
            }

            if (HasOpenDropdown && c == '\x1B')
            {
                CloseDropdown();
                return true;
            }

            if (socialFocusedInput != 0)
            {
                HandleSocialInputChar(c);
                return true;
            }

            if (journalFocusedInput != 0)
            {
                HandleJournalInputChar(c);
                return true;
            }

            if (ComponentKeepFocused)
            {
                if (c == '\r' || c == '\n')
                    CommitComponentKeepIfEditing();
                else if (c == '\x1B')
                {
                    componentKeepFocusedWcid = 0;
                    componentKeepReplaceOnType = false;
                }
                else if (c == '\b')
                {
                    if (componentKeepReplaceOnType)
                    {
                        componentKeepEditText = string.Empty;
                        componentKeepReplaceOnType = false;
                    }
                    else if (componentKeepEditText.Length > 0)
                        componentKeepEditText = componentKeepEditText.Substring(0, componentKeepEditText.Length - 1);
                }
                else if (char.IsAsciiDigit(c))
                {
                    if (componentKeepReplaceOnType)
                    {
                        componentKeepEditText = c.ToString();
                        componentKeepReplaceOnType = false;
                    }
                    else if (componentKeepEditText.Length < 4)
                        componentKeepEditText += c;
                }
                return true;
            }

            if (StackSplitFocused)
            {
                if (c == '\r' || c == '\n')
                    CommitStackSplitIfEditing();
                else if (c == '\x1B')
                {
                    StackSplitFocused = false;
                    stackSplitReplaceOnType = false;
                }
                else if (c == '\b')
                {
                    if (stackSplitReplaceOnType)
                    {
                        stackSplitEditText = string.Empty;
                        stackSplitReplaceOnType = false;
                    }
                    else if (stackSplitEditText.Length > 0)
                        stackSplitEditText = stackSplitEditText.Substring(0, stackSplitEditText.Length - 1);
                }
                else if (char.IsAsciiDigit(c))
                {
                    if (stackSplitReplaceOnType)
                    {
                        stackSplitEditText = c.ToString();
                        stackSplitReplaceOnType = false;
                    }
                    else if (stackSplitEditText.Length < 7)
                        stackSplitEditText += c;
                }
                return true;
            }

            if (InscriptionFocused)
            {
                if (c == '\r' || c == '\n')
                {
                    CommitInscriptionIfChanged();
                    InscriptionFocused = false;
                }
                else if (c == '\x1B')
                {
                    inscriptionEditText = CurrentExamine?.Inscription ?? string.Empty;
                    InscriptionFocused = false;
                }
                else if (c == '\b')
                {
                    if (inscriptionEditText.Length > 0)
                        inscriptionEditText = inscriptionEditText.Substring(0, inscriptionEditText.Length - 1);
                }
                else if (!char.IsControl(c) && inscriptionEditText.Length < 1000)
                    inscriptionEditText += c;
                return true;
            }

            if (BookEditFocused && Book.IsOpen && Book.CanEditCurrentPage)
            {
                if (c == '\x1B')
                {
                    CommitBookPageIfDirty();
                    BookEditFocused = false;
                }
                else if (c == '\r' || c == '\n')
                {
                    if (Book.EditText.Length < Book.MaxCharactersPerPage)
                    {
                        Book.EditText += '\n';
                        Book.Dirty = true;
                    }
                }
                else if (c == '\b')
                {
                    if (Book.EditText.Length > 0)
                    {
                        Book.EditText = Book.EditText.Substring(0, Book.EditText.Length - 1);
                        Book.Dirty = true;
                    }
                }
                else if (!char.IsControl(c) && Book.EditText.Length < Book.MaxCharactersPerPage)
                {
                    Book.EditText += c;
                    Book.Dirty = true;
                }
                return true;
            }

            if (!ChatFocused)
                return false;

            if (c == '\r' || c == '\n')
                return HandleChatKey(ChatEditKey.Enter);
            if (c == '\b')
                return HandleChatKey(ChatEditKey.Backspace);
            if (c == '\x1B')
                return HandleChatKey(ChatEditKey.Escape);

            if (!char.IsControl(c))
                Chat.InsertChar(c);
            return true;
        }

        private void StartHudRepeat(UiElement target, Action action, double delay = 0.5, double interval = 0.125)
        {
            hudRepeatElement = target;
            hudRepeatAction = action;
            hudRepeatElapsed = 0.0;
            hudRepeatNextFire = Math.Max(0.05, delay);
            hudRepeatInterval = Math.Max(0.03, interval);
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

        private bool TryBeginHudScrollbarInteraction(UiElement hit, int x, int y)
        {
            UiElement scrollEl = null;
            for (var cur = hit; cur != null; cur = cur.Parent)
                if (cur.ScrollbarStepUp != null && cur.ScrollbarStepDown != null)
                {
                    scrollEl = cur;
                    break;
                }
            if (scrollEl == null)
                return false;

            var decId = scrollEl.ScrollbarDecButtonId != 0 ? scrollEl.ScrollbarDecButtonId : 0x10000072u;
            var incId = scrollEl.ScrollbarIncButtonId != 0 ? scrollEl.ScrollbarIncButtonId : 0x10000071u;
            var btnA = scrollEl.FindById(decId) ?? scrollEl.FindById(0x10000072u);
            var btnB = scrollEl.FindById(incId) ?? scrollEl.FindById(0x10000071u);
            if ((btnA != null && btnA.Bounds.Contains(x, y)) || (btnB != null && btnB.Bounds.Contains(x, y)))
                return false;

            var thumb = scrollEl.FindById(0x00000001u);
            if (thumb != null && thumb.Visible && thumb.Bounds.Contains(x, y))
            {
                draggingHudScrollbar = scrollEl;
                hudScrollGrabX = x;
                hudScrollGrabY = y;
                hudScrollResetOffset = scrollEl.ScrollbarLastOffset;
                hudScrollAppliedOffset = scrollEl.ScrollbarLastOffset;
                hudScrollCenterX = scrollEl.Bounds.X + scrollEl.Bounds.Width / 2;
                hudScrollCenterY = scrollEl.Bounds.Y + scrollEl.Bounds.Height / 2;
                return true;
            }

            // Retail UIElement_Scrollbar::HandlePageClick pages on track clicks with 0.5s/0.125s HotClick repeat.
            var pageDir = scrollEl.ScrollbarIsHorizontal
                ? (thumb != null && x < thumb.Bounds.X ? -1 : 1)
                : (thumb != null && y < thumb.Bounds.Y ? -1 : 1);
            var pageSteps = Math.Max(1, scrollEl.ScrollbarLastVisibleSpan > 1 ? Math.Min(scrollEl.ScrollbarLastVisibleSpan - 1, 12) : 5);
            Action pageAction = () =>
            {
                var step = pageDir < 0 ? scrollEl.ScrollbarStepUp : scrollEl.ScrollbarStepDown;
                for (var i = 0; i < pageSteps; i++)
                    step?.Invoke();
            };
            pageAction();
            StartHudRepeat(scrollEl, pageAction);
            return true;
        }

        private void DragHudScrollbar(int x, int y)
        {
            var sb = draggingHudScrollbar;
            if (sb == null || sb.ScrollbarLastMaxOffset <= 0)
                return;

            // Retail UIElement_Scrollbar::ScrollNPixelsFromReset snaps back if cursor pulls >100px off-axis.
            int targetOffset;
            var offAxis = sb.ScrollbarIsHorizontal ? Math.Abs(y - hudScrollCenterY) : Math.Abs(x - hudScrollCenterX);
            if (offAxis > 100)
                targetOffset = hudScrollResetOffset;
            else
            {
                var decId = sb.ScrollbarDecButtonId != 0 ? sb.ScrollbarDecButtonId : 0x10000072u;
                var incId = sb.ScrollbarIncButtonId != 0 ? sb.ScrollbarIncButtonId : 0x10000071u;
                var btnA = sb.FindById(decId) ?? sb.FindById(0x10000072u);
                var btnB = sb.FindById(incId) ?? sb.FindById(0x10000071u);
                if (btnA == btnB)
                    btnB = null;
                var thumb = sb.FindById(0x00000001u);
                float deltaFrac;
                if (sb.ScrollbarIsHorizontal)
                {
                    var leftBtn = btnA != null && btnB != null ? (btnA.Bounds.X <= btnB.Bounds.X ? btnA : btnB) : btnA ?? btnB;
                    var rightBtn = btnA != null && btnB != null ? (btnA.Bounds.X <= btnB.Bounds.X ? btnB : btnA) : null;
                    var trackLeft = leftBtn != null ? leftBtn.Bounds.Right : sb.Bounds.X;
                    var trackRight = rightBtn != null ? rightBtn.Bounds.X : sb.Bounds.Right;
                    var activeW = Math.Max(1, trackRight - trackLeft - (thumb?.Bounds.Width ?? 0));
                    deltaFrac = (x - hudScrollGrabX) / (float)activeW;
                }
                else
                {
                    var topBtn = btnA != null && btnB != null ? (btnA.Bounds.Y <= btnB.Bounds.Y ? btnA : btnB) : btnA ?? btnB;
                    var botBtn = btnA != null && btnB != null ? (btnA.Bounds.Y <= btnB.Bounds.Y ? btnB : btnA) : null;
                    var trackTop = topBtn != null ? topBtn.Bounds.Bottom : sb.Bounds.Y;
                    var trackBottom = botBtn != null ? botBtn.Bounds.Y : sb.Bounds.Bottom;
                    var activeH = Math.Max(1, trackBottom - trackTop - (thumb?.Bounds.Height ?? 0));
                    deltaFrac = (y - hudScrollGrabY) / (float)activeH;
                }
                targetOffset = Math.Clamp(hudScrollResetOffset + (int)MathF.Round(deltaFrac * sb.ScrollbarLastMaxOffset), 0, sb.ScrollbarLastMaxOffset);
            }

            var diff = targetOffset - hudScrollAppliedOffset;
            if (diff == 0)
                return;
            var step = diff > 0 ? sb.ScrollbarStepDown : sb.ScrollbarStepUp;
            var count = Math.Min(Math.Abs(diff), 64);
            for (var i = 0; i < count; i++)
                step?.Invoke();
            hudScrollAppliedOffset += diff > 0 ? count : -count;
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

            var minW = panel.MinWidth > 0 ? panel.MinWidth : 64;
            var minH = panel.MinHeight > 0 ? panel.MinHeight : 48;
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
