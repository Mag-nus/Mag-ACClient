using System;

using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui.Layout
{
    /// <summary>
    /// How a window is framed: its border, the space around and inside it, and its title.
    /// </summary>
    /// <param name="TopOnly">The border is a rule across the top, with nothing down the sides or along the bottom.</param>
    internal readonly record struct WindowFrame(BorderKind Border, BorderKind FocusedBorder, bool TopOnly, Sides Margin, Sides Padding, string Title)
    {
        /// <summary>
        /// The usual frame: a plain border, and a double one while the window has the keyboard.
        /// </summary>
        public static WindowFrame Pane(string title)
        {
            return new WindowFrame(BorderKind.Plain, BorderKind.Double, false, default, default, title);
        }

        /// <summary>
        /// The part of the window's area that its border goes around: the area less the margin.
        /// </summary>
        public Rect GetBorderArea(Rect area)
        {
            return area.Shrink(Margin.Top, Margin.Right, Margin.Bottom, Margin.Left);
        }

        /// <summary>
        /// The part of the window's area that it draws in: the area less the margin, the border and the padding.
        /// </summary>
        public Rect GetContentArea(Rect area, bool focused)
        {
            var inside = GetBorderArea(area);

            if ((focused ? FocusedBorder : Border) != BorderKind.None)
                inside = TopOnly ? inside.Shrink(1, 0, 0, 0) : inside.Shrink(1);

            return inside.Shrink(Padding.Top, Padding.Right, Padding.Bottom, Padding.Left);
        }
    }
}
