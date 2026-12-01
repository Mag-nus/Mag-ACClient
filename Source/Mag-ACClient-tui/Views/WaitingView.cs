using System;

using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui.Views
{
    /// <summary>
    /// One line in the middle of the screen, while the client logs in, enters the world or leaves.
    /// </summary>
    internal static class WaitingView
    {
        public static void Draw(ScreenBuffer buffer, UiModel model)
        {
            var text = model.Banner ?? string.Empty;
            var x = Math.Max(0, (buffer.Width - text.Length) / 2);

            buffer.Write(x, buffer.Height / 2, text, Style.Of(Theme.Summary), buffer.Width - x);
        }
    }
}
