using System;
using System.Collections.Generic;

using Mag_ACClient.Tui.Drawing;
using Mag_ACClient.Tui.Layout;

namespace Mag_ACClient.Tui.Views
{
    /// <summary>
    /// What the character hears and the client's log, newest at the bottom.
    /// </summary>
    internal static class ChatWindow
    {
        private static readonly string[] views = { "Everything", "Chat", "Log" };

        public static void Draw(ScreenBuffer buffer, Rect area, WindowFrame frame, bool focused, UiModel model)
        {
            var content = frame.GetContentArea(area, focused);
            var lines = Wrap(model, content.Width);

            // Scrolled as far as there is to scroll, and no further.
            var scroll = Math.Clamp(model.ChatScroll, 0, Math.Max(0, lines.Count - content.Height));
            var title = frame.Title ?? " World Chat ";

            if (lines.Count > content.Height && content.Height > 0)
                title = $"{title.TrimEnd()} [{lines.Count - scroll}/{lines.Count}] ";

            WindowPainter.Frame(buffer, area, frame, focused, title);

            var edge = frame.GetBorderArea(area);
            if ((focused ? frame.FocusedBorder : frame.Border) != BorderKind.None && !frame.TopOnly && !edge.IsEmpty)
            {
                // The views go at the right of the bottom edge, two cells short of its corner.
                // Each is its name, a number in brackets and three spaces, with a bar between one and the next.
                var width = 2 + views.Length - 1;
                foreach (var view in views)
                    width += view.Length + 6;

                WindowPainter.Tabs(buffer, Math.Max(edge.X + 1, edge.Right - 1 - width), edge.Bottom - 1, edge.Right - 1, views, 1, (int)model.ChatView);
            }

            // The newest line sits on the bottom row, and a short conversation leaves the top empty.
            var last = lines.Count - scroll;
            for (var row = 0; row < content.Height; row++)
            {
                var index = last - content.Height + row;
                if (index >= 0 && index < lines.Count)
                    buffer.Write(content.X, content.Y + row, lines[index].Text, Style.Of(lines[index].Color), content.Width);
            }
        }

        /// <summary>
        /// Draws the newest lines that fit in an area, the last on its bottom row.
        /// </summary>
        public static void DrawNewest(ScreenBuffer buffer, Rect area, UiModel model)
        {
            var lines = Wrap(model, area.Width);

            for (var row = Math.Max(0, area.Height - lines.Count); row < area.Height; row++)
            {
                var line = lines[lines.Count - area.Height + row];
                buffer.Write(area.X, area.Y + row, line.Text, Style.Of(line.Color), area.Width);
            }
        }

        /// <summary>
        /// How many screen lines the window's view has when it is so wide: what there is to scroll through.
        /// </summary>
        public static int CountLines(UiModel model, int width)
        {
            return Wrap(model, width).Count;
        }

        private static List<ChatLine> Wrap(UiModel model, int width)
        {
            var wrapped = new List<ChatLine>();
            if (width <= 0)
                return wrapped;

            foreach (var line in model.Lines)
            {
                if (!Shows(model.ChatView, line.Kind))
                    continue;

                foreach (var part in TextWrap.Wrap(line.Text, width))
                    wrapped.Add(line with { Text = part });
            }

            return wrapped;
        }

        private static bool Shows(ChatView view, ChatLineKind kind)
        {
            switch (view)
            {
                case ChatView.Chat:
                    return kind == ChatLineKind.Chat;

                case ChatView.Log:
                    return kind == ChatLineKind.Log;

                default:
                    return true;
            }
        }
    }
}
