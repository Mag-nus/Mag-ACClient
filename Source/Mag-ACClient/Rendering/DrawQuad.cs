using System;

namespace Mag_ACClient.Rendering
{
    /// <summary>
    /// One rectangle to draw: a part of a picture, tinted, and cut off at the edges of <see cref="Clip"/>.
    /// U and V are the part's corners in the picture, from 0 to 1.
    /// </summary>
    internal readonly record struct DrawQuad(RectF Rect, PixelImage Image, float U0, float V0, float U1, float V1, Color Color, RectF Clip);
}
