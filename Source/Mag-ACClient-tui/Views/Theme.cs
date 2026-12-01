using System;

using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui.Views
{
    /// <summary>
    /// The colors the windows share.
    /// They follow Holtburger's terminal client.
    /// </summary>
    internal static class Theme
    {
        public const Color Focus = Color.Yellow;
        public const Color SelectionBackground = Color.DarkGray;
        public const Color Summary = Color.Cyan;
        public const Color Error = Color.Red;
        public const Color Health = Color.Red;
        public const Color Stamina = Color.LightGreen;
        public const Color Mana = Color.Blue;

        public static Style Border(bool focused)
        {
            return focused ? Style.Of(Focus) : Style.Plain;
        }

        public static Style Title(bool focused)
        {
            return focused ? Style.Of(Focus, bold: true) : Style.Plain;
        }
    }
}
