using System;
using System.Numerics;

using ACE.Physics.Common;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// The ground of one landblock as the physics walks on it: 64 squares, each cut into two triangles.
    /// A client that draws the world draws these, so that what the character stands on is what is seen.
    /// </summary>
    public sealed class TerrainPatch
    {
        public const int TriangleCount = Landblock.SideCellCount * Landblock.SideCellCount * 2;

        private TerrainPatch(uint number, Vector3[] corners, bool[] isWater, float minZ, float maxZ)
        {
            Number = number;
            Corners = corners;
            IsWater = isWater;
            MinZ = minZ;
            MaxZ = maxZ;
        }

        /// <summary>
        /// The landblock's number: its place from the west in the high byte, and from the south in the low one.
        /// </summary>
        public uint Number { get; }

        /// <summary>
        /// Three corners for each triangle, in metres from the landblock's south-west corner.
        /// </summary>
        public Vector3[] Corners { get; }

        /// <summary>
        /// For each triangle, whether its square has water in it.
        /// </summary>
        public bool[] IsWater { get; }

        public float MinZ { get; }

        public float MaxZ { get; }

        internal static TerrainPatch From(Landblock block)
        {
            var corners = new Vector3[TriangleCount * 3];
            var isWater = new bool[TriangleCount];
            var next = 0;

            foreach (var cell in block.LandCells)
            {
                foreach (var polygon in cell.Polygons)
                {
                    isWater[next / 3] = cell.WaterType != WaterType.NotWater;

                    foreach (var corner in polygon.Vertices)
                        corners[next++] = corner;
                }
            }

            return new TerrainPatch(block.Id >> 16, corners, isWater, block.MinZ, block.MaxZ);
        }
    }
}
