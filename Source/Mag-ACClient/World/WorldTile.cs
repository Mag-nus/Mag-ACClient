using System;
using System.Numerics;

namespace Mag_ACClient.World
{
    /// <summary>
    /// A mesh and where it is drawn: its own 0, 0, 0 goes to <paramref name="Offset"/>.
    /// </summary>
    internal readonly record struct WorldTile(WorldMesh Mesh, Vector3 Offset);
}
