using System;

using Mag_ACClient.Mods;
using Mag_ACClient.Mods.UI;

namespace Mag_ACClient.UI
{
    public sealed partial class ModUiHost
    {
        private readonly ScrollbarDrag scrollbarDrag = new ScrollbarDrag();
        private ModView pressedScrollView;
        private UiElement pressedElement;
        private UiElement repeatElement;
        private Action repeatAction;
        private long nextRepeatAt;
        private ManagedWindow movingWindow;
        private ManagedHudOverlay draggingOverlay;
        private int dragOffsetX;
        private int dragOffsetY;
        private ModSlider draggingSlider;
        private int sliderGrabOffset;
        private float sliderStartFraction;
        private ModCanvas capturedCanvas;
        // a button held down outside the mod interface, whose drag is the game's
        private bool pressedOutside;
        private ModKeyModifiers lastMods;

        /// <summary>
        /// Plays a press sound of the dat, as the HUD's handler does.
        /// </summary>
        public Action<uint, uint> UiSoundTriggered { get; set; }

        private bool CanHandleMouse => !IsDormant && currentPhase != ClientPhase.LoggingOut;

        private void StartRepeat(UiElement target, Action action)
        {
            repeatElement = target;
            repeatAction = action;
            nextRepeatAt = Environment.TickCount64 + (long)(target.ButtonHotClickDelay * 1000);
        }

        // Repeats a held arrow or page click.
        private void UpdateRepeat()
        {
            if (repeatAction == null || Environment.TickCount64 < nextRepeatAt)
                return;

            // retail: no click while the mouse is off the button
            if (repeatElement.ScrollbarTarget == null && !repeatElement.Bounds.Contains(lastMouseX, lastMouseY))
                return;

            repeatAction();
            nextRepeatAt = Environment.TickCount64 + (long)(repeatElement.ButtonHotClickRepeat * 1000);
            if (pressedScrollView != null)
                CommitScroll(pressedScrollView);
        }

        /// <summary>
        /// The element of a window or overlay under the point, frontmost first.
        /// </summary>
        private UiElement HitTestViews(int x, int y)
        {
            for (var i = root.Children.Count - 1; i >= 0; i--)
            {
                var child = root.Children[i];
                // an overlay that lets the mouse through also does so for what is on it
                if (!child.MouseVisible && IsOverlayFrame(child))
                    continue;
                if (child.HitTest(x, y) is { } hit)
                    return hit;
            }
            return null;
        }

        /// <summary>Whether the point is on the mod interface as it was last laid out.</summary>
        public bool Covers(int x, int y) => CanHandleMouse && HitTestViews(x, y) != null;

        private bool IsOverlayFrame(UiElement element)
        {
            foreach (var overlay in overlays)
                if (overlay.Element == element)
                    return true;
            return false;
        }

        private ManagedWindow WindowOf(UiElement element)
        {
            foreach (var win in windows)
                if (win.Element != null && UiAutomation.IsDescendantOrSelf(element, win.Element))
                    return win;
            return null;
        }

        public bool HandleMouseDown(int x, int y, ModMouseButton button, ModKeyModifiers mods)
        {
            lastMouseX = x;
            lastMouseY = y;
            lastMods = mods;
            if (!CanHandleMouse)
                return false;

            mouseHeld = true;
            var taken = Press(x, y, button, mods);
            pressedOutside = !taken;
            return taken;
        }

