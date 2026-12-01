using System;
using System.Globalization;

using Mag_ACClient.Core;
using Mag_ACClient.Tui.Drawing;
using Mag_ACClient.Tui.Layout;

namespace Mag_ACClient.Tui.Views
{
    /// <summary>
    /// Where the character is and which way it faces.
    /// </summary>
    internal static class StatusWindow
    {
        public static void Draw(ScreenBuffer buffer, Rect area, WindowFrame frame, UiModel model)
        {
            var content = WindowPainter.Frame(buffer, area, frame, false);
            if (content.IsEmpty)
                return;

            var world = model.World;
            var place = world.Place ?? "--";

            if (world.Heading is double heading)
                place += string.Create(CultureInfo.InvariantCulture, $" > {heading:000}° {WorldGeometry.GetCompassPoint(heading)}");

            buffer.Write(content.X + 1, content.Y, place, Style.Plain, content.Width - 1);

            if (world.IsTeleporting)
            {
                const string Portal = "Portal space ";
                buffer.Write(content.Right - Portal.Length, content.Y, Portal, Style.Of(Color.LightMagenta, bold: true));
            }
        }
    }
}
