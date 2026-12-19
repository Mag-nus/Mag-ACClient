using System;

namespace Mag_ACClient.Rendering
{
    /// <summary>
    /// A color, with how much of what is behind it shows through: 255 is none.
    /// </summary>
    internal readonly record struct Color(byte R, byte G, byte B, byte A = 255)
    {
        public static readonly Color White = new Color(255, 255, 255);

        /// <summary>
        /// The color that 0xRRGGBB names.
        /// </summary>
        public static Color Rgb(uint rgb)
        {
            return new Color((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }

        public Color WithAlpha(byte alpha)
        {
            return new Color(R, G, B, alpha);
        }
    }
}
