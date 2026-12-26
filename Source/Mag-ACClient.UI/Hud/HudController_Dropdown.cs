using System;
using System.Collections.Generic;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        private ActiveDropdownState activeDropdown;
        public bool HasOpenDropdown => activeDropdown != null;

        // retail: UIElement_Menu::MakePopup, RecalculatePopupSize and Open, which doesn't keep the popup inside the screen.
        private void OpenDropdown(ActiveDropdownState dropdown)
        {
            CloseDropdown();
            if (dropdown.Entries.Count == 0)
                return;

            var built = dropdown.Build(tag =>
            {
                CloseDropdown();
                dropdown.OnSelected(tag);
            });
            if (!built)
                return;

            var menu = dropdown.Anchor;
            var popup = dropdown.Popup;
            var anchorRect = menu.Bounds;
            popup.AuthoredX = menu.MenuCentersPopup ? anchorRect.X - (popup.AuthoredWidth - anchorRect.Width) / 2 : anchorRect.X;
            popup.AuthoredY = menu.MenuOpensUpward ? anchorRect.Y - popup.AuthoredHeight : anchorRect.Bottom - 1;
            root.AddChild(popup);

            activeDropdown = dropdown;
            if (dropdown.Anchor.HasState(UiElement.StateSelected))
                dropdown.Anchor.SetState(UiElement.StateSelected);
            dropdown.ShowSelected();
            SyncDropdown();
            Layout(viewportWidth, viewportHeight);
        }

        public void CloseDropdown()
        {
            if (activeDropdown == null)
                return;

            var dropdown = activeDropdown;
            activeDropdown = null;
            root.Children.Remove(dropdown.Popup);
            if (dropdown.Anchor.HasState(UiElement.StateNormal))
                dropdown.Anchor.SetState(UiElement.StateNormal);
        }

        private void SyncDropdown() => activeDropdown?.Sync(lastMouseX, lastMouseY);

        private void HandleDropdownMouseDown(int x, int y)
        {
            var hit = activeDropdown.Popup.HitTest(x, y);
            if (TryBeginHudScrollbarInteraction(hit, x, y))
                return;

            for (var cur = hit; cur != null && cur != root; cur = cur.Parent)
                if (cur.Clicked != null)
                {
                    cur.Clicked(cur);
                    if (cur.ButtonHotClick)
                        StartHudRepeat(cur, () => cur.Clicked(cur), cur.ButtonHotClickDelay, cur.ButtonHotClickRepeat);
                    return;
                }
        }
    }
}
