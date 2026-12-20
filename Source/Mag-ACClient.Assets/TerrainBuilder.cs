using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// Terrain of one landblock as triangles: x y z, normal, cell uv and the merged texture layer of the cell (9 floats per vertex).
    /// </summary>
    public sealed class TerrainBlock
    {
        public const int FloatsPerVertex = 9;

        public int BlockX;
        public int BlockY;

        /// <summary>
        /// 1 for the full 8x8 cells, 2, 4 or 8 for the coarser levels (4x4, 2x2 and 1 cell); a coarse block uses the smaller merged textures.
        /// </summary>
        public int LodDiv = 1;
        public float[] Vertices;
        public int[] Surfaces;
        public Vector3 Min;
        public Vector3 Max;
        public int VertexCount => Vertices.Length / FloatsPerVertex;
    }

    /// <summary>
    /// The ground textures of the blocks built so far: one merged texture per cell surface, all the same size, as the retail client
    /// composites them in software, and the landscape detail texture.
    /// </summary>
    public sealed class TerrainTextures
    {
        public int MergedSize;

        /// <summary>
        /// The surfaces of the coarse blocks are a quarter of the size on a side.
        /// </summary>
        public int MergedLodSize;

        /// <summary>
        /// The landscape detail texture (RGBA, null if the region has none) and how many times it repeats across a cell.
        /// </summary>
        public byte[] Detail;
        public int DetailWidth;
        public int DetailHeight;
        public float DetailTiling;

        /// <summary>
        /// Retail Building multiplicative detail texture (TerrainDesc[1], 0x05001787, tiling 4 in EoR).
        /// </summary>
        public byte[] BuildingDetail;
        public int BuildingDetailWidth;
        public int BuildingDetailHeight;
        public float BuildingDetailTiling;

        /// <summary>
        /// Retail Environment (EnvCell) multiplicative detail texture (TerrainDesc[2], 0x05001787, tiling 4 in EoR).
        /// </summary>
        public byte[] EnvironmentDetail;
        public int EnvironmentDetailWidth;
        public int EnvironmentDetailHeight;
        public float EnvironmentDetailTiling;
    }
    /// <summary>
    /// The sides of a block that face a block of finer detail, which the block's edge is stitched to.
    /// </summary>
    [Flags]
    public enum BlockSides
    {
        None = 0,
        North = 1,
        South = 2,
        East = 4,
        West = 8
    }

    /// <summary>
    /// Builds landblock terrain from client_cell_1.dat and the terrain textures of client_portal.dat.
    /// The cell surface selection ports ACE's client-side terrain code (LandblockStruct, TexMerge), matching retail client behaviour.
    /// </summary>
    public sealed class TerrainBuilder
    {
        public const int BlockSide = 8;
        public const int VertexDim = 9;
        public const float BlockLength = 192f;
        public const float CellLength = 24f;

        private const uint RoadType = 0x20;
        private const int Overlays = 3;
        private const int RoadAlphas = 2;

        // Corner uvs, SW SE NE NW, with v increasing to the south as in the retail client.
        private static readonly Vector2[] CornerUvs = { new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), new Vector2(0, 0) };

        private sealed class CellSurface
        {
            public int Index;
            public bool Coarse;
            public int Base;
            public int[] Overlays = { -1, -1, -1 };
            public int[] OverlayAlphas = { -1, -1, -1 };
            public int[] OverlayRotations = new int[3];
            public int Road = -1;
            public int[] RoadAlphas = { -1, -1 };
            public int[] RoadRotations = new int[2];
        }

        private readonly Lock cacheLock = new Lock();
        private readonly RegionDesc region = DatManager.PortalDat.RegionDesc;
        private readonly TexMerge texMerge;
        private readonly Dictionary<uint, TerrainTex> terrainTextures = new Dictionary<uint, TerrainTex>();
        private readonly Dictionary<uint, int> colorLayers = new Dictionary<uint, int>();
        private readonly List<(byte[] rgba, int width, int height, float tiling)> colors = new List<(byte[], int, int, float)>();
        private readonly Dictionary<uint, int> alphaLayers = new Dictionary<uint, int>();
        private readonly List<(byte[] rgba, int width, int height)> alphas = new List<(byte[], int, int)>();
        private readonly List<CellSurface> fullSurfaces = new List<CellSurface>();
        private readonly List<CellSurface> coarseSurfaces = new List<CellSurface>();
        private readonly Dictionary<uint, CellSurface> surfaces = new Dictionary<uint, CellSurface>();

        public TerrainBuilder()
        {
            texMerge = region.TerrainInfo.LandSurfaces.TexMerge;
            foreach (var desc in texMerge.TerrainDesc)
                terrainTextures.TryAdd(desc.TerrainType, desc.TerrainTex);
        }

        /// <summary>
        /// The merged texture sizes and the landscape detail texture; the cell surfaces are merged one at a time with <see cref="MergeSurface"/>, as the retail client does when a surface is first drawn.
        /// </summary>
        public TerrainTextures GetTextures()
        {
            var size = MergeSize;
            var textures = new TerrainTextures
            {
                MergedSize = size,
                MergedLodSize = Math.Max(8, size / 4)
            };
            // The retail client takes the landscape's detail texture from row 0 and building/environment detail from row 1/2.
            if (texMerge.TerrainDesc.Count > 0)
            {
                var detail = texMerge.TerrainDesc[0].TerrainTex;
                if (detail.DetailTexGID != 0)
                {
                    var texture = ReadTexture(detail.DetailTexGID);
                    textures.Detail = TextureDecoder.ToRgba(texture);
                    textures.DetailWidth = texture.Width;
                    textures.DetailHeight = texture.Height;
                    textures.DetailTiling = detail.DetailTexTiling;
                }
            }

            if (texMerge.TerrainDesc.Count > 1)
            {
                var bldDetail = texMerge.TerrainDesc[1].TerrainTex;
                if (bldDetail.DetailTexGID == 0 && texMerge.TerrainDesc.Count > 2)
                    bldDetail = texMerge.TerrainDesc[2].TerrainTex;
                if (bldDetail.DetailTexGID != 0)
                {
                    var texture = ReadTexture(bldDetail.DetailTexGID);
                    textures.BuildingDetail = TextureDecoder.ToRgba(texture);
                    textures.BuildingDetailWidth = texture.Width;
                    textures.BuildingDetailHeight = texture.Height;
                    textures.BuildingDetailTiling = bldDetail.DetailTexTiling > 0 ? bldDetail.DetailTexTiling : 4f;
                }

                var envDetail = texMerge.TerrainDesc.Count > 2 ? texMerge.TerrainDesc[2].TerrainTex : bldDetail;
                if (envDetail.DetailTexGID == 0)
                    envDetail = bldDetail;
                if (envDetail.DetailTexGID != 0)
                {
                    if (envDetail.DetailTexGID == bldDetail.DetailTexGID && textures.BuildingDetail != null)
                    {
                        textures.EnvironmentDetail = textures.BuildingDetail;
                        textures.EnvironmentDetailWidth = textures.BuildingDetailWidth;
                        textures.EnvironmentDetailHeight = textures.BuildingDetailHeight;
                    }
                    else
                    {
                        var texture = ReadTexture(envDetail.DetailTexGID);
                        textures.EnvironmentDetail = TextureDecoder.ToRgba(texture);
                        textures.EnvironmentDetailWidth = texture.Width;
                        textures.EnvironmentDetailHeight = texture.Height;
                    }
                    textures.EnvironmentDetailTiling = envDetail.DetailTexTiling > 0 ? envDetail.DetailTexTiling : 4f;
                }
            }

            return textures;
        }

        /// <summary>
        /// How many distinct full-detail and coarse cell surfaces the blocks built so far use.
        /// </summary>
        public int FullSurfaceCount
        {
            get
            {
                lock (cacheLock)
                    return fullSurfaces.Count;
            }
        }

        public int CoarseSurfaceCount
        {
            get
            {
                lock (cacheLock)
                    return coarseSurfaces.Count;
            }
        }

        /// <summary>
        /// The RGBA texels of one cell surface, by its index in the vertices' layer attribute.
        /// </summary>
        public byte[] MergeSurface(bool coarse, int index)
        {
            var size = coarse ? Math.Max(8, MergeSize / 4) : MergeSize;
            var merged = new byte[size * size * 4];
            MergeSurfaceInto(coarse, index, merged);
            return merged;
        }

        /// <summary>
        /// Renders a cell surface into a caller-supplied RGBA buffer (size * size * 4 bytes) without allocating on the LOH.
        /// </summary>
        public void MergeSurfaceInto(bool coarse, int index, byte[] destination)
        {
            var size = coarse ? Math.Max(8, MergeSize / 4) : MergeSize;
            CellSurface surface;
            (byte[] rgba, int width, int height, float tiling) baseTex;
            (byte[] rgba, int width, int height, float tiling)[] overlayTex = null;
            (byte[] rgba, int width, int height)[] overlayAlpha = null;
            (byte[] rgba, int width, int height, float tiling) roadTex = default;
            (byte[] rgba, int width, int height)[] roadAlpha = null;

            lock (cacheLock)
            {
                surface = coarse ? coarseSurfaces[index] : fullSurfaces[index];
                baseTex = colors[surface.Base];
                for (var i = 0; i < surface.Overlays.Length; i++)
                {
                    if (surface.Overlays[i] < 0)
                        continue;
                    overlayTex ??= new (byte[], int, int, float)[surface.Overlays.Length];
                    overlayAlpha ??= new (byte[], int, int)[surface.Overlays.Length];
                    overlayTex[i] = colors[surface.Overlays[i]];
                    overlayAlpha[i] = alphas[surface.OverlayAlphas[i]];
                }
                if (surface.Road >= 0)
                {
                    roadTex = colors[surface.Road];
                    roadAlpha = new (byte[], int, int)[surface.RoadAlphas.Length];
                    for (var i = 0; i < surface.RoadAlphas.Length; i++)
                        if (surface.RoadAlphas[i] >= 0)
                            roadAlpha[i] = alphas[surface.RoadAlphas[i]];
                }
            }

            // Coarse LOD surfaces (MergeSize / 4) always rescale their tiling step so distant blocks match full-detail tiling instead of 4x cropping.
            var rescale = Use2005TextureRescaling || coarse;
            Tile(destination, size, baseTex.rgba, baseTex.width, baseTex.height, (int)baseTex.tiling, rescale);

            if (overlayTex != null)
                for (var i = 0; i < surface.Overlays.Length; i++)
                    if (surface.Overlays[i] >= 0)
                        MergeOverlay(destination, size, overlayAlpha[i], surface.OverlayRotations[i], overlayTex[i], rescale);

            if (surface.Road >= 0 && roadAlpha != null)
                for (var i = 0; i < surface.RoadAlphas.Length; i++)
                    if (surface.RoadAlphas[i] >= 0)
                        MergeOverlay(destination, size, roadAlpha[i], surface.RoadRotations[i], roadTex, rescale);
        }

        /// <summary>
        /// The texels of a merged cell texture: the region's base size shifted down by the landscape texture detail setting, at least 8.
        /// </summary>
        public int MergeSize => Math.Max(8, (int)texMerge.BaseTexSize >> TextureShifts[Math.Clamp(TextureDetail, 0, TextureShifts.Length - 1)]);

        /// <summary>
        /// The landscape texture detail setting as an index into the retail ImageShift table 0, 1, 2, 4, 8.
        /// </summary>
        public int TextureDetail;

        /// <summary>
        /// When true (CustomDM 2005 TileCSI/MergeTexture patch), lower landscape detail rescales base and overlay textures across the tile instead of stock EoR's top-left crop.
        /// </summary>
        public bool Use2005TextureRescaling;

        private static readonly int[] TextureShifts = { 0, 1, 2, 4, 8 };

        internal static void Tile(byte[] merged, int size, byte[] rgba, int width, int height, int tiling, bool rescale2005 = false)
        {
            tiling = Math.Max(tiling, 1);
            var stepX = rescale2005 ? Math.Max(1, tiling * width / size) : 1;
            var stepY = rescale2005 ? Math.Max(1, tiling * height / size) : 1;
            var srcPixels = MemoryMarshal.Cast<byte, uint>(rgba.AsSpan());
            var dstPixels = MemoryMarshal.Cast<byte, uint>(merged.AsSpan(0, size * size * 4));
            if (stepX == 1)
            {
                for (var y = 0; y < size; y++)
                {
                    var srcRow = ((y * stepY) % height) * width;
                    var dstRow = y * size;
                    var x = 0;
                    while (x < size)
                    {
                        var copy = Math.Min(width, size - x);
                        srcPixels.Slice(srcRow, copy).CopyTo(dstPixels.Slice(dstRow + x, copy));
                        x += copy;
                    }
                }
                return;
            }

            for (var y = 0; y < size; y++)
            {
                var srcRow = ((y * stepY) % height) * width;
                var dstRow = y * size;
                for (var x = 0; x < size; x++)
                    dstPixels[dstRow + x] = srcPixels[srcRow + (x * stepX) % width];
            }
        }

        /// <summary>
        /// Blends the overlay into the merged texture through the rotated alpha map (alpha 255 leaves base, 0 shows overlay).
        /// </summary>
        internal static void MergeOverlay(byte[] merged, int size, (byte[] rgba, int width, int height) alpha, int rotation, (byte[] rgba, int width, int height, float tiling) overlay, bool rescale2005 = false)
        {
            var tiling = Math.Max((int)overlay.tiling, 1);
            var stepX = rescale2005 ? Math.Max(1, tiling * overlay.width / size) : 1;
            var stepY = rescale2005 ? Math.Max(1, tiling * overlay.height / size) : 1;
            var alphaRgba = alpha.rgba;
            var alphaW = alpha.width;
            var alphaH = alpha.height;
            var overlayRgba = overlay.rgba;
            var overlayW = overlay.width;
            var overlayH = overlay.height;
            var colStride = rotation switch
            {
                0 => 1,
                1 => alphaW,
                2 => -1,
                _ => -alphaW
            };

            // Fast path when size >= alphaW and both are powers of two: each alpha texel spans a contiguous run of pixels.
            if (size >= alphaW && BitOperations.IsPow2(size) && BitOperations.IsPow2(alphaW) && BitOperations.IsPow2(overlayW))
            {
                var run = size / alphaW;
                var overlayMaskX = overlayW - 1;
                var alphaShiftY = BitOperations.Log2((uint)size) - BitOperations.Log2((uint)alphaH);
                var pow2H = size >= alphaH && BitOperations.IsPow2(alphaH);

                for (var y = 0; y < size; y++)
                {
                    var alphaY = pow2H ? (y >> alphaShiftY) : (y * alphaH / size);
                    var rowBase = rotation switch
                    {
                        0 => alphaY * alphaW,
                        1 => alphaW - 1 - alphaY,
                        2 => alphaW * alphaH - 1 - alphaY * alphaW,
                        _ => (alphaH - 1) * alphaW + alphaY
                    };
                    var sourceRow = ((y * stepY) % overlayH) * overlayW;
                    var dstRow = y * size;
                    var alphaIdx = rowBase;

                    for (var ax = 0; ax < alphaW; ax++, alphaIdx += colStride)
                    {
                        var a = alphaRgba[alphaIdx * 4 + 3];
                        if (a == 255)
                            continue;

                        var xStart = ax * run;
                        var xEnd = xStart + run;
                        if (a == 0)
                        {
                            for (var x = xStart; x < xEnd; x++)
                            {
                                var source = (sourceRow + ((x * stepX) & overlayMaskX)) * 4;
                                var target = (dstRow + x) * 4;
                                merged[target] = overlayRgba[source];
                                merged[target + 1] = overlayRgba[source + 1];
                                merged[target + 2] = overlayRgba[source + 2];
                            }
                        }
                        else
                        {
                            var weight = a > 128 ? a + 1 : a;
                            var invWeight = 256 - weight;
                            for (var x = xStart; x < xEnd; x++)
                            {
                                var source = (sourceRow + ((x * stepX) & overlayMaskX)) * 4;
                                var target = (dstRow + x) * 4;
                                merged[target] = (byte)((overlayRgba[source] * invWeight + merged[target] * weight) >> 8);
                                merged[target + 1] = (byte)((overlayRgba[source + 1] * invWeight + merged[target + 1] * weight) >> 8);
                                merged[target + 2] = (byte)((overlayRgba[source + 2] * invWeight + merged[target + 2] * weight) >> 8);
                            }
                        }
                    }
                }
                return;
            }

            for (var y = 0; y < size; y++)
            {
                var alphaY = y * alphaH / size;
                var rowBase = rotation switch
                {
                    0 => alphaY * alphaW,
                    1 => alphaW - 1 - alphaY,
                    2 => alphaW * alphaH - 1 - alphaY * alphaW,
                    _ => (alphaH - 1) * alphaW + alphaY
                };
                var sourceRow = ((y * stepY) % overlayH) * overlayW;
                var dstRow = y * size;
                for (var x = 0; x < size; x++)
                {
                    var a = alphaRgba[(rowBase + (x * alphaW / size) * colStride) * 4 + 3];
                    if (a == 255)
                        continue;

                    var weight = a > 128 ? a + 1 : a;
                    var invWeight = 256 - weight;
                    var source = (sourceRow + (x * stepX) % overlayW) * 4;
                    var target = (dstRow + x) * 4;
                    merged[target] = (byte)((overlayRgba[source] * invWeight + merged[target] * weight) >> 8);
                    merged[target + 1] = (byte)((overlayRgba[source + 1] * invWeight + merged[target + 1] * weight) >> 8);
                    merged[target + 2] = (byte)((overlayRgba[source + 2] * invWeight + merged[target + 2] * weight) >> 8);
                }
            }
        }
        /// <summary>
        /// The block lies <paramref name="dx"/> and <paramref name="dy"/> blocks from the viewer's: its level of detail by the ring it is in
        /// (the viewer's block and its neighbours full, then 4x4, 2x2 and one cell) and the sides where its edge stitches to a finer block.
        /// </summary>
        public static (int lodDiv, BlockSides stitch) GetLod(int dx, int dy)
        {
            var ring = Math.Max(Math.Abs(dx), Math.Abs(dy));
            int lodDiv, band;
            if (ring <= 1)
                (lodDiv, band) = (1, 1);
            else if (ring == 2)
                (lodDiv, band) = (2, 2);
            else if (ring <= 4)
                (lodDiv, band) = (4, 4);
            else
                return (8, BlockSides.None);

            // The band is the one ring where the detail halves, so rings 3 and 5 and beyond never stitch.
            var stitch = BlockSides.None;
            if (dx == band)
                stitch |= BlockSides.East;
            else if (dx == -band)
                stitch |= BlockSides.West;
            if (dy == band)
                stitch |= BlockSides.North;
            else if (dy == -band)
                stitch |= BlockSides.South;
            return (lodDiv, stitch);
        }

        /// <summary>
        /// The terrain of a landblock, at 8, 4, 2 or 1 cells a side for a <paramref name="lodDiv"/> of 1, 2, 4 or 8, sampling the 9x9 terrain
        /// grid at every lodDiv-th vertex as the retail client does.
        /// </summary>
        public TerrainBlock Build(int blockX, int blockY, int lodDiv = 1, BlockSides stitch = BlockSides.None)
        {
            var landblock = DatManager.CellDat.ReadFromDat<CellLandblock>((uint)(blockX << 24 | blockY << 16 | 0xFFFF));
            var heights = region.LandDefs.LandHeightTable;

            var side = BlockSide / lodDiv;
            var vertexSide = side + 1;
            var cellLength = BlockLength / side;

            // Emit landblock-local coordinates [0..192] so GPU vertices never lose float32 precision at large Dereth world coordinates.
            var positions = new Vector3[vertexSide * vertexSide];
            for (var x = 0; x < vertexSide; x++)
                for (var y = 0; y < vertexSide; y++)
                    positions[x * vertexSide + y] = new Vector3(x * cellLength, y * cellLength, heights[landblock.Height[(x * VertexDim + y) * lodDiv]]);

            if (stitch != BlockSides.None && side > 1 && side < BlockSide)
                Stitch(positions, landblock, side, stitch);

            // The two triangles of every cell, as corners (SW 0, SE 1, NE 2, NW 3) of the cell, and where the corners are in the 9x9 terrain grid.
            var cells = new (int[] corners, int[] words, int[][] triangles)[side * side];
            for (var x = 0; x < side; x++)
                for (var y = 0; y < side; y++)
                {
                    var corners = new[] { x * vertexSide + y, (x + 1) * vertexSide + y, (x + 1) * vertexSide + y + 1, x * vertexSide + y + 1 };
                    var words = new[] { (x * VertexDim + y) * lodDiv, ((x + 1) * VertexDim + y) * lodDiv, ((x + 1) * VertexDim + y + 1) * lodDiv, (x * VertexDim + y + 1) * lodDiv };
                    var triangles = IsSwToNeCut(blockX * BlockSide + x, blockY * BlockSide + y)
                        ? new[] { new[] { 0, 1, 2 }, new[] { 0, 2, 3 } }
                        : new[] { new[] { 0, 1, 3 }, new[] { 2, 3, 1 } };
                    cells[x * side + y] = (corners, words, triangles);
                }

            // The retail vertex normal: the sum of the plane normals of the polygons around it, normalized, so every polygon counts the same.
            // Only this landblock's polygons are counted, so a vertex on the border is lit from one side.
            var normals = new Vector3[positions.Length];
            foreach (var (corners, _, triangles) in cells)
                foreach (var triangle in triangles)
                {
                    var p0 = positions[corners[triangle[0]]];
                    var normal = Vector3.Normalize(Vector3.Cross(positions[corners[triangle[1]]] - p0, positions[corners[triangle[2]]] - p0));
                    foreach (var corner in triangle)
                        normals[corners[corner]] += normal;
                }
            for (var i = 0; i < normals.Length; i++)
                normals[i] = normals[i].Length() < 0.0002f ? Vector3.UnitZ : Vector3.Normalize(normals[i]);

            var vertices = new List<float>(side * side * 6 * TerrainBlock.FloatsPerVertex);
            var surfaceSet = new HashSet<int>();
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);

            foreach (var (corners, words, triangles) in cells)
            {
                var surface = GetSurface(landblock, words, lodDiv);
                surfaceSet.Add(surface.Index);
                foreach (var triangle in triangles)
                    AddTriangle(vertices, positions, normals, corners, surface, triangle[0], triangle[1], triangle[2]);
            }

            foreach (var p in positions)
            {
                var shifted = new Vector3(p.X, p.Y, p.Z - 0.01f);
                min = Vector3.Min(min, shifted);
                max = Vector3.Max(max, shifted);
            }

            return new TerrainBlock { BlockX = blockX, BlockY = blockY, LodDiv = lodDiv, Vertices = vertices.ToArray(), Surfaces = surfaceSet.ToArray(), Min = min, Max = max };
        }

        /// <summary>
        /// The retail transition adjustment of a coarse block, so that its edges meet its neighbours': an edge toward a coarser block runs
        /// straight between every other vertex, and for a block of 4x4 cells the edge toward the viewer's full-detail ring is pulled down
        /// to hide the crack behind the nearer block (matching the retail client).
        /// </summary>
        private void Stitch(Vector3[] positions, CellLandblock landblock, int side, BlockSides stitch)
        {
            var vertexSide = side + 1;
            var heights = region.LandDefs.LandHeightTable;

            for (var n = 1; n < side; n += 2)
            {
                if (stitch.HasFlag(BlockSides.North))
                    positions[n * vertexSide + side].Z = (positions[(n - 1) * vertexSide + side].Z + positions[(n + 1) * vertexSide + side].Z) / 2;
                if (stitch.HasFlag(BlockSides.South))
                    positions[n * vertexSide].Z = (positions[(n - 1) * vertexSide].Z + positions[(n + 1) * vertexSide].Z) / 2;
                if (stitch.HasFlag(BlockSides.West))
                    positions[n].Z = (positions[n - 1].Z + positions[n + 1].Z) / 2;
                if (stitch.HasFlag(BlockSides.East))
                    positions[side * vertexSide + n].Z = (positions[side * vertexSide + n - 1].Z + positions[side * vertexSide + n + 1].Z) / 2;
            }

            if (side != 4 || stitch != BlockSides.North && stitch != BlockSides.South && stitch != BlockSides.East && stitch != BlockSides.West)
                return;

            float Height(int a, int b) => heights[landblock.Height[a * VertexDim + b]];

            foreach (var n in new[] { 1, 3 })
            {
                var g = 2 * n;
                int vertex;
                Func<int, float> sample;
                switch (stitch)
                {
                    case BlockSides.North:
                        (vertex, sample) = (n * vertexSide, k => Height(k, 0));
                        break;
                    case BlockSides.South:
                        (vertex, sample) = (n * vertexSide + 4, k => Height(k, 8));
                        break;
                    case BlockSides.East:
                        (vertex, sample) = (n, k => Height(0, k));
                        break;
                    default:
                        (vertex, sample) = (4 * vertexSide + n, k => Height(8, k));
                        break;
                }
                var low = 2 * sample(g - 1) - sample(g - 2);
                var high = 2 * sample(g + 1) - sample(g + 2);
                positions[vertex].Z = Math.Min(positions[vertex].Z, Math.Min(low, high));
            }
        }
        /// <summary>
        /// The height of the ground at a point of a landblock (x and y in metres from its south-west corner), on the triangle the point is in.
        /// </summary>
        public float GetGroundHeight(int blockX, int blockY, float x, float y)
        {
            return GetGround(blockX, blockY, x, y, out _);
        }

        /// <summary>
        /// The ground height at a point of a landblock and the unit normal (pointing up) of the triangle the point is in.
        /// </summary>
        public float GetGround(int blockX, int blockY, float x, float y, out Vector3 normal)
        {
            var cellX = Math.Min((int)(x / CellLength), BlockSide - 1);
            var cellY = Math.Min((int)(y / CellLength), BlockSide - 1);
            var u = x / CellLength - cellX;
            var v = y / CellLength - cellY;

            var globalX = blockX * BlockSide + cellX;
            var globalY = blockY * BlockSide + cellY;
            float sw = GetHeight(globalX, globalY), se = GetHeight(globalX + 1, globalY), ne = GetHeight(globalX + 1, globalY + 1), nw = GetHeight(globalX, globalY + 1);

            var cell = CellLength;
            Vector3 a, b, c;
            float height;
            if (IsSwToNeCut(globalX, globalY))
            {
                if (u >= v)
                {
                    (a, b, c) = (new Vector3(0, 0, sw), new Vector3(cell, 0, se), new Vector3(cell, cell, ne));
                    height = sw + u * (se - sw) + v * (ne - se);
                }
                else
                {
                    (a, b, c) = (new Vector3(0, 0, sw), new Vector3(cell, cell, ne), new Vector3(0, cell, nw));
                    height = sw + u * (ne - nw) + v * (nw - sw);
                }
            }
            else if (u + v <= 1)
            {
                (a, b, c) = (new Vector3(0, 0, sw), new Vector3(cell, 0, se), new Vector3(0, cell, nw));
                height = sw + u * (se - sw) + v * (nw - sw);
            }
            else
            {
                (a, b, c) = (new Vector3(cell, cell, ne), new Vector3(0, cell, nw), new Vector3(cell, 0, se));
                height = ne + (1 - u) * (nw - ne) + (1 - v) * (se - ne);
            }

            normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            if (normal.Z < 0)
                normal = -normal;
            return height;
        }

        /// <summary>
        /// The height of a vertex by its coordinates in the whole world grid, which has 8 vertices per landblock and one more at the far edge.
        /// </summary>
        private float GetHeight(int globalX, int globalY)
        {
            globalX = Math.Clamp(globalX, 0, 255 * BlockSide);
            globalY = Math.Clamp(globalY, 0, 255 * BlockSide);

            var blockX = Math.Min(globalX / BlockSide, 254);
            var blockY = Math.Min(globalY / BlockSide, 254);
            var landblock = DatManager.CellDat.ReadFromDat<CellLandblock>((uint)(blockX << 24 | blockY << 16 | 0xFFFF));
            return region.LandDefs.LandHeightTable[landblock.Height[(globalX - blockX * BlockSide) * VertexDim + globalY - blockY * BlockSide]];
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

        /// <summary>
        /// A cell's surface depends only on the terrain types and roads of its four corners, packed as the retail client's "palette code".
        /// </summary>
        private CellSurface GetSurface(CellLandblock landblock, int[] words, int lodDiv)
        {
            uint terrainBits = 0;
            uint roadBits = 0;
            for (var i = 0; i < 4; i++)
            {
                var terrain = landblock.Terrain[words[i]];
                terrainBits |= (uint)CellLandblock.GetType(terrain) << (15 - 5 * i);
                roadBits |= (uint)CellLandblock.GetRoad(terrain) << (26 - 2 * i);
            }

            // The client's palette code carries the texture level of detail: 1 for the full cells, 4 for every coarser block.
            var coarse = lodDiv > 1;
            var pcode = (coarse ? 4u : 1u) << 28 | roadBits | terrainBits;
            lock (cacheLock)
            {
                if (surfaces.TryGetValue(pcode, out var existing))
                    return existing;
            }

            var built = BuildSurface(pcode);
            built.Coarse = coarse;
            lock (cacheLock)
            {
                if (surfaces.TryGetValue(pcode, out var existing))
                    return existing;

                var list = coarse ? coarseSurfaces : fullSurfaces;
                built.Index = list.Count;
                list.Add(built);
                surfaces[pcode] = built;
                return built;
            }
        }
        private CellSurface BuildSurface(uint pcode)
        {
            var surface = new CellSurface();

            var terrain = GetTerrainTextures(pcode, out var tcodes);

            var allRoad = false;
            var rcodes = GetRoadCodes(pcode, ref allRoad);
            var roadTexture = GetTerrainTex(RoadType);

            if (allRoad)
            {
                surface.Base = GetColorLayer(roadTexture);
                return surface;
            }

            surface.Base = GetColorLayer(terrain[0]);

            for (var i = 0; i < Overlays && tcodes[i] != 0; i++)
            {
                var alpha = FindTerrainAlpha(pcode, tcodes[i], out var rotation);
                if (alpha == null)
                    continue;

                surface.Overlays[i] = GetColorLayer(terrain[i + 1]);
                surface.OverlayAlphas[i] = GetAlphaLayer(alpha.TexGID);
                surface.OverlayRotations[i] = rotation;
            }

            for (var i = 0; i < RoadAlphas && rcodes[i] != 0; i++)
            {
                var alpha = FindRoadAlpha(pcode, rcodes[i], out var rotation);
                if (alpha == null)
                    continue;

                surface.Road = GetColorLayer(roadTexture);
                surface.RoadAlphas[i] = GetAlphaLayer(alpha.RoadTexGID);
                surface.RoadRotations[i] = rotation;
            }

            return surface;
        }

        private TerrainTex GetTerrainTex(uint type) => terrainTextures.TryGetValue(type, out var texture) ? texture : texMerge.TerrainDesc[0].TerrainTex;

        /// <summary>
        /// The textures for the four corner types of a cell, SW SE NE NW, with the corners each overlay covers as a bit mask (SW 1, SE 2, NE 4, NW 8).
        /// </summary>
        private TerrainTex[] GetTerrainTextures(uint pcode, out uint[] tcodes)
        {
            tcodes = new uint[3];
            var types = new uint[] { pcode >> 15 & 0x1F, pcode >> 10 & 0x1F, pcode >> 5 & 0x1F, pcode & 0x1F };

            for (var i = 0; i < 4; i++)
                for (var j = i + 1; j < 4; j++)
                    if (types[i] == types[j])
                        return GetSharedTerrainTextures(types, tcodes, i);

            // Four different types: each of the other three corners is an overlay.
            for (var i = 0; i < 3; i++)
                tcodes[i] = 1u << (i + 1);
            return new[] { GetTerrainTex(types[0]), GetTerrainTex(types[1]), GetTerrainTex(types[2]), GetTerrainTex(types[3]) };
        }

        private TerrainTex[] GetSharedTerrainTextures(uint[] types, uint[] tcodes, int first)
        {
            var result = new TerrainTex[3];
            var baseType = types[first];
            uint secondType = 0;

            result[0] = GetTerrainTex(baseType);

            for (var k = 0; k < 4; k++)
            {
                if (types[k] == baseType)
                    continue;

                if (tcodes[0] == 0)
                {
                    tcodes[0] = 1u << k;
                    secondType = types[k];
                    result[1] = GetTerrainTex(secondType);
                }
                else
                {
                    if (secondType == types[k] && tcodes[0] == 1u << (k - 1))
                        tcodes[0] += 1u << k;
                    else
                    {
                        result[2] = GetTerrainTex(types[k]);
                        tcodes[1] = 1u << k;
                    }
                    break;
                }
            }
            return result;
        }

        private static uint[] GetRoadCodes(uint pcode, ref bool allRoad)
        {
            var rcodes = new uint[2];

            uint mask = 0;
            if ((pcode & 0xC000000) != 0)
                mask = 1;
            if ((pcode & 0x3000000) != 0)
                mask |= 2;
            if ((pcode & 0xC00000) != 0)
                mask |= 4;
            if ((pcode & 0x300000) != 0)
                mask |= 8;

            switch (mask)
            {
                case 0xF:
                    allRoad = true;
                    break;
                case 0xE:
                    rcodes[0] = 6;
                    rcodes[1] = 12;
                    break;
                case 0xD:
                    rcodes[0] = 9;
                    rcodes[1] = 12;
                    break;
                case 0xB:
                    rcodes[0] = 9;
                    rcodes[1] = 3;
                    break;
                case 0x7:
                    rcodes[0] = 3;
                    rcodes[1] = 6;
                    break;
                case 0x0:
                    break;
                default:
                    rcodes[0] = mask;
                    break;
            }
            return rcodes;
        }

        /// <summary>
        /// The retail client picks one of the alpha maps with a hash of the cell's palette code.
        /// </summary>
        private static int PickVariant(uint pcode, int count)
        {
            unchecked
            {
                var variant = (int)Math.Floor((uint)(1379576222u * pcode - 1372186442u) * 2.3283064e-10 * count);
                return variant >= count ? 0 : variant;
            }
        }

        private TerrainAlphaMap FindTerrainAlpha(uint pcode, uint tcode, out int rotation)
        {
            // Overlays on a single corner use the corner maps, on two corners the side maps.
            var maps = tcode == 1 || tcode == 2 || tcode == 4 || tcode == 8 ? texMerge.CornerTerrainMaps : texMerge.SideTerrainMaps;
            var alpha = maps[PickVariant(pcode, maps.Count)];

            rotation = 0;
            var code = alpha.TCode;
            while (code != tcode)
            {
                code *= 2;
                if (code >= 16)
                    code -= 15;
                if (++rotation >= 4)
                    return null;
            }
            return alpha;
        }

        private RoadAlphaMap FindRoadAlpha(uint pcode, uint rcode, out int rotation)
        {
            rotation = 0;
            var count = texMerge.RoadMaps.Count;
            if (count == 0)
                return null;

            var start = PickVariant(pcode, count);
            for (var i = 0; i < count; i++)
            {
                var alpha = texMerge.RoadMaps[(i + start) % count];
                var code = alpha.RCode;
                for (var j = 0; j < 4; j++)
                {
                    if (code == rcode)
                    {
                        rotation = j;
                        return alpha;
                    }
                    code *= 2;
                    if (code >= 16)
                        code -= 15;
                }
            }
            return null;
        }

        private int GetColorLayer(TerrainTex tex)
        {
            lock (cacheLock)
                if (colorLayers.TryGetValue(tex.TexGID, out var existing))
                    return existing;

            var texture = ReadTexture(tex.TexGID);
            var rgba = TextureDecoder.ToRgba(texture);
            lock (cacheLock)
            {
                if (colorLayers.TryGetValue(tex.TexGID, out var existing))
                    return existing;

                var layer = colors.Count;
                colors.Add((rgba, texture.Width, texture.Height, tex.TexTiling));
                colorLayers[tex.TexGID] = layer;
                return layer;
            }
        }

        private int GetAlphaLayer(uint textureId)
        {
            lock (cacheLock)
                if (alphaLayers.TryGetValue(textureId, out var existing))
                    return existing;

            var texture = ReadTexture(textureId);
            var rgba = TextureDecoder.ToRgba(texture);
            lock (cacheLock)
            {
                if (alphaLayers.TryGetValue(textureId, out var existing))
                    return existing;

                var layer = alphas.Count;
                alphas.Add((rgba, texture.Width, texture.Height));
                alphaLayers[textureId] = layer;
                return layer;
            }
        }

        /// <summary>
        /// A surface texture lists the same image at several resolutions; the high-resolution dat has priority, as in the retail client.
        /// </summary>
        public static Texture ReadTexture(uint id)
        {
            if (id >> 24 != 0x05)
                return DatManager.PortalDat.ReadFromDatUncached<Texture>(id);

            foreach (var textureId in DatManager.PortalDat.ReadFromDat<SurfaceTexture>(id).Textures)
            {
                if (DatManager.HighResDat != null && DatManager.HighResDat.AllFiles.ContainsKey(textureId))
                    return DatManager.HighResDat.ReadFromDatUncached<Texture>(textureId);
                if (DatManager.PortalDat.AllFiles.ContainsKey(textureId))
                    return DatManager.PortalDat.ReadFromDatUncached<Texture>(textureId);
            }
            throw new InvalidOperationException($"Surface texture {id:X8} has no texture in the dats.");
        }

        private static void AddTriangle(List<float> vertices, Vector3[] positions, Vector3[] normals, int[] corners, CellSurface surface, int a, int b, int c)
        {
            AddVertex(vertices, positions, normals, corners, surface, a);
            AddVertex(vertices, positions, normals, corners, surface, b);
            AddVertex(vertices, positions, normals, corners, surface, c);
        }

        private static void AddVertex(List<float> vertices, Vector3[] positions, Vector3[] normals, int[] corners, CellSurface surface, int corner)
        {
            var p = positions[corners[corner]];
            var n = normals[corners[corner]];
            var uv = CornerUvs[corner];

            // Retail lowers drawn terrain vertices by 0.01 m (keeping true Z for placement/physics) to prevent z-fighting with ground objects.
            vertices.Add(p.X);
            vertices.Add(p.Y);
            vertices.Add(p.Z - 0.01f);
            vertices.Add(n.X);
            vertices.Add(n.Y);
            vertices.Add(n.Z);
            vertices.Add(uv.X);
            vertices.Add(uv.Y);
            vertices.Add(surface.Index);
        }    }
}
