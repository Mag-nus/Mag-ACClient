using System;

namespace Mag_ACClient.Tui.Layout
{
    /// <summary>
    /// One arrangement of the windows, and the screens it is for.
    /// The first arrangement in the file that the screen fits is used, and the last one if none does.
    /// </summary>
    internal sealed class LayoutSettings
    {
        public string Name { get; set; }

        /// <summary>
        /// For a screen more than this many times as wide as it is tall, counted in cells.
        /// </summary>
        public double? WiderThan { get; set; }

        /// <summary>
        /// For a screen at least this many columns wide.
        /// </summary>
        public int? MinWidth { get; set; }

        /// <summary>
        /// For a screen at least this many lines tall.
        /// </summary>
        public int? MinHeight { get; set; }

        public LayoutNode Root { get; set; }

        public bool Fits(int width, int height)
        {
            if (WiderThan is double ratio && !(width > ratio * height))
                return false;

            return width >= (MinWidth ?? 0) && height >= (MinHeight ?? 0);
        }
    }
}
