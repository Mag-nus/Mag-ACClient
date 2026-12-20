using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Retail bitmap font (0x40xxxxxx) layout and glyph quad emission with signed sbyte kerning offsets and outline/background surface support.
    /// </summary>
    public sealed class UiFont
    {
        private readonly Dictionary<char, FontCharDesc> glyphs = new Dictionary<char, FontCharDesc>();

        public uint FontId { get; }
        public int LineHeight { get; }
        public int MaxCharWidth { get; }
        public int HorizontalBorder { get; }
        public int VerticalBorder { get; }
        public uint ForegroundTextureId { get; }
        public uint BackgroundTextureId { get; }
        public int ForegroundWidth { get; }
        public int ForegroundHeight { get; }
        public int BackgroundWidth { get; }
        public int BackgroundHeight { get; }

        public UiFont(Font font, int fgWidth, int fgHeight, int bgWidth = 0, int bgHeight = 0)
        {
            FontId = font.Id;
            LineHeight = (int)Math.Max(1u, font.MaxCharHeight);
            MaxCharWidth = (int)font.MaxCharWidth;
            HorizontalBorder = (int)font.NumHorizontalBorderPixels;
            VerticalBorder = (int)font.NumVerticalBorderPixels;
            ForegroundTextureId = font.ForegroundSurfaceDataID;
            BackgroundTextureId = font.BackgroundSurfaceDataID;
            ForegroundWidth = fgWidth;
            ForegroundHeight = fgHeight;
            BackgroundWidth = bgWidth;
            BackgroundHeight = bgHeight;

            foreach (var ch in font.CharDescs)
                glyphs[(char)ch.Unicode] = ch;
        }

        public static UiFont LoadFromDat(uint fontId, Func<uint, (int Width, int Height)> getTextureSize)
        {
            var dat = fontId >= 0x40001000u ? (DatDatabase)DatManager.LanguageDat : DatManager.PortalDat;
            if (dat == null || !dat.AllFiles.ContainsKey(fontId))
                return null;

            var font = dat.ReadFromDat<Font>(fontId);
            var (fgW, fgH) = font.ForegroundSurfaceDataID != 0 ? getTextureSize(font.ForegroundSurfaceDataID) : (0, 0);
            var (bgW, bgH) = font.BackgroundSurfaceDataID != 0 ? getTextureSize(font.BackgroundSurfaceDataID) : (0, 0);
            return new UiFont(font, fgW, fgH, bgW, bgH);
        }

        public (int Width, int Height) Measure(string text, int maxWidth = 0, bool oneLine = false)
        {
            if (string.IsNullOrEmpty(text))
                return (0, LineHeight);

            var lines = WrapLineSpans(text, maxWidth, oneLine);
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

            var lines = WrapLineSpans(text, maxWidth, oneLine);
            for (var i = 0; i < lines.Count; i++)
                result.Add((lines[i].StartIndex, lines[i].Width, LineHeight));
            return result;
        }

        /// <summary>
        /// Emits background outline quads (Pass 0, if <paramref name="outlineColor"/> is set) and foreground glyph quads (Pass 1)
        /// matching retail two-pass <c>UIElement_Text::DrawSelf</c>, with optional per-range color runs.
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
            IReadOnlyList<(int Start, int Length, UiColor Color)> colorRuns = null)
        {
            if (string.IsNullOrEmpty(text) || ForegroundTextureId == 0 || ForegroundWidth <= 0 || ForegroundHeight <= 0)
                return;

            var hasBg = outlineColor.HasValue && BackgroundTextureId != 0 && BackgroundWidth > 0 && BackgroundHeight > 0;
            var lines = WrapLineSpans(text, maxWidth, oneLine);
            var maxLineW = 0;
            for (var i = 0; i < lines.Count; i++)
                maxLineW = Math.Max(maxLineW, lines[i].Width);
            // Retail UIElement_Text::CalcJustification shares one span = max(availW, maxLineW) across all lines.
            var sharedSpan = Math.Max(maxWidth, maxLineW);

            var startPass = outlineColor.HasValue ? 0 : 1;
            for (var pass = startPass; pass < 2; pass++)
            {
                var lineY = y;
                for (var li = 0; li < lines.Count; li++)
                {
                    var span = lines[li];
                    var lineOffsetX = 0;
                    if (horizontalJustification != 0 && sharedSpan > 0)
                    {
                        lineOffsetX = horizontalJustification switch
                        {
                            1u => (sharedSpan >> 1) - (span.Width >> 1),
                            3u or 5u => sharedSpan - span.Width,
                            _ => 0
                        };
                    }

                    var cursorX = x + lineOffsetX;
                    var endIdx = span.StartIndex + span.Length;
                    for (var ci = span.StartIndex; ci < endIdx; ci++)
                    {
                        var c = text[ci];
                        if (c == '\r' || c == '\n')
                            continue;
                        if (!TryGetGlyph(c, out var g))
                        {
                            if (c == ' ')
                                cursorX += SpaceAdvance();
                            continue;
                        }

                        var hBefore = (sbyte)g.HorizontalOffsetBefore;
                        var hAfter = (sbyte)g.HorizontalOffsetAfter;
                        var vBefore = (sbyte)g.VerticalOffsetBefore;
                        var gx = cursorX + hBefore;
                        var gy = lineY + vBefore;
                        if (g.Width > 0 && g.Height > 0)
                        {
                            if (pass == 0)
                            {
                                var oc = outlineColor.Value;
                                if (hasBg)
                                {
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
                                    var uv = GlyphUv(g);
                                    for (var oy = -1; oy <= 1; oy++)
                                        for (var ox = -1; ox <= 1; ox++)
                                            if (ox != 0 || oy != 0)
                                                list.AddImage(ForegroundTextureId, new UiRect(gx + ox, gy + oy, g.Width, g.Height), uv, oc, clip);
                                }
                            }
                            else
                            {
                                var glyphColor = ResolveGlyphColor(ci, color, colorRuns);
                                list.AddImage(ForegroundTextureId, new UiRect(gx, gy, g.Width, g.Height), GlyphUv(g), glyphColor, clip);
                            }
                        }

                        cursorX = gx + g.Width + hAfter;
                    }

                    lineY += LineHeight;
                }
            }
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
        private List<(int StartIndex, int Length, int Width)> WrapLineSpans(string text, int maxWidth, bool oneLine)
        {
            var result = new List<(int, int, int)>();
            if (string.IsNullOrEmpty(text))
                return result;

            if (oneLine)
            {
                var w = 0;
                for (var i = 0; i < text.Length; i++)
                    if (text[i] != '\r' && text[i] != '\n')
                        w += CharAdvance(text[i]);
                result.Add((0, text.Length, w));
                return result;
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
                        var lastSpace = -1;
                        var lastSpaceW = 0;
                        var i = segStart;
                        for (; i < segLimit; i++)
                        {
                            var ch = text[i];
                            var adv = CharAdvance(ch);
                            var isWs = ch == ' ' || ch == '\t' || ch == '\r';
                            var testW = isWs ? curW : curW + adv;
                            if (i > segStart && testW > maxWidth)
                                break;
                            if (isWs)
                            {
                                lastSpace = i;
                                lastSpaceW = curW;
                            }
                            curW += adv;
                        }

                        if (i >= segLimit)
                        {
                            result.Add((segStart, segLimit - segStart, curW));
                            break;
                        }

                        if (lastSpace > segStart)
                        {
                            result.Add((segStart, lastSpace - segStart, lastSpaceW));
                            segStart = lastSpace + 1;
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

            return result;
        }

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
            if (TryGetGlyph(c, out var g))
                return (sbyte)g.HorizontalOffsetBefore + g.Width + (sbyte)g.HorizontalOffsetAfter;
            return c == ' ' ? SpaceAdvance() : 0;
        }

        private int SpaceAdvance() => Math.Max(4, MaxCharWidth / 2);

        private bool TryGetGlyph(char c, out FontCharDesc glyph)
        {
            if (glyphs.TryGetValue(c, out glyph))
                return true;
            if (c != ' ' && glyphs.TryGetValue('?', out glyph))
                return true;
            return false;
        }

        private Vector4 GlyphUv(FontCharDesc g) => new Vector4(
            g.OffsetX / (float)ForegroundWidth,
            g.OffsetY / (float)ForegroundHeight,
            (g.OffsetX + g.Width) / (float)ForegroundWidth,
            (g.OffsetY + g.Height) / (float)ForegroundHeight);
    }
}
