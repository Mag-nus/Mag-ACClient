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

            var lines = oneLine ? new List<string> { text.Replace("\r", string.Empty).Replace("\n", " ") } : WrapLines(text, maxWidth);
            var maxW = 0;
            foreach (var line in lines)
                maxW = Math.Max(maxW, MeasureLine(line));
            return (maxW, lines.Count * LineHeight);
        }

        /// <summary>
        /// Emits background outline quads (if <paramref name="outlineColor"/> is set) and foreground glyph quads into <paramref name="list"/>.
        /// When <paramref name="horizontalJustification"/> is 1 (center) or 3/5 (right), each wrapped line is aligned inside <paramref name="maxWidth"/>.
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
            bool oneLine = false)
        {
            if (string.IsNullOrEmpty(text) || ForegroundTextureId == 0 || ForegroundWidth <= 0 || ForegroundHeight <= 0)
                return;

            var hasBg = outlineColor.HasValue && BackgroundTextureId != 0 && BackgroundWidth > 0 && BackgroundHeight > 0;
            var lines = oneLine ? new List<string> { text.Replace("\r", string.Empty).Replace("\n", " ") } : WrapLines(text, maxWidth);
            var lineY = y;

            foreach (var line in lines)
            {
                var lineOffsetX = 0;
                if (horizontalJustification != 0 && maxWidth > 0)
                {
                    var lineW = MeasureLine(line);
                    var span = Math.Max(maxWidth, lineW);
                    lineOffsetX = horizontalJustification switch
                    {
                        1u => (span >> 1) - (lineW >> 1),
                        3u or 5u => span - lineW,
                        _ => 0
                    };
                }

                var cursorX = x + lineOffsetX;
                foreach (var c in line)
                {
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
                        if (outlineColor.HasValue)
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

                        list.AddImage(ForegroundTextureId, new UiRect(gx, gy, g.Width, g.Height), GlyphUv(g), color, clip);
                    }

                    cursorX = gx + g.Width + hAfter;
                }

                lineY += LineHeight;
            }
        }

        private List<string> WrapLines(string text, int maxWidth)
        {
            var result = new List<string>();
            foreach (var rawParagraph in text.Split('\n'))
            {
                var paragraph = rawParagraph.Length > 0 && rawParagraph[^1] == '\r'
                    ? rawParagraph.Substring(0, rawParagraph.Length - 1)
                    : rawParagraph;
                if (maxWidth <= 0 || MeasureLine(paragraph) <= maxWidth)
                {
                    result.Add(paragraph);
                    continue;
                }

                var start = 0;
                while (start < paragraph.Length)
                {
                    var curW = 0;
                    var lastSpace = -1;
                    var lastSlash = -1;
                    var i = start;
                    for (; i < paragraph.Length; i++)
                    {
                        var adv = CharAdvance(paragraph[i]);
                        if (paragraph[i] == ' ')
                            lastSpace = i;
                        else if (paragraph[i] == '/')
                            lastSlash = i;
                        if (i > start && curW + adv > maxWidth)
                            break;
                        curW += adv;
                    }

                    if (i >= paragraph.Length)
                    {
                        result.Add(paragraph.Substring(start));
                        break;
                    }

                    if (lastSpace > start)
                    {
                        result.Add(paragraph.Substring(start, lastSpace - start));
                        start = lastSpace + 1;
                    }
                    else if (lastSlash > start)
                    {
                        result.Add(paragraph.Substring(start, lastSlash - start + 1));
                        start = lastSlash + 1;
                    }
                    else
                    {
                        result.Add(paragraph.Substring(start, i - start));
                        start = i;
                    }
                }
            }
            return result;
        }

        private int MeasureLine(string line)
        {
            var w = 0;
            foreach (var c in line)
                w += CharAdvance(c);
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
