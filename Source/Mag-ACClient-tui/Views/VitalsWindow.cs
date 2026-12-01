using System;
using System.Globalization;

using Mag_ACClient.Tui.Drawing;
using Mag_ACClient.Tui.Layout;

namespace Mag_ACClient.Tui.Views
{
    /// <summary>
    /// The character's health, stamina and mana as they are now, and its level.
    /// The most each can be isn't shown: that takes a formula from the dat files.
    /// </summary>
    internal static class VitalsWindow
    {
        public static void Draw(ScreenBuffer buffer, Rect area, WindowFrame frame, UiModel model)
        {
            var content = WindowPainter.Frame(buffer, area, frame, false);
            if (content.IsEmpty)
                return;

            var world = model.World;
            var x = content.X + 1;

            x += Vital(buffer, x, content, "H", world.Health, Theme.Health);
            x += Vital(buffer, x, content, "S", world.Stamina, Theme.Stamina);
            Vital(buffer, x, content, "M", world.Mana, Theme.Mana);

            if (world.Level is int level)
            {
                var text = string.Create(CultureInfo.InvariantCulture, $"Lv {level} ");
                buffer.Write(content.Right - text.Length, content.Y, text, Style.Of(Theme.Summary));
            }
        }

        private static int Vital(ScreenBuffer buffer, int x, Rect content, string letter, uint? value, Color color)
        {
            var text = value == null ? $"{letter} --  " : string.Create(CultureInfo.InvariantCulture, $"{letter} {value}  ");
            return buffer.Write(x, content.Y, text, Style.Of(color), content.Right - x);
        }
    }
}
