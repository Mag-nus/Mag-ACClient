using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Retail bitmap font (0x40xxxxxx) layout and glyph quad emission with signed sbyte kerning offsets and outline/background surface support.
    /// </summary>
    public sealed class UiFont
    {
        private readonly Dictionary<char, FontCharDesc> glyphs = new Dictionary<char, FontCharDesc>();
        private readonly List<(int StartIndex, int Length, int Width)> wrapScratch = new List<(int, int, int)>(16);

        // The font's range of characters, what stands in for one it lacks within it, and the font for those outside it.
        private readonly char firstChar = char.MaxValue;
        private readonly char lastChar;
        private readonly FontCharDesc standIn;
        private Func<UiFont> loadFallback;
        private UiFont fallback;

        public uint FontId { get; }
        public int LineHeight { get; }
        public int MaxCharWidth { get; }
        public int HorizontalBorder { get; }
        public int VerticalBorder { get; }
        public uint ForegroundTextureId { get; }
        public uint BackgroundTextureId { get; }
        public bool ForegroundIsA8 { get; }
        public bool BackgroundIsA8 { get; }
        public int ForegroundWidth { get; }
        public int ForegroundHeight { get; }
        public int BackgroundWidth { get; }
        public int BackgroundHeight { get; }

        public UiFont(Font font, int fgWidth, int fgHeight, int bgWidth = 0, int bgHeight = 0, bool fgIsA8 = true, bool bgIsA8 = true)
        {
            FontId = font.Id;
            LineHeight = (int)Math.Max(1u, font.MaxCharHeight);
            MaxCharWidth = (int)font.MaxCharWidth;
            HorizontalBorder = (int)font.NumHorizontalBorderPixels;
            VerticalBorder = (int)font.NumVerticalBorderPixels;
            ForegroundTextureId = font.ForegroundSurfaceDataID;
            BackgroundTextureId = font.BackgroundSurfaceDataID;
            ForegroundIsA8 = fgIsA8;
            BackgroundIsA8 = bgIsA8;
            ForegroundWidth = fgWidth;
            ForegroundHeight = fgHeight;
            BackgroundWidth = bgWidth;
            BackgroundHeight = bgHeight;

            foreach (var ch in font.CharDescs)
            {
                glyphs[(char)ch.Unicode] = ch;
                firstChar = (char)Math.Min(firstChar, ch.Unicode);
                lastChar = (char)Math.Max(lastChar, ch.Unicode);
            }
            if (font.CharDescs.Count > 0)
                standIn = font.CharDescs[0];
        }

        public static UiFont LoadFromDat(uint fontId, Func<uint, (int Width, int Height)> getTextureSize)
        {
            var dat = fontId >= 0x40001000u ? (DatDatabase)DatManager.LanguageDat : DatManager.PortalDat;
            if (dat == null || !dat.AllFiles.ContainsKey(fontId))
                return null;

            var font = dat.ReadFromDat<Font>(fontId);
            var (fgW, fgH) = font.ForegroundSurfaceDataID != 0 ? getTextureSize(font.ForegroundSurfaceDataID) : (0, 0);
            var (bgW, bgH) = font.BackgroundSurfaceDataID != 0 ? getTextureSize(font.BackgroundSurfaceDataID) : (0, 0);
            var fgA8 = IsA8Texture(font.ForegroundSurfaceDataID);
            var bgA8 = IsA8Texture(font.BackgroundSurfaceDataID);
            var loaded = new UiFont(font, fgW, fgH, bgW, bgH, fgA8, bgA8);

            // retail: Glyph::SetFont, DBObj::GetByEnum(22, else 20, 9)
            var fallbackId = UiElement.ResolveUiAssetDid(22u, 9u);
            if (fallbackId == 0)
                fallbackId = UiElement.ResolveUiAssetDid(20u, 9u);
            if (fallbackId != 0 && fallbackId != fontId)
                loaded.loadFallback = () => LoadFromDat(fallbackId, getTextureSize);
            return loaded;
        }

        private static bool IsA8Texture(uint textureId)
        {
            if (textureId == 0)
                return true;

            var dat = DatManager.HighResDat != null && DatManager.HighResDat.AllFiles.ContainsKey(textureId)
                ? (DatDatabase)DatManager.HighResDat
                : DatManager.PortalDat;
            if (dat == null || !dat.AllFiles.ContainsKey(textureId))
                return true;

            var tex = dat.ReadFromDatUncached<Texture>(textureId);
            return tex == null || tex.Id == 0 || tex.Format == SurfacePixelFormat.PFID_A8;
        }

        public (int Width, int Height) Measure(string text, int maxWidth = 0, bool oneLine = false)
        {
            if (string.IsNullOrEmpty(text))
                return (0, LineHeight);

            WrapLineSpansInto(text, maxWidth, oneLine, wrapScratch);
            return MeasureWrappedLines(wrapScratch);
        }

        internal IReadOnlyList<(int StartIndex, int Length, int Width)> WrapLinesIntoScratch(string text, int maxWidth, bool oneLine)
        {
            WrapLineSpansInto(text, maxWidth, oneLine, wrapScratch);
            return wrapScratch;
        }

        /// <summary>
        /// The character of a wrapped line at a distance from the line's start.
        /// </summary>
        internal int GetCharIndexInLine(string text, (int StartIndex, int Length, int Width) line, int x)
        {
            var previous = 0;
            for (var i = 1; i <= line.Length; i++)
            {
                var width = Measure(text.Substring(line.StartIndex, i), int.MaxValue, oneLine: true).Width;
                if (x < (previous + width) / 2)
                    return line.StartIndex + i - 1;
                previous = width;
            }
            return line.StartIndex + line.Length;
        }

        internal (int Width, int Height) MeasureWrappedLines(IReadOnlyList<(int StartIndex, int Length, int Width)> lines)
        {
            var maxW = 0;
            for (var i = 0; i < lines.Count; i++)
                maxW = Math.Max(maxW, lines[i].Width);
            return (maxW, Math.Max(1, lines.Count) * LineHeight);
        }

        /// <summary>
        /// Computes wrapped line start indices, pixel widths, and heights matching retail <c>GlyphLine</c> metrics.
        /// </summary>
        public List<(int StartIndex, int Width, int Height)> ComputeLineMetrics(string text, int maxWidth = 0, bool oneLine = false)
        {
            var result = new List<(int, int, int)>();
            if (string.IsNullOrEmpty(text))
                return result;

            WrapLineSpansInto(text, maxWidth, oneLine, wrapScratch);
            for (var i = 0; i < wrapScratch.Count; i++)
                result.Add((wrapScratch[i].StartIndex, wrapScratch[i].Width, LineHeight));
            return result;
        }

        /// <summary>
        /// Emits background outline quads (Pass 0, if <paramref name="outlineColor"/> is set) and foreground glyph quads (Pass 1)
        /// matching retail two-pass <c>UIElement_Text::DrawSelf</c>, with optional per-range color runs, selection inversion, and ellipsis truncation.
        /// </summary>
        public void EmitText(
            UiDrawList list,
            string text,
            int x,
            int y,
            int maxWidth,
            UiColor color,
            UiColor? outlineColor,
            UiRect clip,
            uint horizontalJustification = 0,
            bool oneLine = false,
            IReadOnlyList<(int Start, int Length, UiColor Color)> colorRuns = null,
            int selectionStart = -1,
            int selectionEnd = -1,
            string truncateString = null,
            int truncateLineIdx = -1,
            int truncateCharIdx = -1,
            int truncateLineWidth = 0,
            int caretIndex = -1,
            bool caretVisible = false)
        {
            if (ForegroundTextureId == 0 || ForegroundWidth <= 0 || ForegroundHeight <= 0)
                return;

            if (string.IsNullOrEmpty(text))
            {
                if (caretVisible && caretIndex >= 0)
                    list.AddSolid(new UiRect(x, y, 1, LineHeight), color, clip);
                return;
            }

            WrapLineSpansInto(text, maxWidth, oneLine, wrapScratch);
            EmitTextFromLines(
                list, text, wrapScratch, x, y, maxWidth, color, outlineColor, clip,
                horizontalJustification, colorRuns, selectionStart, selectionEnd,
                truncateString, truncateLineIdx, truncateCharIdx, truncateLineWidth,
                caretIndex, caretVisible);
        }

        internal void EmitTextFromLines(
            UiDrawList list,
            string text,
            IReadOnlyList<(int StartIndex, int Length, int Width)> lines,
            int x,
            int y,
            int maxWidth,
            UiColor color,
            UiColor? outlineColor,
            UiRect clip,
            uint horizontalJustification = 0,
            IReadOnlyList<(int Start, int Length, UiColor Color)> colorRuns = null,
            int selectionStart = -1,
            int selectionEnd = -1,
            string truncateString = null,
            int truncateLineIdx = -1,
            int truncateCharIdx = -1,
            int truncateLineWidth = 0,
            int caretIndex = -1,
            bool caretVisible = false)
        {
            if (string.IsNullOrEmpty(text) || lines.Count == 0 || ForegroundTextureId == 0 || ForegroundWidth <= 0 || ForegroundHeight <= 0)
                return;

            var hasBg = outlineColor.HasValue && BackgroundTextureId != 0 && BackgroundWidth > 0 && BackgroundHeight > 0;
            var lineCount = truncateLineIdx >= 0 && truncateLineIdx < lines.Count ? truncateLineIdx + 1 : lines.Count;
            var maxLineW = 0;
            for (var i = 0; i < lineCount; i++)
            {
                var lw = i == truncateLineIdx && truncateLineWidth > 0 ? truncateLineWidth : lines[i].Width;
                maxLineW = Math.Max(maxLineW, lw);
            }
            // Retail UIElement_Text::CalcJustification shares one span = max(availW, maxLineW) across all lines.
            var sharedSpan = Math.Max(maxWidth, maxLineW);
            var hasSelection = selectionStart >= 0 && selectionEnd > selectionStart;

            var startPass = outlineColor.HasValue ? 0 : 1;
            var drawCaret = caretVisible && caretIndex >= 0;
            var clampedCaret = drawCaret ? Math.Clamp(caretIndex, 0, text.Length) : -1;
            var caretDrawn = false;
            var caretX = x;
            var caretY = y;

            for (var pass = startPass; pass < 2; pass++)
            {
                var lineY = y;
                for (var li = 0; li < lineCount; li++)
                {
                    var span = lines[li];
                    var isTruncLine = li == truncateLineIdx && truncateCharIdx >= 0 && !string.IsNullOrEmpty(truncateString);
                    var lineW = isTruncLine && truncateLineWidth > 0 ? truncateLineWidth : span.Width;
                    var lineOffsetX = 0;
                    if (horizontalJustification != 0 && sharedSpan > 0)
                    {
                        lineOffsetX = horizontalJustification switch
                        {
                            1u => (sharedSpan >> 1) - (lineW >> 1),
                            3u or 5u => sharedSpan - lineW,
                            _ => 0
                        };
                    }

                    var cursorX = x + lineOffsetX;
                    var endIdx = isTruncLine ? Math.Min(span.StartIndex + span.Length, truncateCharIdx) : span.StartIndex + span.Length;
                    var selX0 = -1;
                    var selX1 = -1;

                    for (var ci = span.StartIndex; ci < endIdx; ci++)
                    {
                        if (pass == 1 && drawCaret && !caretDrawn && ci == clampedCaret)
                        {
                            caretX = cursorX;
                            caretY = lineY;
                            caretDrawn = true;
                        }

                        var c = text[ci];
                        if (c == '\r' || c == '\n')
                            continue;

                        var glyphColor = ResolveGlyphColor(ci, color, colorRuns);
                        var beforeX = cursorX;
                        cursorX = EmitSingleChar(list, c, cursorX, lineY, pass, hasBg, glyphColor, outlineColor, clip);
                        if (pass == 1 && hasSelection && ci >= selectionStart && ci < selectionEnd && cursorX > beforeX)
                        {
                            if (selX0 < 0)
                                selX0 = beforeX;
                            selX1 = cursorX;
                        }
                    }

                    if (pass == 1 && drawCaret && !caretDrawn && (clampedCaret <= endIdx || li == lineCount - 1))
                    {
                        caretX = cursorX;
                        caretY = lineY;
                        caretDrawn = true;
                    }

                    if (isTruncLine)
                        for (var ei = 0; ei < truncateString.Length; ei++)
                            cursorX = EmitSingleChar(list, truncateString[ei], cursorX, lineY, pass, hasBg, color, outlineColor, clip);

                    // Retail UIElement_Text::DrawSelf (acclient.c:163935): post-draw SurfaceWindow::NotColorBits RGB invert over selection span (BlitMode 3).
                    if (pass == 1 && selX0 >= 0 && selX1 > selX0)
                        list.AddSolid(new UiRect(selX0, lineY, selX1 - selX0, LineHeight), UiColor.White, clip, blitMode: 3);

                    lineY += LineHeight;
                }
            }

            // Retail UIElement_Text::DrawSelf (acclient.c:163960): 1px solid vertical bar in TextColor at cursor X (zero character shift).
            if (drawCaret && caretDrawn)
                list.AddSolid(new UiRect(caretX, caretY, 1, LineHeight), color, clip);
        }

        private int EmitSingleChar(
            UiDrawList list,
            char c,
            int cursorX,
            int lineY,
            int pass,
            bool hasBg,
            UiColor glyphColor,
            UiColor? outlineColor,
            UiRect clip)
        {
            var source = FindGlyph(c, out var g);
            if (source == null)
                return cursorX + (c == ' ' ? SpaceAdvance() : 0);
            if (source != this)
                return source.EmitSingleChar(list, c, cursorX, lineY, pass, hasBg && source.BackgroundTextureId != 0, glyphColor, outlineColor, clip);

            var hBefore = (sbyte)g.HorizontalOffsetBefore;
            var hAfter = (sbyte)g.HorizontalOffsetAfter;
            var vBefore = (sbyte)g.VerticalOffsetBefore;
            var gx = cursorX + hBefore;
            var gy = lineY + vBefore;

            if (g.Width > 0 && g.Height > 0)
            {
                if (pass == 0)
                {
                    if (hasBg)
                    {
                        // Retail Font::DrawChar (acclient.c:124621): non-A8 background surfaces render untinted white.
                        var oc = BackgroundIsA8 ? outlineColor.Value : UiColor.White;
                        var bx = HorizontalBorder;
                        var by = VerticalBorder;
                        var bgRect = new UiRect(gx - bx, gy - by, g.Width + 2 * bx, g.Height + 2 * by);
                        var bgUv = new Vector4(
                            (g.OffsetX - bx) / (float)BackgroundWidth,
                            (g.OffsetY - by) / (float)BackgroundHeight,
                            (g.OffsetX + g.Width + bx) / (float)BackgroundWidth,
                            (g.OffsetY + g.Height + by) / (float)BackgroundHeight);
                        list.AddImage(BackgroundTextureId, bgRect, bgUv, oc, clip);
                    }
                    else
                    {
                        var oc = outlineColor.Value;
                        var uv = GlyphUv(g);
                        for (var oy = -1; oy <= 1; oy++)
                            for (var ox = -1; ox <= 1; ox++)
                                if (ox != 0 || oy != 0)
                                    list.AddImage(ForegroundTextureId, new UiRect(gx + ox, gy + oy, g.Width, g.Height), uv, oc, clip);
                    }
                }
                else
                {
                    var fg = ForegroundIsA8 ? glyphColor : UiColor.White;
                    list.AddImage(ForegroundTextureId, new UiRect(gx, gy, g.Width, g.Height), GlyphUv(g), fg, clip);
                }
            }

            return gx + g.Width + hAfter;
        }

        /// <summary>
        /// Computes retail <c>UIElement_Text::RecalculateTruncation</c> (<c>acclient.c:161629</c>) cutoff line, character index, and truncated line width.
        /// Returns <c>(-1, -1, 0)</c> when text fits within (<paramref name="availW"/>, <paramref name="availH"/>).
        /// </summary>
        public (int LineIndex, int CharIndex, int TruncatedLineWidth) ComputeTruncation(string text, int availW, int availH, bool oneLine, string ellipsis)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(ellipsis) || availW <= 0)
                return (-1, -1, 0);

            WrapLineSpansInto(text, availW, oneLine, wrapScratch);
            return ComputeTruncationFromLines(text, wrapScratch, availW, availH, oneLine, ellipsis);
        }

        internal (int LineIndex, int CharIndex, int TruncatedLineWidth) ComputeTruncationFromLines(
            string text,
            IReadOnlyList<(int StartIndex, int Length, int Width)> lines,
            int availW,
            int availH,
            bool oneLine,
            string ellipsis)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(ellipsis) || availW <= 0 || lines.Count == 0)
                return (-1, -1, 0);

            var overflow = oneLine ? lines[0].Width > availW : (lines.Count * LineHeight > availH && availH > 0);
            if (!overflow)
                return (-1, -1, 0);

            var targetLine = oneLine ? 0 : Math.Clamp(availH / LineHeight - 1, 0, lines.Count - 1);
            var ellipsisW = MeasureSpan(ellipsis, 0, ellipsis.Length);
            var budget = Math.Max(0, availW - ellipsisW);
            var span = lines[targetLine];
            var curW = 0;
            var cutIdx = span.StartIndex;
            var endIdx = span.StartIndex + span.Length;
            for (var i = span.StartIndex; i < endIdx; i++)
            {
                var adv = CharAdvance(text[i]);
                // retail: GlyphList::FindPosFromLineAndPixels drops a glyph that only just fits
                if (curW + adv >= budget)
                    break;
                curW += adv;
                cutIdx = i + 1;
            }

            return (targetLine, cutIdx, curW + ellipsisW);
        }

        private static UiColor ResolveGlyphColor(int charIndex, UiColor defaultColor, IReadOnlyList<(int Start, int Length, UiColor Color)> runs)
        {
            if (runs == null)
                return defaultColor;

            for (var i = 0; i < runs.Count; i++)
                if (charIndex >= runs[i].Start && charIndex < runs[i].Start + runs[i].Length)
                    return runs[i].Color;
            return defaultColor;
        }

        // Retail GlyphList::Recalculate (acclient.c:174551-174636): breaks on newline or whitespace only (never '/'),
        // ignoring trailing whitespace width when checking wrap overflow.
        private void WrapLineSpansInto(string text, int maxWidth, bool oneLine, List<(int StartIndex, int Length, int Width)> result)
        {
            result.Clear();
            if (string.IsNullOrEmpty(text))
                return;

            if (oneLine)
            {
                var w = 0;
                for (var i = 0; i < text.Length; i++)
                    if (text[i] != '\r' && text[i] != '\n')
                        w += CharAdvance(text[i]);
                result.Add((0, text.Length, w));
                return;
            }

            var lineStart = 0;
            var pos = 0;
            while (pos <= text.Length)
            {
                var nl = text.IndexOf('\n', pos);
                var paraEnd = nl >= 0 ? nl : text.Length;
                var paraLen = paraEnd - lineStart;
                if (paraLen > 0 && text[lineStart + paraLen - 1] == '\r')
                    paraLen--;

                var paraW = MeasureSpan(text, lineStart, paraLen);
                if (maxWidth <= 0 || paraW <= maxWidth)
                    result.Add((lineStart, paraLen, paraW));
                else
                {
                    var segStart = lineStart;
                    var segLimit = lineStart + paraLen;
                    while (segStart < segLimit)
                    {
                        var curW = 0;
                        var breakIdx = -1;
                        var breakW = 0;
                        var breakConsumeWs = false;
                        var i = segStart;
                        for (; i < segLimit; i++)
                        {
                            var ch = text[i];
                            if (i > segStart && CanBreakBetween(text[i - 1], ch))
                            {
                                var prevWs = IsWrapWhitespace(text[i - 1]);
                                breakIdx = prevWs ? i - 1 : i;
                                breakW = prevWs ? curW - CharAdvance(text[i - 1]) : curW;
                                breakConsumeWs = prevWs;
                            }
                            var adv = CharAdvance(ch);
                            var isWs = IsWrapWhitespace(ch);
                            var testW = isWs ? curW : curW + adv;
                            if (i > segStart && testW > maxWidth)
                                break;
                            curW += adv;
                        }

                        if (i >= segLimit)
                        {
                            result.Add((segStart, segLimit - segStart, curW));
                            break;
                        }

                        if (breakIdx > segStart)
                        {
                            result.Add((segStart, breakIdx - segStart, Math.Max(0, breakW)));
                            segStart = breakConsumeWs ? breakIdx + 1 : breakIdx;
                        }
                        else
                        {
                            result.Add((segStart, i - segStart, curW));
                            segStart = i;
                        }
                    }
                }

                if (nl < 0)
                    break;
                pos = nl + 1;
                lineStart = pos;
                if (pos == text.Length)
                {
                    result.Add((pos, 0, 0));
                    break;
                }
            }
        }

        // Retail line-break predicate sub_4729D0 (acclient.c:172901-172960).
        private static bool CanBreakBetween(char prev, char next) =>
            (IsWrapWhitespace(prev) || IsCjk(prev) || IsCjk(next)) && !IsNoStartChar(next) && !IsNoEndChar(prev);

        private static bool IsWrapWhitespace(char c) => c == ' ' || c == '\t' || c == '\r';

        private static bool IsCjk(char c) =>
            (c >= '\u1100' && c <= '\u11FF') ||
            (c >= '\u3000' && c <= '\uD7AF') ||
            (c >= '\uF900' && c <= '\uFAFF') ||
            (c >= '\uFF00' && c <= '\uFFDC');

        private static bool IsNoStartChar(char c) =>
            c == '!' || c == ')' || c == ',' || c == '.' || c == '?' ||
            c == '\u3001' || c == '\u3002' || c == '\u30FC' ||
            c == '\uFF01' || c == '\uFF09' || c == '\uFF1F' ||
            c == '\uFF70' || c == '\uFF9E' || c == '\uFF9F';

        private static bool IsNoEndChar(char c) => c == '(' || c == '\uFF08';

        private int MeasureSpan(string text, int start, int length)
        {
            var w = 0;
            var end = start + length;
            for (var i = start; i < end; i++)
                w += CharAdvance(text[i]);
            return w;
        }

        private int CharAdvance(char c)
        {
            // FontCharDesc offset fields are signed i8 in retail (stored as byte in ACE.DatLoader).
            if (FindGlyph(c, out var g) != null)
                return (sbyte)g.HorizontalOffsetBefore + g.Width + (sbyte)g.HorizontalOffsetAfter;
            return c == ' ' ? SpaceAdvance() : 0;
        }

        private int SpaceAdvance() => Math.Max(4, MaxCharWidth / 2);

        // The font that has the character's glyph, or null. retail: Font::GetCharDesc and Glyph::SetFont
        private UiFont FindGlyph(char c, out FontCharDesc glyph)
        {
            if (glyphs.TryGetValue(c, out glyph))
                return this;
            if (c >= firstChar && c <= lastChar)
            {
                glyph = standIn;
                return this;
            }

            fallback ??= loadFallback?.Invoke();
            return fallback?.FindGlyph(c, out glyph);
        }

        private Vector4 GlyphUv(FontCharDesc g) => new Vector4(
            g.OffsetX / (float)ForegroundWidth,
            g.OffsetY / (float)ForegroundHeight,
            (g.OffsetX + g.Width) / (float)ForegroundWidth,
            (g.OffsetY + g.Height) / (float)ForegroundHeight);
    }
}
