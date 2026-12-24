using System;
using System.Collections.Generic;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        // The options list draws its own rows; its menus use the popup and rows of this one.
        private const uint LayoutMenus = 0x21000043u;
        private const uint OptionMenuId = 0x10000353u;
        // The book's rows show the author themselves and the page in this child.
        private const uint MenuRowLabelId = 0x10000479u;
        private const int DropdownZLevel = -100000;

        private readonly record struct DropdownEntry(string Label, string SecondaryLabel, int Tag, bool Selected, bool Disabled = false);

        private sealed class ActiveDropdownState
        {
            public UiElement Anchor;
            public UiRect? AnchorRect;
            // The element that names the popup and its rows, when it isn't the anchor.
            public UiElement Menu;
            // A dialog's pick list, whose popup is over the dialog.
            public bool AboveDialogs;
            public List<DropdownEntry> Entries;
            public Action<int> OnSelected;

            public UiElement Popup;
            public UiElement List;
            public UiElement Scrollbar;
            public int RowHeight;
            public int Columns;
            public int RowsPerColumn;
            public readonly ScrollState Scroll = new ScrollState();

            public int GetLine(int index) => List.ListFillsRowsFirst ? index / Columns : index % RowsPerColumn;
        }

        private ActiveDropdownState activeDropdown;
        public bool HasOpenDropdown => activeDropdown != null;

        // retail: UIElement_Menu::MakePopup, RecalculatePopupSize and Open, which doesn't keep the popup inside the screen.
        private void OpenDropdown(ActiveDropdownState dropdown)
        {
            CloseDropdown();
            if (dropdown.Entries.Count == 0)
                return;

            var menu = dropdown.Menu ?? dropdown.Anchor;
            var popup = UiElement.FromLayoutElement(menu.MenuPopupLayoutId, menu.MenuPopupElementId);
            var list = popup?.FindById(menu.MenuListId);
            if (list == null)
                return;

            var rows = new List<UiElement>(dropdown.Entries.Count);
            foreach (var entry in dropdown.Entries)
            {
                var row = UiElement.FromLayoutElement(menu.MenuRowTemplateLayoutId, menu.MenuRowTemplateId);
                if (row == null)
                    return;

                var label = row.FindById(MenuRowLabelId);
                if (label != null)
                    row.Text = entry.SecondaryLabel;
                (label ?? row).Text = entry.Label;
                row.Clicked = _ =>
                {
                    if (entry.Disabled)
                        return;

                    CloseDropdown();
                    dropdown.OnSelected(entry.Tag);
                };
                rows.Add(row);
            }

            var columns = Math.Clamp(list.ItemListColumns, 1, rows.Count);
            dropdown.Popup = popup;
            dropdown.List = list;
            dropdown.RowHeight = rows[0].AuthoredHeight;
            dropdown.Columns = columns;
            dropdown.RowsPerColumn = (rows.Count + columns - 1) / columns;
            var contentHeight = dropdown.RowsPerColumn * dropdown.RowHeight;
            popup.ResizeAuthored(
                popup.AuthoredWidth - list.AuthoredWidth + columns * rows[0].AuthoredWidth,
                popup.AuthoredHeight - list.AuthoredHeight + contentHeight);
            list.ClipChildren = true;
            for (var i = 0; i < rows.Count; i++)
            {
                rows[i].AuthoredX = (list.ListFillsRowsFirst ? i % columns : i / dropdown.RowsPerColumn) * rows[i].AuthoredWidth;
                rows[i].LeftEdge = rows[i].TopEdge = rows[i].RightEdge = rows[i].BottomEdge = 0;
                list.AddChild(rows[i]);
            }

            dropdown.Scroll.Measure(contentHeight, dropdown.RowHeight, list.AuthoredHeight);
            dropdown.Scrollbar = popup.Children.Find(c => c.Type == UiElement.ScrollbarElementType);

            var anchorRect = dropdown.AnchorRect ?? dropdown.Anchor.Bounds;
            popup.AuthoredX = anchorRect.X;
            popup.AuthoredY = menu.MenuOpensUpward ? anchorRect.Y - popup.AuthoredHeight : anchorRect.Bottom - 1;
            popup.LeftEdge = popup.TopEdge = popup.RightEdge = popup.BottomEdge = 0;
            popup.ZLevel = DropdownZLevel;
            popup.MouseVisible = true;
            popup.Scrolled = (_, delta) => dropdown.Scroll.StepBy(-delta);
            root.AddChild(popup);

            activeDropdown = dropdown;
            if (dropdown.Anchor.HasState(UiElement.StateSelected))
                dropdown.Anchor.SetState(UiElement.StateSelected);
            var selected = dropdown.Entries.FindIndex(e => e.Selected);
            dropdown.Scroll.Show(dropdown.GetLine(selected) * dropdown.RowHeight, dropdown.RowHeight);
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

        private void SyncDropdown()
        {
            if (activeDropdown == null)
                return;

            var list = activeDropdown.List;
            for (var i = 0; i < list.Children.Count; i++)
            {
                var row = list.Children[i];
                row.AuthoredY = activeDropdown.GetLine(i) * activeDropdown.RowHeight - activeDropdown.Scroll.Offset;
                var hovered = list.Bounds.Contains(lastMouseX, lastMouseY) && row.Bounds.Contains(lastMouseX, lastMouseY);
                row.SyncButtonState(!activeDropdown.Entries[i].Disabled, hovered, pressed: false, activeDropdown.Entries[i].Selected);
            }
            activeDropdown.Scrollbar?.SyncScrollbar(activeDropdown.Scroll);
        }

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
