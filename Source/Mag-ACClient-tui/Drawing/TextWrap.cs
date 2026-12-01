using System;
using System.Collections.Generic;

namespace Mag_ACClient.Tui.Drawing
{
    /// <summary>
    /// Breaks text into lines no wider than a window.
    /// </summary>
    internal static class TextWrap
    {
        /// <summary>
        /// Breaks at spaces where it can, and in the middle of a word that is wider than the line.
        /// The text's own line breaks are kept.
        /// </summary>
        public static List<string> Wrap(string text, int width)
        {
            var lines = new List<string>();
            if (width <= 0)
                return lines;

            foreach (var paragraph in (text ?? string.Empty).Replace("\r\n", "\n").Split('\n'))
            {
                var rest = paragraph;

                while (rest.Length > width)
                {
                    // The last space that leaves the line no wider than it may be.
                    var cut = rest.LastIndexOf(' ', width);
                    if (cut <= 0)
                    {
                        lines.Add(rest.Substring(0, width));
                        rest = rest.Substring(width);
                    }
                    else
                    {
                        lines.Add(rest.Substring(0, cut));
                        rest = rest.Substring(cut + 1);
                    }
                }

                lines.Add(rest);
            }

            return lines;
        }
    }
}
