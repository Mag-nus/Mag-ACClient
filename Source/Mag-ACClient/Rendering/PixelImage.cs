using System;

namespace Mag_ACClient.Rendering
{
    /// <summary>
    /// A picture as plain pixels: four bytes each, red, green, blue and alpha, row by row from the top.
    /// The renderer makes a texture of it the first time it is drawn.
    /// </summary>
    internal sealed class PixelImage
    {
        /// <summary>
        /// One white pixel, which a plain rectangle is drawn with.
        /// </summary>
        public static readonly PixelImage White = new PixelImage(1, 1, new byte[] { 255, 255, 255, 255 });

        public PixelImage(int width, int height, byte[] pixels)
        {
            if (pixels.Length != width * height * 4)
                throw new ArgumentException("A picture has four bytes for each pixel.", nameof(pixels));

            Width = width;
            Height = height;
            Pixels = pixels;
        }

        public int Width { get; }

        public int Height { get; }

        public byte[] Pixels { get; }
    }
}
