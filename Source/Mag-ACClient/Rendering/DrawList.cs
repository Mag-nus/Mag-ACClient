using System;
using System.Collections.Generic;

namespace Mag_ACClient.Rendering
{
    /// <summary>
    /// What one frame draws, in order: the screens fill it, and the renderer draws it.
    /// It knows nothing of the graphics card, so a screen can be drawn and read without one.
    /// </summary>
    internal sealed class DrawList
    {
        private readonly List<RectF> clips = new List<RectF>();

        /// <summary>
        /// The rectangles, the later ones over the earlier.
        /// </summary>
        public List<DrawQuad> Quads { get; } = new List<DrawQuad>();

        /// <summary>
        /// The text among them.
        /// </summary>
        public List<TextRun> Texts { get; } = new List<TextRun>();

        /// <summary>
        /// The frame's size, in the screens' units.
        /// </summary>
        public float Width { get; private set; }

        public float Height { get; private set; }

        /// <summary>
        /// What drawing is cut off at just now.
        /// </summary>
        public RectF Clip => clips.Count > 0 ? clips[clips.Count - 1] : new RectF(0, 0, Width, Height);

        /// <summary>
        /// Empties the list for a new frame of the given size.
        /// </summary>
        public void Begin(float width, float height)
        {
            Quads.Clear();
            Texts.Clear();
            clips.Clear();
            Width = width;
            Height = height;
        }

        /// <summary>
        /// Cuts what is drawn from now on off at the rectangle's edges, and at those of the clip already in force.
        /// </summary>
        public void PushClip(RectF rect)
        {
            clips.Add(Clip.Intersect(rect));
        }

        public void PopClip()
        {
            clips.RemoveAt(clips.Count - 1);
        }

        public void Rect(RectF rect, Color color)
        {
            if (rect.Width > 0 && rect.Height > 0 && color.A > 0)
                Quads.Add(new DrawQuad(rect, PixelImage.White, 0, 0, 1, 1, color, Clip));
        }

        /// <summary>
        /// A frame around the inside of the rectangle's edge.
        /// </summary>
        public void Border(RectF rect, Color color, float thickness = 1)
        {
            Rect(new RectF(rect.X, rect.Y, rect.Width, thickness), color);
            Rect(new RectF(rect.X, rect.Bottom - thickness, rect.Width, thickness), color);
            Rect(new RectF(rect.X, rect.Y + thickness, thickness, rect.Height - 2 * thickness), color);
            Rect(new RectF(rect.Right - thickness, rect.Y + thickness, thickness, rect.Height - 2 * thickness), color);
        }

        /// <summary>
        /// One line of text, with the top left of its line at the given point.
        /// </summary>
        public void Text(Font font, string text, float x, float y, Color color)
        {
            if (string.IsNullOrEmpty(text))
                return;

            Texts.Add(new TextRun(text, x, y, color));

            // On whole pixels, so that the characters stay sharp.
            var scale = font.Scale;
            var penX = MathF.Round(x * scale);
            var baseline = MathF.Round((y + font.Ascent) * scale);
            var image = font.Image;

            foreach (var c in text)
            {
                var glyph = font.Find(c);

                if (glyph.Width > 0)
                {
                    var rect = new RectF((MathF.Round(penX) + glyph.OffsetX) / scale, (baseline + glyph.OffsetY) / scale, glyph.Width / scale, glyph.Height / scale);

                    Quads.Add(new DrawQuad(rect, image,
                        (float)glyph.X / image.Width, (float)glyph.Y / image.Height,
                        (float)(glyph.X + glyph.Width) / image.Width, (float)(glyph.Y + glyph.Height) / image.Height,
                        color, Clip));
                }

                penX += glyph.Advance;
            }
        }
    }
}
