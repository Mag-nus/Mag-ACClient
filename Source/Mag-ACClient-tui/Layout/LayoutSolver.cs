using System;
using System.Collections.Generic;

using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui.Layout
{
    /// <summary>
    /// Turns an arrangement and a screen size into a rectangle for each window.
    /// </summary>
    internal static class LayoutSolver
    {
        /// <summary>
        /// The area of each window the arrangement places, by the window's name.
        /// A window that gets no room is left out.
        /// </summary>
        public static Dictionary<string, Rect> Solve(LayoutNode root, Rect area)
        {
            var windows = new Dictionary<string, Rect>();
            Place(root, area, windows);
            return windows;
        }

        private static void Place(LayoutNode node, Rect area, Dictionary<string, Rect> windows)
        {
            if (area.IsEmpty)
                return;

            if (node.Window != null)
            {
                windows[node.Window] = area;
                return;
            }

            var isRow = string.Equals(node.Direction, "row", StringComparison.OrdinalIgnoreCase);
            var lengths = Divide(node.Children, isRow ? area.Width : area.Height, Math.Max(0, node.Spacing), isRow);
            var offset = 0;

            for (var i = 0; i < node.Children.Count; i++)
            {
                var child = isRow ? new Rect(area.X + offset, area.Y, lengths[i], area.Height) : new Rect(area.X, area.Y + offset, area.Width, lengths[i]);
                Place(node.Children[i], child, windows);
                offset += lengths[i] + Math.Max(0, node.Spacing);
            }
        }

        /// <summary>
        /// Shares a length among the children of a row or column.
        /// Those with a size or a percentage are given it first, and the rest share what is left by their proportions.
        /// </summary>
        internal static int[] Divide(List<LayoutNode> children, int total, int spacing, bool isRow)
        {
            var lengths = new int[children.Count];
            var available = Math.Max(0, total - spacing * (children.Count - 1));

            var used = 0;
            var weights = 0.0;
            var lastFixed = -1;

            for (var i = 0; i < children.Count; i++)
            {
                var child = children[i];
                var size = child.Size ?? (isRow ? child.Width : child.Height);

                if (size != null)
                    lengths[i] = Clamp(child, size.Value);
                else if (child.Percent != null)
                    lengths[i] = Clamp(child, (int)Math.Round(available * Math.Clamp(child.Percent.Value, 0, 100) / 100, MidpointRounding.AwayFromZero));
                else
                {
                    weights += Weight(child);
                    continue;
                }

                used += lengths[i];
                lastFixed = i;
            }

            var remaining = Math.Max(0, available - used);

            if (weights > 0)
            {
                // Each flexible child gets its whole share, and the cells that rounding and limits leave over go one at a time to those that can grow.
                var given = 0;
                for (var i = 0; i < children.Count; i++)
                {
                    if (!IsFlexible(children[i], isRow))
                        continue;

                    lengths[i] = Clamp(children[i], (int)Math.Floor(remaining * Weight(children[i]) / weights));
                    given += lengths[i];
                }

                var grew = true;
                while (given < remaining && grew)
                {
                    grew = false;

                    for (var i = 0; i < children.Count && given < remaining; i++)
                    {
                        if (!IsFlexible(children[i], isRow) || lengths[i] >= (children[i].Max ?? int.MaxValue))
                            continue;

                        lengths[i]++;
                        given++;
                        grew = true;
                    }
                }

                used += given;
            }
            else if (lastFixed >= 0 && used < available && children[lastFixed].Percent != null)
            {
                // Percentages that round to a cell short of the whole: the last one takes the cell.
                lengths[lastFixed] += available - used;
                used = available;
            }

            // More asked for than there is: the last children give way.
            for (var i = children.Count - 1; i >= 0 && used > available; i--)
            {
                var cut = Math.Min(lengths[i], used - available);
                lengths[i] -= cut;
                used -= cut;
            }

            return lengths;
        }

        private static bool IsFlexible(LayoutNode child, bool isRow)
        {
            return child.Size == null && (isRow ? child.Width : child.Height) == null && child.Percent == null;
        }

        private static double Weight(LayoutNode child)
        {
            return Math.Max(0, child.Proportion ?? 1);
        }

        private static int Clamp(LayoutNode child, int length)
        {
            return Math.Max(child.Min ?? 0, Math.Min(child.Max ?? int.MaxValue, Math.Max(0, length)));
        }
    }
}
