using System;
using System.Globalization;

using Mag_ACClient.Tui.Drawing;
using Mag_ACClient.Tui.Layout;

namespace Mag_ACClient.Tui.Views
{
    /// <summary>
    /// The bar under the dashboard: who is playing, and the object that was last examined, with its health if the server told it.
    /// </summary>
    internal static class TargetWindow
    {
        private const int BarWidth = 12;

        public static void Draw(ScreenBuffer buffer, Rect area, WindowFrame frame, UiModel model)
        {
            var title = frame.Title ?? $" {model.Account ?? "?"}:{model.World.CharacterName ?? "?"} on {model.ServerName ?? "?"} ";
            var content = WindowPainter.Frame(buffer, area, frame, false, title);
            if (content.IsEmpty)
                return;

            if (model.SelectedId == 0)
            {
                buffer.Write(content.X + 2, content.Y, "Nothing examined.", Style.Of(Color.DarkGray), content.Width - 2);
                return;
            }

            var x = content.X + 2;
            x += buffer.Write(x, content.Y, model.SelectedName ?? "Unknown", Style.Of(Color.Yellow, bold: true), content.Right - x);
            x += buffer.Write(x, content.Y, $" ({model.SelectedId:X8}) ", Style.Of(Color.Gray), content.Right - x);

            if (model.Appraisal?.Creature is { MaxHealth: > 0 } creature && x + BarWidth + 2 <= content.Right)
                DrawHealth(buffer, x, content.Y, creature.Health, creature.MaxHealth);
        }

        /// <summary>
        /// A bar of twelve cells, green for the health that is left and red for what is gone, with the share written across it.
        /// </summary>
        private static void DrawHealth(ScreenBuffer buffer, int x, int y, uint health, uint most)
        {
            var share = Math.Clamp((double)health / most, 0, 1);
            var filled = (int)Math.Round(share * BarWidth, MidpointRounding.AwayFromZero);
            var label = string.Create(CultureInfo.InvariantCulture, $"{share * 100:0}%").PadLeft((BarWidth + 4) / 2).PadRight(BarWidth);

            buffer.Write(x, y, "[", Style.Of(Color.DarkGray));

            for (var i = 0; i < BarWidth; i++)
            {
                var style = i < filled ? new Style(Color.Black, Color.Green, true) : new Style(Color.White, Color.Red, true);
                buffer.Set(x + 1 + i, y, label[i], style);
            }

            buffer.Write(x + 1 + BarWidth, y, "]", Style.Of(Color.DarkGray));
        }
    }
}
