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

            if (activeDropdown?.AboveDialogs == true)
            {
                pressedDialog = null;
                if (activeDropdown.Popup.Bounds.Contains(x, y))
                    HandleDropdownMouseDown(x, y);
                else
                    CloseDropdown();
                return true;
            }

            pressedDialog = FindDialogAt(x, y);
            if (pressedDialog != null)
            {
                pressedDialog.Host.HandleMouseDown(x, y, ShiftHeld);
                return true;
            }

            if (Keyboard.IsOpen)
                return HandleKeyboardModalMouseDown(x, y);

            if (Barber.IsOpen)
                return HandleBarberMouseDown(x, y);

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

            // The order is behaviour: the first handler that takes the press ends it.
            if (HandleStackSliderMouseDown(x, y)
                || HandleCombatPanelMouseDown(x, y)
                || HandleSalvageListMouseDown(x, y)
                || HandleVendorListMouseDown(x, y)
                || HandleSpellbarMouseDown(x, y)
                || HandleDockMouseDown(x, y)
                || HandleExaminePortraitMouseDown(x, y)
                || HandlePaperdollModelMouseDown(x, y)
                || HandleMapMouseDown(x, y)
                || HandleRadarMouseDown(x, y)
                || HandleItemSlotMouseDown(x, y))
                return true;

            var hit = root.HitTest(x, y);
            if (hit == null || hit == root)
            {
                BlurTextInputs();
                return false;
            }

            if (HandleChatLogMouseDown(hit, x, y))
                return true;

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

            if (FindAncestorByType(hit, UiElement.DragbarElementType) == null)
                ToggleVitalsDisplayState(hit);

            if (!LockUi && pressedElement == null && hudRepeatAction == null)
            {
                // retail: only a drag bar moves a window (UIElement_Dragbar::StartMouseMoving)
                var dragbar = FindAncestorByType(hit, UiElement.DragbarElementType);
                UiElement dragTarget = null;
                for (var cur = dragbar?.Parent; cur != null && cur != root; cur = cur.Parent)
                {
                    if (cur.Draggable || cur.Parent == root)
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

            return ContainsPoint(x, y);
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
            if (finishedDrag)
                LayoutChanged?.Invoke();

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

                RememberDatPlacement(draggingElement);
                draggingElement.LeftEdge = 1;
                draggingElement.RightEdge = 0;
                draggingElement.TopEdge = 1;
                draggingElement.BottomEdge = 0;
                draggingElement.AuthoredX = targetX;
                draggingElement.AuthoredY = targetY;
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

            // retail: UIElement::MouseResizeElement, Shift snaps the dragged edge to a multiple of 10
            var snap = ShiftHeld ? 10 : 1;

            if ((edges & UiElement.ResizeEdgeRight) != 0)
            {
                var right = resizeStartX + resizeStartW + dx;
                newW = Math.Clamp(right - right % snap - newX, minW, Math.Min(maxW, viewportWidth - newX));
            }
            else if ((edges & UiElement.ResizeEdgeLeft) != 0)
            {
                var rightEdge = resizeStartX + resizeStartW;
                var left = resizeStartX + dx;
                newW = Math.Clamp(rightEdge - (left - left % snap), minW, Math.Min(maxW, rightEdge));
                newX = rightEdge - newW;
            }

            if ((edges & UiElement.ResizeEdgeBottom) != 0)
            {
                var bottom = resizeStartY + resizeStartH + dy;
                newH = Math.Clamp(bottom - bottom % snap - newY, minH, Math.Min(maxH, viewportHeight - newY));
            }
            else if ((edges & UiElement.ResizeEdgeTop) != 0)
            {
                var bottomEdge = resizeStartY + resizeStartH;
                var top = resizeStartY + dy;
                newH = Math.Clamp(bottomEdge - (top - top % snap), minH, Math.Min(maxH, bottomEdge));
                newY = bottomEdge - newH;
            }

            RememberDatPlacement(panel);
            panel.LeftEdge = 1;
            panel.RightEdge = 0;
            panel.TopEdge = 1;
            panel.BottomEdge = 0;
            panel.AuthoredX = Math.Clamp(newX, 0, Math.Max(0, viewportWidth - newW));
            panel.AuthoredY = Math.Clamp(newY, 0, Math.Max(0, viewportHeight - newH));
            panel.ResizeAuthored(newW, newH);
            resizedThisGesture = true;
            Layout(viewportWidth, viewportHeight);
        }
    }
}
