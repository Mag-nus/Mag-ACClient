using System;

namespace Mag_ACClient.Tui.Layout
{
    /// <summary>
    /// How one window is framed, where the settings file says other than the usual.
    /// </summary>
    internal sealed class WindowSettings
    {
        /// <summary>
        /// The border's line: "plain", "rounded", "double", "thick" or "none".
        /// </summary>
        public string Border { get; set; }

        /// <summary>
        /// The border's line while the window has the keyboard.
        /// </summary>
        public string FocusedBorder { get; set; }

        /// <summary>
        /// "all" for a border on every side, or "top" for a rule across the top alone.
        /// </summary>
        public string BorderSides { get; set; }

        /// <summary>
        /// Empty cells outside the border.
        /// </summary>
        public Sides? Margin { get; set; }

        /// <summary>
        /// Empty cells between the border and what the window shows.
        /// </summary>
        public Sides? Padding { get; set; }

        /// <summary>
        /// Text for the top of the border, in place of the window's own.
        /// </summary>
        public string Title { get; set; }
    }
}
