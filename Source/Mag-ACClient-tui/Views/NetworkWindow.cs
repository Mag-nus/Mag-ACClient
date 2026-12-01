using System;

using Mag_ACClient.Tui.Drawing;
using Mag_ACClient.Tui.Layout;

namespace Mag_ACClient.Tui.Views
{
    /// <summary>
    /// A letter for where the session is, and two bars for how much is coming in and going out.
    /// </summary>
    internal static class NetworkWindow
    {
        private const string Bars = " ▂▃▄▅▆▇█";

        // Fewer datagrams than this in a moment never fill a bar.
        private const int LeastFullBar = 8;

        public static void Draw(ScreenBuffer buffer, Rect area, WindowFrame frame, UiModel model)
        {
            var content = WindowPainter.Frame(buffer, area, frame, false);
            if (content.IsEmpty)
                return;

            var busiest = LeastFullBar;
            foreach (var moment in model.Traffic)
                busiest = Math.Max(busiest, Math.Max(moment.In, moment.Out));

            var now = model.Traffic.Count > 0 ? model.Traffic[model.Traffic.Count - 1] : (In: 0, Out: 0);
            var x = content.X + Math.Max(0, (content.Width - 4) / 2);

            buffer.Set(x, content.Y, model.SessionSymbol, Style.Plain.Bolded());
            buffer.Set(x + 2, content.Y, Bar(now.In, busiest), Style.Of(Color.Green));
            buffer.Set(x + 3, content.Y, Bar(now.Out, busiest), Style.Of(Color.Blue));
        }

        private static char Bar(int count, int busiest)
        {
            return Bars[Math.Clamp(count * (Bars.Length - 1) / busiest, count > 0 ? 1 : 0, Bars.Length - 1)];
        }
    }
}
