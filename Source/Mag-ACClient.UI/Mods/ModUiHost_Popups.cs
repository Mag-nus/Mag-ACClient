using System;
using System.Collections.Generic;

using Mag_ACClient.Mods.UI;

namespace Mag_ACClient.UI
{
    public sealed partial class ModUiHost
    {
        private const int SeparatorHeight = 6;
        private const int ContextMenuMinWidth = 120;
        private const int ContextMenuTextMargin = 16;

        // A combo box's drop-down or a context menu, both drawn as the game draws its drop-downs.
        private sealed class ModPopup
        {
            // null for a context menu, which stays where it was opened
            public ModComboBox Combo;
            public int X;
            public int Y;
            public int Width;
            public int MaxHeight = int.MaxValue;

            // the game's menu button, which names the popup and the row
            public UiElement Menu;
            public UiElement Element;
            public UiElement List;
            public UiElement Scrollbar;
            public readonly ScrollState Scroll = new ScrollState();
            public readonly List<(UiElement Row, bool Enabled, bool Selected)> Rows = new List<(UiElement, bool, bool)>();
        }

        private ModPopup popup;

        // retail: UIElement_Menu::MakePopup, from the elements the menu button names
        private static ModPopup NewPopup()
        {
            var menu = Load(ComboElement);
            if (menu == null)
                return null;

            var element = UiElement.FromLayoutElement(menu.MenuPopupLayoutId, menu.MenuPopupElementId);
            var list = element?.FindById(menu.MenuListId);
            var scrollbar = element?.Children.Find(child => child.Type == UiElement.ScrollbarElementType);
            if (list == null || scrollbar == null)
                return null;

            Unplaced(element).MouseVisible = true;
            element.Children.Clear();
            list.ClipChildren = true;
            var popup = new ModPopup { Menu = menu, Element = element, List = Unplaced(list), Scrollbar = Unplaced(scrollbar) };
            element.Scrolled = (_, delta) => popup.Scroll.StepBy(-delta);
            return popup;
        }

        private UiElement AddRow(ModPopup target, string text, bool enabled, bool selected, Action click)
        {
            var row = UiElement.FromLayoutElement(target.Menu.MenuRowTemplateLayoutId, target.Menu.MenuRowTemplateId);
            if (row == null)
                return null;

            Unplaced(row);
            row.Text = text;
            if (!enabled)
                row.TextColor = PlaceholderColor;
            if (click != null)
                row.Clicked = _ =>
                {
                    popup = null;
                    click();
                };
            target.List.AddChild(row);
            target.Rows.Add((row, enabled, selected));
            return row;
        }

        private void OpenCombo(ModComboBox combo)
        {
            popup = null;
            if (combo.Items.Count == 0 || NewPopup() is not { } opened)
                return;

            opened.Combo = combo;
            for (var i = 0; i < combo.Items.Count; i++)
            {
                var index = i;
                if (AddRow(opened, combo.Items[i], enabled: true, i == combo.SelectedIndex, () => combo.SelectedIndex = index) == null)
                    return;
            }

            var rowHeight = opened.Rows[0].Row.AuthoredHeight;
            opened.Width = Math.Max(opened.Rows[0].Row.AuthoredWidth, combo.ComputedBounds.Width);
            opened.MaxHeight = Math.Max(1, combo.MaxDropdownItems) * rowHeight;
            popup = opened;
            popup.Scroll.Measure(opened.Rows.Count * rowHeight, rowHeight, opened.MaxHeight);
            popup.Scroll.Show(combo.SelectedIndex * rowHeight, rowHeight);
        }

        public void ShowContextMenu(int screenX, int screenY, IReadOnlyList<ModContextMenuItem> items)
        {
            popup = null;
            if (items == null || items.Count == 0 || NewPopup() is not { } opened)
                return;

            opened.X = screenX;
            opened.Y = screenY;
            opened.Width = ContextMenuMinWidth;
            foreach (var item in items)
            {
                var click = item.IsSeparator || !item.Enabled ? null : item.OnClick ?? (() => { });
                var row = AddRow(opened, item.IsSeparator ? string.Empty : item.Label, item.Enabled, item.IsChecked, click);
                if (row == null)
                    return;

                if (item.IsSeparator)
                {
                    row.ResizeAuthored(row.AuthoredWidth, SeparatorHeight);
                    if (Load(DividerElement) is { } divider)
                    {
                        divider.MouseVisible = false;
                        row.AddChild(divider);
                    }
                }
                else if (FontOf(row.FontId) is { } font)
                    opened.Width = Math.Max(opened.Width, font.Measure(item.Label, int.MaxValue, oneLine: true).Width + ContextMenuTextMargin);
            }
            popup = opened;
        }

        // Over everything else: below its combo box, or above it where there is no room.
        private void ArrangePopup(UiRect screen)
        {
            if (popup == null)
                return;

            var x = popup.X;
            var y = popup.Y;
            var contentHeight = 0;
            foreach (var (row, _, _) in popup.Rows)
                contentHeight += row.AuthoredHeight;
            var height = Math.Min(contentHeight, popup.MaxHeight);

            if (popup.Combo is { } combo)
            {
                if (!views.TryGetValue(combo, out var view) || !arranged.Contains(view))
                {
                    popup = null;
                    return;
                }
                var anchor = combo.ComputedBounds;
                x = anchor.X;
                y = anchor.Y + anchor.Height + height <= screen.Height ? anchor.Y + anchor.Height : anchor.Y - height;
            }

            var barWidth = contentHeight > height ? popup.Scrollbar.AuthoredWidth : 0;
            var width = popup.Width + barWidth;
            var rect = new UiRect(Math.Clamp(x, 0, Math.Max(0, screen.Width - width)), Math.Clamp(y, 0, Math.Max(0, screen.Height - height)), width, height);
            popup.Element.Children.Clear();
            Put(root, popup.Element, screen, rect);
            Put(popup.Element, popup.List, rect, new UiRect(rect.X, rect.Y, popup.Width, height));
            Put(popup.Element, popup.Scrollbar, rect, new UiRect(rect.X + popup.Width, rect.Y, popup.Scrollbar.AuthoredWidth, height));

            popup.Scroll.Measure(contentHeight, popup.Rows[0].Row.AuthoredHeight, height);
            var rowY = -popup.Scroll.Offset;
            foreach (var (row, _, _) in popup.Rows)
            {
                row.ResizeAuthored(popup.Width, row.AuthoredHeight);
                row.AuthoredY = rowY;
                rowY += row.AuthoredHeight;
            }
            popup.Scrollbar.SyncScrollbar(popup.Scroll);
            popup.Scrollbar.Visible = barWidth > 0;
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
