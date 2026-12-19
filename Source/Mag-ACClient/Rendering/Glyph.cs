using System;

namespace Mag_ACClient.Rendering
{
    /// <summary>
    /// One character of a <see cref="Font"/>: where its picture is in the font's image, where that goes beside the pen, and how far the pen moves.
    /// Sizes are in the image's pixels.
    /// </summary>
    internal readonly record struct Glyph(int X, int Y, int Width, int Height, int OffsetX, int OffsetY, float Advance);
}
