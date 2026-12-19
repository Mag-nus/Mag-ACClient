using System;

using Mag_ACClient.Rendering;

namespace Mag_ACClient.Ui
{
    /// <summary>
    /// The client's own colors and sizes, in one place.
    /// </summary>
    internal static class Theme
    {
        public static readonly Color Background = Color.Rgb(0x12161C);
        public static readonly Color Panel = Color.Rgb(0x1B212A);
        public static readonly Color PanelEdge = Color.Rgb(0x2F3947);
        public static readonly Color Field = Color.Rgb(0x10141A);

        public static readonly Color Text = Color.Rgb(0xE4E8EE);
        public static readonly Color DimText = Color.Rgb(0x8A96A8);
        public static readonly Color FaintText = Color.Rgb(0x5B6677);

        public static readonly Color Accent = Color.Rgb(0x3E9FA0);
        public static readonly Color AccentHot = Color.Rgb(0x52B9BA);
        public static readonly Color AccentText = Color.Rgb(0x081416);

        public static readonly Color Button = Color.Rgb(0x2A3340);
        public static readonly Color ButtonHot = Color.Rgb(0x364252);
        public static readonly Color ButtonDown = Color.Rgb(0x222A35);

        public static readonly Color Selected = Color.Rgb(0x1F4347);
        public static readonly Color RowHot = Color.Rgb(0x232B36);

        public static readonly Color Danger = Color.Rgb(0xC65B45);
        public static readonly Color DangerHot = Color.Rgb(0xDB705A);
        public static readonly Color Warning = Color.Rgb(0xD9A441);
        public static readonly Color Good = Color.Rgb(0x6FBF73);

        /// <summary>
        /// What dims the screen behind a dialog.
        /// </summary>
        public static readonly Color Shade = new Color(0, 0, 0, 150);

        public const float Gap = 8;
        public const float Padding = 12;
        public const float RowHeight = 28;
        public const float ButtonHeight = 34;
    }
}
