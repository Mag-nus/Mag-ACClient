using System;
using System.Collections.Generic;

using ACE.Networking.Common.Messages.GameEvents;

using Mag_ACClient.Tui.Drawing;
using Mag_ACClient.Tui.Layout;

namespace Mag_ACClient.Tui.Views
{
    /// <summary>
    /// What is known about the object the dashboard's cursor is on: its appraisal, once it has been examined.
    /// With nothing chosen it lists the keys.
    /// </summary>
    internal static class ContextWindow
    {
        private static readonly string[] help =
        {
            "[Tab] next window, [Shift+Tab] the one before",
            "[Enter] type a line, [Esc] stop typing",
            "[1] to [5] the dashboard's tabs",
            "[Up] [Down] [PgUp] [PgDn] move or scroll",
            "[A] examine what the cursor is on",
            "[Ctrl+Q] leave the client",
            "",
            "A line that starts with / is a command:",
            "/logout goes back to the character list,",
            "/quit leaves, and the rest are the game's own.",
        };

        public static void Draw(ScreenBuffer buffer, Rect area, WindowFrame frame, bool focused, UiModel model)
        {
            var examined = model.Appraisal != null || model.AppraisalNote != null;
            var content = WindowPainter.Frame(buffer, area, frame, focused, frame.Title ?? (examined ? " Object Appraisal " : " Context Information "));
            if (content.IsEmpty)
                return;

            var lines = GetLines(model, content.Width);
            var scroll = Math.Clamp(model.ContextScroll, 0, Math.Max(0, lines.Count - content.Height));

            for (var row = 0; row < content.Height && scroll + row < lines.Count; row++)
                buffer.Write(content.X, content.Y + row, lines[scroll + row].Text, Style.Of(lines[scroll + row].Color), content.Width);
        }

        /// <summary>
        /// The window's lines when it is so wide: what there is to scroll through.
        /// </summary>
        public static List<ChatLine> GetLines(UiModel model, int width)
        {
            var source = new List<ChatLine>();

            if (model.Appraisal is GameEventIdentifyObjectResponse appraisal)
            {
                source.AddRange(AppraisalText.Build(appraisal, model.SelectedName));
            }
            else if (model.AppraisalNote != null)
            {
                source.Add(new ChatLine(model.SelectedName ?? string.Empty, Color.Yellow, ChatLineKind.Chat));
                source.Add(new ChatLine(model.AppraisalNote, Color.DarkGray, ChatLineKind.Chat));
            }
            else
            {
                foreach (var line in help)
                    source.Add(new ChatLine(line, Color.Default, ChatLineKind.Chat));
            }

            var wrapped = new List<ChatLine>();
            if (width <= 0)
                return wrapped;

            foreach (var line in source)
            {
                foreach (var part in TextWrap.Wrap(line.Text, width))
                    wrapped.Add(line with { Text = part });
            }

            return wrapped;
        }
    }
}
