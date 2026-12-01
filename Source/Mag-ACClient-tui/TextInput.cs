using System;
using System.Collections.Generic;
using System.Text;

namespace Mag_ACClient.Tui
{
    /// <summary>
    /// The line being typed, with its cursor and the lines sent before it.
    /// </summary>
    internal sealed class TextInput
    {
        private const int HistoryLimit = 100;

        private readonly StringBuilder text = new StringBuilder();
        private readonly List<string> history = new List<string>();

        // Which earlier line is showing, counted back from the newest, or -1 for the line being typed.
        private int recalled = -1;
        private string draft = string.Empty;

        public string Text => text.ToString();

        public int Cursor { get; private set; }

        public bool IsEmpty => text.Length == 0;

        public void Insert(char character)
        {
            if (char.IsControl(character))
                return;

            text.Insert(Cursor, character);
            Cursor++;
        }

        public void Backspace()
        {
            if (Cursor == 0)
                return;

            text.Remove(Cursor - 1, 1);
            Cursor--;
        }

        public void Delete()
        {
            if (Cursor < text.Length)
                text.Remove(Cursor, 1);
        }

        public void MoveLeft()
        {
            Cursor = Math.Max(0, Cursor - 1);
        }

        public void MoveRight()
        {
            Cursor = Math.Min(text.Length, Cursor + 1);
        }

        public void MoveToStart()
        {
            Cursor = 0;
        }

        public void MoveToEnd()
        {
            Cursor = text.Length;
        }

        /// <summary>
        /// Shows the line sent before the one showing.
        /// What was being typed is kept, and comes back after the newest.
        /// </summary>
        public void RecallPrevious()
        {
            if (recalled + 1 >= history.Count)
                return;

            if (recalled < 0)
                draft = Text;

            recalled++;
            Set(history[history.Count - 1 - recalled]);
        }

        public void RecallNext()
        {
            if (recalled < 0)
                return;

            recalled--;
            Set(recalled < 0 ? draft : history[history.Count - 1 - recalled]);
        }

        /// <summary>
        /// Takes the line, remembers it, and starts a new one.
        /// </summary>
        public string Submit()
        {
            var line = Text;

            if (line.Trim().Length > 0 && (history.Count == 0 || history[history.Count - 1] != line))
            {
                history.Add(line);
                if (history.Count > HistoryLimit)
                    history.RemoveAt(0);
            }

            Clear();
            return line;
        }

        public void Clear()
        {
            text.Clear();
            Cursor = 0;
            recalled = -1;
            draft = string.Empty;
        }

        /// <summary>
        /// The part of the line that fits in a window so wide, and where in it the cursor is.
        /// A line longer than the window scrolls sideways to keep the cursor in view.
        /// </summary>
        public (string Visible, int CursorColumn) GetView(int width)
        {
            if (width <= 0)
                return (string.Empty, 0);

            // One cell is kept free at the end, for the cursor after the last character.
            var start = Math.Max(0, Cursor - (width - 1));
            var length = Math.Min(width, text.Length - start);

            return (text.ToString(start, length), Cursor - start);
        }

        private void Set(string line)
        {
            text.Clear();
            text.Append(line);
            Cursor = text.Length;
        }
    }
}
