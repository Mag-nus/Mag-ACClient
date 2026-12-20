using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Mag_ACClient.UI
{
    public readonly record struct UiAutomationStep(int LineNumber, string Command, string[] Args, string RawArg);

    public readonly record struct UiReachabilityIssue(uint ElementId, UiRect Bounds, uint HitElementId, string Reason);

    public readonly record struct UiTextOverflowIssue(uint ElementId, UiRect Bounds, int MeasuredHeight, int AvailableHeight, string TextPreview);

    /// <summary>
    /// Parses line-based UI automation scripts and inspects a laid-out <see cref="UiElement"/> tree for blocked buttons,
    /// unclipped text overflow, and JSON dumps.
    /// </summary>
    public static class UiAutomation
    {
        public static List<UiAutomationStep> ParseScript(string text)
        {
            var steps = new List<UiAutomationStep>();
            if (string.IsNullOrEmpty(text))
                return steps;

            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0 || line[0] == '#')
                    continue;

                var firstSpace = line.IndexOfAny(new[] { ' ', '\t' });
                string cmd;
                string rawArg;
                if (firstSpace < 0)
                {
                    cmd = line.ToLowerInvariant();
                    rawArg = string.Empty;
                }
                else
                {
                    cmd = line.Substring(0, firstSpace).ToLowerInvariant();
                    rawArg = line.Substring(firstSpace + 1).Trim();
                }

                var args = TokenizeArgs(rawArg);
                steps.Add(new UiAutomationStep(i + 1, cmd, args, rawArg));
            }
            return steps;
        }

        public static string[] TokenizeArgs(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return Array.Empty<string>();

            var tokens = new List<string>();
            var sb = new StringBuilder();
            var inQuotes = false;
            for (var i = 0; i < raw.Length; i++)
            {
                var c = raw[i];
                if (c == '"' && (i == 0 || raw[i - 1] != '\\'))
                {
                    inQuotes = !inQuotes;
                    continue;
                }
                if (c == '\\' && inQuotes && i + 1 < raw.Length && raw[i + 1] == '"')
                {
                    sb.Append('"');
                    i++;
                    continue;
                }
                if (!inQuotes && char.IsWhiteSpace(c))
                {
                    if (sb.Length > 0)
                    {
                        tokens.Add(sb.ToString());
                        sb.Clear();
                    }
                    continue;
                }
                sb.Append(c);
            }
            if (sb.Length > 0)
                tokens.Add(sb.ToString());
            return tokens.ToArray();
        }

        public static bool TryParseElementId(string token, out uint id)
        {
            id = 0;
            if (string.IsNullOrWhiteSpace(token))
                return false;

            var s = token.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return uint.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out id);
            return uint.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out id);
        }

        public static bool IsEffectivelyVisible(UiElement el)
        {
            for (var cur = el; cur != null; cur = cur.Parent)
                if (!cur.Visible)
                    return false;
            return el != null;
        }

        public static bool IsEffectivelyEnabled(UiElement el)
        {
            for (var cur = el; cur != null; cur = cur.Parent)
                if (!cur.Visible || !cur.Enabled)
                    return false;
            return el != null;
        }

        public static bool IsDescendantOrSelf(UiElement candidate, UiElement ancestor)
        {
            for (var cur = candidate; cur != null; cur = cur.Parent)
                if (cur == ancestor)
                    return true;
            return false;
        }

        /// <summary>
        /// Checks that every visible enabled interactive element (or the explicitly requested IDs) resolves to itself or one of its descendants under <see cref="UiElement.HitTest"/>.
        /// </summary>
        public static List<UiReachabilityIssue> FindUnreachableElements(IUiScreen screen, IReadOnlyList<uint> filterIds = null)
        {
            var issues = new List<UiReachabilityIssue>();
            var root = screen?.RootElement;
            if (root == null)
                return issues;

            var targets = new List<UiElement>();
            if (filterIds != null && filterIds.Count > 0)
            {
                for (var i = 0; i < filterIds.Count; i++)
                {
                    var el = screen.FindElement(filterIds[i]);
                    if (el == null)
                        issues.Add(new UiReachabilityIssue(filterIds[i], default, 0, "element not found"));
                    else
                        targets.Add(el);
                }
            }
            else if (screen.InteractiveElements != null && screen.InteractiveElements.Count > 0)
            {
                for (var i = 0; i < screen.InteractiveElements.Count; i++)
                    if (IsEffectivelyEnabled(screen.InteractiveElements[i]))
                        targets.Add(screen.InteractiveElements[i]);
            }
            else
                CollectInteractive(root, targets);

            var seen = new HashSet<UiElement>();
            foreach (var el in targets)
            {
                if (!seen.Add(el))
                    continue;
                if (!IsEffectivelyEnabled(el))
                {
                    if (filterIds != null && filterIds.Count > 0)
                        issues.Add(new UiReachabilityIssue(el.ElementId, el.Bounds, 0, "hidden or disabled"));
                    continue;
                }
                if (el.Bounds.Width <= 0 || el.Bounds.Height <= 0)
                {
                    issues.Add(new UiReachabilityIssue(el.ElementId, el.Bounds, 0, "empty bounds"));
                    continue;
                }

                var cx = el.Bounds.X + el.Bounds.Width / 2;
                var cy = el.Bounds.Y + el.Bounds.Height / 2;
                var hit = root.HitTest(cx, cy);
                if (hit == null)
                    issues.Add(new UiReachabilityIssue(el.ElementId, el.Bounds, 0, $"HitTest({cx},{cy}) returned null"));
                else if (!IsDescendantOrSelf(hit, el))
                    issues.Add(new UiReachabilityIssue(el.ElementId, el.Bounds, hit.ElementId, $"HitTest({cx},{cy}) blocked by 0x{hit.ElementId:X8}"));
            }

            return issues;
        }

        /// <summary>
        /// Checks visible unclipped multi-line text elements for text spilling vertically beyond their laid-out bounds.
        /// </summary>
        public static List<UiTextOverflowIssue> FindTextOverflows(
            IUiScreen screen,
            Func<uint, UiFont> getFont,
            IReadOnlyList<uint> filterIds = null)
        {
            var issues = new List<UiTextOverflowIssue>();
            var root = screen?.RootElement;
            if (root == null || getFont == null)
                return issues;

            var candidates = new List<UiElement>();
            if (filterIds != null && filterIds.Count > 0)
            {
                for (var i = 0; i < filterIds.Count; i++)
                {
                    var el = screen.FindElement(filterIds[i]);
                    if (el != null && IsEffectivelyVisible(el))
                        candidates.Add(el);
                }
            }
            else
                CollectVisibleTextElements(root, candidates);

            foreach (var el in candidates)
            {
                if (el.ClipChildren || el.TextOneLine || string.IsNullOrEmpty(el.Text))
                    continue;
                if (el.Type == 12u && el.FindTextScrollbar() != null)
                    continue;
                if (el.Bounds.Width <= 0 || el.Bounds.Height <= 0)
                    continue;

                var font = getFont(el.FontId);
                if (font == null)
                    continue;

                var ml = el.MarginLeft > 0 ? el.MarginLeft : el.TextPaddingX;
                var mt = el.MarginTop > 0 ? el.MarginTop : el.TextPaddingY;
                var mr = el.MarginRight > 0 ? el.MarginRight : el.TextPaddingX;
                var mb = el.MarginBottom > 0 ? el.MarginBottom : el.TextPaddingY;
                var availW = Math.Max(0, el.Bounds.Width - ml - mr);
                var availH = Math.Max(0, el.Bounds.Height - mt - mb);
                var (_, th) = font.Measure(el.Text, availW, oneLine: false);
                var tolerance = el.Type == 12u ? 6 : 2;
                if (th > availH + tolerance)
                {
                    var preview = el.Text.Length > 60 ? el.Text.Substring(0, 60).Replace('\n', ' ') + "..." : el.Text.Replace('\n', ' ');
                    issues.Add(new UiTextOverflowIssue(el.ElementId, el.Bounds, th, availH, preview));
                }
            }

            return issues;
        }

        /// <summary>
        /// Serializes all visible elements in <paramref name="root"/> as indented JSON for debugging and offline diffing.
        /// </summary>
        public static string DumpVisibleTreeJson(UiElement root, Func<uint, UiFont> getFont = null)
        {
            var nodes = new List<object>();
            if (root != null)
                CollectDumpNodes(root, nodes, getFont);

            return JsonSerializer.Serialize(nodes, new JsonSerializerOptions { WriteIndented = true });
        }

        private static void CollectInteractive(UiElement el, List<UiElement> result)
        {
            if (!el.Visible || !el.Enabled)
                return;

            if (el.Clicked != null || el.Type == 1u || el.HasPressedState)
                result.Add(el);

            for (var i = 0; i < el.Children.Count; i++)
                CollectInteractive(el.Children[i], result);
        }

        private static void CollectVisibleTextElements(UiElement el, List<UiElement> result)
        {
            if (!el.Visible)
                return;

            if (!string.IsNullOrEmpty(el.Text))
                result.Add(el);

            for (var i = 0; i < el.Children.Count; i++)
                CollectVisibleTextElements(el.Children[i], result);
        }

        private static void CollectDumpNodes(UiElement el, List<object> nodes, Func<uint, UiFont> getFont)
        {
            if (!el.Visible)
                return;

            var measuredH = 0;
            if (getFont != null && !string.IsNullOrEmpty(el.Text) && el.Bounds.Width > 0)
            {
                var font = getFont(el.FontId);
                if (font != null)
                {
                    var ml = el.MarginLeft > 0 ? el.MarginLeft : el.TextPaddingX;
                    var mr = el.MarginRight > 0 ? el.MarginRight : el.TextPaddingX;
                    (_, measuredH) = font.Measure(el.Text, Math.Max(0, el.Bounds.Width - ml - mr), el.TextOneLine);
                }
            }

            nodes.Add(new
            {
                id = $"0x{el.ElementId:X8}",
                parent = el.Parent != null ? $"0x{el.Parent.ElementId:X8}" : null,
                type = $"0x{el.Type:X}",
                state = $"0x{el.StateId:X}",
                enabled = el.Enabled,
                mouseVisible = el.MouseVisible,
                blocksClicks = el.BlocksClicks,
                clipChildren = el.ClipChildren,
                x = el.Bounds.X,
                y = el.Bounds.Y,
                w = el.Bounds.Width,
                h = el.Bounds.Height,
                image = el.ImageTextureId != 0 ? $"0x{el.ImageTextureId:X8}" : null,
                text = el.Text,
                measuredTextHeight = measuredH
            });

            for (var i = 0; i < el.Children.Count; i++)
                CollectDumpNodes(el.Children[i], nodes, getFont);
        }
    }
}
