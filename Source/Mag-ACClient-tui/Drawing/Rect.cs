using System;

namespace Mag_ACClient.Tui.Drawing
{
    /// <summary>
    /// A rectangle of cells.
    /// </summary>
    internal readonly record struct Rect(int X, int Y, int Width, int Height)
    {
        public int Right => X + Width;

        public int Bottom => Y + Height;

        public bool IsEmpty => Width <= 0 || Height <= 0;

        /// <summary>
        /// The rectangle with so many cells taken off each side, and never less than nothing.
        /// </summary>
        public Rect Shrink(int top, int right, int bottom, int left)
        {
            var width = Math.Max(0, Width - left - right);
            var height = Math.Max(0, Height - top - bottom);
            return new Rect(X + Math.Min(left, Width), Y + Math.Min(top, Height), width, height);
        }

        public Rect Shrink(int all)
        {
            return Shrink(all, all, all, all);
        }
    }
}
