using System;
using System.Globalization;

using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui.Views
{
    /// <summary>
    /// The account's characters, to pick the one to play.
    /// </summary>
    internal static class SelectionView
    {
        public static void Draw(ScreenBuffer buffer, UiModel model)
        {
            var area = buffer.Area;
            Border.Draw(buffer, area, BorderKind.Double, Theme.Border(true));
            Border.Title(buffer, area, " Character Dashboard ", Theme.Title(true));
            Border.Title(buffer, area, " [ENTER] Enter the world   [Ctrl+Q] Quit ", Style.Plain, bottom: true);

            var content = area.Shrink(1);
            if (content.IsEmpty)
                return;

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