        private bool Press(int x, int y, ModMouseButton button, ModKeyModifiers mods)
        {
            var left = button == ModMouseButton.Left;

            ArrangeViews();
            var hit = HitTestViews(x, y);

            if (popup != null)
            {
                if (hit != null && UiAutomation.IsDescendantOrSelf(hit, popup.Element))
                {
                    if (left && !TryPressScrollbar(hit, x, y))
                        PressControl(hit, x, y, button, mods);
                    return true;
                }

                var anchor = popup.Combo;
                popup = null;
                // a second press on its combo box only closes it
                if (anchor != null && anchor.ComputedBounds.Contains(x, y))
                    return true;
            }

            // overlays are taken by Ctrl+Drag, whether or not they let the mouse through
            var onBar = hit != null && UiAutomation.IsDescendantOrSelf(hit, barElement);
            var win = WindowOf(hit);
            if (left && !onBar && win == null && (mods & ModKeyModifiers.Control) != 0 && TryBeginOverlayDrag(x, y))
                return true;

            focusedTextBox = null;
            if (hit == null)
                return false;

            if (win != null)
                BringWindowToFront(win);

            foreach (var (tableOrWaveId, soundType) in hit.GetPressSounds())
                UiSoundTriggered?.Invoke(tableOrWaveId, soundType);

            if (left && TryPressScrollbar(hit, x, y))
                return true;

            if (left && win != null && !IsLayoutLocked && win.Resizable && windowManager.TryBeginResize(hit, x, y))
            {
                movingWindow = win;
                return true;
            }

            if (PressControl(hit, x, y, button, mods))
                return true;

            if (left && !IsLayoutLocked && (onBar || win is { Draggable: true }))
            {
                windowManager.BeginDrag(hit, x, y);
                movingBar = onBar && windowManager.IsMovingOrSizing;
                movingWindow = win != null && windowManager.IsMovingOrSizing ? win : null;
            }
            return true;
        }

        private bool TryBeginOverlayDrag(int x, int y)
        {
            for (var i = overlays.Count - 1; i >= 0; i--)
            {
                var overlay = overlays[i];
                if (!IsShown(overlay) || !overlay.AllowCtrlDrag || !new UiRect(overlay.X, overlay.Y, overlay.Width, overlay.Height).Contains(x, y))
                    continue;

                draggingOverlay = overlay;
                dragOffsetX = x - overlay.X;
                dragOffsetY = y - overlay.Y;
                return true;
            }
            return false;
        }

        private bool TryPressScrollbar(UiElement hit, int x, int y)
        {
            var bar = HudController.FindAncestorByType(hit, UiElement.ScrollbarElementType);
            if (bar?.ScrollbarTarget == null || bar.Parent == null)
                return false;

            foreach (var candidate in arranged)
                if (candidate.Scrollbar == bar)
                    pressedScrollView = candidate;

            if (!scrollbarDrag.TryPress(bar, x, y, () => (lastMouseX, lastMouseY), StartRepeat) && hit.Clicked != null)
            {
                hit.Clicked(hit);
                StartRepeat(hit, () => hit.Clicked?.Invoke(hit));
            }
            if (pressedScrollView != null)
                CommitScroll(pressedScrollView);
            return true;
        }

        // Gives the press to the control under it, if one takes input.
        private bool PressControl(UiElement hit, int x, int y, ModMouseButton button, ModKeyModifiers mods)
        {
            var left = button == ModMouseButton.Left;
            for (var cur = hit; cur != null; cur = cur.Parent)
            {
                viewsByElement.TryGetValue(cur, out var view);
                switch (view?.Control)
                {
                    case ModCanvas canvas:
                        if (IsEnabled(canvas))
                        {
                            capturedCanvas = canvas;
                            canvas.RaiseMouseDown(x - cur.Bounds.X, y - cur.Bounds.Y, button, mods);
                        }
                        return true;
                    case ModTextBox box:
                        if (left && IsEnabled(box))
                            PressTextBox(view, box, x, y, (mods & ModKeyModifiers.Shift) != 0);
                        return true;
                    case ModComboBox combo:
                        if (left && IsEnabled(combo))
                            OpenCombo(combo);
                        return true;
                    case ModSlider slider:
                        if (left && IsEnabled(slider))
                            PressSlider(view, slider, x);
                        return true;
                    case ModListView list:
                        if (left && IsEnabled(list))
                            ClickList(view, list, x, y);
                        return true;
                }

                if (cur.Clicked == null)
                    continue;

                if (left && (view == null || IsEnabled(view.Control)))
                {
                    // a button clicks when let go over it, a tab at once
                    if (cur.HasPressedState || cur.Type == UiElement.ButtonElementType)
                        pressedElement = cur;
                    else
                        cur.Clicked(cur);
                }
                return true;
            }
            return false;
        }

