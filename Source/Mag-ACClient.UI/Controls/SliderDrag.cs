using System;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// The mouse on a horizontal slider without arrows.
    /// </summary>
    internal sealed class SliderDrag
    {
        private int grabOffset;
        private float startFraction = -1f;

        /// <summary>
        /// Takes a press. Returns whether the thumb was taken, which moves nothing by itself.
        /// </summary>
        public bool Press(UiElement slider, int x, int y)
        {
            var thumb = slider.ScrollbarThumb;
            var onThumb = thumb != null && thumb.Bounds.Contains(x, y);
            grabOffset = onThumb ? x - thumb.Bounds.X : (thumb?.Bounds.Width ?? 0) / 2;
            startFraction = -1f;
            if (onThumb)
                startFraction = Fraction(slider, x, y);
            return onThumb;
        }

        // retail: UIElement_Scrollbar::PointToPosition, and back to the start when a dragged thumb is left by over 100 pixels
        public float Fraction(UiElement slider, int x, int y)
        {
            if (startFraction >= 0f && Math.Abs(y - slider.Bounds.Y) > 100)
                return startFraction;

            var last = slider.Bounds.Width - (slider.ScrollbarThumb?.Bounds.Width ?? 0) - 1;
            return last <= 0 ? 0f : Math.Clamp(x - slider.Bounds.X - grabOffset, 0, last) / (float)last;
        }
    }
}
