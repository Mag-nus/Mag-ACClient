using System;

namespace Mag_ACClient.Screens
{
    /// <summary>
    /// The line the player types into the console, and where in it the next character goes.
    /// </summary>
    internal sealed class ChatEntry
    {
        /// <summary>
        /// This client's own limit. The retail client's comes from its window's layout in the dat files, which this client doesn't read.
        /// </summary>
        public const int MostCharacters = 250;

        public string Text { get; private set; } = "";

        /// <summary>
        /// How many of the characters are before the caret.
        /// </summary>
        public int Cursor { get; private set; }

        /// <summary>
        /// Whether the whole line is selected, so that the next character typed takes its place.
        /// </summary>
        public bool AllSelected { get; private set; }

        /// <summary>
        /// Puts a line in place of what is there, with the caret at its end.
        /// </summary>
        public void Set(string text)
        {
            Text = text.Length > MostCharacters ? text.Substring(0, MostCharacters) : text;
            Cursor = Text.Length;
            AllSelected = false;
        }

        public void Clear()
        {
            Set("");
        }

        public void SelectAll()
        {
            AllSelected = Text.Length > 0;
            Cursor = Text.Length;
        }

        public void Insert(char c)
        {
            if (char.IsControl(c))
                return;

            DropSelection();

            if (Text.Length >= MostCharacters)
                return;

            Text = Text.Insert(Cursor, c.ToString());
            Cursor++;
        }

        public void Backspace()
        {
            if (DropSelection() || Cursor == 0)
                return;

            Text = Text.Remove(Cursor - 1, 1);
            Cursor--;
        }

        public void Delete()
        {
            if (DropSelection() || Cursor >= Text.Length)
                return;

            Text = Text.Remove(Cursor, 1);
        }

        public void Left()
        {
            if (AllSelected)
                Home();
            else if (Cursor > 0)
                Cursor--;
        }

        public void Right()
        {
            if (AllSelected)
                End();
            else if (Cursor < Text.Length)
                Cursor++;
        }

        /// <summary>
        /// Moves the caret back to the start of a word.
        /// </summary>
        public void WordLeft()
        {
            AllSelected = false;

            while (Cursor > 0 && Text[Cursor - 1] == ' ')
                Cursor--;

            while (Cursor > 0 && Text[Cursor - 1] != ' ')
                Cursor--;
        }

        /// <summary>
        /// Moves the caret on to the start of the next word.
        /// </summary>
        public void WordRight()
        {
            AllSelected = false;

            while (Cursor < Text.Length && Text[Cursor] != ' ')
                Cursor++;

            while (Cursor < Text.Length && Text[Cursor] == ' ')
                Cursor++;
        }

        public void Home()
        {
            AllSelected = false;
            Cursor = 0;
        }

        public void End()
        {
            AllSelected = false;
            Cursor = Text.Length;
        }

        // What is selected goes when a character is typed or taken away.
        private bool DropSelection()
        {
            if (!AllSelected)
                return false;

            Clear();
            return true;
        }
    }
}