        private void PressSlider(ModView view, ModSlider slider, int x)
        {
            var thumb = view.Slider.ScrollbarThumb;
            var onThumb = thumb != null && x >= thumb.Bounds.X && x < thumb.Bounds.Right;
            sliderGrabOffset = onThumb ? x - thumb.Bounds.X : (thumb?.Bounds.Width ?? 0) / 2;
            sliderStartFraction = -1f;
            draggingSlider = slider;
            if (onThumb)
                sliderStartFraction = slider.Max > slider.Min ? (slider.Value - slider.Min) / (slider.Max - slider.Min) : 0f;
            else
                DragSlider(x, lastMouseY);
        }

        // retail: UIElement_Scrollbar::PointToPosition, and back to the start when a dragged thumb is left by over 100 pixels
        private void DragSlider(int x, int y)
        {
            if (!views.TryGetValue(draggingSlider, out var view))
                return;

            var track = view.Slider;
            var last = track.Bounds.Width - (track.ScrollbarThumb?.Bounds.Width ?? 0) - 1;
            var fraction = sliderStartFraction >= 0f && Math.Abs(y - track.Bounds.Y) > 100
                ? sliderStartFraction
                : last <= 0 ? 0f : Math.Clamp(x - track.Bounds.X - sliderGrabOffset, 0, last) / (float)last;
            draggingSlider.Value = draggingSlider.Min + (draggingSlider.Max - draggingSlider.Min) * fraction;
        }

        private void ClickList(ModView view, ModListView list, int x, int y)
        {
            var row = HudController.ListRowAt(view.List, x, y);
            if (row < 0 || row >= list.Rows.Count)
                return;

            list.SelectedIndex = row;
            var column = 0;
            var cellX = view.List.Bounds.X + ListCellInset;
            for (var c = 0; c < list.Columns.Count; c++)
            {
                if (x >= cellX && x < cellX + list.Columns[c].Width)
                {
                    column = c;
                    break;
                }
                cellX += list.Columns[c].Width;
            }

            // the selection's handler may have refilled the list
            if (row >= list.Rows.Count)
                return;
            if (KindOf(list, column) == ModListColumnKind.Checkbox && column < list.Rows[row].Cells.Count)
            {
                var cell = list.Rows[row].Cells[column];
                cell.Checked = !cell.Checked;
                list.RaiseCellCheckboxChanged(row, column, cell.Checked);
            }
            list.RaiseCellClicked(row, column);
        }

        public bool HandleMouseUp(int x, int y, ModMouseButton button, ModKeyModifiers mods)
        {
            lastMouseX = x;
            lastMouseY = y;
            lastMods = mods;
            mouseHeld = false;
            mouseRestingSince = Environment.TickCount64;
            if (!CanHandleMouse)
                return false;

            var outside = pressedOutside;
            pressedOutside = false;

            if (button == ModMouseButton.Left)
                selectingTextBox = null;

            if (button == ModMouseButton.Left && movingBar)
            {
                movingBar = false;
                if (windowManager.EndDrag())
                    SaveLayout();
                return true;
            }

            if (capturedCanvas is { } canvas)
            {
                capturedCanvas = null;
                canvas.RaiseMouseUp(x - canvas.ComputedBounds.X, y - canvas.ComputedBounds.Y, button, mods);
                return true;
            }

            if (button != ModMouseButton.Left || outside)
                return false;

            if (scrollbarDrag.IsActive || repeatAction != null || pressedScrollView != null)
            {
                EndScrollbarPress();
                return true;
            }

            if (pressedElement is { } pressed)
            {
                pressedElement = null;
                ArrangeViews();
                if (IsShownElement(pressed) && pressed.Bounds.Contains(x, y))
                    pressed.Clicked?.Invoke(pressed);
                return true;
            }

            if (draggingSlider != null)
            {
                draggingSlider = null;
                return true;
            }

            if (movingWindow is { } win)
            {
                var moved = windowManager.EndDrag() | (windowManager.TryEndResize(out var resized) && resized);
                movingWindow = null;
                if (moved)
                {
                    win.RaiseBoundsChanged();
                    SaveLayout();
                }
                return true;
            }

            if (draggingOverlay != null)
            {
                draggingOverlay.RaiseBoundsChanged();
                draggingOverlay = null;
                SaveLayout();
                return true;
            }

            return false;
        }

