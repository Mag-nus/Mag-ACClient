using System;
using System.Collections.Generic;
using System.Numerics;

using Mag_ACClient.Rendering;

namespace Mag_ACClient.World
{
    /// <summary>
    /// The shape that stands for an object in the world view: an upright post with a nose on the side it faces.
    /// It is one unit across its radius and one unit tall, standing on its base, and is stretched to each object's size.
    /// </summary>
    internal static class MarkerMesh
    {
        private const int Sides = 12;

        public static WorldMesh Build()
        {
            var vertices = new List<WorldVertex>();
            var top = new Vector3(0, 0, 1);

            for (var side = 0; side < Sides; side++)
            {
                var from = Around(side);
                var to = Around(side + 1);

                // The wall, and the slice of the lid above it.
                Add(vertices, from, to, to + top);
                Add(vertices, from, to + top, from + top);
                Add(vertices, top, from + top, to + top);
            }

            // The nose points along +Y, which is the way an object faces.
            var left = new Vector3(-0.45f, 0.85f, 0.62f);
            var right = new Vector3(0.45f, 0.85f, 0.62f);
            var tip = new Vector3(0, 1.75f, 0.72f);
            var above = new Vector3(0, 0.85f, 0.9f);

            Add(vertices, left, tip, above);
            Add(vertices, tip, right, above);
            Add(vertices, right, tip, left);

            return new WorldMesh(vertices.ToArray());
        }

        private static Vector3 Around(int side)
        {
            var angle = side * 2 * MathF.PI / Sides;

            return new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0);
        }

        // A triangle whose corners go counter-clockwise as seen from outside.
        private static void Add(List<WorldVertex> vertices, Vector3 a, Vector3 b, Vector3 c)
        {
            var normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));

            vertices.Add(new WorldVertex(a, normal, Color.White));
            vertices.Add(new WorldVertex(b, normal, Color.White));
            vertices.Add(new WorldVertex(c, normal, Color.White));
        }
    }
}
