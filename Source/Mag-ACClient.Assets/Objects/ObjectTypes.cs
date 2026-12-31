using System.Collections.Generic;
using System.Numerics;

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
        /// The retail surface flags (used to choose alpha test and blend factors as D3DPolyRender::SetSurface does).
        /// </summary>
        public SurfaceType Flags;

        /// <summary>
        /// True for paletted textures (P8/INDEX16), which retail alpha-tests at 100/255 instead of 200/255.
        /// </summary>
        public bool Paletted;

        /// <summary>
        /// True for DXT textures, which retail gives fewer mip levels.
        /// </summary>
        public bool Compressed;

        /// <summary>
        /// The material's emissive and diffuse factors (the retail surface's luminosity and diffuse values).
        /// </summary>
        public float Emissive;
        public float Diffuse = 1f;
        public string Description;
    }

    /// <summary>
    /// A static point light attached to a placed SetupModel (e.g. a torch, brazier, or wall sconce).
    /// </summary>
    public readonly record struct PointLight
    {
        public Vector3 Position { get; init; }
        public Vector3 Color { get; init; }
        public float Intensity { get; init; }
        public float Falloff { get; init; }
        /// <summary>The object whose scripts turn the light on and off, or null.</summary>
        public AnimatedObject Owner { get; init; }
    }

    /// <summary>
    /// One level of a retail GfxObjDegradeInfo chain: distance thresholds, billboarding mode (1..5), and the GfxObj id (0 = draw nothing).
    /// </summary>
    public readonly struct DegradeBand
    {
        public uint GfxId { get; init; }
        public int Mode { get; init; }
        public float MinDist { get; init; }
        public float IdealDist { get; init; }
        public float MaxDist { get; init; }
    }

    /// <summary>
    /// A placed part whose GfxObj has a multi-level DIDDegrade chain or billboard mode (2..5), evaluated per frame against the camera.
    /// </summary>
    public sealed class DynamicObject
    {
        public Vector3 WorldOrigin;
        public int BlockX;
        public int BlockY;
        public Vector3 LocalOrigin;
        public bool HasLocalOrigin;
        public Quaternion WorldOrientation;
        public Vector3 Scale;
        public bool Indoor;
        public bool IsBuilding;
        public DegradeBand[] Bands;

        /// <summary>
        /// From the part's origin to the origin of the whole object, and to the part's sort centre.
        /// </summary>
        public Vector3 ObjectOffset;
        public Vector3 SortCenterOffset;

        /// <summary>
        /// The cell of the whole object, and the others it reaches.
        /// They decide when it is drawn.
        /// </summary>
        public uint CellId;
        public uint[] ShadowCellIds;
    }

    /// <summary>
    /// The triangles of one surface in a landblock's static objects, in world space: x y z, normal, uv (8 floats per vertex).
    /// </summary>
    public sealed class ObjectDraw
    {
        public const int FloatsPerVertex = 8;

        public ObjectSurface Surface;
        public float[] Vertices;

        /// <summary>
        /// True for EnvCell geometry and static objects inside EnvCells, which retail lights with point lights and no sun (useSunlightSet(0)).
        /// </summary>
        public bool Indoor;

        /// <summary>
        /// True for exterior building shells eligible for retail building detail texturing (TerrainDesc[1], 0x05001787).
        /// </summary>
        public bool IsBuilding;

        /// <summary>
        /// True for EnvCell wall/floor/ceiling geometry eligible for retail environment detail texturing (TerrainDesc[2], 0x05001787).
        /// </summary>
        public bool IsEnvCell;

        /// <summary>
        /// True when the polygon's Stippling bit (or SurfaceType.Stippled) enables tiled UV wrapping (D3DTADDRESS_WRAP); false uses CLAMP_TO_EDGE.
        /// </summary>
        public bool Tiled;

        /// <summary>
        /// Optional pre-baked per-vertex static point lighting (3 floats RGB per vertex, matching retail calc_point_light) for indoor EnvCell meshes.
        /// </summary>
        public float[] BakedLights;

        public int VertexCount => Vertices.Length / FloatsPerVertex;
    }

    /// <summary>
    /// Self-contained, thread-safe build output for one landblock's outdoor static objects, dynamic billboards, lights, scripts, animated scenery, and building interiors.
    /// </summary>
    public sealed class BuiltObjectBlock
    {
        public int BlockX { get; init; }
        public int BlockY { get; init; }
        public List<ObjectDraw> Draws { get; init; }
        public List<DynamicObject> DynamicObjects { get; init; }

        /// <summary>
        /// The land cells of the buildings whose shell is in <see cref="Draws"/>.
        /// </summary>
        public List<uint> BuildingCells { get; init; }
        public List<PointLight> Lights { get; init; }
        public List<AnimatedObject> StaticAnimatedObjects { get; init; }
        public List<StaticScriptPlacement> StaticScripts { get; init; }
        public BlockBuildingScene Buildings { get; init; }
    }
}
