using System;

namespace Mag_ACClient.Rendering
{
    /// <summary>
    /// What is left of a rectangle as a screen takes pieces off its sides: a row off the top for a title, a column off the left for a list.
    /// </summary>
    internal struct Area
    {
        public Area(RectF rest)
        {
            Rest = rest;
        }

        /// <summary>
        /// What has not been taken yet.
        /// </summary>
        public RectF Rest;

        /// <summary>
        /// Takes a row off the top, and then a gap that nothing gets.
        /// </summary>
        public RectF Top(float height, float gap = 0)
        {
            height = Math.Min(height, Rest.Height);
            var piece = new RectF(Rest.X, Rest.Y, Rest.Width, height);
            var taken = Math.Min(height + gap, Rest.Height);
            Rest = new RectF(Rest.X, Rest.Y + taken, Rest.Width, Rest.Height - taken);

            return piece;
        }

        public RectF Bottom(float height, float gap = 0)
        {
            height = Math.Min(height, Rest.Height);
            var piece = new RectF(Rest.X, Rest.Bottom - height, Rest.Width, height);
            Rest = new RectF(Rest.X, Rest.Y, Rest.Width, Rest.Height - Math.Min(height + gap, Rest.Height));

            return piece;
        }

        public RectF Left(float width, float gap = 0)
        {
            width = Math.Min(width, Rest.Width);
            var piece = new RectF(Rest.X, Rest.Y, width, Rest.Height);
            var taken = Math.Min(width + gap, Rest.Width);
            Rest = new RectF(Rest.X + taken, Rest.Y, Rest.Width - taken, Rest.Height);

            return piece;
        }

        public RectF Right(float width, float gap = 0)
        {
            width = Math.Min(width, Rest.Width);
            var piece = new RectF(Rest.Right - width, Rest.Y, width, Rest.Height);
            Rest = new RectF(Rest.X, Rest.Y, Rest.Width - Math.Min(width + gap, Rest.Width), Rest.Height);

            return piece;
        }
    }
}
