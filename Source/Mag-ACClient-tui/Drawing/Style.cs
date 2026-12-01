using System;

namespace Mag_ACClient.Tui.Drawing
{
    /// <summary>
    /// How a cell is drawn.
    /// </summary>
    internal readonly record struct Style(Color Foreground = Color.Default, Color Background = Color.Default, bool Bold = false, bool Italic = false)
    {
        public static Style Plain => new Style(Color.Default, Color.Default, false, false);

        public static Style Of(Color foreground, bool bold = false)
        {
            return new Style(foreground, Color.Default, bold, false);
        }

        public Style On(Color background)
        {
            return this with { Background = background };
        }

        public Style Bolded()
        {
            return this with { Bold = true };
        }
    }
}
