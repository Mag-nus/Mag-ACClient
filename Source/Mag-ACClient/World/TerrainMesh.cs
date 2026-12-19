using System;
using System.Numerics;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Rendering;

namespace Mag_ACClient.World
{
    /// <summary>
    /// Turns a landblock's ground into triangles to draw: the same triangles the character walks on, flat-colored.
    /// </summary>
    internal static class TerrainMesh
    {
        // How steep a face is before it is drawn wholly in the slope's color: the part of its normal that isn't upward.
        private const float SteepAt = 0.35f;

        // Neighbouring squares differ this much in brightness, so that the ground shows its scale: a square is 24 m.
        private const float SquareContrast = 0.035f;

        public static WorldMesh Build(TerrainPatch patch)
        {
            var vertices = new WorldVertex[patch.Corners.Length];

            for (var triangle = 0; triangle < patch.IsWater.Length; triangle++)
            {
                var a = patch.Corners[triangle * 3];
                var b = patch.Corners[triangle * 3 + 1];
                var c = patch.Corners[triangle * 3 + 2];
                var normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));

                // The ground is seen from above, whichever way round its corners are listed.
                if (normal.Z < 0)
                    normal = -normal;

                // Two triangles to a square, and eight squares to a row.
                var square = triangle / 2;
                var isOdd = ((square / 8 + square % 8) & 1) == 1;
                var color = Shade(ColorOf(patch.IsWater[triangle], normal), isOdd ? 1 + SquareContrast : 1 - SquareContrast);

                vertices[triangle * 3] = new WorldVertex(a, normal, color);
                vertices[triangle * 3 + 1] = new WorldVertex(b, normal, color);
                vertices[triangle * 3 + 2] = new WorldVertex(c, normal, color);
            }

            return new WorldMesh(vertices);
        }

        private static Color ColorOf(bool isWater, Vector3 normal)
        {
            if (isWater)
                return WorldPalette.Water;

            var steep = Math.Clamp((1 - normal.Z) / SteepAt, 0, 1);

            return Mix(WorldPalette.Ground, WorldPalette.Slope, steep);
        }

        private static Color Mix(Color from, Color to, float amount)
        {
            return new Color(
                (byte)(from.R + (to.R - from.R) * amount),
                (byte)(from.G + (to.G - from.G) * amount),
                (byte)(from.B + (to.B - from.B) * amount));
        }

        private static Color Shade(Color color, float by)
        {
            return new Color((byte)Math.Clamp(color.R * by, 0, 255), (byte)Math.Clamp(color.G * by, 0, 255), (byte)Math.Clamp(color.B * by, 0, 255));
        }
    }
}
