using System;
using System.Numerics;

using Mag_ACClient.Rendering;

namespace Mag_ACClient.World
{
    /// <summary>
    /// An object in the world view: a post of its size at its place, turned the way it faces.
    /// </summary>
    /// <param name="Position">Where its base is.</param>
    /// <param name="Turn">How far it is turned from north, counter-clockwise as seen from above, in radians.</param>
    internal readonly record struct WorldMarker(Vector3 Position, float Radius, float Height, float Turn, Color Color);
}
