using System;

namespace Mag_ACClient.UI
{
    public enum ChatEditKey
    {
        Enter,
        Escape,
        Backspace,
        Delete,
        Left,
        Right,
        WordLeft,
        WordRight,
        Home,
        End,
        TextStart,
        TextEnd,
        Up,
        Down,
        PageUp,
        PageDown,
        SelectAll
    }

    /// <summary>
    /// The text, caret and selection of an editable field, as in retail UIElement_Text.
    /// </summary>
    public sealed class TextEditor
    {
        public int MaxLength { get; set; } = int.MaxValue;
        public bool OneLine { get; set; } = true;
        public bool DigitsOnly { get; set; }
        public int CaretIndex { get; private set; }
        public int SelectionAnchor { get; private set; } = -1;
        public Action Edited { get; set; }

        public string Text { get; private set; } = string.Empty;
        public int Length => Text.Length;
        public bool HasSelection => SelectionAnchor >= 0 && SelectionAnchor != CaretIndex;
        public (int Start, int End) SelectionRange => HasSelection
            ? (Math.Min(SelectionAnchor, CaretIndex), Math.Max(SelectionAnchor, CaretIndex))
            : (CaretIndex, CaretIndex);
        public string SelectedText
        {
            get
            {
                var (start, end) = SelectionRange;
                return Text.Substring(start, end - start);
            }
        }

        /// <summary>
        /// Replaces the text without calling Edited, and puts the caret at its end.
        /// </summary>
        public void SetText(string value)
        {
            Text = value == null ? string.Empty : value.Substring(0, Math.Min(value.Length, MaxLength));
            CaretIndex = Text.Length;
            SelectionAnchor = -1;
        }

        public void InsertChar(char c)
        {
            var deleted = RemoveSelection();
            if (InsertAtCaret(c) || deleted)
                Edited?.Invoke();
        }

        public void InsertText(string text)
        {
            if (string.IsNullOrEmpty(text))
                return;

            RemoveSelection();
            foreach (var c in text)
                InsertAtCaret(c);
            Edited?.Invoke();
        }

        private bool InsertAtCaret(char c)
        {
            if (Text.Length >= MaxLength || (char.IsControl(c) && (c != '\n' || OneLine)) || (DigitsOnly && !char.IsAsciiDigit(c)))
                return false;

            Text = Text.Insert(CaretIndex, c.ToString());
            CaretIndex++;
            return true;
        }

        public string CutSelection()
        {
            var text = SelectedText;
            if (RemoveSelection())
                Edited?.Invoke();
            return text;
        }

        private bool RemoveSelection()
        {
            var (start, end) = SelectionRange;
            SelectionAnchor = -1;
            if (start == end)
                return false;

            Text = Text.Remove(start, end - start);
            CaretIndex = start;
            return true;
        }

        public void Backspace()
        {
            if (!RemoveSelection())
            {
                if (CaretIndex == 0)
                    return;
                Text = Text.Remove(--CaretIndex, 1);
            }
            Edited?.Invoke();
        }

        public void Delete()
        {
            if (!RemoveSelection())
            {
                if (CaretIndex == Text.Length)
                    return;
                Text = Text.Remove(CaretIndex, 1);
            }
            Edited?.Invoke();
        }

        public void SelectAll()
        {
            CaretIndex = Text.Length;
            SelectionAnchor = CaretIndex > 0 ? 0 : -1;
        }

        public void MoveCaret(int position, bool extendSelection = false)
        {
            if (!extendSelection)
                SelectionAnchor = -1;
            else if (SelectionAnchor < 0)
                SelectionAnchor = CaretIndex;
            CaretIndex = Math.Clamp(position, 0, Text.Length);
            if (SelectionAnchor == CaretIndex)
                SelectionAnchor = -1;
        }

        public void MoveLeft(bool extendSelection = false) => MoveCaret(CaretIndex - 1, extendSelection);
        public void MoveRight(bool extendSelection = false) => MoveCaret(CaretIndex + 1, extendSelection);

        // retail: GlyphList::FindPrevWord
        public void MoveWordLeft(bool extendSelection = false)
        {
            var i = CaretIndex;
            while (i > 0 && IsWordBreak(Text[i - 1]))
                i--;
            while (i > 0 && !IsWordBreak(Text[i - 1]))
                i--;
            MoveCaret(i, extendSelection);
        }

        // retail: GlyphList::FindNextWord
        public void MoveWordRight(bool extendSelection = false)
        {
            var i = CaretIndex;
            while (i < Text.Length && !IsWordBreak(Text[i]))
                i++;
            while (i < Text.Length && IsWordBreak(Text[i]))
                i++;
            MoveCaret(i, extendSelection);
        }

        private static bool IsWordBreak(char c) => c is ' ' or '\t' or '\r';
    }
}
