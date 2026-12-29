using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// A help page's body as lines of text of one height, wrapped to a width.
    /// </summary>
    public sealed class HelpPageLayout
    {
        public const string Bullet = "\u2022";

        // a list's text, and how far before it the marker of an item stands
        private const int ListIndent = 46;
        private const int MarkerOffset = 16;

        private readonly int width;
        private readonly Func<string, int> measure;
        private readonly List<List<HelpRun>> lines = new List<List<HelpRun>>();
        private List<HelpRun> line = new List<HelpRun>();
        private readonly StringBuilder word = new StringBuilder();
        private bool wordBold;
        private string wordLink;
        private bool spacePending;
        private int lineX;
        private int indent;

        private HelpPageLayout(int width, Func<string, int> measure)
        {
            this.width = width;
            this.measure = measure;
        }

        public static IReadOnlyList<IReadOnlyList<HelpRun>> Build(XElement body, int width, Func<string, int> measure)
        {
            var layout = new HelpPageLayout(width, measure);
            layout.Add(body, false, null);
            layout.EndWord();
            if (layout.line.Count > 0)
                layout.BreakLine();
            return layout.lines;
        }

        private void Add(XElement element, bool bold, string link)
        {
            var number = 0;
            foreach (var node in element.Nodes())
            {
                if (node is XText text)
                {
                    AddText(text.Value, bold, link);
                    continue;
                }
                if (node is not XElement child)
                    continue;

                switch (child.Name.LocalName.ToLowerInvariant())
                {
                    case "br":
                        EndWord();
                        BreakLine();
                        break;
                    case "b":
                        Add(child, true, link);
                        break;
                    case "a":
                        Add(child, bold, (string)child.Attribute("href"));
                        break;
                    case "h2":
                        NewLine();
                        Add(child, true, link);
                        NewLine();
                        break;
                    case "ul":
                    case "ol":
                        NewLine();
                        indent += ListIndent;
                        Add(child, bold, link);
                        NewLine();
                        indent -= ListIndent;
                        break;
                    case "li":
                        NewLine();
                        var marker = element.Name.LocalName.Equals("ol", StringComparison.OrdinalIgnoreCase) ? $"{++number}." : Bullet;
                        line.Add(new HelpRun(Math.Max(0, indent - MarkerOffset), measure(marker), marker, false, null));
                        Add(child, bold, link);
                        NewLine();
                        break;
                    default:
                        Add(child, bold, link);
                        break;
                }
            }
        }

        // White space collapses to one space, as in HTML.
        private void AddText(string text, bool bold, string link)
        {
            foreach (var c in text)
            {
                if (c is ' ' or '\t' or '\r' or '\n')
                {
                    EndWord();
                    spacePending = true;
                    continue;
                }
                // a long address wraps before a slash
                if (word.Length > 0 && (c == '/' || bold != wordBold || link != wordLink))
                    EndWord();
                wordBold = bold;
                wordLink = link;
                word.Append(c);
            }
        }

        private void EndWord()
        {
            if (word.Length == 0)
                return;

            var text = word.ToString();
            word.Clear();
            // no space before the first word, which may follow an item's marker
            var last = lineX > indent ? line.LastOrDefault() : null;
            var space = spacePending && last != null ? " " : "";
            spacePending = false;

            var joins = last != null && last.Bold == wordBold && last.Link == wordLink;
            var run = joins ? last.Text + space + text : text;
            var x = joins ? last.X : lineX + (space.Length > 0 ? measure(" ") : 0);
            // bold is the same text drawn twice, a pixel apart
            var runWidth = measure(run) + (wordBold ? 1 : 0);

            if (x + runWidth > width && line.Count > 0)
            {
                BreakLine();
                line.Add(new HelpRun(lineX, measure(text) + (wordBold ? 1 : 0), text, wordBold, wordLink));
            }
            else
            {
                if (joins)
                    line.RemoveAt(line.Count - 1);
                line.Add(new HelpRun(x, runWidth, run, wordBold, wordLink));
            }
            lineX = line[^1].X + line[^1].Width;
        }

        private void BreakLine()
        {
            lines.Add(line);
            line = new List<HelpRun>();
            lineX = indent;
            spacePending = false;
        }

        // Ends the line if it has anything, for elements that stand on lines of their own.
        private void NewLine()
        {
            EndWord();
            if (line.Count > 0)
                BreakLine();
            lineX = indent;
        }
    }
}
