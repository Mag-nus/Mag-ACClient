using System;

using Mag_ACClient.Tui.Drawing;
using Mag_ACClient.Tui.Layout;

namespace Mag_ACClient.Tui.Views
{
    /// <summary>
    /// Draws the frame every window has: its border and the title on it.
    /// </summary>
    internal static class WindowPainter
    {
        /// <summary>
        /// Draws a window's border and title, and returns the area left for what the window shows.
        /// </summary>
        /// <param name="title">The title to show, or null for the frame's own.</param>
        public static Rect Frame(ScreenBuffer buffer, Rect area, WindowFrame frame, bool focused, string title = null)
        {
            var edge = frame.GetBorderArea(area);
            var kind = focused ? frame.FocusedBorder : frame.Border;

            Border.Draw(buffer, edge, kind, Theme.Border(focused), frame.TopOnly);

            if (kind != BorderKind.None)
                Border.Title(buffer, edge, title ?? frame.Title, Theme.Title(focused));

            return frame.GetContentArea(area, focused);
        }

        /// <summary>
        /// The row of labels a window puts on its border to choose between its views, the chosen one in bold.
        /// Returns the column after the last label.
        /// </summary>
        public static int Tabs(ScreenBuffer buffer, int x, int y, int limit, string[] labels, int first, int chosen)
        {
            for (var i = 0; i < labels.Length && x < limit; i++)
            {
                if (i > 0)
                    x += buffer.Write(x, y, "|", Style.Plain, limit - x);

                x += buffer.Write(x, y, $" [{first + i}] {labels[i]} ", first + i - 1 == chosen ? Style.Plain.Bolded() : Style.Plain, limit - x);
            }

            return x;
        }
    }
}
