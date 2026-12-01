using System;

namespace Mag_ACClient.Tui.Drawing
{
    /// <summary>
    /// Draws the border of a window, and the titles that sit on it.
    /// </summary>
    internal static class Border
    {
        // For each kind: top left, top right, bottom left, bottom right, horizontal, vertical.
        private const string PlainLines = "┌┐└┘─│";
        private const string RoundedLines = "╭╮╰╯─│";
        private const string DoubleLines = "╔╗╚╝═║";
        private const string ThickLines = "┏┓┗┛━┃";

        /// <summary>
        /// Draws a border around the edge of an area.
        /// </summary>
        /// <param name="topOnly">Draw the top edge alone, as a rule across the area.</param>
        public static void Draw(ScreenBuffer buffer, Rect area, BorderKind kind, Style style, bool topOnly = false)
        {
            if (kind == BorderKind.None || area.IsEmpty)
                return;

            var lines = Lines(kind);

            if (topOnly)
            {
                for (var x = area.X; x < area.Right; x++)
                    buffer.Set(x, area.Y, lines[4], style);

                return;
            }

            for (var x = area.X + 1; x < area.Right - 1; x++)
            {
                buffer.Set(x, area.Y, lines[4], style);
                buffer.Set(x, area.Bottom - 1, lines[4], style);
            }

            for (var y = area.Y + 1; y < area.Bottom - 1; y++)
            {
                buffer.Set(area.X, y, lines[5], style);
                buffer.Set(area.Right - 1, y, lines[5], style);
            }

            buffer.Set(area.X, area.Y, lines[0], style);
            buffer.Set(area.Right - 1, area.Y, lines[1], style);
            buffer.Set(area.X, area.Bottom - 1, lines[2], style);
            buffer.Set(area.Right - 1, area.Bottom - 1, lines[3], style);
        }

        /// <summary>
        /// Writes a title on the top or bottom edge of an area, inside its corners.
        /// </summary>
        public static void Title(ScreenBuffer buffer, Rect area, string title, Style style, TitleAlignment alignment = TitleAlignment.Left, bool bottom = false)
        {
            var room = area.Width - 2;
            if (string.IsNullOrEmpty(title) || room <= 0 || area.Height <= 0)
                return;

            var length = Math.Min(title.Length, room);
            var x = area.X + 1;

            if (alignment == TitleAlignment.Center)
                x += (room - length) / 2;
            else if (alignment == TitleAlignment.Right)
                x += room - length;

            buffer.Write(x, bottom ? area.Bottom - 1 : area.Y, title, style, length);
        }

        private static string Lines(BorderKind kind)
        {
            switch (kind)
            {
                case BorderKind.Rounded:
                    return RoundedLines;

                case BorderKind.Double:
                    return DoubleLines;

                case BorderKind.Thick:
                    return ThickLines;

                default:
                    return PlainLines;
            }
        }
    }
}
