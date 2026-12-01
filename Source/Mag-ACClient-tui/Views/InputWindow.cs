using System;

using Mag_ACClient.Tui.Drawing;
using Mag_ACClient.Tui.Layout;

namespace Mag_ACClient.Tui.Views
{
    /// <summary>
    /// The line being typed.
    /// </summary>
    internal static class InputWindow
    {
        /// <summary>
        /// Draws the line, and returns where the text cursor goes while the window has the keyboard.
        /// </summary>
        public static (int X, int Y)? Draw(ScreenBuffer buffer, Rect area, WindowFrame frame, bool focused, UiModel model)
        {
            var content = WindowPainter.Frame(buffer, area, frame, focused);
            if (content.IsEmpty)
                return null;

            var (visible, cursor) = model.Input.GetView(content.Width);
            buffer.Write(content.X, content.Y, visible, Style.Plain, content.Width);

            return focused ? (content.X + cursor, content.Y) : null;
        }
    }
}
