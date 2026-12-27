using System;

namespace Mag_ACClient.UI
{
    public sealed partial class UiElement
    {
        private UiFont textLayoutFont;
        private int textLayoutX;
        private int textLayoutY;
        private int textLayoutWidth;

        /// <summary>
        /// Keeps where the text was last drawn, to find the character under the mouse and the line above or below the caret.
        /// </summary>
        internal void SetTextLayout(UiFont font, int x, int y, int width)
        {
            textLayoutFont = font;
            textLayoutX = x;
            textLayoutY = y;
            textLayoutWidth = width;
        }

        internal void ShowEditor(TextEditor editor, bool caretVisible)
        {
            Text = editor.Text;
            CaretIndex = editor.CaretIndex;
            CaretVisible = caretVisible;
            (SelectionStart, SelectionEnd) = editor.HasSelection ? editor.SelectionRange : (-1, -1);
        }

        internal void HideEditor()
        {
            CaretIndex = -1;
            CaretVisible = false;
            SelectionStart = -1;
            SelectionEnd = -1;
        }

        internal int GetTextIndexAt(int x, int y)
        {
            if (textLayoutFont == null || string.IsNullOrEmpty(Text))
                return 0;

            var lines = textLayoutFont.WrapLinesIntoScratch(Text, textLayoutWidth, TextOneLine);
            if (lines.Count == 0)
                return 0;
            var row = Math.Clamp((int)Math.Floor((y - textLayoutY) / (double)Math.Max(1, textLayoutFont.LineHeight)), 0, lines.Count - 1);
            return textLayoutFont.GetCharIndexInLine(Text, lines[row], x - textLayoutX - GetLineOffset(lines[row].Width));
        }

        /// <summary>
        /// The position the given number of lines below (or above, when negative) an index, at the same horizontal place.
        /// </summary>
        internal int MoveTextIndexByLines(int index, int lineCount)
        {
            if (!TryFindLine(index, out var line, out var row, out var rows))
                return index;

            var target = Math.Clamp(row + lineCount, 0, rows - 1);
            if (target == row)
                return index;

            var x = textLayoutFont.Measure(Text.Substring(line.Start, index - line.Start), int.MaxValue, oneLine: true).Width;
            return textLayoutFont.GetCharIndexInLine(Text, textLayoutFont.WrapLinesIntoScratch(Text, textLayoutWidth, TextOneLine)[target], x);
        }

        /// <summary>
        /// Scrolls by pages and gives the position at the top left of the new view.
        /// </summary>
        // retail: UIElement_Text::MoveCursor
        internal int PageText(int pages)
        {
            TextScroll.PageBy(pages);
            if (textLayoutFont == null || string.IsNullOrEmpty(Text))
                return 0;

            var lines = textLayoutFont.WrapLinesIntoScratch(Text, textLayoutWidth, TextOneLine);
            if (lines.Count == 0)
                return 0;

            // retail: GlyphList::FindLineFromY takes the line before when the view starts right at the end of it
            var line = lines[Math.Min(Math.Max(0, TextScroll.Offset - 1) / Math.Max(1, textLayoutFont.LineHeight), lines.Count - 1)];
            return textLayoutFont.GetCharIndexInLine(Text, line, Bounds.X - textLayoutX - GetLineOffset(line.Width));
        }

        internal (int Start, int End) GetTextLineAt(int index) =>
            TryFindLine(index, out var line, out _, out _) ? line : (0, Text?.Length ?? 0);

        /// <summary>
        /// Scrolls a multi-line text by the least amount that shows the line of an index.
        /// </summary>
        internal void ScrollTextIntoView(int index)
        {
            if (TextOneLine || !TryFindLine(index, out _, out var row, out _))
                return;

            TextScroll.Show(row * textLayoutFont.LineHeight, textLayoutFont.LineHeight);
        }

        private bool TryFindLine(int index, out (int Start, int End) line, out int row, out int rows)
        {
            line = default;
            row = 0;
            rows = 0;
            if (textLayoutFont == null || string.IsNullOrEmpty(Text))
                return false;

            var lines = textLayoutFont.WrapLinesIntoScratch(Text, textLayoutWidth, TextOneLine);
            rows = lines.Count;
            if (rows == 0)
                return false;

            row = rows - 1;
            while (row > 0 && index < lines[row].StartIndex)
                row--;
            line = (lines[row].StartIndex, lines[row].StartIndex + lines[row].Length);
            return true;
        }

        private int GetLineOffset(int lineWidth) => HorizontalJustification switch
        {
            1u => (textLayoutWidth - lineWidth) >> 1,
            3u or 5u => textLayoutWidth - lineWidth,
            _ => 0
        };
    }
}
