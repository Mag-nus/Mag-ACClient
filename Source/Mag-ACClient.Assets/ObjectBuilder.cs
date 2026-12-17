using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// A material of the static objects: the texels of its surface (RGBA) and how it is blended.
    /// </summary>
    public sealed class ObjectSurface
    {
        public uint Id;
        public byte[] Rgba;
        public int Width;
        public int Height;

        /// <summary>
        /// 1 is opaque, from the surface's translucency.
        /// </summary>
        public float Alpha = 1f;

        /// <summary>
        /// The texture's own alpha cuts out the shape (the retail clip map surfaces).
        /// </summary>
        public bool Clip;
        public bool Additive;
        public bool Luminous;
    }

    /// <summary>
    /// The triangles of one surface in a landblock's static objects, in world space: x y z, normal, uv (8 floats per vertex).
    /// </summary>
    public sealed class ObjectDraw
    {
        public const int FloatsPerVertex = 8;

        public ObjectSurface Surface;
        public float[] Vertices;
        public int VertexCount => Vertices.Length / FloatsPerVertex;
    }

    /// <summary>
    /// Builds the static objects of a landblock (the placed objects and the buildings of its landblock info) from the dats: each setup's parts
    /// are posed in the setup's default placement, each part's polygons are triangulated, and everything is transformed to world space and grouped by surface.
    /// </summary>
    public sealed class ObjectBuilder
    {
        private const uint DefaultPlacement = 0x65;

        private readonly Dictionary<uint, Dictionary<uint, List<float>>> gfxMeshes = new Dictionary<uint, Dictionary<uint, List<float>>>();
        private readonly Dictionary<uint, ObjectSurface> surfaces = new Dictionary<uint, ObjectSurface>();

        /// <summary>
        /// The objects and buildings of a landblock, or nothing if it has no landblock info.
        /// </summary>
        public List<ObjectDraw> Build(int blockX, int blockY)
        {
            var infoId = (uint)(blockX << 24 | blockY << 16 | 0xFFFE);
            var draws = new List<ObjectDraw>();
            if (!DatManager.CellDat.AllFiles.ContainsKey(infoId))
                return draws;

            var info = DatManager.CellDat.ReadFromDat<LandblockInfo>(infoId);
            var groups = new Dictionary<uint, List<float>>();
            var origin = new Vector3(blockX * 192f, blockY * 192f, 0f);
            foreach (var stab in info.Objects)
                AddObject(groups, stab.Id, stab.Frame, origin);

            foreach (var building in info.Buildings)
                AddObject(groups, building.ModelId, building.Frame, origin);

            foreach (var (surfaceId, vertices) in groups)
                draws.Add(new ObjectDraw { Surface = GetSurface(surfaceId), Vertices = vertices.ToArray() });

            return draws;
        }

        private void AddObject(Dictionary<uint, List<float>> groups, uint modelId, Frame frame, Vector3 blockOrigin)
        {
            var parts = GetParts(modelId);
            foreach (var (gfxId, partOrigin, partOrientation, scale) in parts)
            {
                foreach (var (surfaceId, local) in GetGfxMesh(gfxId))
                {
                    if (!groups.TryGetValue(surfaceId, out var list))
                        groups[surfaceId] = list = new List<float>();

                    for (var i = 0; i < local.Count; i += ObjectDraw.FloatsPerVertex)
                    {
                        var p = new Vector3(local[i], local[i + 1], local[i + 2]) * scale;
                        var n = new Vector3(local[i + 3], local[i + 4], local[i + 5]);
                        p = Vector3.Transform(p, partOrientation) + partOrigin;
                        n = Vector3.Transform(n, partOrientation);
                        p = Vector3.Transform(p, frame.Orientation) + frame.Origin + blockOrigin;
                        n = Vector3.Transform(n, frame.Orientation);
                        list.AddRange([p.X, p.Y, p.Z, n.X, n.Y, n.Z, local[i + 6], local[i + 7]]);
                    }
                }
            }
        }

        /// <summary>
        /// The parts of a model with their pose: a setup (0x02) lists its parts in the default placement, a bare graphics object (0x01) is its own part.
        /// </summary>
        private static List<(uint gfx, Vector3 origin, Quaternion orientation, Vector3 scale)> GetParts(uint modelId)
        {
            var parts = new List<(uint, Vector3, Quaternion, Vector3)>();
            if (modelId >> 24 == 0x01)
            {
                parts.Add((modelId, Vector3.Zero, Quaternion.Identity, Vector3.One));
                return parts;
            }

            if (modelId >> 24 != 0x02)
                return parts;

            var setup = DatManager.PortalDat.ReadFromDat<SetupModel>(modelId);
            setup.PlacementFrames.TryGetValue((int)DefaultPlacement, out var placement);
            for (var i = 0; i < setup.Parts.Count; i++)
            {
                var frame = placement != null && i < placement.AnimFrame.Frames.Count ? placement.AnimFrame.Frames[i] : null;
                var scale = i < setup.DefaultScale.Count ? setup.DefaultScale[i] : Vector3.One;
                parts.Add((setup.Parts[i], frame?.Origin ?? Vector3.Zero, frame?.Orientation ?? Quaternion.Identity, scale));
            }

            return parts;
        }

        /// <summary>
        /// The triangles of a graphics object by surface, in its own space; a polygon with a surface on its back also gives the reversed triangle with that surface.
        /// </summary>
        private Dictionary<uint, List<float>> GetGfxMesh(uint gfxId)
        {
            if (gfxMeshes.TryGetValue(gfxId, out var mesh))
                return mesh;

            mesh = new Dictionary<uint, List<float>>();
            gfxMeshes[gfxId] = mesh;
            if (!DatManager.PortalDat.AllFiles.ContainsKey(gfxId))
                return mesh;

            var gfx = DatManager.PortalDat.ReadFromDat<GfxObj>(gfxId);
            foreach (var polygon in gfx.Polygons.Values)
            {
                AddPolygon(mesh, gfx, polygon, polygon.PosSurface, polygon.PosUVIndices, false);
                if (polygon.NegSurface >= 0 && polygon.SidesType != CullMode.None)
                    AddPolygon(mesh, gfx, polygon, polygon.NegSurface, polygon.NegUVIndices, true);
            }

            return mesh;
        }

        private static void AddPolygon(Dictionary<uint, List<float>> mesh, GfxObj gfx, Polygon polygon, short surfaceIndex, List<byte> uvIndices, bool back)
        {
            if (surfaceIndex < 0 || surfaceIndex >= gfx.Surfaces.Count || polygon.VertexIds.Count < 3)
                return;

            var surfaceId = gfx.Surfaces[surfaceIndex];
            if (!mesh.TryGetValue(surfaceId, out var list))
                mesh[surfaceId] = list = new List<float>();

            void Add(int corner)
            {
                var vertex = gfx.VertexArray.Vertices[(ushort)polygon.VertexIds[corner]];
                var uv = vertex.UVs.Count > 0 ? vertex.UVs[Math.Min(corner < uvIndices.Count ? uvIndices[corner] : 0, vertex.UVs.Count - 1)] : null;
                var normal = back ? -vertex.Normal : vertex.Normal;
                list.AddRange([vertex.Origin.X, vertex.Origin.Y, vertex.Origin.Z, normal.X, normal.Y, normal.Z, uv?.U ?? 0f, uv?.V ?? 0f]);
            }

            // The retail polygons run clockwise seen from the front, the opposite of the right-handed world: the fan is reversed for the front side.
            var count = polygon.VertexIds.Count;
            for (var i = 1; i < count - 1; i++)
            {
                if (back)
                {
                    Add(0);
                    Add(i);
                    Add(i + 1);
                }
                else
                {
                    Add(0);
                    Add(i + 1);
                    Add(i);
                }
            }
        }

        private ObjectSurface GetSurface(uint surfaceId)
        {
            if (surfaces.TryGetValue(surfaceId, out var result))
                return result;

            var surface = DatManager.PortalDat.ReadFromDat<Surface>(surfaceId);
            result = new ObjectSurface { Id = surfaceId, Alpha = 1f - Math.Clamp(surface.Translucency, 0f, 1f) };
            if (surface.Type.HasFlag(SurfaceType.Base1Image) || surface.Type.HasFlag(SurfaceType.Base1ClipMap))
            {
                var texture = TerrainBuilder.ReadTexture(surface.OrigTextureId);
                result.Rgba = TextureDecoder.ToRgba(texture, surface.OrigPaletteId != 0 ? surface.OrigPaletteId : null);
                result.Width = texture.Width;
                result.Height = texture.Height;
                result.Clip = surface.Type.HasFlag(SurfaceType.Base1ClipMap);
            }
            else
            {
                var c = surface.ColorValue;
                result.Rgba = [(byte)(c >> 16), (byte)(c >> 8), (byte)c, 255];
                result.Width = result.Height = 1;
            }

            result.Additive = surface.Type.HasFlag(SurfaceType.Additive);
            result.Luminous = surface.Type.HasFlag(SurfaceType.Luminous);
            surfaces[surfaceId] = result;
            return result;
        }
    }
}
