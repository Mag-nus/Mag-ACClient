using System;
using System.Collections.Generic;
using System.Globalization;

using Mag_ACClient.Tui.Drawing;
using Mag_ACClient.Tui.Layout;

namespace Mag_ACClient.Tui.Views
{
    /// <summary>
    /// The dashboard: a list under one of five tabs, and under the list the keys that act on the row the cursor is on.
    /// </summary>
    internal static class DashboardWindow
    {
        // The tabs that go on the top of the border, and those on the bottom, as in Holtburger.
        private static readonly string[] topTabs = { "Near", "Inv", "Char" };
        private static readonly string[] bottomTabs = { "Spells", "Equip" };

        // The rule above the keys, and the keys.
        private const int FooterHeight = 2;

        public static void Draw(ScreenBuffer buffer, Rect area, WindowFrame frame, bool focused, UiModel model)
        {
            var content = WindowPainter.Frame(buffer, area, frame, focused, string.Empty);
            var edge = frame.GetBorderArea(area);

            if ((focused ? frame.FocusedBorder : frame.Border) != BorderKind.None && !edge.IsEmpty)
            {
                WindowPainter.Tabs(buffer, edge.X + 1, edge.Y, edge.Right - 1, topTabs, 1, (int)model.Tab);

                if (!frame.TopOnly)
                    WindowPainter.Tabs(buffer, edge.X + 1, edge.Bottom - 1, edge.Right - 1, bottomTabs, 1 + topTabs.Length, (int)model.Tab);
            }

            if (content.IsEmpty)
                return;

            var rows = model.World.GetRows(model.Tab);
            var list = content.Shrink(0, 0, Math.Min(FooterHeight, Math.Max(0, content.Height - 1)), 0);

            DrawList(buffer, list, rows, model.Cursor, focused, Nothing(model.Tab));

            if (content.Height > FooterHeight)
            {
                var footer = new Rect(content.X, list.Bottom, content.Width, FooterHeight);
                Border.Draw(buffer, footer, BorderKind.Plain, Style.Plain, topOnly: true);
                buffer.Write(footer.X + 1, footer.Y + 1, GetVerbs(model.Tab, Selected(rows, model.Cursor)), Style.Plain, footer.Width - 1);
            }
        }

        /// <summary>
        /// The keys that act on a row, as the footer shows them.
        /// Only what this client can do is offered.
        /// </summary>
        public static string GetVerbs(DashboardTab tab, ObjectRow? row)
        {
            if (row == null || row.Value.Id == 0)
                return string.Empty;

            switch (tab)
            {
                case DashboardTab.Near:
                    return row.Value.CanPickUp ? "[E]xamine   [F] Pick Up" : "[E]xamine";

                case DashboardTab.Inventory:
                    return "[E]xamine   [D]rop";

                case DashboardTab.Equipment:
                    return "[E]xamine";

                default:
                    return string.Empty;
            }
        }

        public static ObjectRow? Selected(IReadOnlyList<ObjectRow> rows, int cursor)
        {
            return cursor >= 0 && cursor < rows.Count ? rows[cursor] : null;
        }

        private static void DrawList(ScreenBuffer buffer, Rect list, IReadOnlyList<ObjectRow> rows, int cursor, bool focused, string nothing)
        {
            if (list.IsEmpty)
                return;

            if (rows.Count == 0)
            {
                buffer.Write(list.X + 1, list.Y, nothing, Style.Of(Color.DarkGray), list.Width - 1);
                return;
            }

            // The list scrolls just enough to keep the cursor in it.
            cursor = Math.Clamp(cursor, 0, rows.Count - 1);
            var first = Math.Clamp(cursor - list.Height + 1, 0, Math.Max(0, rows.Count - list.Height));
            if (cursor < first)
                first = cursor;

            for (var i = 0; i < list.Height && first + i < rows.Count; i++)
            {
                var row = rows[first + i];
                var y = list.Y + i;
                var chosen = first + i == cursor;

                buffer.Write(list.X, y, chosen ? "> " : "  ", Style.Plain.Bolded(), list.Width);
                buffer.Write(list.X + 2, y, Describe(row), Style.Of(row.Color), list.Width - 2);

                if (chosen)
                    buffer.Highlight(new Rect(list.X, y, list.Width, 1), Theme.SelectionBackground, bold: true);
            }
        }

        /// <summary>
        /// A row's text: for an object, a letter for its kind, its name, and how far away it is.
        /// </summary>
        private static string Describe(ObjectRow row)
        {
            if (row.Id == 0)
                return row.Text;

            var indent = new string(' ', row.Indent * 2);

            if (row.Distance is float distance)
                return string.Create(CultureInfo.InvariantCulture, $"{indent}[{row.Symbol}] {row.Text,-15} [{distance:0.0}m]");

            return $"{indent}[{row.Symbol}] {row.Text}";
        }

        private static string Nothing(DashboardTab tab)
        {
            switch (tab)
            {
                case DashboardTab.Near:
                    return "Nothing nearby.";

                case DashboardTab.Inventory:
                    return "Nothing carried.";

                case DashboardTab.Equipment:
                    return "Nothing worn or wielded.";

                default:
                    return "Nothing known yet.";
            }
        }
    }
}
