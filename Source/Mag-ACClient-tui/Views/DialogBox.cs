using System;
using System.Collections.Generic;

using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui.Views
{
    /// <summary>
    /// A box in the middle of the screen, on top of everything, with a question or a message and the keys that answer it.
    /// </summary>
    internal static class DialogBox
    {
        private const int LeastWidth = 24;

        public static void Draw(ScreenBuffer buffer, Dialog dialog)
        {
            var screen = buffer.Area;
            var title = dialog.Title ?? string.Empty;
            var most = Math.Max(1, screen.Width - 8);

            // As wide as its longest line, within the screen.
            var lines = new List<string>();
            lines.AddRange(TextWrap.Wrap(dialog.Text, most));
            lines.Add(string.Empty);
            lines.Add(dialog.Hint);

            var widest = title.Length;
            foreach (var line in lines)
                widest = Math.Max(widest, line.Length);

            // A border and one cell of padding on every side.
            var width = Math.Clamp(widest + 4, Math.Min(LeastWidth, screen.Width), Math.Max(1, screen.Width - 4));
            var height = Math.Min(screen.Height, lines.Count + 4);
            var box = new Rect((screen.Width - width) / 2, (screen.Height - height) / 2, width, height);

            var style = new Style(Color.White, Color.Black, true);
            buffer.Fill(box, ' ', style);
            Border.Draw(buffer, box, BorderKind.Plain, new Style(Theme.Focus, Color.Black));
            Border.Title(buffer, box, title, new Style(Theme.Focus, Color.Black, true), TitleAlignment.Center);

            var inside = box.Shrink(2);
            for (var i = 0; i < lines.Count && i < inside.Height; i++)
            {
                var line = lines[i].Length > inside.Width ? lines[i].Substring(0, inside.Width) : lines[i];
                buffer.Write(inside.X + (inside.Width - line.Length) / 2, inside.Y + i, line, style);
            }
        }
    }
}
