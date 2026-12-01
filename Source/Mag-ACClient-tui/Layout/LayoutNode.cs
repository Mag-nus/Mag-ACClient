using System;
using System.Collections.Generic;

namespace Mag_ACClient.Tui.Layout
{
    /// <summary>
    /// One piece of a layout: a window, or a row or column of pieces.
    /// How much of its parent it takes is a fixed number of cells, a percentage, or a share of what the others leave.
    /// </summary>
    internal sealed class LayoutNode
    {
        /// <summary>
        /// The window shown here, by name.
        /// A piece with children has none.
        /// </summary>
        public string Window { get; set; }

        /// <summary>
        /// "row" for children side by side, or "column" for one above another.
        /// </summary>
        public string Direction { get; set; }

        public List<LayoutNode> Children { get; set; }

        /// <summary>
        /// Empty cells between one child and the next.
        /// </summary>
        public int Spacing { get; set; }

        /// <summary>
        /// A fixed number of cells along the parent's direction: columns in a row, lines in a column.
        /// </summary>
        public int? Size { get; set; }

        /// <summary>
        /// The same as <see cref="Size"/>, for a piece in a row.
        /// </summary>
        public int? Width { get; set; }

        /// <summary>
        /// The same as <see cref="Size"/>, for a piece in a column.
        /// </summary>
        public int? Height { get; set; }

        /// <summary>
        /// A share of the parent, from 0 to 100.
        /// </summary>
        public double? Percent { get; set; }

        /// <summary>
        /// A share of what the pieces with a size or a percentage leave over, against the other pieces' proportions.
        /// A piece with no size, percentage or proportion has a proportion of 1.
        /// </summary>
        public double? Proportion { get; set; }

        /// <summary>
        /// The fewest cells it is given.
        /// </summary>
        public int? Min { get; set; }

        /// <summary>
        /// The most cells it is given.
        /// </summary>
        public int? Max { get; set; }
    }
}
