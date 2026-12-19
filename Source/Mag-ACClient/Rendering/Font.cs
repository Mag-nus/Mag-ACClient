using System;
using System.Collections.Generic;
using System.IO;

using StbTrueTypeSharp;

namespace Mag_ACClient.Rendering
{
    /// <summary>
    /// A typeface at one size, drawn once into an image that text is then cut from.
    /// It has the characters of western European text, and shows any other as a question mark.
    /// </summary>
    internal sealed unsafe class Font
    {
        private const string ResourceName = "LiberationSans-Regular.ttf";

        // A gap around each character's picture, so that a neighbour doesn't bleed in when the image is scaled.
        private const int Padding = 1;

        private readonly Dictionary<char, Glyph> glyphs = new Dictionary<char, Glyph>();
        private readonly float scale;

        /// <param name="file">The bytes of a TrueType file.</param>
        /// <param name="size">The height of a line of capitals and descenders, in the screens' units.</param>
        /// <param name="scale">How many pixels one of the screens' units is.</param>
        public Font(byte[] file, float size, float scale = 1)
        {
            this.scale = scale;

            var info = StbTrueType.CreateFont(file, 0);
            if (info == null)
                throw new InvalidDataException("The font file can't be read.");

            var pixels = size * scale;
            var toPixels = StbTrueType.stbtt_ScaleForPixelHeight(info, pixels);

            int ascent, descent, lineGap;
            StbTrueType.stbtt_GetFontVMetrics(info, &ascent, &descent, &lineGap);

            Size = size;
            Ascent = MathF.Round(ascent * toPixels) / scale;
            LineHeight = MathF.Round((ascent - descent + lineGap) * toPixels) / scale;

            var characters = new List<char>();
            for (var c = ' '; c <= '~'; c++)
                characters.Add(c);
            for (var c = '\u00A0'; c <= '\u00FF'; c++)
                characters.Add(c);
            // The dashes, the quotation marks, the bullet and the ellipsis
            characters.AddRange("\u2013\u2014\u2018\u2019\u201C\u201D\u2022\u2026");

            // The image is as wide as it takes for the rows to make it roughly square.
            var side = 64;
            while (side * side < characters.Count * (pixels + 2 * Padding) * (pixels * 0.75f + 2 * Padding))
                side *= 2;

            var alpha = new byte[side * side];
            var penX = Padding;
            var penY = Padding;
            var rowHeight = 0;

            fixed (byte* output = alpha)
            {
                foreach (var c in characters)
                {
                    var glyph = StbTrueType.stbtt_FindGlyphIndex(info, c);
                    if (glyph == 0 && c != ' ')
                        continue;

                    int advance, bearing, x0, y0, x1, y1;
                    StbTrueType.stbtt_GetGlyphHMetrics(info, glyph, &advance, &bearing);
                    StbTrueType.stbtt_GetGlyphBitmapBox(info, glyph, toPixels, toPixels, &x0, &y0, &x1, &y1);

                    var width = x1 - x0;
                    var height = y1 - y0;

                    if (penX + width + Padding > side)
                    {
                        penX = Padding;
                        penY += rowHeight + Padding;
                        rowHeight = 0;
                    }

                    if (penY + height + Padding > side)
                        throw new InvalidOperationException("The font's image is too small for its characters.");

                    if (width > 0 && height > 0)
                        StbTrueType.stbtt_MakeGlyphBitmap(info, output + penY * side + penX, width, height, side, toPixels, toPixels, glyph);

                    glyphs[c] = new Glyph(penX, penY, width, height, x0, y0, advance * toPixels);

                    penX += width + Padding;
                    rowHeight = Math.Max(rowHeight, height);
                }
            }

            // White everywhere, with the character's coverage as alpha, so that the color text is drawn in is the color it has.
            var rgba = new byte[side * side * 4];
            for (var i = 0; i < alpha.Length; i++)
            {
                rgba[i * 4] = 255;
                rgba[i * 4 + 1] = 255;
                rgba[i * 4 + 2] = 255;
                rgba[i * 4 + 3] = alpha[i];
            }

            Image = new PixelImage(side, side, rgba);
        }

        /// <summary>
        /// The size the font was made at, in the screens' units.
        /// </summary>
        public float Size { get; }

        /// <summary>
        /// From the top of a line down to where its letters stand.
        /// </summary>
        public float Ascent { get; }

        /// <summary>
        /// From one line's top to the next line's.
        /// </summary>
        public float LineHeight { get; }

        /// <summary>
        /// The picture that every character is in.
        /// </summary>
        public PixelImage Image { get; }

        /// <summary>
        /// How many pixels one of the screens' units is.
        /// </summary>
        public float Scale => scale;

        /// <summary>
        /// Reads the client's own typeface, which is inside the program.
        /// </summary>
        public static byte[] ReadBuiltIn()
        {
            using (var stream = typeof(Font).Assembly.GetManifestResourceStream(ResourceName))
            {
                if (stream == null)
                    throw new InvalidOperationException($"The program has no {ResourceName} inside it.");

                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);

                return bytes;
            }
        }

        /// <summary>
        /// The character's picture, or the question mark's if the font has none for it.
        /// </summary>
        public Glyph Find(char c)
        {
            return glyphs.TryGetValue(c, out var glyph) ? glyph : glyphs['?'];
        }

        /// <summary>
        /// How wide the text is on one line, in the screens' units.
        /// </summary>
        public float Measure(ReadOnlySpan<char> text)
        {
            var width = 0f;

            foreach (var c in text)
                width += Find(c).Advance;

            return width / scale;
        }

        /// <summary>
        /// Breaks text into lines no wider than the width, at its spaces and at its own line breaks.
        /// A word wider than the width gets a line to itself.
        /// </summary>
        public List<string> Wrap(string text, float width)
        {
            var lines = new List<string>();

            foreach (var paragraph in text.Split('\n'))
            {
                var line = "";

                foreach (var word in paragraph.Split(' '))
                {
                    var longer = line.Length == 0 ? word : line + " " + word;

                    if (line.Length > 0 && Measure(longer) > width)
                    {
                        lines.Add(line);
                        line = word;
                    }
                    else
                    {
                        line = longer;
                    }
                }

                lines.Add(line);
            }

            return lines;
        }
    }
}
