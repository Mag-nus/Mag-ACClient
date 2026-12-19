using System;
using System.Collections.Generic;

using Mag_ACClient.Rendering;
using Mag_ACClient.Ui;

namespace Mag_ACClient.Screens
{
    /// <summary>
    /// The text the game gives the player, with a line to type into.
    /// It does what the retail client's chat window does with the keyboard, and has none of that window's frame, tabs or buttons.
    /// How it looks is this client's own.<para />
    /// retail: ChatInterface
    /// </summary>
    internal sealed class GameConsole
    {
        /// <summary>
        /// How much text is kept: past the first number of characters, the oldest lines go until the second is left.
        /// retail: ChatInterface::RecvNotice_DisplayFinalStringInfo
        /// </summary>
        public const int MostCharacters = 10000;
        public const int CharactersKept = 7500;

        /// <summary>
        /// How many of the lines sent are kept to be called back.
        /// retail: ChatInterface::ProcessCommand
        /// </summary>
        public const int MostHistory = 100;

        public const string Hint = "Enter to type. Shift+Esc to log out.";
        public const string MoreBelow = "More below";

        // How many rows a notch of the wheel moves the text.
        private const int RowsPerNotch = 3;

        private static readonly Color Backdrop = new Color(8, 12, 16, 110);
        private static readonly Color BackdropTyping = new Color(8, 12, 16, 170);
        private static readonly Color Selection = Theme.Selected;

        private readonly List<ConsoleLine> lines = new List<ConsoleLine>();
        private readonly List<string> history = new List<string>();
        private readonly ChatEntry entry = new ChatEntry();
        private int characters;

        // Which of the lines sent is in the entry, or -1 for none.
        private int historyAt = -1;

        // The lines broken to the width they were last drawn at.
        private readonly List<ConsoleLine> rows = new List<ConsoleLine>();
        private Font rowsFont;
        private float rowsWidth;
        private bool rowsStale = true;

        // How many rows the text is scrolled up from its end, how many fit, and whether text has come that isn't in view.
        private int scroll;
        private int visibleRows = 1;
        private bool hasUnseen;

        /// <summary>
        /// Whether what is typed goes into the console's line.
        /// </summary>
        public bool IsTyping { get; private set; }

        public IReadOnlyList<ConsoleLine> Lines => lines;

        /// <summary>
        /// The line being typed.
        /// </summary>
        public ChatEntry Entry => entry;

        /// <summary>
        /// The lines sent, oldest first.
        /// </summary>
        public IReadOnlyList<string> History => history;

        /// <summary>
        /// How many rows up from the newest text the view is.
        /// </summary>
        public int Scroll => scroll;

        /// <summary>
        /// Adds text to the end. It stays out of view if the player has scrolled up, as in the retail client.
        /// </summary>
        public void Add(string text, Color color)
        {
            if (string.IsNullOrEmpty(text))
                return;

            foreach (var line in text.Split('\n'))
            {
                lines.Add(new ConsoleLine(line.TrimEnd('\r'), color));
                characters += line.Length + 1;
            }

            if (characters > MostCharacters)
            {
                while (characters > CharactersKept && lines.Count > 1)
                {
                    characters -= lines[0].Text.Length + 1;
                    lines.RemoveAt(0);
                }
            }

            rowsStale = true;
        }

        /// <summary>
        /// Forgets the text and what is being typed, and keeps the lines sent.
        /// </summary>
        public void Reset()
        {
            lines.Clear();
            characters = 0;
            entry.Clear();
            historyAt = -1;
            IsTyping = false;
            scroll = 0;
            hasUnseen = false;
            rowsStale = true;
        }

        /// <summary>
        /// Moves the text by the wheel: away from the player is toward older text.
        /// </summary>
        public void TurnWheel(float notches)
        {
            ScrollBy((int)MathF.Round(notches * RowsPerNotch));
        }

        /// <summary>
        /// Draws the console and takes the keys that are its own.
        /// </summary>
        /// <param name="staysInChat">The character's option to go on typing after a line is sent.</param>
        /// <returns>The line the player sent, or null.</returns>
        public string Draw(UiContext ui, RectF area, bool staysInChat)
        {
            var font = ui.Fonts.Normal;
            var entryHeight = font.LineHeight + 8;
            var log = new RectF(area.X + 8, area.Y + 4, area.Width - 16, area.Height - entryHeight - 8);
            var line = new RectF(area.X, area.Bottom - entryHeight, area.Width, entryHeight);

            Wrap(font, log.Width);
            visibleRows = Math.Max(1, (int)(log.Height / font.LineHeight));
            scroll = Math.Clamp(scroll, 0, Math.Max(0, rows.Count - visibleRows));

            var sent = ui.Enabled ? TakeKeys(ui.Input, staysInChat) : null;

            if (scroll == 0)
                hasUnseen = false;

            ui.Draw.Rect(area, IsTyping ? BackdropTyping : Backdrop);
            DrawLog(ui, font, log);
            DrawEntry(ui, font, line);

            return sent;
        }

