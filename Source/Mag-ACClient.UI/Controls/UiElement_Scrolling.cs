using System;

namespace Mag_ACClient.UI
{
    public sealed partial class UiElement
    {
        private const uint ScrollbarThumbId = 1u;
        private const uint ScrollbarFillLeftId = 4u;
        private const uint ScrollbarFillAboveId = 5u;
        private const uint ScrollbarFillRightId = 6u;
        private const uint ScrollbarFillBelowId = 7u;
        private const uint ScrollbarDefaultDecButtonId = 0x10000072u;
        private const uint ScrollbarDefaultIncButtonId = 0x10000071u;

        /// <summary>
        /// What this scrollbar scrolls.
        /// </summary>
        public ScrollState ScrollbarTarget { get; private set; }

        public ScrollState TextScroll { get; } = new ScrollState(isText: true);

        public UiElement ScrollbarThumb => FindById(ScrollbarThumbId);

        /// <summary>A scrollbar beside this text rather than inside it, as its 0x72 names.</summary>
        public UiElement TextScrollbar { get; set; }

        /// <summary>
        /// Returns <see cref="TextScrollbar"/>, or the direct vertical scrollbar child (Type 11) owned by a scrollable <c>UIElement_Text</c>, if present.
        /// </summary>
        public UiElement FindTextScrollbar()
        {
            if (TextScrollbar != null)
                return TextScrollbar;
            for (var i = 0; i < Children.Count; i++)
                if (Children[i].Type == ScrollbarElementType && Children[i].AuthoredHeight >= Children[i].AuthoredWidth)
                    return Children[i];
            return null;
        }

        // retail: UIElement_Scrollbar::PointToPosition and PositionToWidgetX0Y0, the thumb's centre over the height without the thumb
        public float VerticalSliderPosition(int y)
        {
            var thumbHeight = ScrollbarThumb?.Bounds.Height ?? 0;
            return Math.Clamp((y - Bounds.Y - thumbHeight * 0.5f) / Math.Max(1, Bounds.Height - thumbHeight), 0f, 1f);
        }

        public void PlaceVerticalSliderThumb(double position)
        {
            if (ScrollbarThumb is not { } thumb)
                return;
            thumb.AuthoredX = 0;
            thumb.AuthoredY = (int)(Math.Max(0, AuthoredHeight - thumb.AuthoredHeight) * Math.Clamp(position, 0.0, 1.0));
        }

        /// <summary>
        /// The arrows in the order they are on screen, which varies between layouts.
        /// </summary>
        public (UiElement First, UiElement Last) GetScrollbarButtons()
        {
            var first = (ScrollbarDecButtonId != 0 ? FindById(ScrollbarDecButtonId) : null) ?? FindById(ScrollbarDefaultDecButtonId);
            var last = (ScrollbarIncButtonId != 0 ? FindById(ScrollbarIncButtonId) : null) ?? FindById(ScrollbarDefaultIncButtonId);
            if (first == last)
                last = null;
            if (first != null && last != null && (ScrollbarIsHorizontal ? first.AuthoredX > last.AuthoredX : first.AuthoredY > last.AuthoredY))
                (first, last) = (last, first);
            return (first, last);
        }

        public void BindScrollbar(ScrollState scroll)
        {
            ScrollbarTarget = scroll;
            var (first, last) = GetScrollbarButtons();
            BindArrow(first, -1);
            BindArrow(last, 1);

            void BindArrow(UiElement arrow, int step)
            {
                if (arrow == null)
                    return;
                arrow.ButtonHotClick = true;
                arrow.Clicked = _ => scroll.StepBy(step);
            }
        }

