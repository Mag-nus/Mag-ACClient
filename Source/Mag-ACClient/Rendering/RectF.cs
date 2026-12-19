using System;

namespace Mag_ACClient.Rendering
{
    /// <summary>
    /// A rectangle on the screen, from its top left corner.
    /// </summary>
    internal readonly record struct RectF(float X, float Y, float Width, float Height)
    {
        public float Right => X + Width;

        public float Bottom => Y + Height;

        public bool Contains(float x, float y)
        {
            return x >= X && x < Right && y >= Y && y < Bottom;
        }

        /// <summary>
        /// The rectangle with a margin taken off every side.
        /// </summary>
        public RectF Inset(float margin)
        {
            return Inset(margin, margin);
        }

        public RectF Inset(float horizontal, float vertical)
        {
            return new RectF(X + horizontal, Y + vertical, Math.Max(0, Width - 2 * horizontal), Math.Max(0, Height - 2 * vertical));
        }

        /// <summary>
        /// The part that is in both rectangles, which is empty when they don't meet.
        /// </summary>
        public RectF Intersect(RectF other)
        {
            var left = Math.Max(X, other.X);
            var top = Math.Max(Y, other.Y);
            var right = Math.Min(Right, other.Right);
            var bottom = Math.Min(Bottom, other.Bottom);

            return new RectF(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        }

        /// <summary>
        /// A rectangle of the given size in the middle of this one.
        /// </summary>
        public RectF Centered(float width, float height)
        {
            return new RectF(X + (Width - width) / 2, Y + (Height - height) / 2, width, height);
        }
    }
}
