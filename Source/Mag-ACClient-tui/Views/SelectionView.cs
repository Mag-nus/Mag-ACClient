using System;
using System.Globalization;

using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui.Views
{
    /// <summary>
    /// The account's characters, to pick the one to play. Under them is what a script at the list says, and the command being typed.
    /// </summary>
    internal static class SelectionView
    {
        // The most lines of the log and the chat that show under the list.
        private const int MostLines = 10;

        /// <summary>
        /// Draws the screen, and returns where the text cursor goes while a command is typed.
        /// </summary>
        public static (int X, int Y)? Draw(ScreenBuffer buffer, UiModel model)
        {
            var area = buffer.Area;
            Border.Draw(buffer, area, BorderKind.Double, Theme.Border(true));
            Border.Title(buffer, area, " Character Dashboard ", Theme.Title(true));
            Border.Title(buffer, area, " [ENTER] Enter the world   [/] Command   [Ctrl+Q] Quit ", Style.Plain, bottom: true);

            var content = area.Shrink(1);
            if (content.IsEmpty)
                return null;

            var cursor = DrawUnder(buffer, ref content, model);
            DrawCharacters(buffer, content, model);
            return cursor;
        }

        /// <summary>
        /// Draws the newest lines and the command, if there are any, and takes their rows off the area for the list.
        /// </summary>
        private static (int X, int Y)? DrawUnder(ScreenBuffer buffer, ref Rect content, UiModel model)
        {
            var typed = (ValueTuple<int, int>?)null;

            if (model.IsTyping && content.Height > 1)
            {
                var y = content.Y + content.Height - 1;
                var (visible, cursor) = model.Input.GetView(content.Width);
                buffer.Write(content.X, y, visible, Style.Plain, content.Width);
                typed = (content.X + cursor, y);
                content = new Rect(content.X, content.Y, content.Width, content.Height - 1);
            }

            var lines = model.ShowsLines ? Math.Min(MostLines, content.Height / 3) : 0;

            if (lines > 0)
            {
                ChatWindow.DrawNewest(buffer, new Rect(content.X, content.Y + content.Height - lines, content.Width, lines), model);
                content = new Rect(content.X, content.Y, content.Width, content.Height - lines);
            }

            return typed;
        }

        private static void DrawCharacters(ScreenBuffer buffer, Rect content, UiModel model)
        {
            if (model.Characters.Count == 0)
            {
                const string None = "No characters found on this account.";
                buffer.Write(content.X + Math.Max(0, (content.Width - None.Length) / 2), content.Y + content.Height / 2, None, Style.Of(Color.DarkGray), content.Width);
                return;
            }

            var cursor = Math.Clamp(model.CharacterCursor, 0, model.Characters.Count - 1);
            var first = Math.Clamp(cursor - content.Height + 1, 0, Math.Max(0, model.Characters.Count - content.Height));

            for (var i = 0; i < content.Height && first + i < model.Characters.Count; i++)
            {
                var chosen = first + i == cursor;
                var y = content.Y + i;
                var text = string.Create(CultureInfo.InvariantCulture, $"{first + i + 1,2}. {model.Characters[first + i].Name}");

                buffer.Write(content.X, y, chosen ? "» " : "  ", Style.Plain.Bolded());
                buffer.Write(content.X + 2, y, text, Style.Plain, content.Width - 2);

                if (chosen)
                    buffer.Highlight(new Rect(content.X, y, content.Width, 1), Theme.SelectionBackground, bold: true);
            }
        }
    }
}
