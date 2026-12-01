using System;
using System.Text;

namespace Mag_ACClient.Tui.Drawing
{
    /// <summary>
    /// A screen's worth of cells, drawn into and then shown.
    /// Everything that draws clips to it, so nothing has to check that it fits.
    /// A character is one cell: there is no support for characters two cells wide.
    /// </summary>
    internal sealed class ScreenBuffer
    {
        private readonly Cell[] cells;

        public ScreenBuffer(int width, int height)
        {
            Width = Math.Max(0, width);
            Height = Math.Max(0, height);
            cells = new Cell[Width * Height];
            Clear();
        }

        public int Width { get; }

        public int Height { get; }

        public Rect Area => new Rect(0, 0, Width, Height);

        /// <summary>
        /// The cell at a place, or a blank one for a place outside the buffer.
        /// </summary>
        public Cell this[int x, int y] => Contains(x, y) ? cells[y * Width + x] : Cell.Blank;

        public void Clear()
        {
            Array.Fill(cells, Cell.Blank);
        }

        public void Set(int x, int y, char symbol, Style style)
        {
            if (Contains(x, y))
                cells[y * Width + x] = new Cell(Printable(symbol), style);
        }

        /// <summary>
        /// Writes text on one row, from a column, in no more than so many cells.
        /// Returns how many cells it would take if nothing were cut off, up to that limit.
        /// </summary>
        public int Write(int x, int y, string text, Style style, int maxWidth = int.MaxValue)
        {
            if (string.IsNullOrEmpty(text) || maxWidth <= 0)
                return 0;

            var length = Math.Min(text.Length, maxWidth);
            for (var i = 0; i < length; i++)
                Set(x + i, y, text[i], style);

            return length;
        }

        public void Fill(Rect area, char symbol, Style style)
        {
            for (var y = area.Y; y < area.Bottom; y++)
            {
                for (var x = area.X; x < area.Right; x++)
                    Set(x, y, symbol, style);
            }
        }

        /// <summary>
        /// Gives the cells of an area a background, and makes them bold if asked, keeping what is written in them.
        /// </summary>
        public void Highlight(Rect area, Color background, bool bold)
        {
            for (var y = area.Y; y < area.Bottom; y++)
            {
                for (var x = area.X; x < area.Right; x++)
                {
                    if (!Contains(x, y))
                        continue;

                    var cell = cells[y * Width + x];
                    cells[y * Width + x] = cell with { Style = cell.Style with { Background = background, Bold = cell.Style.Bold || bold } };
                }
            }
        }

        /// <summary>
        /// A row's characters, without their styles.
        /// </summary>
        public string GetRow(int y)
        {
            var row = new StringBuilder(Width);
            for (var x = 0; x < Width; x++)
                row.Append(this[x, y].Symbol);

            return row.ToString();
        }

        /// <summary>
        /// Every row's characters, each row without the spaces at its end, one row to a line.
        /// </summary>
        public string ToText()
        {
            var text = new StringBuilder();
            for (var y = 0; y < Height; y++)
                text.Append(GetRow(y).TrimEnd()).Append('\n');

            return text.ToString();
        }

        private bool Contains(int x, int y)
        {
            return x >= 0 && y >= 0 && x < Width && y < Height;
        }

        private static char Printable(char symbol)
        {
            // Control characters would move the terminal's cursor, and half of a pair isn't a character.
            return char.IsControl(symbol) || char.IsSurrogate(symbol) ? '?' : symbol;
        }
    }
}
