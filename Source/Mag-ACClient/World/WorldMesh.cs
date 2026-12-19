using System;

namespace Mag_ACClient.World
{
    /// <summary>
    /// Triangles that are drawn together: three corners each.
    /// A mesh doesn't change once made, so the renderer sends it to the graphics card once and knows it again by the object.
    /// </summary>
    internal sealed class WorldMesh
    {
        public WorldMesh(WorldVertex[] vertices)
        {
            Vertices = vertices;
        }

        public WorldVertex[] Vertices { get; }
    }
}
