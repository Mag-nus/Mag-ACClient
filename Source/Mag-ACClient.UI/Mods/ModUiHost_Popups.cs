using System;
using System.Collections.Generic;

using Mag_ACClient.Mods.UI;

namespace Mag_ACClient.UI
{
    public sealed partial class ModUiHost
    {
        private const int ContextMenuMinWidth = 120;
        private const int ContextMenuTextMargin = 16;

        // A combo box's drop-down or a context menu, both the game's drop-down.
        private sealed class ModPopup
        {
            // null for a context menu, which stays where it was opened
            public ModComboBox Combo;
            public int X;
            public int Y;
            public ActiveDropdownState Dropdown;
        }

        private ModPopup popup;

        private void OpenCombo(ModComboBox combo)
        {
            popup = null;
            var entries = new List<DropdownEntry>();
            for (var i = 0; i < combo.Items.Count; i++)
                entries.Add(new DropdownEntry(combo.Items[i], null, i, i == combo.SelectedIndex));

            var opened = new ModPopup { Combo = combo };
            if (Open(opened, entries, index => combo.SelectedIndex = index, _ => combo.ComputedBounds.Width, Math.Max(1, combo.MaxDropdownItems)))
                opened.Dropdown.ShowSelected();
        }

        public void ShowContextMenu(int screenX, int screenY, IReadOnlyList<ModContextMenuItem> items)
        {
            popup = null;
            if (items == null)
                return;

            var entries = new List<DropdownEntry>();
            // the mod may change its list while the menu is open
            var actions = new Action[items.Count];
            for (var i = 0; i < items.Count; i++)
            {
                entries.Add(new DropdownEntry(items[i].IsSeparator ? string.Empty : items[i].Label, null, i, items[i].IsChecked, !items[i].Enabled, items[i].IsSeparator));
                actions[i] = items[i].OnClick;
            }

            var opened = new ModPopup { X = screenX, Y = screenY };
            if (!Open(opened, entries, index => actions[index]?.Invoke(),
                row => Math.Max(ContextMenuMinWidth, (FontOf(row.FontId)?.Measure(row.Text ?? string.Empty, int.MaxValue, oneLine: true).Width ?? 0) + ContextMenuTextMargin)))
                return;

            for (var i = 0; i < entries.Count; i++)
            {
                var row = opened.Dropdown.Rows[i];
                if (entries[i].Disabled)
                    row.TextColor = PlaceholderColor;
                if (entries[i].Separator && Load(DividerElement) is { } divider)
                {
                    divider.MouseVisible = false;
                    row.AddChild(divider);
                }
            }
        }

        private bool Open(ModPopup opened, List<DropdownEntry> entries, Action<int> picked, Func<UiElement, int> rowWidth, int maxRows = int.MaxValue)
        {
            // the menu button names the popup and the row
            if (entries.Count == 0 || Load(ComboElement) is not { } menu)
                return false;

            opened.Dropdown = new ActiveDropdownState { Anchor = menu, Entries = entries };
            var built = opened.Dropdown.Build(index =>
            {
                popup = null;
                picked(index);
            }, rowWidth, maxRows);
            if (built)
                popup = opened;
            return built;
        }

        // Over everything else: below its combo box, or above it where there is no room.
        private void ArrangePopup(UiRect screen)
        {
            if (popup == null)
                return;

            var element = popup.Dropdown.Popup;
            var x = popup.X;
            var y = popup.Y;
            if (popup.Combo is { } combo)
            {
                if (!views.TryGetValue(combo, out var view) || !arranged.Contains(view))
                {
                    popup = null;
                    return;
                }
                var anchor = combo.ComputedBounds;
                x = anchor.X;
                y = anchor.Y + anchor.Height + element.AuthoredHeight <= screen.Height ? anchor.Y + anchor.Height : anchor.Y - element.AuthoredHeight;
            }

            element.AuthoredX = Math.Clamp(x, 0, Math.Max(0, screen.Width - element.AuthoredWidth));
            element.AuthoredY = Math.Clamp(y, 0, Math.Max(0, screen.Height - element.AuthoredHeight));
            root.AddChild(element);
        }

        // retail: a tooltip shows once the mouse has rested for the delay, and stays put while it is over the same thing
        private void DrawTooltip(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> getFont, UiRect clip)
        {
            if (getTextureSize == null)
                return;

            var text = ShowTooltips && !mouseHeld && !string.IsNullOrWhiteSpace(activeTooltip) ? activeTooltip : null;
            var now = Environment.TickCount64;
            if (text != pendingTooltip)
            {
                pendingTooltip = text;
                tooltipShownAt = null;
            }
            if (text != null && tooltipShownAt == null && now - mouseRestingSince >= (long)(TooltipDelay * 1000))
                tooltipShownAt = now;

            var shown = tooltipShownAt is { } since && now - since <= TooltipLifetimeMs ? text : null;
            tooltip.Draw(list, tooltipOwner, shown, lastMouseX, lastMouseY, viewportWidth, viewportHeight, getTextureSize, getFont, clip);
        }
    }
}
