using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// Terrain of one landblock as triangles: x y z, normal, u v, texture layer (9 floats per vertex).
    /// </summary>
    public sealed class TerrainBlock
    {
        public const int FloatsPerVertex = 9;

        public int BlockX;
        public int BlockY;
        public float[] Vertices;
        public int VertexCount => Vertices.Length / FloatsPerVertex;
    }

    /// <summary>
    /// Builds landblock terrain from client_cell_1.dat and the terrain textures of client_portal.dat.
    /// </summary>
    public sealed class TerrainBuilder
    {
        public const int BlockSide = 8;
        public const int VertexDim = 9;
        public const float BlockLength = 192f;
        public const float CellLength = 24f;

        private const uint RoadType = 0x20;

        private readonly RegionDesc region = DatManager.PortalDat.RegionDesc;
        private readonly Dictionary<uint, uint> terrainTextures = new Dictionary<uint, uint>();
        private readonly Dictionary<uint, int> layerByTexture = new Dictionary<uint, int>();
        private readonly List<byte[]> layers = new List<byte[]>();
        private readonly List<(int width, int height)> layerSizes = new List<(int, int)>();

        public TerrainBuilder()
        {
            foreach (var desc in region.TerrainInfo.LandSurfaces.TexMerge.TerrainDesc)
                terrainTextures[desc.TerrainType] = desc.TerrainTex.TexGID;
        }

        /// <summary>
        /// The terrain texture layers used so far, all resampled to the largest size.
        /// </summary>
        public (int size, byte[][] layers) GetTextureLayers()
        {
            var size = 1;
            foreach (var (width, height) in layerSizes)
                size = Math.Max(size, Math.Max(width, height));

            var resampled = new byte[layers.Count][];
            for (var i = 0; i < layers.Count; i++)
                resampled[i] = Resample(layers[i], layerSizes[i].width, layerSizes[i].height, size);

            return (size, resampled);
        }

        public TerrainBlock Build(int blockX, int blockY)
        {
            var landblock = DatManager.CellDat.ReadFromDat<CellLandblock>((uint)(blockX << 24 | blockY << 16 | 0xFFFF));
            var heights = region.LandDefs.LandHeightTable;

            var positions = new Vector3[VertexDim * VertexDim];
            for (var x = 0; x < VertexDim; x++)
            {
                for (var y = 0; y < VertexDim; y++)
                    positions[x * VertexDim + y] = new Vector3(blockX * BlockLength + x * CellLength, blockY * BlockLength + y * CellLength, heights[landblock.Height[x * VertexDim + y]]);
            }

            var normals = new Vector3[positions.Length];
            for (var x = 0; x < VertexDim; x++)
            {
                for (var y = 0; y < VertexDim; y++)
                {
                    var dx = positions[Math.Min(x + 1, VertexDim - 1) * VertexDim + y].Z - positions[Math.Max(x - 1, 0) * VertexDim + y].Z;
                    var dy = positions[x * VertexDim + Math.Min(y + 1, VertexDim - 1)].Z - positions[x * VertexDim + Math.Max(y - 1, 0)].Z;
                    var spanX = (Math.Min(x + 1, VertexDim - 1) - Math.Max(x - 1, 0)) * CellLength;
                    var spanY = (Math.Min(y + 1, VertexDim - 1) - Math.Max(y - 1, 0)) * CellLength;
                    normals[x * VertexDim + y] = Vector3.Normalize(new Vector3(-dx / spanX, -dy / spanY, 1f));
                }
            }

            var vertices = new List<float>(BlockSide * BlockSide * 6 * TerrainBlock.FloatsPerVertex);

            for (var x = 0; x < BlockSide; x++)
            {
                for (var y = 0; y < BlockSide; y++)
                {
                    var layer = GetCellLayer(landblock, x, y);

                    // corners: SW, SE, NE, NW
                    int sw = x * VertexDim + y, se = (x + 1) * VertexDim + y, ne = (x + 1) * VertexDim + y + 1, nw = x * VertexDim + y + 1;

                    if (IsSwToNeCut(blockX * BlockSide + x, blockY * BlockSide + y))
                    {
                        AddTriangle(vertices, positions, normals, layer, (sw, 0, 0), (se, 1, 0), (ne, 1, 1));
                        AddTriangle(vertices, positions, normals, layer, (sw, 0, 0), (ne, 1, 1), (nw, 0, 1));
                    }
                    else
                    {
                        AddTriangle(vertices, positions, normals, layer, (sw, 0, 0), (se, 1, 0), (nw, 0, 1));
                        AddTriangle(vertices, positions, normals, layer, (ne, 1, 1), (nw, 0, 1), (se, 1, 0));
                    }
                }
            }

            return new TerrainBlock { BlockX = blockX, BlockY = blockY, Vertices = vertices.ToArray() };
        }

        /// <summary>
        /// The retail pseudo-random choice of the diagonal that splits a cell in two triangles, from the cell's global coordinates.
        /// </summary>
        private static bool IsSwToNeCut(int globalCellX, int globalCellY)
        {
            unchecked
            {
                var magicA = (uint)globalCellX * 214614067u + 1813693831u;
                var magicB = (uint)globalCellX * 1109124029u;
                var split = (uint)globalCellY * magicA - magicB - 1369149221u;
                return split >= 0x80000000u;
            }
        }

        private int GetCellLayer(CellLandblock landblock, int x, int y)
        {
            var terrain = landblock.Terrain[x * VertexDim + y];
            var corners = new[] { terrain, landblock.Terrain[(x + 1) * VertexDim + y], landblock.Terrain[(x + 1) * VertexDim + y + 1], landblock.Terrain[x * VertexDim + y + 1] };

            var allRoad = true;
            foreach (var corner in corners)
                allRoad &= CellLandblock.GetRoad(corner) != 0;

            var type = allRoad ? RoadType : CellLandblock.GetType(terrain);
            return GetLayer(terrainTextures.TryGetValue(type, out var textureId) ? textureId : terrainTextures[0]);
        }

        private int GetLayer(uint textureId)
        {
            if (layerByTexture.TryGetValue(textureId, out var layer))
                return layer;

            var id = textureId;
            if (id >> 24 == 0x05)
                id = DatManager.PortalDat.ReadFromDat<SurfaceTexture>(id).Textures[0];

            var texture = DatManager.PortalDat.ReadFromDat<Texture>(id);
            layer = layers.Count;
            layers.Add(TextureDecoder.ToRgba(texture));
            layerSizes.Add((texture.Width, texture.Height));
            layerByTexture[textureId] = layer;
            return layer;
        }

        private static void AddTriangle(List<float> vertices, Vector3[] positions, Vector3[] normals, int layer, (int index, float u, float v) a, (int index, float u, float v) b, (int index, float u, float v) c)
        {
            foreach (var (index, u, v) in new[] { a, b, c })
            {
                var p = positions[index];
                var n = normals[index];
                vertices.AddRange(new[] { p.X, p.Y, p.Z, n.X, n.Y, n.Z, u, v, layer });
            }
        }

        private static byte[] Resample(byte[] rgba, int width, int height, int size)
        {
            if (width == size && height == size)
                return rgba;

            var result = new byte[size * size * 4];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                    Array.Copy(rgba, ((y * height / size) * width + x * width / size) * 4, result, (y * size + x) * 4, 4);
            }
            return result;
        }
    }
}