        private string TakeKeys(InputState input, bool staysInChat)
        {
            if (!IsTyping)
            {
                // retail: ChatInterface::OnAction. Enter starts a line with what was left there selected, and Tab goes to the line and back.
                if (input.Take(UiKey.Enter))
                {
                    IsTyping = true;
                    entry.SelectAll();
                }
                else if (input.Take(UiKey.Tab))
                {
                    IsTyping = true;
                }

                return null;
            }

            foreach (var c in input.Typed)
                entry.Insert(c);

            input.Typed.Clear();

            string sent = null;
            var keys = input.Keys.ToArray();
            input.Keys.Clear();

            foreach (var key in keys)
            {
                if (!IsTyping)
                {
                    // The line has been left, and the rest of the keys are someone else's.
                    input.Keys.Add(key);
                    continue;
                }

                switch (key)
                {
                    // retail: ChatInterface::HandleEnterKey, ChatInterface::ProcessCommand
                    case UiKey.Enter:
                        if (!staysInChat)
                            IsTyping = false;

                        if (entry.Text.Length > 0)
                        {
                            sent = entry.Text;
                            history.Add(sent);

                            while (history.Count > MostHistory)
                                history.RemoveAt(0);

                            historyAt = -1;
                            entry.Clear();
                        }

                        break;

                    case UiKey.Escape:
                    case UiKey.Tab:
                        IsTyping = false;
                        break;

                    case UiKey.Up:
                        Recall(true);
                        break;

                    case UiKey.Down:
                        Recall(false);
                        break;

                    case UiKey.PageUp:
                        ScrollBy(visibleRows - 1);
                        break;

                    case UiKey.PageDown:
                        ScrollBy(-(visibleRows - 1));
                        break;

                    // With Control these go to the top and the end of the text, and without it to the ends of the line.
                    case UiKey.Home:
                        if (input.Control)
                            ScrollBy(rows.Count);
                        else
                            entry.Home();

                        break;

                    case UiKey.End:
                        if (input.Control)
                            ScrollBy(-rows.Count);
                        else
                            entry.End();

                        break;

                    case UiKey.Left:
                        if (input.Control)
                            entry.WordLeft();
                        else
                            entry.Left();

                        break;

                    case UiKey.Right:
                        if (input.Control)
                            entry.WordRight();
                        else
                            entry.Right();

                        break;

                    case UiKey.Backspace:
                        entry.Backspace();
                        break;

                    case UiKey.Delete:
                        entry.Delete();
                        break;
                }
            }

            return sent;
        }

        // retail: ChatInterface::SelectCommandFromHistory
        private void Recall(bool previous)
        {
            if (previous)
            {
                if (historyAt >= 0)
                {
                    // At the oldest it stays there.
                    if (historyAt == 0)
                        return;

                    historyAt--;
                }
                else
                {
                    if (history.Count == 0)
                        return;

                    historyAt = history.Count - 1;
                }

                entry.Set(history[historyAt]);
            }
            else if (historyAt < 0)
            {
                entry.Clear();
            }
            else
            {
                historyAt++;

                if (historyAt < history.Count)
                {
                    entry.Set(history[historyAt]);
                }
                else
                {
                    // Past the newest is an empty line.
                    entry.Clear();
                    historyAt = -1;
                }
            }
        }

        private void ScrollBy(int rowsUp)
        {
            scroll = Math.Clamp(scroll + rowsUp, 0, Math.Max(0, rows.Count - visibleRows));
        }

        private void Wrap(Font font, float width)
        {
            if (!rowsStale && ReferenceEquals(font, rowsFont) && width == rowsWidth)
                return;

            var before = rows.Count;
            var wasStale = rowsStale;
            rows.Clear();

            foreach (var line in lines)
            {
                foreach (var row in font.Wrap(line.Text, width))
                    rows.Add(new ConsoleLine(row, line.Color));
            }

            // retail: text that comes while the player is reading older text doesn't move it, and a mark says there is more.
            if (wasStale && scroll > 0 && rows.Count > before)
            {
                scroll += rows.Count - before;
                hasUnseen = true;
            }

            rowsFont = font;
            rowsWidth = width;
            rowsStale = false;
        }

        private void DrawLog(UiContext ui, Font font, RectF log)
        {
            ui.Draw.PushClip(log);

            // The newest row in view sits at the bottom.
            var last = rows.Count - scroll;
            var y = log.Bottom - font.LineHeight;

            for (var i = last - 1; i >= 0 && y > log.Y - font.LineHeight; i--)
            {
                ui.Draw.Text(font, rows[i].Text, log.X, y, rows[i].Color);
                y -= font.LineHeight;
            }

            ui.Draw.PopClip();

            if (hasUnseen)
            {
                var small = ui.Fonts.Small;
                var width = small.Measure(MoreBelow) + 12;
                var mark = new RectF(log.Right - width, log.Bottom - small.LineHeight - 2, width, small.LineHeight + 2);
                ui.Draw.Rect(mark, Theme.Warning);
                ui.Label(mark, MoreBelow, small, Theme.AccentText, Align.Center);
            }
        }

        private void DrawEntry(UiContext ui, Font font, RectF line)
        {
            var inner = line.Inset(8, 0);
            var y = line.Y + (line.Height - font.LineHeight) / 2;

            if (!IsTyping)
            {
                // What was left in the line shows, and otherwise how to start one.
                if (entry.Text.Length > 0)
                    ui.Label(inner, entry.Text, font, Theme.DimText);
                else
                    ui.Label(inner, Hint, ui.Fonts.Small, Theme.DimText);

                return;
            }

            ui.Draw.Rect(line, Theme.Field);
            ui.Draw.Border(line, Theme.Accent);

            // A line longer than the box is moved left until the caret shows.
            var caret = font.Measure(entry.Text.AsSpan(0, entry.Cursor));
            var shift = Math.Max(0, caret - (inner.Width - 2));

            ui.Draw.PushClip(inner);

            if (entry.AllSelected)
                ui.Draw.Rect(new RectF(inner.X - shift, y, font.Measure(entry.Text), font.LineHeight), Selection);

            ui.Draw.Text(font, entry.Text, inner.X - shift, y, Theme.Text);

            // The caret, on for half of each second.
            if (ui.Time % 1.0 < 0.5)
                ui.Draw.Rect(new RectF(inner.X - shift + caret, y, 1.5f, font.LineHeight), Theme.Text);

            ui.Draw.PopClip();
        }
    }
}
