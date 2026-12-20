using System;
using System.Numerics;

using Mag_ACClient.Assets;

namespace Mag_ACClient.Render
{
    /// <summary>
    /// Camera reference origin decomposed into exact integer landblock coordinates plus cell-local offset [0..192),
    /// keeping all GPU vertex and matrix math near the origin so float32 never loses precision at large Dereth world coordinates.
    /// </summary>
    public readonly record struct RenderOrigin(int BlockX, int BlockY, Vector3 Local)
    {
        public const float BlockLength = TerrainBuilder.BlockLength;

        public static RenderOrigin FromCell(uint cellId, Vector3 local) =>
            new RenderOrigin((int)(cellId >> 24), (int)(cellId >> 16 & 0xFFu), local);

        public static RenderOrigin FromWorld(Vector3 world)
        {
            var bx = (int)MathF.Floor(world.X / BlockLength);
            var by = (int)MathF.Floor(world.Y / BlockLength);
            return new RenderOrigin(bx, by, new Vector3(world.X - bx * BlockLength, world.Y - by * BlockLength, world.Z));
        }

        public Vector3 BlockOffset(int blockX, int blockY) =>
            new Vector3((blockX - BlockX) * BlockLength - Local.X, (blockY - BlockY) * BlockLength - Local.Y, -Local.Z);

        public Vector3 ToRelative(int blockX, int blockY, Vector3 local) =>
            new Vector3((blockX - BlockX) * BlockLength + (local.X - Local.X), (blockY - BlockY) * BlockLength + (local.Y - Local.Y), local.Z - Local.Z);

        public Vector3 ToRelative(uint cellId, Vector3 local) =>
            ToRelative((int)(cellId >> 24), (int)(cellId >> 16 & 0xFFu), local);

        public Vector3 ToRelativeWorld(Vector3 world) =>
            new Vector3((world.X - BlockX * BlockLength) - Local.X, (world.Y - BlockY * BlockLength) - Local.Y, world.Z - Local.Z);
    }
}
