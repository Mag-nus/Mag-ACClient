using System;
using System.Globalization;
using System.Text;

using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui.Terminal
{
    /// <summary>
    /// Writes frames as the escape sequences terminals understand.
    /// Only the cells that changed since the last frame are written, so a screen that hasn't changed costs nothing.
    /// </summary>
    internal static class AnsiWriter
    {
        public const string EnterScreen = "\u001B[?1049h\u001B[?25l\u001B[2J";
        public const string LeaveScreen = "\u001B[0m\u001B[?25h\u001B[?1049l";

        private const string HideCursor = "\u001B[?25l";
        private const string ShowCursor = "\u001B[?25h";
        private const string ResetStyle = "\u001B[0m";

        /// <summary>
        /// What to write to turn the last frame shown into the next.
        /// </summary>
        /// <param name="previous">The last frame, or null to write the whole of the next: at the start, and after the terminal changes size.</param>
        /// <param name="cursor">Where the text cursor goes, or null to hide it.</param>
        public static string Write(ScreenBuffer previous, ScreenBuffer next, (int X, int Y)? cursor)
        {
            var output = new StringBuilder();
            var whole = previous == null || previous.Width != next.Width || previous.Height != next.Height;

            output.Append(HideCursor);
            if (whole)
                output.Append("\u001B[2J");

            Style? current = null;

            for (var y = 0; y < next.Height; y++)
            {
                var writing = false;

                for (var x = 0; x < next.Width; x++)
                {
                    var cell = next[x, y];
                    if (!whole && cell == previous[x, y])
                    {
                        writing = false;
                        continue;
                    }

                    // After a cell is written the terminal is at the next one, so a run of changed cells needs one move.
                    if (!writing)
                    {
                        MoveTo(output, x, y);
                        writing = true;
                    }

                    if (current != cell.Style)
                    {
                        AppendStyle(output, cell.Style);
                        current = cell.Style;
                    }

                    output.Append(cell.Symbol);
                }
            }

            output.Append(ResetStyle);

            if (cursor is (int X, int Y) at)
            {
                MoveTo(output, at.X, at.Y);
                output.Append(ShowCursor);
            }

            return output.ToString();
        }

        private static void MoveTo(StringBuilder output, int x, int y)
        {
            output.Append("\u001B[").Append((y + 1).ToString(CultureInfo.InvariantCulture)).Append(';').Append((x + 1).ToString(CultureInfo.InvariantCulture)).Append('H');
        }

        /// <summary>
        /// Every style is written whole, starting from none, so that nothing is left over from the style before it.
        /// </summary>
        private static void AppendStyle(StringBuilder output, Style style)
        {
            output.Append("\u001B[0");

            if (style.Bold)
                output.Append(";1");

            if (style.Italic)
                output.Append(";3");

            if (style.Foreground != Color.Default)
                output.Append(';').Append(ColorCode(style.Foreground, 30).ToString(CultureInfo.InvariantCulture));

            if (style.Background != Color.Default)
                output.Append(';').Append(ColorCode(style.Background, 40).ToString(CultureInfo.InvariantCulture));

            output.Append('m');
        }

        /// <summary>
        /// The eight plain colors are 30 to 37 as text and 40 to 47 behind it, and the bright ones 60 more.
        /// </summary>
        private static int ColorCode(Color color, int plainBase)
        {
            var number = (int)color;
            return number < 8 ? plainBase + number : plainBase + 60 + number - 8;
        }
    }
}