        private void EndScrollbarPress()
        {
            scrollbarDrag.End();
            pressedScrollView = null;
            repeatElement = null;
            repeatAction = null;
        }

        private bool IsShownElement(UiElement element)
        {
            for (var cur = element; cur != root; cur = cur.Parent)
                if (cur?.Parent == null || !cur.Visible || !cur.Parent.Children.Contains(cur))
                    return false;
            return true;
        }

        public bool HandleMouseMove(int x, int y, ModKeyModifiers mods)
        {
            if (x != lastMouseX || y != lastMouseY)
                mouseRestingSince = Environment.TickCount64;
            lastMouseX = x;
            lastMouseY = y;
            lastMods = mods;
            if (!CanHandleMouse)
                return false;

            if (movingBar)
            {
                if (windowManager.TryDrag(x, y, viewportWidth, viewportHeight, (mods & ModKeyModifiers.Shift) != 0))
                {
                    savedLayout.BarX = barElement.AuthoredX;
                    savedLayout.BarY = barElement.AuthoredY;
                }
                return true;
            }

            if (scrollbarDrag.IsActive)
            {
                scrollbarDrag.Move(x, y);
                if (pressedScrollView != null)
                    CommitScroll(pressedScrollView);
                return true;
            }

            if (selectingTextBox != null)
            {
                DragTextSelection(x, y);
                return true;
            }

            if (movingWindow is { Element: { } element } win)
            {
                var snap = (mods & ModKeyModifiers.Shift) != 0;
                if (windowManager.TryDrag(x, y, viewportWidth, viewportHeight, snap) || windowManager.TryResize(x, y, viewportWidth, viewportHeight, snap))
                {
                    win.X = element.AuthoredX;
                    win.Y = element.AuthoredY;
                    win.Width = element.AuthoredWidth;
                    win.Height = element.AuthoredHeight;
                    ArrangeViews();
                }
                return true;
            }

            if (draggingOverlay != null)
            {
                draggingOverlay.X = x - dragOffsetX;
                draggingOverlay.Y = y - dragOffsetY;
                ClampOverlayToViewport(draggingOverlay);
                return true;
            }

            if (draggingSlider != null)
            {
                DragSlider(x, y);
                return true;
            }

            if (capturedCanvas != null)
            {
                capturedCanvas.RaiseMouseMove(x - capturedCanvas.ComputedBounds.X, y - capturedCanvas.ComputedBounds.Y, mods);
                return true;
            }

            if (pressedElement != null)
                return true;

            if (pressedOutside)
                return false;

            var hit = HitTestViews(x, y);
            for (var cur = hit; cur != null; cur = cur.Parent)
                if (viewsByElement.TryGetValue(cur, out var view) && view.Control is ModCanvas canvas)
                {
                    canvas.RaiseMouseMove(x - cur.Bounds.X, y - cur.Bounds.Y, mods);
                    break;
                }

            // the game under the mod interface shows no hover
            return hit != null;
        }

        public bool HandleScroll(int x, int y, int delta, ModKeyModifiers mods)
        {
            lastMouseX = x;
            lastMouseY = y;
            lastMods = mods;
            if (IsDormant || delta == 0)
                return false;

            ArrangeViews();
            var hit = HitTestViews(x, y);
            for (var cur = hit; cur != null; cur = cur.Parent)
                if (cur.Scrolled != null)
                {
                    cur.Scrolled(cur, delta);
                    if (viewsByElement.TryGetValue(cur, out var view))
                        CommitScroll(view);
                    break;
                }
            return hit != null;
        }

        public bool HandleKeyDown(string keyName, ModKeyModifiers mods)
        {
            if (IsDormant || currentPhase == ClientPhase.LoggingOut)
                return false;

            if (string.Equals(keyName, "Escape", StringComparison.OrdinalIgnoreCase))
            {
                if (popup != null)
                {
                    popup = null;
                    return true;
                }
                if (focusedTextBox != null)
                {
                    focusedTextBox = null;
                    return true;
                }
            }

            if (!HasTextInputFocus)
                return false;

            HandleTextBoxKey(focusedTextBox, keyName, mods);
            return true;
        }
    }
}
