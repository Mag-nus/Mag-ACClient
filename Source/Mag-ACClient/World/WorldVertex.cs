using System;
using System.Numerics;
using System.Runtime.InteropServices;

using Mag_ACClient.Rendering;

namespace Mag_ACClient.World
{
    /// <summary>
    /// One corner of a triangle in the world: where it is, which way its face looks, and its color.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct WorldVertex
    {
        public Vector3 Position;
        public Vector3 Normal;

        /// <summary>
        /// Red in the lowest byte, which is the order the graphics card reads four bytes in.
        /// </summary>
        public uint Color;

        public WorldVertex(Vector3 position, Vector3 normal, Color color)
        {
            Position = position;
            Normal = normal;
            Color = (uint)(color.R | color.G << 8 | color.B << 16 | color.A << 24);
        }
    }
}
