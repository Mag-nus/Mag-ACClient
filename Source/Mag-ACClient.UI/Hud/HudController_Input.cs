using ACE.DatLoader.Entity;
using System;
using System.Collections.Generic;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        public bool ContainsPoint(int x, int y)
        {
            if (Keyboard.IsOpen || dialogs.FindAt(x, y) != null || Help.Contains(x, y))
                return true;

            // around a sized view there is no world to click
            var view = WorldView;
            if (view.Width > 0 && !view.Contains(x, y))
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
                dialogs.Pressed = null;
                if (activeDropdown.Popup.Bounds.Contains(x, y))
                    HandleDropdownMouseDown(x, y);
                else
                    CloseDropdown();
                return true;
            }

            // the help windows are in front of everything else
            if (Help.HandleMouseDown(x, y))
            {
                dialogs.Pressed = null;
                return true;
            }

            dialogs.Pressed = dialogs.FindAt(x, y);
            if (dialogs.Pressed != null)
            {
                dialogs.Pressed.Host.HandleMouseDown(x, y, ShiftHeld);
                return true;
            }

            if (Keyboard.IsOpen)
                return HandleKeyboardModalMouseDown(x, y);

            // The barber screen is not modal: other windows, also where they cover it, take their own presses.
            if (Barber.IsOpen && root.HitTest(x, y) is { } top && UiAutomation.IsDescendantOrSelf(top, barberModalPanel))
                return HandleBarberMouseDown(x, y);

            if (activeDropdown != null)
            {
                if (activeDropdown.Popup.Bounds.Contains(x, y))
                {
                    HandleDropdownMouseDown(x, y);
                    return true;
                }

                var clickedSameAnchor = activeDropdown.Anchor.Bounds.Contains(x, y);
                CloseDropdown();
                if (clickedSameAnchor)
                    return true;
            }

            // The order is behaviour: the first handler that takes the press ends it.
            // Most go by their own bounds, so each is asked only when no other window is over it.
            if ((!IsCovered(targetStackSliderEl, x, y) && HandleStackSliderMouseDown(x, y))
                || (!IsCovered(combPanel, x, y) && HandleCombatPanelMouseDown(x, y))
                || HandleStagedListMouseDown(x, y)
                || (!IsCovered(vendorPage, x, y) && HandleVendorListMouseDown(x, y))
                || (!IsCovered(tradePanel, x, y) && HandleTradeListMouseDown(x, y))
                || (!IsCovered(combPanel, x, y) && HandleSpellbarMouseDown(x, y))
                || (!IsCovered(dockPanel, x, y) && HandleDockMouseDown(x, y))
                || (!IsCovered(examineCreatureViewportEl, x, y) && HandleExaminePortraitMouseDown(x, y))
                || (!IsCovered(paperdollViewportEl, x, y) && HandlePaperdollModelMouseDown(x, y))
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

            HoldPressed(hit);

            if (TryBeginFieldSelection(hitField, x, y))
                return true;

            // Retail UIElement_Scrollbar thumb drag (relative delta + >100px snap-back) and track page-click + hold-repeat across all HUD scrollbars.
            if (TryBeginHudScrollbarInteraction(hit, x, y))
                return true;

            // Retail UIElement_ResizeBar (Type 9): unlocked border/corner handles resize parent panel clamped to 0x3C..0x3F.
            if (!IsWindowLocked(hit) && windows.TryBeginResize(hit, x, y))
                return true;

            for (var cur = hit; cur != null; cur = cur.Parent)
                if (cur.Clicked != null)
                {
                    if (!cur.Enabled || (cur.StateId == UiElement.StateDisabled && !cur.ButtonClickWhenDisabled))
                        return true;
                    if (cur.ButtonHotClick)
                        PressHotClick(cur);
                    else if ((cur.HasPressedState || cur.Type == UiElement.ButtonElementType) && FindTextField(cur) == HudTextField.None && cur.Type != UiElement.MenuElementType && cur.MenuPopupElementId == 0)
                        PressButton(cur);
                    else
                        cur.Clicked(cur);
                    break;
                }

            if (FindAncestorByType(hit, UiElement.DragbarElementType) == null)
                ToggleVitalsDisplayState(hit);

            if (!IsWindowLocked(hit) && pressedElement == null && hudRepeatAction == null)
                windows.BeginDrag(hit, x, y);
            return true;
        }

        // retail: UIElement_Button::MouseDown shows any button under the mouse pressed, whatever the press goes on to do
        private void HoldPressed(UiElement hit)
        {
            var button = hit?.FindPressable();
            if (button == null)
                return;

            RestoreHoverState();
            heldElement = button;
            heldSavedState = button.StateId;
            button.ShowPressed();
        }

        private void PressButton(UiElement button)
        {
            RestoreHoverState();
            pressedElement = button;
            pressedSavedState = button.StateId;
            if (button == heldElement)
            {
                pressedSavedState = heldSavedState;
                heldElement = null;
            }
            button.ShowPressed();
        }

        // retail: UIElement_Button::MouseDown shows a hot click button pressed, clicks at once and repeats while it is held
        private void PressHotClick(UiElement button)
        {
            PressButton(button);
            button.Clicked?.Invoke(button);
            var isScrollbarArrow = button.Parent?.Type == UiElement.ScrollbarElementType;
            StartHudRepeat(button, () => button.Clicked?.Invoke(button),
                button.ButtonHotClickDelay ?? (isScrollbarArrow ? 0.5 : 0.2), button.ButtonHotClickRepeat ?? (isScrollbarArrow ? 0.125 : 0.05));
        }

        private bool IsWindowLocked(UiElement element)
        {
            for (var cur = element; cur != null; cur = cur.Parent)
                if (cur.IgnoresUiLock)
                    return false;
            return LockUi;
        }

        // retail: UIElementManager::MouseDownEvent hit-tests from the root, so the window in front takes the pointer.
        private bool IsCovered(UiElement element, int x, int y)
        {
            var top = root.HitTest(x, y);
            return element != null && top != null && top != root && WindowOf(top) != WindowOf(element);

            UiElement WindowOf(UiElement child)
            {
                while (child.Parent != null && child.Parent != root)
                    child = child.Parent;
                return child;
            }
        }

        // retail: the statistics lists select with either button, the title list with the left one only (UIElement_ListBox::MouseDown).
        private bool TrySelectCharacterRow(int x, int y, bool rightButton = false)
        {
            if (TryFindAttributeRowAt(x, y, out var attrIdx))
                CharacterSheet.SelectedAttributeIndex = CharacterSheet.SelectedAttributeIndex == attrIdx ? -1 : attrIdx;
            // retail: gmSkillUI::SetSelection, a header row holds no skill, so it clears the selection
            else if (TryFindSkillRowAt(x, y, out var skill))
                CharacterSheet.SelectedSkillId = CharacterSheet.SelectedSkillId == skill.SkillId ? 0u : skill.SkillId;
            else if (!rightButton && DockRowAt(HudPanelTab.Paperdoll, charTitlePageEl, charTitleListEl, x, y) is var titleRow && titleRow >= 0 && titleRow < CharacterSheet.Titles.Count)
                CharacterSheet.SelectedTitleId = CharacterSheet.Titles[titleRow].TitleId;
            else
                return false;

            ChatFocused = false;
            return true;
        }

        public bool HandleRightClick(int x, int y)
        {
            lastMouseX = x;
            lastMouseY = y;
            if (Help.Contains(x, y) || dialogs.FindAt(x, y) != null)
                return true;
            if (Keyboard.IsOpen)
                return HandleKeyboardModalRightClick(x, y);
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

            if (ActiveTab == HudPanelTab.Paperdoll && !IsCovered(dockPanel, x, y) && TrySelectCharacterRow(x, y, rightButton: true))
                return true;

            // retail: gmMapUI takes a press of either button
            if (HandleMapMouseDown(x, y))
                return true;

            // The order is behaviour, as in HandleMouseDown.
            if ((!IsCovered(combPanel, x, y) && HandleSpellbarRightClick(x, y))
                || (!IsCovered(dockPanel, x, y) && HandleSpellbookListRightClick(x, y))
                || HandleStagedListRightClick(x, y)
                || (!IsCovered(vendorPage, x, y) && HandleVendorListRightClick(x, y))
                || (!IsCovered(tradePanel, x, y) && HandleTradeListRightClick(x, y))
                || (!IsCovered(paperdollViewportEl, x, y) && HandlePaperdollModelRightClick(x, y))
                || HandleItemSlotRightClick(x, y))
                return true;

            return ContainsPoint(x, y);
        }

        // retail: UIElement_Button::UpdateState_ releases to Normal, which passes down to the children; a lamp's own state comes after
        private static void RestoreReleasedState(UiElement button, uint savedState)
        {
            if (savedState > UiElement.StateDisabled && button.HasState(UiElement.StateNormal))
                button.SetState(UiElement.StateNormal);
            button.SetState(savedState);
        }

        // false once the click gave the button another state, which then stays
        private static bool ShowsHeld(UiElement button)
        {
            return button.StateId is UiElement.StateHover or UiElement.StateSelectedHover or UiElement.StatePressed or UiElement.StateSelectedPressed;
        }

        // retail: UIElement_Button::UpdateState_, pressed while the mouse is over the held button and hover when dragged off
        private static void ShowHeld(UiElement button, uint savedState, bool inside)
        {
            if (savedState == UiElement.StateDisabled)
                return;

            var isSelected = savedState >= UiElement.StateSelected && savedState <= UiElement.StateSelectedPressed;
            var targetState = inside
                ? (isSelected ? UiElement.StateSelectedPressed : UiElement.StatePressed)
                : (isSelected ? UiElement.StateSelectedHover : UiElement.StateHover);
            if (button.HasState(targetState))
                button.SetState(targetState);
            else if (!inside)
                RestoreReleasedState(button, savedState);
        }

        private bool IsHovered(UiElement element)
        {
            return element != null && (ReferenceEquals(hoveredElement, element) || ReferenceEquals(pressedElement, element) && element.Bounds.Contains(lastMouseX, lastMouseY));
        }

        public void HandleMouseUp()
        {
            Help.HandleMouseUp();
            EndMouseGesture();
            // retail: UIElementManager::MouseUpEvent finds the element under the mouse again on every release
            HandleMouseMove(lastMouseX, lastMouseY);
        }

        private void EndMouseGesture()
        {
            draggingStackSlider = false;
            draggingPowerSlider = false;
            draggedOptionSlider = null;
            draggingBarberShade = false;
            draggingExaminePortrait = false;
            hudScrollbarDrag.End();
            hudRepeatAction = null;
            hudRepeatElement = null;
            if (heldElement != null)
            {
                if (ShowsHeld(heldElement))
                    RestoreReleasedState(heldElement, heldSavedState);
                heldElement = null;
            }
            if (dialogs.Pressed != null)
            {
                var dialog = dialogs.Pressed;
                dialogs.Pressed = null;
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

            if (windows.TryEndResize(out var resized))
            {
                if (resized != null)
                    ReportPlace(resized);
                return;
            }

            if (pressedAttackButton != null)
            {
                // retail: only a click ends the request, so away from the button the attack stays held
                if (pressedAttackButton.Bounds.Contains(lastMouseX, lastMouseY))
                    AttackButtonChanged?.Invoke(pressedAttackHeight, false);
                RestoreReleasedState(pressedAttackButton, pressedAttackSavedState);
                pressedAttackButton = null;
                return;
            }

            if (activeSpellDrag.HasValue)
            {
                var spellPayload = activeSpellDrag.Value;
                activeSpellDrag = null;
                pendingSpellDrag = null;
                if (!Help.Contains(lastMouseX, lastMouseY))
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
                if (!Help.Contains(lastMouseX, lastMouseY))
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

            if (windows.EndDrag() is { } moved)
                ReportPlace(moved);

            if (pressedElement == null)
                return;

            var target = pressedElement;
            var savedState = pressedSavedState;
            pressedElement = null;
            RestoreReleasedState(target, savedState);
            // a hot click button has clicked already
            if (!target.ButtonHotClick && target.Visible && target.Enabled && target.Bounds.Contains(lastMouseX, lastMouseY))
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

        // retail: UIElementManager::CheckCursor, the held element's cursor before the one of the element under the mouse
        public MediaDesc ElementCursor => (windows.HeldElement ?? pressedElement)?.CursorMedia ?? mouseOverElement?.CursorMedia;

        public void HandleMouseMove(int x, int y)
        {
            Help.HandleMouseMove(x, y, viewportWidth, viewportHeight, ShiftHeld);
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

            if (windows.TryResize(x, y, viewportWidth, viewportHeight, ShiftHeld))
            {
                Layout(viewportWidth, viewportHeight);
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
            if (draggedOptionSlider != null)
            {
                optionSliders[draggedOptionSlider](sliderDrag.Fraction(draggedOptionSlider, lastMouseX, lastMouseY));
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
                {
                    var payload = pendingItemDrag.Value.Payload;
                    activeItemDrag = payload;
                    // retail: gmToolbarUI::RecvNotice_ItemListBeginDrag
                    if (payload.Source == HudItemDragSource.ToolbarShortcut)
                        ShortcutRemoved?.Invoke(payload.SourceSlotIndex);
                    // retail: gmSlumlordUI::RecvNotice_ItemListBeginDrag; the drag then goes on as any item's
                    else if (payload.Source == HudItemDragSource.Slumlord)
                        Slumlord.RemoveStagedItem(payload.Item.ObjectId);
                    // retail: gmSalvageUI and gmVendorUI::RecvNotice_ItemListBeginDrag take it off the list the same way
                    else if (payload.Source == HudItemDragSource.Salvage)
                        Salvage.RemoveItem(payload.Item.ObjectId);
                    else if (payload.Source == HudItemDragSource.VendorSell)
                        BeginSellListDrag(payload.Item.ObjectId);
                }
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

            if (windows.TryDrag(x, y, viewportWidth, viewportHeight, ShiftHeld))
            {
                Layout(viewportWidth, viewportHeight);
                return;
            }

            if (pressedElement != null)
            {
                ShowHeld(pressedElement, pressedSavedState, pressedElement.Bounds.Contains(x, y));
                return;
            }

            if (heldElement != null && ShowsHeld(heldElement))
                ShowHeld(heldElement, heldSavedState, heldElement.Bounds.Contains(x, y));

            // retail: UIElementManager::MouseMoveHandler hovers only what is in front, so the dialogs under it see the mouse gone
            var overHelp = Help.Contains(x, y);
            var under = dialogs.Pressed ?? (overHelp ? null : dialogs.FindAt(x, y));
            foreach (var dialog in dialogs.Open)
                if (dialog == under)
                    dialog.Host.HandleMouseMove(x, y);
                else
                    dialog.Host.HandleMouseMove(-1, -1);
            if (under != null)
                return;
            if (overHelp)
            {
                RestoreHoverState();
                mouseOverElement = null;
                ActiveTooltipText = null;
                return;
            }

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

            // a held button has the mouse to itself
            var hoverTarget = heldElement != null ? null : FindHoverTarget(hit);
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
            if (Help.HandleScroll(x, y, delta))
                return true;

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

        internal static UiElement FindAncestorByType(UiElement el, uint type)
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
                if (cur.ScrollbarTarget != null)
                {
                    scrollEl = cur;
                    break;
                }

            return hudScrollbarDrag.TryPress(scrollEl, x, y, () => (lastMouseX, lastMouseY), (el, page) => StartHudRepeat(el, page, el.ButtonHotClickDelay ?? 0.5, el.ButtonHotClickRepeat ?? 0.125));
        }
    }
}