        /// <summary>
        /// Shows the position of a scrollable on its scrollbar.
        /// </summary>
        // retail: UIElement_Scrollable::UpdateScrollbarSize_, UIElement_Scrollbar::UpdateLayout
        public void SyncScrollbar(ScrollState scroll)
        {
            if (ScrollbarTarget != scroll)
                BindScrollbar(scroll);

            var disabled = scroll.MaxOffset <= 0;
            Visible = !disabled || !ScrollbarHideDisabled;
            var ghostState = disabled ? StateDisabled : StateNormal;
            if (ScrollbarGhostWhenDisabled && HasState(ghostState))
                SetState(ghostState);
            var thumb = ScrollbarThumb;
            if (thumb == null)
                return;

            var (first, last) = GetScrollbarButtons();
            var length = ScrollbarIsHorizontal ? AuthoredWidth : AuthoredHeight;
            var start = SizeAlong(first);
            var track = Math.Max(0, length - start - SizeAlong(last));
            // A thumb of one image keeps its size.
            if (scroll.ViewSize > 0 && track > 0 && (ScrollbarProportional || thumb.Children.Count > 0))
            {
                var part = scroll.ViewSize / (float)(scroll.ViewSize + scroll.MaxOffset);
                var size = Math.Clamp((int)(track * part + 0.5f), Math.Min(ScrollbarMinThumbSize, track), track);
                if (SizeAlong(thumb) != size)
                    thumb.ResizeAuthored(ScrollbarIsHorizontal ? size : thumb.AuthoredWidth, ScrollbarIsHorizontal ? thumb.AuthoredHeight : size);
            }

            var travel = Math.Max(0, track - SizeAlong(thumb));
            var position = start + (scroll.MaxOffset > 0 ? (int)(travel * Math.Min(1f, scroll.Offset / (float)scroll.MaxOffset)) : 0);
            thumb.AuthoredX = ScrollbarIsHorizontal ? position : 0;
            thumb.AuthoredY = ScrollbarIsHorizontal ? 0 : position;
            Relayout(thumb);

            // retail: UIElement_Scrollbar::UpdateLayout stretches the track's fills to the thumb's middle, 4 and 6 across, 5 and 7 down
            var middleX = thumb.AuthoredX + thumb.AuthoredWidth / 2;
            var middleY = thumb.AuthoredY + thumb.AuthoredHeight / 2;
            Fill(ScrollbarFillLeftId, 0, 0, middleX, AuthoredHeight);
            Fill(ScrollbarFillRightId, middleX, 0, AuthoredWidth - middleX, AuthoredHeight);
            Fill(ScrollbarFillAboveId, 0, 0, AuthoredWidth, middleY);
            Fill(ScrollbarFillBelowId, 0, middleY, AuthoredWidth, AuthoredHeight - middleY);

            void Fill(uint id, int x, int y, int width, int height)
            {
                if (Children.Find(c => c.ElementId == id) is not { } fill)
                    return;
                fill.Visible = !disabled;
                fill.AuthoredX = x;
                fill.AuthoredY = y;
                fill.ResizeAuthored(width, height);
                Relayout(fill);
            }

            void Relayout(UiElement child)
            {
                if (Bounds.Width > 0 && Bounds.Height > 0)
                    child.Layout(Bounds, AuthoredWidth > 0 ? AuthoredWidth : Bounds.Width, AuthoredHeight > 0 ? AuthoredHeight : Bounds.Height);
            }

            int SizeAlong(UiElement el) => el == null ? 0 : ScrollbarIsHorizontal ? el.AuthoredWidth : el.AuthoredHeight;
        }

        /// <summary>
        /// Moves the content by a drag of the thumb over a number of pixels.
        /// </summary>
        // retail: UIElement_Scrollbar::ScrollNPixelsFromReset
        public void DragScrollbar(int startOffset, int pixels)
        {
            var (first, last) = GetScrollbarButtons();
            var travel = SizeAlong(this) - SizeAlong(first) - SizeAlong(last) - SizeAlong(ScrollbarThumb);
            ScrollbarTarget.MoveTo(startOffset + (int)(pixels / (float)Math.Max(1, travel) * ScrollbarTarget.MaxOffset));

            int SizeAlong(UiElement el) => el == null ? 0 : ScrollbarIsHorizontal ? el.Bounds.Width : el.Bounds.Height;
        }

        /// <summary>
        /// The page for the mouse beside the thumb, or 0 when it is on it.
        /// </summary>
        // retail: UIElement_Scrollbar::HandlePageClick
        public int GetScrollbarPageDirection(int mouseX, int mouseY)
        {
            var thumb = ScrollbarThumb;
            if (thumb == null)
                return 0;

            var (mouse, start, end) = ScrollbarIsHorizontal
                ? (mouseX, thumb.Bounds.X, thumb.Bounds.Right)
                : (mouseY, thumb.Bounds.Y, thumb.Bounds.Bottom);
            return mouse < start ? -1 : mouse > end ? 1 : 0;
        }

        /// <summary>
        /// The index of the item in the first slot of a scrolled item list.
        /// </summary>
        public int ItemListFirstIndex { get; private set; }

        /// <summary>
        /// Places the slots of an item list for its scroll position: a grid scrolls by rows, a single row sideways.
        /// </summary>
        public void ScrollItemListSlots(ScrollState scroll, int itemCount)
        {
            var slotW = Children[0].AuthoredWidth;
            var slotH = Children[0].AuthoredHeight;
            var isStrip = AuthoredHeight < slotH * 2;
            var perLine = isStrip ? 1 : GetItemListColumns(slotW);
            var lineSize = isStrip ? slotW : slotH;
            var viewSize = isStrip ? AuthoredWidth : AuthoredHeight;
            var lineCount = (itemCount + perLine - 1) / perLine;
            scroll.Measure(lineCount * lineSize, lineSize, viewSize);

            var firstLine = scroll.Offset / lineSize;
            var cutOff = scroll.Offset % lineSize;
            // Empty slots fill the list, but not a part of a slot at its end.
            var shownLines = Math.Max(Math.Max(1, viewSize / lineSize), Math.Min(lineCount - firstLine, (cutOff + viewSize + lineSize - 1) / lineSize));
            ArrangeItemListSlots(shownLines * perLine, isStrip ? shownLines : perLine, isStrip ? cutOff : 0, isStrip ? 0 : cutOff);
            ItemListFirstIndex = firstLine * perLine;
        }
    }
}
