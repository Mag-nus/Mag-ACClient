using System;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// The mouse on a scrollbar: dragging its thumb, and paging beside it.
    /// </summary>
    public sealed class ScrollbarDrag
    {
        private UiElement scrollbar;
        private int grabX;
        private int grabY;
        private int startOffset;

        public bool IsActive => scrollbar != null;

        /// <summary>
        /// Handles a press on a bound scrollbar. Returns false on an arrow, which is a button of its own.
        /// </summary>
        public bool TryPress(UiElement pressed, int x, int y, Func<(int X, int Y)> getMouse, Action<UiElement, Action> startRepeat)
        {
            if (pressed?.ScrollbarTarget == null)
                return false;

            var (first, last) = pressed.GetScrollbarButtons();
            if ((first != null && first.Bounds.Contains(x, y)) || (last != null && last.Bounds.Contains(x, y)))
                return false;

            var thumb = pressed.ScrollbarThumb;
            var onThumb = thumb != null && thumb.Visible && thumb.Bounds.Contains(x, y);
            if (onThumb || (thumb != null && pressed.ScrollbarMoveToTouched))
            {
                // retail: a MoveToTouched press on the track brings the thumb's middle to the mouse, and drags from there
                if (!onThumb)
                    pressed.DragScrollbar(pressed.ScrollbarTarget.Offset, pressed.ScrollbarIsHorizontal
                        ? x - (thumb.Bounds.X + thumb.Bounds.Width / 2)
                        : y - (thumb.Bounds.Y + thumb.Bounds.Height / 2));
                scrollbar = pressed;
                grabX = x;
                grabY = y;
                startOffset = pressed.ScrollbarTarget.Offset;
                return true;
            }

            // retail: UIElement_Scrollbar::HandlePageClick looks at the mouse again for each repeat, and stops when the thumb reaches it.
            void Page()
            {
                var mouse = getMouse();
                pressed.ScrollbarTarget.PageBy(pressed.GetScrollbarPageDirection(mouse.X, mouse.Y));
            }
            Page();
            startRepeat(pressed, Page);
            return true;
        }

        // retail: UIElement_Scrollbar::ScrollNPixelsFromReset goes back to the start when the mouse is over 100 pixels beside the scrollbar
        public void Move(int x, int y)
        {
            var isHorizontal = scrollbar.ScrollbarIsHorizontal;
            var beside = isHorizontal ? Math.Abs(y - scrollbar.Bounds.Y) : Math.Abs(x - scrollbar.Bounds.X);
            var pixels = isHorizontal ? x - grabX : y - grabY;
            scrollbar.DragScrollbar(startOffset, beside > 100 ? 0 : pixels);
        }

        public void End() => scrollbar = null;
    }
}
