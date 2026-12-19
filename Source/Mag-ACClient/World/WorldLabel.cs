using System;

using Mag_ACClient.Rendering;

namespace Mag_ACClient.World
{
    /// <summary>
    /// An object's name, to be written over the view with its middle at <paramref name="X"/> and its foot at <paramref name="Y"/>.
    /// </summary>
    internal readonly record struct WorldLabel(float X, float Y, string Text, Color Color, float Distance);
}
