using System;
using System.Collections.Generic;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// An open pick list: the popup a menu button names, with a row for each entry.
    /// </summary>
    internal sealed class ActiveDropdownState
    {
        // The book's rows show the author themselves and the page in this child.
        private const uint MenuRowLabelId = 0x10000479u;
        private const int DropdownZLevel = -100000;
        private const int SeparatorHeight = 6;

        public UiElement Anchor;
        // A dialog's pick list, whose popup is over the dialog.
        public bool AboveDialogs;
        public List<DropdownEntry> Entries;
        public Action<int> OnSelected;

        public UiElement Popup;
        private UiElement List;
        public UiElement Scrollbar;
        private int RowHeight;
        private int Columns;
        private int RowsPerColumn;
        public readonly ScrollState Scroll = new ScrollState();
        public readonly List<UiElement> Rows = new List<UiElement>();
        private readonly List<int> rowTops = new List<int>();

        /// <summary>
        /// Makes the popup and its rows, which the caller places. Returns false when the dat has none.
        /// </summary>
        /// <param name="rowWidth">How wide a row has to be, where that can be more than its template.</param>
        /// <param name="maxRows">Past this many the list scrolls.</param>
        // retail: UIElement_Menu::MakePopup and RecalculatePopupSize
        public bool Build(Action<int> picked, Func<UiElement, int> rowWidth = null, int maxRows = int.MaxValue)
        {
            var popup = UiElement.FromLayoutElement(Anchor.MenuPopupLayoutId, Anchor.MenuPopupElementId);
            var list = popup?.FindById(Anchor.MenuListId);
            if (list == null)
                return false;

            var width = 0;
            foreach (var entry in Entries)
            {
                var row = UiElement.FromLayoutElement(Anchor.MenuRowTemplateLayoutId, Anchor.MenuRowTemplateId);
                if (row == null)
                    return false;

                var label = row.FindById(MenuRowLabelId);
                if (label != null)
                    row.Text = entry.SecondaryLabel;
                (label ?? row).Text = entry.Label;
                if (!entry.Separator)
                    row.Clicked = _ =>
                    {
                        if (!entry.Disabled)
                            picked(entry.Tag);
                    };
                width = Math.Max(width, Math.Max(row.AuthoredWidth, rowWidth?.Invoke(row) ?? 0));
                Rows.Add(row);
            }

            var columns = Math.Clamp(list.ItemListColumns, 1, Rows.Count);
            Popup = popup;
            List = list;
            RowHeight = Rows[0].AuthoredHeight;
            Columns = columns;
            RowsPerColumn = (Rows.Count + columns - 1) / columns;
            // only a list of one column has separators, which are lower than a row
            var contentHeight = 0;
            for (var i = 0; i < Rows.Count; i++)
            {
                var height = Entries[i].Separator ? SeparatorHeight : RowHeight;
                if (Rows[i].AuthoredWidth != width || height != RowHeight)
                    Rows[i].ResizeAuthored(width, height);
                rowTops.Add(columns == 1 ? contentHeight : GetLine(i) * RowHeight);
                contentHeight += height;
            }
            if (columns > 1)
                contentHeight = RowsPerColumn * RowHeight;

            var listHeight = (int)Math.Min(contentHeight, (long)Math.Max(1, maxRows) * RowHeight);
            // retail: UIElement_Menu::RecalculatePopupSize, only where the list is anchored to both sides does the popup follow it
            popup.ResizeAuthored(
                list.LeftEdge == 1 && list.RightEdge == 1 ? popup.AuthoredWidth - list.AuthoredWidth + columns * width : popup.AuthoredWidth,
                list.TopEdge == 1 && list.BottomEdge == 1 ? popup.AuthoredHeight - list.AuthoredHeight + listHeight : popup.AuthoredHeight);
            list.ClipChildren = true;
            for (var i = 0; i < Rows.Count; i++)
            {
                Rows[i].AuthoredX = (list.ListFillsRowsFirst ? i % columns : i / RowsPerColumn) * width;
                Rows[i].AuthoredY = rowTops[i];
                Rows[i].LeftEdge = Rows[i].TopEdge = Rows[i].RightEdge = Rows[i].BottomEdge = 0;
                list.AddChild(Rows[i]);
            }

            Scroll.Measure(contentHeight, RowHeight, list.AuthoredHeight);
            Scrollbar = popup.ScrollbarOf(list);
            popup.LeftEdge = popup.TopEdge = popup.RightEdge = popup.BottomEdge = 0;
            popup.ZLevel = DropdownZLevel;
            popup.MouseVisible = true;
            popup.Scrolled = (_, delta) => Scroll.StepBy(-delta);
            return true;
        }

        private int GetLine(int index) => List.ListFillsRowsFirst ? index / Columns : index % RowsPerColumn;

        public void ShowSelected()
        {
            var selected = Entries.FindIndex(e => e.Selected);
            if (selected >= 0)
                Scroll.Show(rowTops[selected], RowHeight);
        }

        /// <summary>Puts the rows where the list is scrolled to, with their looks for where the mouse is.</summary>
        public void Sync(int mouseX, int mouseY)
        {
            for (var i = 0; i < Rows.Count; i++)
            {
                var row = Rows[i];
                row.AuthoredY = rowTops[i] - Scroll.Offset;
                var hovered = List.Bounds.Contains(mouseX, mouseY) && row.Bounds.Contains(mouseX, mouseY);
                // an entry that names a state keeps it, whatever the mouse does
                if (Entries[i].State == 0)
                    row.SyncButtonState(!Entries[i].Disabled, hovered, pressed: false, Entries[i].Selected);
                else if (row.StateId != Entries[i].State)
                    row.SetState(Entries[i].State);
            }
            Scrollbar?.SyncScrollbar(Scroll);
        }
    }
}
