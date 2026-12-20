using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Silk.NET.OpenGL;

using ACE.Entity.Enum;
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

    /// <summary>
    /// Draws the static objects of the landblocks (placed objects and buildings): one vertex buffer per surface and landblock, lit per vertex like the ground
    /// and fogged the same way, opaque surfaces first and then the translucent ones.
    /// </summary>
    public sealed unsafe class ObjectLayer : IDisposable
    {
        private const string VertexShader = @"#version 330 core
layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec2 aUv;
layout(location = 3) in vec3 aBakedLight;
uniform mat4 uViewProj;
uniform mat4 uModel;
uniform vec3 uEye;
uniform vec3 uSunVector;
uniform vec3 uSunColor;
uniform vec3 uAmbient;
uniform vec2 uFogRange;
uniform vec2 uUvOffset;
uniform bool uForceFarDepth;
uniform bool uUseSun;
uniform bool uUseStaticLights;
uniform int uDynamicLightCount;
uniform int uLightCount;
uniform vec3 uLightPos[8];
uniform vec3 uLightColor[8];
uniform float uLightIntensity[8];
uniform float uLightFalloff[8];
out float vFog;
out vec3 vSun;
out vec3 vBakedLight;
out vec3 vDynLight;
out vec3 vAmbient;
out vec2 vUv;
void main()
{
    vec3 world = (uModel * vec4(aPosition, 1.0)).xyz;
    vec3 nraw = transpose(inverse(mat3(uModel))) * aNormal;
    float nlen = length(nraw);
    vec3 normal = nlen > 1e-6 ? nraw / nlen : vec3(0.0, 0.0, 1.0);
    vSun = uUseSun ? uSunColor * max(dot(normal, uSunVector), 0.0) : vec3(0.0);

    // Retail shared 8-light D3DLIGHT_POINT budget: baked EnvCells use dynamic slots only; unbaked indoor meshes also include static PVS lights up to 8 total.
    vDynLight = vec3(0.0);
    int hwLightCount = uUseStaticLights ? uLightCount : uDynamicLightCount;
    for (int i = 0; i < hwLightCount; i++)
    {
        vec3 delta = uLightPos[i] - world;
        float dist = length(delta);
        float range = uLightFalloff[i] * 1.5;
        if (dist < range)
        {
            float ndotl = dist > 0.001 ? max(dot(normal, delta / dist), 0.0) : 1.0;
            float atten = dist > 0.001 ? 1.0 / dist : 1.0;
            vDynLight += uLightColor[i] * (uLightIntensity[i] * atten * ndotl);
        }
    }

    vBakedLight = aBakedLight;
    vAmbient = uAmbient;
    vFog = uFogRange.y > 0.0 ? clamp((uFogRange.y - length(world - uEye)) / (uFogRange.y - uFogRange.x), 0.0, 1.0) : 1.0;
    vUv = aUv + uUvOffset;
    gl_Position = uViewProj * vec4(world, 1.0);
    if (uForceFarDepth)
        gl_Position.z = gl_Position.w * 0.999999;
}";

        private const string FragmentShader = @"#version 330 core
in float vFog;
in vec3 vSun;
in vec3 vBakedLight;
in vec3 vDynLight;
in vec3 vAmbient;
in vec2 vUv;
uniform sampler2D uTexture;
uniform sampler2D uDetail;
uniform float uDetailTiling;
uniform bool uDetailEnabled;
uniform vec3 uFogColor;
uniform float uAlpha;
uniform bool uClip;
uniform float uAlphaTestRef;
uniform bool uFogEnabled;
uniform float uEmissive;
uniform float uDiffuse;
out vec4 oColor;
void main()
{
    vec4 texel = texture(uTexture, vUv);
    if (uClip && texel.a < uAlphaTestRef)
        discard;
    // Retail fixed-function material: emissive + baked static lights + ambient + diffuse * (sun + hardware point lights).
    vec3 light = clamp(vec3(uEmissive) + vBakedLight + vAmbient + uDiffuse * (vSun + vDynLight), 0.0, 1.0);
    vec3 color = texel.rgb * light;
    if (uFogEnabled)
        color = mix(uFogColor, color, vFog);
    // Retail 2-pass Building/Environment detail (D3DBLEND_DESTCOLOR, D3DBLEND_INVSRCALPHA) runs with FFLighting and FFFogEnable active.
    if (uDetailEnabled)
    {
        vec4 detail = texture(uDetail, vUv * uDetailTiling);
        vec3 detailLit = detail.rgb * light;
        vec3 detailSrc = uFogEnabled ? mix(uFogColor, detailLit, vFog) : detailLit;
        color = clamp(color * (detailSrc + vec3(1.0 - detail.a)), 0.0, 1.0);
    }
    oColor = vec4(color, uAlpha * texel.a);
}";

        private sealed class Draw
        {
            public uint Vao;
            public uint Vbo;
            public int Count;
            public ObjectSurface Surface;
            public uint Texture;
            public SkyPiece Piece;
            public bool Indoor;
            public bool IsEnvCell;
            public bool BaseBlend;
            public BlendingFactor BaseSrc;
            public BlendingFactor BaseDst;
            public bool BaseAlphaTest;
            public bool BaseDepthWrite;
            public bool HasAdditive;
            public bool HasBakedLights;
            public bool UseDetail;
            public bool Tiled;
            public float AlphaTestRef;
        }

        private sealed class AnimatedPartEntry
        {
            public List<Draw> DefaultDraws;
            public DegradeBand[] Bands;
            public Dictionary<uint, List<Draw>> BandDraws;
        }

        private sealed class AnimatedEntry
        {
            public int Version;
            public bool IsLocalPlayer;
            public AnimatedPartEntry[] Parts;
        }

        private sealed class BlockBucket
        {
            public readonly List<Draw> Draws = new List<Draw>();
            public readonly List<Draw> OpaqueDraws = new List<Draw>();
            public readonly List<Draw> TranslucentDraws = new List<Draw>();
            public readonly List<DynamicObject> DynamicObjects = new List<DynamicObject>();
            public readonly List<PointLight> Lights = new List<PointLight>();
            public Vector3 Min = Vector3.Zero;
            public Vector3 Max = new Vector3(TerrainBuilder.BlockLength, TerrainBuilder.BlockLength, 256f);
        }

        private sealed class UploadedIndoorCell
        {
            public int RefCount;
            public bool PortalMeshesUploaded;
            public readonly List<Draw> Draws = new List<Draw>();
            public readonly List<Draw> OpaqueDraws = new List<Draw>();
            public readonly List<Draw> TranslucentDraws = new List<Draw>();
            public readonly List<DynamicObject> DynamicObjects = new List<DynamicObject>();
            public readonly List<PointLight> Lights = new List<PointLight>();
            public readonly Dictionary<int, (uint Vao, uint Vbo, int Count)> PortalMeshes = new Dictionary<int, (uint, uint, int)>();
        }

        private sealed class UploadedBlockBuildings
        {
            public BlockBuildingScene Scene;
            public readonly Dictionary<uint, UploadedIndoorCell> Cells = new Dictionary<uint, UploadedIndoorCell>();
            public readonly Dictionary<int, HashSet<uint>> BuildingCells = new Dictionary<int, HashSet<uint>>();
            public readonly List<(OutdoorBuildingPortal Portal, uint Vao, uint Vbo, int Count)> Portals = new List<(OutdoorBuildingPortal, uint, uint, int)>();
        }

        private const float ViewerLightFalloff = 10f;
        private const float ViewerLightIntensity = 2.25f;
        private const float ViewerLightHeight = 2f;
        private const int MaxDynamicLights = 8;
        private const int MaxShaderLights = 8;
        private const long TextureEvictDelayFrames = 180;
        private const int MaxTextureDeletesPerFrame = 8;

        private readonly GL gl;
        private readonly bool trilinear;
        private readonly uint program;
        private readonly int uViewProjLoc;
        private readonly int uModelLoc;
        private readonly int uEyeLoc;
        private readonly int uSunVectorLoc;
        private readonly int uSunColorLoc;
        private readonly int uAmbientLoc;
        private readonly int uFogRangeLoc;
        private readonly int uUvOffsetLoc;
        private readonly int uForceFarDepthLoc;
        private readonly int uUseSunLoc;
        private readonly int uUseStaticLightsLoc;
        private readonly int uDynamicLightCountLoc;
        private readonly int uLightCountLoc;
        private readonly int uTextureLoc;
        private readonly int uDetailLoc;
        private readonly int uDetailTilingLoc;
        private readonly int uDetailEnabledLoc;
        private readonly int uFogColorLoc;
        private readonly int uAlphaLoc;
        private readonly int uClipLoc;
        private readonly int uAlphaTestRefLoc;
        private readonly int uFogEnabledLoc;
        private readonly int uEmissiveLoc;
        private readonly int uDiffuseLoc;
        private readonly int[] uLightPosLoc = new int[MaxShaderLights];
        private readonly int[] uLightColorLoc = new int[MaxShaderLights];
        private readonly int[] uLightIntensityLoc = new int[MaxShaderLights];
        private readonly int[] uLightFalloffLoc = new int[MaxShaderLights];
        private uint detailTexture;
        private float detailTiling = 4f;
        private uint envDetailTexture;
        private float envDetailTiling = 4f;
        private uint boundDetailTexture;
        private float boundDetailTiling;

        public bool BuildingDetailEnabled { get; set; } = true;
        private readonly List<Draw> staticDraws = new List<Draw>();
        private readonly List<Draw> draws = new List<Draw>();
        private readonly Dictionary<uint, UploadedIndoorCell> indoorCellCache = new Dictionary<uint, UploadedIndoorCell>();
        private readonly Dictionary<uint, UploadedIndoorCell> uploadedIndoorCells = new Dictionary<uint, UploadedIndoorCell>();
        private readonly Dictionary<(int X, int Y), UploadedBlockBuildings> uploadedBlockBuildings = new Dictionary<(int X, int Y), UploadedBlockBuildings>();
        private readonly HashSet<uint> outdoorBuildingCellIds = new HashSet<uint>();
        private readonly List<Draw> skyDraws = new List<Draw>();
        private readonly List<(uint ModelId, int Start, int Count)> skyPieceRanges = new List<(uint, int, int)>();
        private sealed class BuildingPortalGroup
        {
            public readonly List<(uint Vao, int Count, ScreenRect Clip)> Portals = new List<(uint, int, ScreenRect)>();
            public ScreenRect UnionClip = ScreenRect.Empty;
            public readonly List<uint> CellOrder = new List<uint>();
            public readonly Dictionary<uint, ScreenRect> CellRects = new Dictionary<uint, ScreenRect>();

            public void Reset()
            {
                Portals.Clear();
                UnionClip = ScreenRect.Empty;
                CellOrder.Clear();
                CellRects.Clear();
            }
        }

        private readonly Dictionary<uint, List<Draw>> sharedGfxDraws = new Dictionary<uint, List<Draw>>();
        private readonly Dictionary<uint, (float BoundRadius, bool HasOpaque, bool HasTranslucent)> sharedGfxMeta = new Dictionary<uint, (float, bool, bool)>();
        private readonly Dictionary<int, BuildingPortalGroup> visibleBuildingsScratch = new Dictionary<int, BuildingPortalGroup>();
        private readonly Stack<BuildingPortalGroup> buildingGroupPool = new Stack<BuildingPortalGroup>();

        private bool stateBlendValid;
        private bool stateBlend;
        private BlendingFactor stateSrc;
        private BlendingFactor stateDst;
        private bool stateUniformsValid;
        private int stateUseSun;
        private int stateDynLights;
        private int stateTotalLights;
        private int stateUseStaticLights;
        private int stateDetailEnabled;
        private float stateAlpha;
        private int stateClip;
        private float stateAlphaTestRef;
        private int stateFogEnabled;
        private float stateEmissive;
        private float stateDiffuse;
        private uint stateTexture;
        private uint stateVao;
        private readonly List<DynamicObject> staticDynamicObjects = new List<DynamicObject>();
        private readonly List<DynamicObject> dynamicObjects = new List<DynamicObject>();
        private readonly Dictionary<(int X, int Y), BlockBucket> blockBuckets = new Dictionary<(int X, int Y), BlockBucket>();
        private readonly List<AnimatedObject> animatedObjects = new List<AnimatedObject>();
        private readonly List<AnimatedObject> staticAnimatedObjects = new List<AnimatedObject>();
        private AnimatedObject portalTunnelObject;
        private AnimatedObject previewCharacterObject;
        private AnimatedObject previewBackgroundObject;
        private readonly Dictionary<AnimatedObject, AnimatedEntry> animatedCache = new Dictionary<AnimatedObject, AnimatedEntry>();
        private readonly Dictionary<uint, DegradeBand[]> particleBands = new Dictionary<uint, DegradeBand[]>();
        private ObjectBuilder animatedBuilder;
        private readonly Dictionary<ObjectSurface, (uint Handle, int RefCount, long UnusedSinceFrame)> textures = new Dictionary<ObjectSurface, (uint, int, long)>();
        private readonly Dictionary<uint, bool> textureWrap = new Dictionary<uint, bool>();
        private readonly List<ObjectSurface> unusedTextureScratch = new List<ObjectSurface>();
        private readonly Dictionary<uint, Vector2> texTotals = new Dictionary<uint, Vector2>();
        private readonly Dictionary<uint, Vector2> texVelocities = new Dictionary<uint, Vector2>();
        private readonly List<PointLight> staticPointLights = new List<PointLight>();
        private readonly List<PointLight> pointLights = new List<PointLight>();
        private readonly List<(PointLight Light, float DistSq)> lightScratch = new List<(PointLight, float)>();
        private readonly List<PointLight> activeLightBuffer = new List<PointLight>(MaxShaderLights);
        private readonly List<PointLight> pvsLightScratch = new List<PointLight>();
        private readonly List<(int BlockX, int BlockY, BlockBucket Bucket, Vector3 Offset, float DistSq)> translucentBucketScratch = new List<(int, int, BlockBucket, Vector3, float)>();
        private readonly List<(DynamicObject Obj, Vector3 Pos, float DistSq)> translucentDynamicScratch = new List<(DynamicObject, Vector3, float)>();
        private readonly List<(AnimatedObject Obj, Vector3 Origin, float DistSq)> translucentAnimatedScratch = new List<(AnimatedObject, Vector3, float)>();
        private readonly List<(uint GfxId, int Mode, bool Indoor, Vector3 RenderPos, Quaternion Orientation, float Scale, float Trans, Vector3 Target, float DistSq)> particleBatchScratch = new List<(uint, int, bool, Vector3, Quaternion, float, float, Vector3, float)>();
        private readonly HashSet<AnimatedObject> liveAnimScratch = new HashSet<AnimatedObject>();
        private readonly List<AnimatedObject> staleAnimScratch = new List<AnimatedObject>();
        private long frameCounter;
        private bool blockListsDirty;
        private IndoorScene activeViewerIndoorScene;
        private int viewerIndoorBlockX;
        private int viewerIndoorBlockY;
        private readonly List<uint> shadowCellScratch = new List<uint>();

        public void SetPointLights(IEnumerable<PointLight> lights)
        {
            staticPointLights.Clear();
            staticPointLights.AddRange(lights);
            RebuildBlockLists();
        }

        /// <summary>
        /// Registers animated characters or creatures drawn per frame with their current pose, ObjDesc overrides, and attached children.
        /// </summary>
        public void AddAnimatedObjects(IEnumerable<AnimatedObject> objects, ObjectBuilder builder)
        {
            animatedBuilder = builder;
            animatedObjects.AddRange(objects);
        }

        /// <summary>
        /// Replaces the active animated object list and frees GPU buffers for any object (or attached child) no longer live.
        /// </summary>
        public void SyncAnimatedObjects(IEnumerable<AnimatedObject> liveObjects)
        {
            var changed = false;
            if (liveObjects is IReadOnlyList<AnimatedObject> list)
            {
                if (list.Count != animatedObjects.Count)
                    changed = true;
                else
                {
                    for (var i = 0; i < list.Count; i++)
                        if (!ReferenceEquals(list[i], animatedObjects[i]))
                        {
                            changed = true;
                            break;
                        }
                }
                if (!changed)
                    return;

                animatedObjects.Clear();
                for (var i = 0; i < list.Count; i++)
                    animatedObjects.Add(list[i]);
            }
            else
            {
                animatedObjects.Clear();
                if (liveObjects != null)
                    animatedObjects.AddRange(liveObjects);
                changed = true;
            }

            if (changed)
                PruneAnimatedCache();
        }

        public void SetStaticAnimatedObjects(IEnumerable<AnimatedObject> staticObjects)
        {
            staticAnimatedObjects.Clear();
            if (staticObjects != null)
                staticAnimatedObjects.AddRange(staticObjects);

            PruneAnimatedCache();
        }

        /// <summary>
        /// Advances the texture-eviction frame counter and frees a bounded number of expired zero-refcount GPU textures.
        /// </summary>
        public void BeginFrame()
        {
            frameCounter++;
            if (blockListsDirty)
                RebuildBlockLists();
            PurgeUnusedTextures(forceAll: false);
        }

        /// <summary>
        /// True while any currently tracked animated object lacks an up-to-date GPU mesh/texture entry.
        /// </summary>
        public bool HasPendingAnimatedPrewarm
        {
            get
            {
                if (animatedBuilder == null || animatedObjects.Count == 0)
                    return false;

                for (var i = 0; i < animatedObjects.Count; i++)
                {
                    var obj = animatedObjects[i];
                    if (!animatedCache.TryGetValue(obj, out var entry) || entry.Version != obj.AppearanceVersion || entry.IsLocalPlayer != obj.IsLocalPlayer)
                        return true;
                }
                return false;
            }
        }

        /// <summary>
        /// Pre-uploads GPU meshes/textures for live animated objects within a wall-clock budget (used during portal space so the first world frame does not hitch).
        /// </summary>
        public bool PrewarmAnimatedObjects(double maxMilliseconds)
        {
            if (animatedBuilder == null || animatedObjects.Count == 0)
                return true;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < animatedObjects.Count; i++)
            {
                var obj = animatedObjects[i];
                if (animatedCache.TryGetValue(obj, out var entry) && entry.Version == obj.AppearanceVersion && entry.IsLocalPlayer == obj.IsLocalPlayer)
                    continue;

                EnsureAnimatedEntry(obj);
                if (sw.Elapsed.TotalMilliseconds >= maxMilliseconds)
                    return false;
            }
            return true;
        }

        private void PruneAnimatedCache()
        {
            if (animatedCache.Count == 0)
                return;

            liveAnimScratch.Clear();
            foreach (var obj in animatedObjects)
                CollectAnimatedTree(obj, liveAnimScratch);
            foreach (var obj in staticAnimatedObjects)
                CollectAnimatedTree(obj, liveAnimScratch);
            if (portalTunnelObject != null)
                CollectAnimatedTree(portalTunnelObject, liveAnimScratch);
            if (previewCharacterObject != null)
                CollectAnimatedTree(previewCharacterObject, liveAnimScratch);
            if (previewBackgroundObject != null)
                CollectAnimatedTree(previewBackgroundObject, liveAnimScratch);

            staleAnimScratch.Clear();
            foreach (var cached in animatedCache.Keys)
                if (!liveAnimScratch.Contains(cached))
                    staleAnimScratch.Add(cached);

            for (var i = 0; i < staleAnimScratch.Count; i++)
            {
                var obj = staleAnimScratch[i];
                DeleteAnimatedEntry(animatedCache[obj]);
                animatedCache.Remove(obj);
            }
        }

        private static void CollectAnimatedTree(AnimatedObject obj, HashSet<AnimatedObject> set)
        {
            if (obj == null || !set.Add(obj))
                return;

            foreach (var attached in obj.Children)
                CollectAnimatedTree(attached.Child, set);
        }

        /// <summary>
        /// Uploads and replaces all static draws, dynamic billboard/degrade objects, and point lights belonging to one landblock.
        /// </summary>
        public void SetBlockObjects(int blockX, int blockY, IEnumerable<ObjectDraw> objectDraws, IEnumerable<DynamicObject> dynObjs, IEnumerable<PointLight> lights, Func<uint, List<ObjectDraw>> buildGfx, bool deferRebuild = false)
        {
            if (blockBuckets.Remove((blockX, blockY), out var oldBucket))
                DeleteDraws(oldBucket.Draws);

            var bucket = new BlockBucket();
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            var hasVerts = false;
            if (objectDraws != null)
                foreach (var d in objectDraws)
                {
                    var created = CreateDraw(d, null);
                    if (created != null)
                    {
                        bucket.Draws.Add(created);
                        (created.BaseDepthWrite ? bucket.OpaqueDraws : bucket.TranslucentDraws).Add(created);
                        for (var i = 0; i < d.Vertices.Length; i += ObjectDraw.FloatsPerVertex)
                        {
                            var v = new Vector3(d.Vertices[i], d.Vertices[i + 1], d.Vertices[i + 2]);
                            min = Vector3.Min(min, v);
                            max = Vector3.Max(max, v);
                            hasVerts = true;
                        }
                    }
                }

            if (hasVerts)
            {
                bucket.Min = min;
                bucket.Max = max;
            }

            if (dynObjs != null)
                foreach (var obj in dynObjs)
                {
                    bucket.DynamicObjects.Add(obj);
                    RegisterSharedGfx(obj, buildGfx);
                }

            if (lights != null)
                bucket.Lights.AddRange(lights);

            blockBuckets[(blockX, blockY)] = bucket;
            if (deferRebuild)
                blockListsDirty = true;
            else
                RebuildBlockLists();
        }

        /// <summary>
        /// Frees all GPU buffers and lights owned by a streamed-out landblock.
        /// </summary>
        public bool RemoveBlockObjects(int blockX, int blockY, bool deferRebuild = false)
        {
            if (!blockBuckets.Remove((blockX, blockY), out var bucket))
                return false;

            DeleteDraws(bucket.Draws);
            if (deferRebuild)
                blockListsDirty = true;
            else
                RebuildBlockLists();
            return true;
        }

        public void CommitBlockChanges()
        {
            if (blockListsDirty)
                RebuildBlockLists();
            PruneUnusedSharedGfx();
        }

        /// <summary>
        /// Uploads and replaces the portal-clipped building interiors belonging to one outdoor landblock, sharing GPU cells with the viewer indoor scene.
        /// </summary>
        public void SetBlockBuildings(int blockX, int blockY, BlockBuildingScene scene, Func<uint, List<ObjectDraw>> buildGfx)
        {
            uploadedBlockBuildings.Remove((blockX, blockY), out var old);
            if (scene == null || scene.Portals.Count == 0 || scene.Cells.Count == 0)
            {
                if (old != null)
                {
                    DeleteBlockBuildings(old);
                    RebuildOutdoorBuildingCellIds();
                }
                return;
            }

            var uploaded = new UploadedBlockBuildings { Scene = scene };
            foreach (var (cellId, cell) in scene.Cells)
            {
                uploaded.Cells[cellId] = AcquireIndoorCell(cellId, cell, buildGfx, uploadOutdoorPortals: false);
                outdoorBuildingCellIds.Add(cellId);
            }

            var buildingQueue = new Queue<uint>();
            foreach (var portal in scene.Portals)
            {
                if (!uploaded.BuildingCells.TryGetValue(portal.BuildingIndex, out var cellSet))
                {
                    cellSet = new HashSet<uint>();
                    uploaded.BuildingCells[portal.BuildingIndex] = cellSet;
                }
                if (uploaded.Cells.ContainsKey(portal.OtherCellId) && cellSet.Add(portal.OtherCellId))
                    buildingQueue.Enqueue(portal.OtherCellId);
                if (portal.StabCells != null)
                    foreach (var stabId in portal.StabCells)
                        if (uploaded.Cells.ContainsKey(stabId) && cellSet.Add(stabId))
                            buildingQueue.Enqueue(stabId);

                while (buildingQueue.Count > 0)
                {
                    var cid = buildingQueue.Dequeue();
                    if (!scene.Cells.TryGetValue(cid, out var cellData))
                        continue;

                    foreach (var cp in cellData.Portals)
                    {
                        if (cp.IsOutdoorExit)
                            continue;

                        var nextId = scene.BlockPrefix | cp.OtherCellIndex;
                        if (uploaded.Cells.ContainsKey(nextId) && cellSet.Add(nextId))
                            buildingQueue.Enqueue(nextId);
                    }
                }

                if (portal.WorldVertices == null || portal.WorldVertices.Length < 3)
                    continue;

                var mesh = UploadPortalPolygon(portal.WorldVertices);
                if (mesh.Count > 0)
                    uploaded.Portals.Add((portal, mesh.Vao, mesh.Vbo, mesh.Count));
            }

            if (old != null)
                DeleteBlockBuildings(old);

            if (uploaded.Portals.Count == 0)
            {
                DeleteBlockBuildings(uploaded);
                RebuildOutdoorBuildingCellIds();
                return;
            }

            uploadedBlockBuildings[(blockX, blockY)] = uploaded;
            RebuildOutdoorBuildingCellIds();
        }

        /// <summary>
        /// Frees all GPU buffers belonging to a landblock's outdoor building interiors.
        /// </summary>
        public void RemoveBlockBuildings(int blockX, int blockY)
        {
            if (!uploadedBlockBuildings.Remove((blockX, blockY), out var old))
                return;

            DeleteBlockBuildings(old);
            RebuildOutdoorBuildingCellIds();
        }

        /// <summary>
        /// True when <paramref name="cellId"/> belongs to a resident outdoor building interior rendered through doorway portals.
        /// </summary>
        public bool ContainsOutdoorBuildingCell(uint cellId) => cellId != 0 && outdoorBuildingCellIds.Contains(cellId);

        private void DeleteBlockBuildings(UploadedBlockBuildings uploaded)
        {
            foreach (var cellId in uploaded.Cells.Keys)
                ReleaseIndoorCell(cellId);
            foreach (var (_, vao, vbo, _) in uploaded.Portals)
            {
                gl.DeleteVertexArray(vao);
                gl.DeleteBuffer(vbo);
            }
        }

        private void RebuildOutdoorBuildingCellIds()
        {
            outdoorBuildingCellIds.Clear();
            foreach (var block in uploadedBlockBuildings.Values)
                foreach (var cellId in block.Cells.Keys)
                    outdoorBuildingCellIds.Add(cellId);
        }

        /// <summary>
        /// Diff-updates the viewer's resident indoor scene so cells shared across doorway steps or already resident in outdoor buildings are reused without GPU teardown.
        /// </summary>
        public void SetViewerIndoorScene(IndoorScene scene, Func<uint, List<ObjectDraw>> buildGfx)
        {
            if (scene == null)
            {
                activeViewerIndoorScene = null;
                ClearUploadedIndoorCells();
                RebuildBlockLists();
                return;
            }

            activeViewerIndoorScene = scene;
            viewerIndoorBlockX = (int)(scene.BlockPrefix >> 24);
            viewerIndoorBlockY = (int)(scene.BlockPrefix >> 16 & 0xFFu);

            // Acquire new cells first so shared cells and textures stay live with RefCount > 0 across room transitions.
            var nextCells = new Dictionary<uint, UploadedIndoorCell>(scene.Cells.Count);
            foreach (var (cellId, cell) in scene.Cells)
            {
                if (uploadedIndoorCells.TryGetValue(cellId, out var existing))
                {
                    EnsureIndoorCellPortalMeshes(existing, cell);
                    nextCells[cellId] = existing;
                }
                else
                    nextCells[cellId] = AcquireIndoorCell(cellId, cell, buildGfx, uploadOutdoorPortals: true);
            }

            foreach (var cellId in uploadedIndoorCells.Keys)
                if (!nextCells.ContainsKey(cellId))
                    ReleaseIndoorCell(cellId);

            uploadedIndoorCells.Clear();
            foreach (var (cellId, cellGpu) in nextCells)
                uploadedIndoorCells[cellId] = cellGpu;

            RebuildBlockLists();
        }

        private UploadedIndoorCell AcquireIndoorCell(uint cellId, IndoorCellData cell, Func<uint, List<ObjectDraw>> buildGfx, bool uploadOutdoorPortals)
        {
            if (indoorCellCache.TryGetValue(cellId, out var cached))
            {
                cached.RefCount++;
                if (uploadOutdoorPortals)
                    EnsureIndoorCellPortalMeshes(cached, cell);
                return cached;
            }

            var uploaded = new UploadedIndoorCell { RefCount = 1 };
            foreach (var d in cell.Draws)
            {
                var created = CreateDraw(d, null);
                if (created != null)
                {
                    uploaded.Draws.Add(created);
                    (created.BaseDepthWrite ? uploaded.OpaqueDraws : uploaded.TranslucentDraws).Add(created);
                }
            }

            foreach (var obj in cell.DynamicObjects)
            {
                uploaded.DynamicObjects.Add(obj);
                RegisterSharedGfx(obj, buildGfx);
            }

            uploaded.Lights.AddRange(cell.Lights);
            if (uploadOutdoorPortals)
                EnsureIndoorCellPortalMeshes(uploaded, cell);

            indoorCellCache[cellId] = uploaded;
            return uploaded;
        }

        private void EnsureIndoorCellPortalMeshes(UploadedIndoorCell uploaded, IndoorCellData cell)
        {
            if (uploaded.PortalMeshesUploaded)
                return;

            uploaded.PortalMeshesUploaded = true;
            foreach (var portal in cell.Portals)
            {
                if (!portal.IsOutdoorExit || portal.WorldVertices == null || portal.WorldVertices.Length < 3)
                    continue;

                var mesh = UploadPortalPolygon(portal.WorldVertices);
                if (mesh.Count > 0)
                    uploaded.PortalMeshes[portal.PortalIndex] = mesh;
            }
        }

        private void ReleaseIndoorCell(uint cellId)
        {
            if (!indoorCellCache.TryGetValue(cellId, out var cell))
                return;

            cell.RefCount--;
            if (cell.RefCount > 0)
                return;

            indoorCellCache.Remove(cellId);
            DeleteDraws(cell.Draws);
            foreach (var (vao, vbo, _) in cell.PortalMeshes.Values)
            {
                gl.DeleteVertexArray(vao);
                gl.DeleteBuffer(vbo);
            }
        }

        private void ClearUploadedIndoorCells()
        {
            foreach (var cellId in uploadedIndoorCells.Keys)
                ReleaseIndoorCell(cellId);
            uploadedIndoorCells.Clear();
        }

        private (uint Vao, uint Vbo, int Count) UploadPortalPolygon(Vector3[] vertices)
        {
            var triCount = vertices.Length - 2;
            var data = new float[triCount * 3 * ObjectDraw.FloatsPerVertex];
            var o = 0;
            for (var i = 1; i < vertices.Length - 1; i++)
            {
                WritePortalVertex(data, ref o, vertices[0]);
                WritePortalVertex(data, ref o, vertices[i]);
                WritePortalVertex(data, ref o, vertices[i + 1]);
            }

            var vao = gl.GenVertexArray();
            var vbo = gl.GenBuffer();
            gl.BindVertexArray(vao);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
            fixed (float* p = data)
                gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(data.Length * sizeof(float)), p, BufferUsageARB.StaticDraw);

            var stride = (uint)(ObjectDraw.FloatsPerVertex * sizeof(float));
            Attribute(0, 3, 0, stride);
            Attribute(1, 3, 3, stride);
            Attribute(2, 2, 6, stride);
            return (vao, vbo, triCount * 3);
        }

        private static void WritePortalVertex(float[] buffer, ref int offset, Vector3 v)
        {
            buffer[offset++] = v.X;
            buffer[offset++] = v.Y;
            buffer[offset++] = v.Z;
            buffer[offset++] = 0f;
            buffer[offset++] = 0f;
            buffer[offset++] = 1f;
            buffer[offset++] = 0f;
            buffer[offset++] = 0f;
        }

        /// <summary>
        /// Removes all sky draws before rebuilding sky layers for a new time or day group, preserving accumulated UV scroll by default.
        /// </summary>
        public void ClearSky(bool resetScroll = false)
        {
            DeleteDraws(skyDraws);
            skyDraws.Clear();
            skyPieceRanges.Clear();
            texVelocities.Clear();
            if (resetScroll)
                texTotals.Clear();
        }

        /// <summary>
        /// Updates per-piece sky parameters in place when the active sky model sequence matches the currently uploaded buffers, avoiding GPU buffer churn.
        /// </summary>
        public bool TryUpdateSkyPieces(IReadOnlyList<SkyPiece> pieces)
        {
            if (pieces == null || pieces.Count != skyPieceRanges.Count)
                return false;

            for (var i = 0; i < pieces.Count; i++)
                if (pieces[i].ModelId != skyPieceRanges[i].ModelId)
                    return false;

            texVelocities.Clear();
            for (var i = 0; i < pieces.Count; i++)
            {
                var piece = pieces[i];
                var (_, start, count) = skyPieceRanges[i];
                for (var j = 0; j < count; j++)
                    skyDraws[start + j].Piece = piece;

                if (piece.TexVelocity != Vector2.Zero)
                {
                    texTotals.TryAdd(piece.ModelId, Vector2.Zero);
                    texVelocities[piece.ModelId] = piece.TexVelocity;
                }
            }

            return true;
        }

        public void BeginSkyPiece(uint modelId)
        {
            skyPieceRanges.Add((modelId, skyDraws.Count, 0));
        }

        public void EndSkyPiece()
        {
            if (skyPieceRanges.Count == 0)
                return;

            var last = skyPieceRanges.Count - 1;
            var (modelId, start, _) = skyPieceRanges[last];
            skyPieceRanges[last] = (modelId, start, skyDraws.Count - start);
        }

        private void RebuildBlockLists()
        {
            blockListsDirty = false;
            draws.Clear();
            draws.AddRange(staticDraws);
            dynamicObjects.Clear();
            dynamicObjects.AddRange(staticDynamicObjects);
            pointLights.Clear();
            pointLights.AddRange(staticPointLights);

            foreach (var bucket in blockBuckets.Values)
            {
                draws.AddRange(bucket.Draws);
                dynamicObjects.AddRange(bucket.DynamicObjects);
                pointLights.AddRange(bucket.Lights);
            }
        }

        private void DeleteDraws(List<Draw> list)
        {
            foreach (var draw in list)
            {
                gl.DeleteVertexArray(draw.Vao);
                gl.DeleteBuffer(draw.Vbo);
                if (draw.Surface != null && textures.TryGetValue(draw.Surface, out var texEntry))
                {
                    var nextRef = Math.Max(0, texEntry.RefCount - 1);
                    textures[draw.Surface] = (texEntry.Handle, nextRef, nextRef == 0 ? frameCounter : 0);
                }
            }
        }

        /// <summary>
        /// Releases all world-scoped shared billboard/degrade draws, particle band caches, and zero-refcount GPU textures on world exit.
        /// </summary>
        public void ResetWorldResources()
        {
            ClearSky(resetScroll: true);
            particleBands.Clear();
            PruneUnusedSharedGfx();
            PurgeUnusedTextures(forceAll: true);
        }

        /// <summary>
        /// Deletes GPU VAOs/VBOs and releases texture refcounts for shared GfxObj meshes no longer referenced by any active block, indoor cell, static dynamic object, or particle band.
        /// </summary>
        public int PruneUnusedSharedGfx()
        {
            if (sharedGfxDraws.Count == 0)
                return 0;

            var referenced = new HashSet<uint>();
            for (var i = 0; i < staticDynamicObjects.Count; i++)
                CollectDynamicGfxIds(staticDynamicObjects[i], referenced);
            foreach (var bucket in blockBuckets.Values)
                for (var i = 0; i < bucket.DynamicObjects.Count; i++)
                    CollectDynamicGfxIds(bucket.DynamicObjects[i], referenced);
            foreach (var cell in indoorCellCache.Values)
                for (var i = 0; i < cell.DynamicObjects.Count; i++)
                    CollectDynamicGfxIds(cell.DynamicObjects[i], referenced);
            foreach (var bands in particleBands.Values)
                for (var i = 0; i < bands.Length; i++)
                    if (bands[i].GfxId != 0)
                        referenced.Add(bands[i].GfxId);

            List<uint> stale = null;
            foreach (var gfxId in sharedGfxDraws.Keys)
                if (!referenced.Contains(gfxId))
                    (stale ??= new List<uint>()).Add(gfxId);

            if (stale == null)
                return 0;

            for (var i = 0; i < stale.Count; i++)
            {
                sharedGfxMeta.Remove(stale[i]);
                if (sharedGfxDraws.Remove(stale[i], out var list))
                    DeleteDraws(list);
            }
            return stale.Count;
        }

        private static void CollectDynamicGfxIds(DynamicObject obj, HashSet<uint> target)
        {
            if (obj?.Bands == null)
                return;
            for (var i = 0; i < obj.Bands.Length; i++)
                if (obj.Bands[i].GfxId != 0)
                    target.Add(obj.Bands[i].GfxId);
        }

        private void PurgeUnusedTextures(bool forceAll)
        {
            unusedTextureScratch.Clear();
            foreach (var (surface, entry) in textures)
                if (entry.RefCount <= 0 && (forceAll || frameCounter - entry.UnusedSinceFrame >= TextureEvictDelayFrames))
                {
                    unusedTextureScratch.Add(surface);
                    if (!forceAll && unusedTextureScratch.Count >= MaxTextureDeletesPerFrame)
                        break;
                }

            for (var i = 0; i < unusedTextureScratch.Count; i++)
            {
                var surface = unusedTextureScratch[i];
                if (textures.Remove(surface, out var entry))
                {
                    textureWrap.Remove(entry.Handle);
                    gl.DeleteTexture(entry.Handle);
                }
            }
        }

        private static float ComputeMaxVertexRadius(float[] vertices)
        {
            if (vertices == null || vertices.Length < ObjectDraw.FloatsPerVertex)
                return 1f;

            var maxSq = 0f;
            for (var i = 0; i < vertices.Length; i += ObjectDraw.FloatsPerVertex)
            {
                var x = vertices[i];
                var y = vertices[i + 1];
                var z = vertices[i + 2];
                var sq = x * x + y * y + z * z;
                if (sq > maxSq)
                    maxSq = sq;
            }
            return MathF.Sqrt(maxSq) + 0.5f;
        }

        private void RegisterSharedGfx(DynamicObject obj, Func<uint, List<ObjectDraw>> buildGfx)
        {
            foreach (var band in obj.Bands)
            {
                if (band.GfxId == 0 || sharedGfxDraws.ContainsKey(band.GfxId))
                    continue;

                var list = new List<Draw>();
                var maxRadius = 1f;
                var hasOpaque = false;
                var hasTranslucent = false;
                foreach (var d in buildGfx(band.GfxId))
                {
                    var created = CreateDraw(d, null);
                    if (created != null)
                    {
                        list.Add(created);
                        maxRadius = MathF.Max(maxRadius, ComputeMaxVertexRadius(d.Vertices));
                        if (created.BaseDepthWrite)
                            hasOpaque = true;
                        else
                            hasTranslucent = true;
                    }
                }
                sharedGfxDraws[band.GfxId] = list;
                sharedGfxMeta[band.GfxId] = (maxRadius, hasOpaque, hasTranslucent);
            }
        }

        public void SetObjectBuilder(ObjectBuilder builder)
        {
            animatedBuilder = builder;
        }

        /// <summary>
        /// Draws active particles from <paramref name="emitters"/> sorted far-to-near with dynamic retail DIDDegrade LOD selection, billboard alignment, and per-particle transparency.
        /// </summary>
        public void RenderParticles(IEnumerable<ParticleEmitter> emitters, Matrix4x4 viewProjection, Vector3 eye, SkyState sky, bool indoorOnly = false, Func<ParticleEmitter, bool> filter = null, IReadOnlyList<PointLight> overrideLights = null, RenderOrigin? cameraOrigin = null, Vector3? viewerLightOrigin = null, Func<uint, bool> visibleCellFilter = null)
        {
            if (animatedBuilder == null || emitters == null)
                return;

            var eyePos = cameraOrigin.HasValue ? Vector3.Zero : eye;
            var cellOriginLocal = cameraOrigin?.Local ?? Vector3.Zero;
            var batch = particleBatchScratch;
            batch.Clear();
            foreach (var emitter in emitters)
            {
                if (filter != null && !filter(emitter))
                    continue;

                var gfxId = emitter.GfxObjId;
                if (gfxId == 0 || emitter.DegradedOut || emitter.Particles.Count == 0)
                    continue;

                var bands = EnsureParticleBands(gfxId);
                if (bands == null || bands.Length == 0)
                    continue;

                foreach (var p in emitter.Particles)
                {
                    if (p.CurrentTrans >= 1f)
                        continue;

                    var renderPos = cameraOrigin.HasValue ? cameraOrigin.Value.ToRelativeWorld(p.WorldOrigin) : p.WorldOrigin;
                    var (band, target) = SelectDegradeBand(bands, renderPos, eyePos, p.CurrentScale, emitter.Indoor, cellOriginLocal);
                    if (band.GfxId == 0)
                        continue;

                    batch.Add((band.GfxId, band.Mode, emitter.Indoor, renderPos, p.WorldOrientation, p.CurrentScale, p.CurrentTrans, target, Vector3.DistanceSquared(renderPos, eyePos)));
                }
            }

            if (batch.Count == 0)
                return;

            batch.Sort((a, b) => b.DistSq.CompareTo(a.DistSq));
            Begin(viewProjection, eye, sky, false, indoorOnly, overrideLights, includeViewerLight: overrideLights != null || indoorOnly, cameraOrigin: cameraOrigin, viewerLightOrigin: viewerLightOrigin, visibleCellFilter: visibleCellFilter);
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            gl.Enable(EnableCap.Blend);
            gl.DepthMask(false);

            foreach (var (gfxId, mode, indoor, renderPos, orientation, scale, trans, target, _) in batch)
            {
                if (!sharedGfxDraws.TryGetValue(gfxId, out var meshDraws) || meshDraws.Count == 0)
                    continue;

                var model = BuildBillboardMatrix(renderPos, orientation, new Vector3(scale), mode, target);
                gl.UniformMatrix4(uModelLoc, 1, false, (float*)&model);
                var alpha = Math.Clamp(1f - trans, 0f, 1f);
                foreach (var draw in meshDraws)
                {
                    draw.Indoor = indoor;
                    DrawOne(draw, null, null, alpha);
                }
            }

            var identity = Matrix4x4.Identity;
            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&identity);
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            gl.Disable(EnableCap.CullFace);
        }

        private DegradeBand[] EnsureParticleBands(uint gfxId)
        {
            if (particleBands.TryGetValue(gfxId, out var cached))
                return cached;

            var bands = animatedBuilder.GetDegradeBandsPublic(gfxId);
            if (bands == null || bands.Length == 0)
                bands = new[] { new DegradeBand { GfxId = gfxId, Mode = 1, MinDist = 0f, IdealDist = float.MaxValue, MaxDist = float.MaxValue } };

            particleBands[gfxId] = bands;
            foreach (var band in bands)
            {
                if (band.GfxId == 0 || sharedGfxDraws.ContainsKey(band.GfxId))
                    continue;

                var list = new List<Draw>();
                var maxRadius = 1f;
                var hasOpaque = false;
                var hasTranslucent = false;
                foreach (var d in animatedBuilder.BuildGfxDraws(band.GfxId))
                {
                    var created = CreateDraw(d, null);
                    if (created != null)
                    {
                        list.Add(created);
                        maxRadius = MathF.Max(maxRadius, ComputeMaxVertexRadius(d.Vertices));
                        if (created.BaseDepthWrite)
                            hasOpaque = true;
                        else
                            hasTranslucent = true;
                    }
                }
                sharedGfxDraws[band.GfxId] = list;
                sharedGfxMeta[band.GfxId] = (maxRadius, hasOpaque, hasTranslucent);
            }
            return bands;
        }

        /// <summary>
        /// Registers dynamic DIDDegrade / billboarded objects and uploads their shared GfxObj meshes once.
        /// </summary>
        public void AddDynamicObjects(IEnumerable<DynamicObject> objects, Func<uint, List<ObjectDraw>> buildGfx)
        {
            foreach (var obj in objects)
            {
                staticDynamicObjects.Add(obj);
                RegisterSharedGfx(obj, buildGfx);
            }
            RebuildBlockLists();
        }

        public int DrawCount => draws.Count;
        public int LastFrameDrawCalls { get; private set; }
        private int currentFrameDrawCalls;

        public void ResetFrameDrawCalls()
        {
            LastFrameDrawCalls = currentFrameDrawCalls;
            currentFrameDrawCalls = 0;
        }
        public int SkyDrawCount => skyDraws.Count;
        public int TextureCount => textures.Count;
        public int ZeroRefTextureCount
        {
            get
            {
                var count = 0;
                foreach (var entry in textures.Values)
                    if (entry.RefCount <= 0)
                        count++;
                return count;
            }
        }
        public int SharedGfxCount => sharedGfxDraws.Count;
        public int SharedGfxDrawCount
        {
            get
            {
                var count = 0;
                foreach (var list in sharedGfxDraws.Values)
                    count += list.Count;
                return count;
            }
        }
        public int AnimatedCacheCount => animatedCache.Count;
        public int IndoorCellCacheCount => indoorCellCache.Count;
        public int UploadedIndoorCellCount => uploadedIndoorCells.Count;
        public int BuildingBlockCount => uploadedBlockBuildings.Count;

        public ObjectLayer(GL gl, bool trilinear)
        {
            this.gl = gl;
            this.trilinear = trilinear;
            var vertex = Compile(ShaderType.VertexShader, VertexShader);
            var fragment = Compile(ShaderType.FragmentShader, FragmentShader);
            program = gl.CreateProgram();
            gl.AttachShader(program, vertex);
            gl.AttachShader(program, fragment);
            gl.LinkProgram(program);
            gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var linked);
            if (linked == 0)
                throw new InvalidOperationException("Object shader link failed: " + gl.GetProgramInfoLog(program));

            gl.DeleteShader(vertex);
            gl.DeleteShader(fragment);

            uViewProjLoc = gl.GetUniformLocation(program, "uViewProj");
            uModelLoc = gl.GetUniformLocation(program, "uModel");
            uEyeLoc = gl.GetUniformLocation(program, "uEye");
            uSunVectorLoc = gl.GetUniformLocation(program, "uSunVector");
            uSunColorLoc = gl.GetUniformLocation(program, "uSunColor");
            uAmbientLoc = gl.GetUniformLocation(program, "uAmbient");
            uFogRangeLoc = gl.GetUniformLocation(program, "uFogRange");
            uUvOffsetLoc = gl.GetUniformLocation(program, "uUvOffset");
            uForceFarDepthLoc = gl.GetUniformLocation(program, "uForceFarDepth");
            uUseSunLoc = gl.GetUniformLocation(program, "uUseSun");
            uUseStaticLightsLoc = gl.GetUniformLocation(program, "uUseStaticLights");
            uDynamicLightCountLoc = gl.GetUniformLocation(program, "uDynamicLightCount");
            uLightCountLoc = gl.GetUniformLocation(program, "uLightCount");
            uTextureLoc = gl.GetUniformLocation(program, "uTexture");
            uDetailLoc = gl.GetUniformLocation(program, "uDetail");
            uDetailTilingLoc = gl.GetUniformLocation(program, "uDetailTiling");
            uDetailEnabledLoc = gl.GetUniformLocation(program, "uDetailEnabled");
            uFogColorLoc = gl.GetUniformLocation(program, "uFogColor");
            uAlphaLoc = gl.GetUniformLocation(program, "uAlpha");
            uClipLoc = gl.GetUniformLocation(program, "uClip");
            uAlphaTestRefLoc = gl.GetUniformLocation(program, "uAlphaTestRef");
            uFogEnabledLoc = gl.GetUniformLocation(program, "uFogEnabled");
            uEmissiveLoc = gl.GetUniformLocation(program, "uEmissive");
            uDiffuseLoc = gl.GetUniformLocation(program, "uDiffuse");
            for (var i = 0; i < MaxShaderLights; i++)
            {
                uLightPosLoc[i] = gl.GetUniformLocation(program, $"uLightPos[{i}]");
                uLightColorLoc[i] = gl.GetUniformLocation(program, $"uLightColor[{i}]");
                uLightIntensityLoc[i] = gl.GetUniformLocation(program, $"uLightIntensity[{i}]");
                uLightFalloffLoc[i] = gl.GetUniformLocation(program, $"uLightFalloff[{i}]");
            }
        }

        public void SetDetailTexture(int width, int height, byte[] rgba, float tiling)
        {
            if (detailTexture != 0)
            {
                gl.DeleteTexture(detailTexture);
                detailTexture = 0;
            }
            if (rgba == null || width <= 0 || height <= 0)
                return;

            detailTiling = tiling > 0f ? tiling : 4f;
            detailTexture = UploadDetailTexture(width, height, rgba);
        }

        public void SetEnvironmentDetailTexture(int width, int height, byte[] rgba, float tiling)
        {
            if (envDetailTexture != 0)
            {
                gl.DeleteTexture(envDetailTexture);
                envDetailTexture = 0;
            }
            if (rgba == null || width <= 0 || height <= 0)
                return;

            envDetailTiling = tiling > 0f ? tiling : 4f;
            envDetailTexture = UploadDetailTexture(width, height, rgba);
        }

        private uint UploadDetailTexture(int width, int height, byte[] rgba)
        {
            var handle = gl.GenTexture();
            gl.BindTexture(TextureTarget.Texture2D, handle);
            fixed (byte* p = rgba)
                gl.TexImage2D(TextureTarget.Texture2D, 0, (int)InternalFormat.Rgba8, (uint)width, (uint)height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, p);
            gl.GenerateMipmap(TextureTarget.Texture2D);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)(trilinear ? TextureMinFilter.LinearMipmapLinear : TextureMinFilter.LinearMipmapNearest));
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
            SurfaceCache.ApplyAnisotropicFiltering(gl, TextureTarget.Texture2D);
            return handle;
        }

        public void Add(ObjectDraw draw) => Add(draw, null);

        /// <summary>
        /// A model of the sky: drawn around the camera, turned by the piece's rotation, self-lit and without fog.
        /// </summary>
        public void AddSky(ObjectDraw draw, SkyPiece piece) => Add(draw, piece);

        private void Add(ObjectDraw draw, SkyPiece piece)
        {
            var created = CreateDraw(draw, piece);
            if (created == null)
                return;

            if (piece == null)
            {
                staticDraws.Add(created);
                draws.Add(created);
            }
            else
            {
                skyDraws.Add(created);
                if (piece.TexVelocity != Vector2.Zero)
                {
                    texTotals.TryAdd(piece.ModelId, Vector2.Zero);
                    texVelocities[piece.ModelId] = piece.TexVelocity;
                }
            }
        }

        private Draw CreateDraw(ObjectDraw draw, SkyPiece piece)
        {
            if (draw.VertexCount == 0)
                return null;

            var hasBaked = draw.BakedLights != null && draw.BakedLights.Length == draw.VertexCount * 3;
            var vao = gl.GenVertexArray();
            var vbo = gl.GenBuffer();
            gl.BindVertexArray(vao);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
            if (hasBaked)
            {
                const int BakedFloatsPerVertex = ObjectDraw.FloatsPerVertex + 3;
                var packed = new float[draw.VertexCount * BakedFloatsPerVertex];
                var srcVerts = draw.Vertices;
                var baked = draw.BakedLights;
                for (var i = 0; i < draw.VertexCount; i++)
                {
                    var s = i * ObjectDraw.FloatsPerVertex;
                    var b = i * 3;
                    var d = i * BakedFloatsPerVertex;
                    packed[d] = srcVerts[s];
                    packed[d + 1] = srcVerts[s + 1];
                    packed[d + 2] = srcVerts[s + 2];
                    packed[d + 3] = srcVerts[s + 3];
                    packed[d + 4] = srcVerts[s + 4];
                    packed[d + 5] = srcVerts[s + 5];
                    packed[d + 6] = srcVerts[s + 6];
                    packed[d + 7] = srcVerts[s + 7];
                    packed[d + 8] = baked[b];
                    packed[d + 9] = baked[b + 1];
                    packed[d + 10] = baked[b + 2];
                }
                fixed (float* p = packed)
                    gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(packed.Length * sizeof(float)), p, BufferUsageARB.StaticDraw);

                var stride = (uint)(BakedFloatsPerVertex * sizeof(float));
                Attribute(0, 3, 0, stride);
                Attribute(1, 3, 3, stride);
                Attribute(2, 2, 6, stride);
                Attribute(3, 3, 8, stride);
            }
            else
            {
                fixed (float* p = draw.Vertices)
                    gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(draw.Vertices.Length * sizeof(float)), p, BufferUsageARB.StaticDraw);

                var stride = (uint)(ObjectDraw.FloatsPerVertex * sizeof(float));
                Attribute(0, 3, 0, stride);
                Attribute(1, 3, 3, stride);
                Attribute(2, 2, 6, stride);
                gl.DisableVertexAttribArray(3);
            }

            uint texture;
            if (textures.TryGetValue(draw.Surface, out var texEntry))
            {
                texture = texEntry.Handle;
                textures[draw.Surface] = (texture, texEntry.RefCount + 1, 0);
            }
            else
            {
                texture = Upload(draw.Surface);
                textures[draw.Surface] = (texture, 1, 0);
            }

            var surface = draw.Surface;
            var flags = surface.Flags;
            var hasAdditive = flags.HasFlag(SurfaceType.Additive);
            BlendingFactor src, dst;
            bool blend;
            var alphaTest = false;
            if (flags.HasFlag(SurfaceType.Alpha))
            {
                src = BlendingFactor.SrcAlpha;
                dst = hasAdditive ? BlendingFactor.One : BlendingFactor.OneMinusSrcAlpha;
                blend = true;
            }
            else if (flags.HasFlag(SurfaceType.InvAlpha))
            {
                src = BlendingFactor.OneMinusSrcAlpha;
                dst = hasAdditive ? BlendingFactor.One : BlendingFactor.SrcAlpha;
                blend = true;
            }
            else if (hasAdditive)
            {
                src = BlendingFactor.One;
                dst = BlendingFactor.One;
                blend = true;
            }
            else
            {
                src = BlendingFactor.One;
                dst = BlendingFactor.Zero;
                blend = false;
            }

            if (flags.HasFlag(SurfaceType.Base1ClipMap))
            {
                if (!blend)
                {
                    src = BlendingFactor.One;
                    dst = BlendingFactor.OneMinusSrcAlpha;
                }
                blend = true;
                alphaTest = true;
            }

            if (flags.HasFlag(SurfaceType.Translucent) && (!blend || alphaTest))
            {
                src = BlendingFactor.SrcAlpha;
                dst = BlendingFactor.OneMinusSrcAlpha;
                blend = true;
                alphaTest = false;
            }

            return new Draw
            {
                Vao = vao,
                Vbo = vbo,
                Count = draw.VertexCount,
                Surface = surface,
                Texture = texture,
                Piece = piece,
                Indoor = draw.Indoor,
                IsEnvCell = draw.IsEnvCell,
                BaseBlend = blend,
                BaseSrc = src,
                BaseDst = dst,
                BaseAlphaTest = alphaTest,
                BaseDepthWrite = alphaTest || !blend,
                HasAdditive = hasAdditive,
                HasBakedLights = hasBaked,
                UseDetail = (draw.IsBuilding || draw.IsEnvCell) && !blend,
                Tiled = draw.Tiled || flags.HasFlag(SurfaceType.Stippled),
                AlphaTestRef = surface.Paletted ? 100f / 255f : 200f / 255f
            };
        }

        /// <summary>
        /// Advances per-model sky texture UV scrolling, wrapping both positive and negative velocities modulo 1.0.
        /// </summary>
        public void Update(float deltaTime)
        {
            foreach (var (modelId, velocity) in texVelocities)
            {
                var total = texTotals[modelId];
                texTotals[modelId] = WrapSkyUvOffset(total, velocity, deltaTime);
            }
        }

        internal static Vector2 WrapSkyUvOffset(Vector2 total, Vector2 velocity, float deltaTime)
        {
            var x = total.X + deltaTime * velocity.X;
            var y = total.Y + deltaTime * velocity.Y;
            x -= MathF.Truncate(x);
            y -= MathF.Truncate(y);
            return new Vector2(x, y);
        }

        /// <summary>
        /// The sky objects drawn either before (<paramref name="after"/> = false) or after (<paramref name="after"/> = true) the landscape, without depth.
        /// </summary>
        public void RenderSky(Matrix4x4 viewProjection, Vector3 eye, SkyState sky, bool after, RenderOrigin? cameraOrigin = null)
        {
            if (skyDraws.Count == 0)
                return;

            Begin(viewProjection, eye, sky, true, cameraOrigin: cameraOrigin);
            gl.Disable(EnableCap.DepthTest);
            // Retail GameSky::Draw keeps back-face culling enabled so dual-winding cloud meshes never double-blend.
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            gl.Enable(EnableCap.Blend);
            DrawList(skyDraws, null, after);
            gl.Disable(EnableCap.Blend);
            gl.Disable(EnableCap.CullFace);
            gl.Enable(EnableCap.DepthTest);
        }

        public void Render(Matrix4x4 viewProjection, Vector3 eye, SkyState sky, bool indoorOnly = false, Func<AnimatedObject, bool> animatedFilter = null)
        {
            if (draws.Count == 0 && dynamicObjects.Count == 0 && animatedObjects.Count == 0 && staticAnimatedObjects.Count == 0)
                return;

            Begin(viewProjection, eye, sky, false, indoorOnly);
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            DrawList(draws, false, null);
            DrawDynamic(dynamicObjects, false);
            DrawAnimatedList(staticAnimatedObjects, false, animatedFilter);
            DrawAnimatedList(animatedObjects, false, animatedFilter);

            gl.Enable(EnableCap.Blend);
            gl.DepthMask(false);
            InvalidateDrawState();
            DrawList(draws, true, null);
            DrawDynamic(dynamicObjects, true);
            DrawAnimatedList(staticAnimatedObjects, true, animatedFilter);
            DrawAnimatedList(animatedObjects, true, animatedFilter);
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            gl.Disable(EnableCap.CullFace);
        }

        public void RenderOutdoorStaticOpaque(Matrix4x4 viewProjection, RenderOrigin cameraOrigin, SkyState sky, Func<AnimatedObject, bool> animatedFilter = null, Vector4[] frustumPlanes = null)
        {
            if (draws.Count == 0 && dynamicObjects.Count == 0 && staticAnimatedObjects.Count == 0)
                return;

            Begin(viewProjection, Vector3.Zero, sky, false, false, cameraOrigin: cameraOrigin);
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            DrawOutdoorStaticBuckets(false, frustumPlanes);
            DrawDynamic(dynamicObjects, false, frustumPlanes);
            DrawAnimatedList(staticAnimatedObjects, false, animatedFilter, frustumPlanes);
            gl.Disable(EnableCap.CullFace);
        }

        public void RenderOutdoorDynamicOpaque(Matrix4x4 viewProjection, RenderOrigin cameraOrigin, SkyState sky, Func<AnimatedObject, bool> animatedFilter = null, Vector4[] frustumPlanes = null)
        {
            if (animatedObjects.Count == 0)
                return;

            Begin(viewProjection, Vector3.Zero, sky, false, false, cameraOrigin: cameraOrigin);
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            DrawAnimatedList(animatedObjects, false, animatedFilter, frustumPlanes);
            gl.Disable(EnableCap.CullFace);
        }

        public void RenderOutdoorTranslucent(Matrix4x4 viewProjection, RenderOrigin cameraOrigin, SkyState sky, Func<AnimatedObject, bool> animatedFilter = null, Vector4[] frustumPlanes = null)
        {
            if (draws.Count == 0 && dynamicObjects.Count == 0 && animatedObjects.Count == 0 && staticAnimatedObjects.Count == 0)
                return;

            Begin(viewProjection, Vector3.Zero, sky, false, false, cameraOrigin: cameraOrigin);
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            gl.Enable(EnableCap.Blend);
            gl.DepthMask(false);
            DrawOutdoorStaticBuckets(true, frustumPlanes);
            DrawDynamic(dynamicObjects, true, frustumPlanes);
            DrawAnimatedList(staticAnimatedObjects, true, animatedFilter, frustumPlanes);
            DrawAnimatedList(animatedObjects, true, animatedFilter, frustumPlanes);
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            gl.Disable(EnableCap.CullFace);
        }

        private void DrawOutdoorStaticBuckets(bool translucent, Vector4[] frustumPlanes)
        {
            if (staticDraws.Count > 0)
            {
                var staticModel = cameraRelative ? Matrix4x4.CreateTranslation(renderOrigin.ToRelativeWorld(Vector3.Zero)) : Matrix4x4.Identity;
                gl.UniformMatrix4(uModelLoc, 1, false, (float*)&staticModel);
                DrawList(staticDraws, translucent, null);
            }

            if (translucent)
            {
                translucentBucketScratch.Clear();
                foreach (var ((bx, by), bucket) in blockBuckets)
                {
                    if (bucket.TranslucentDraws.Count == 0)
                        continue;

                    var offset = cameraRelative ? renderOrigin.BlockOffset(bx, by) : Vector3.Zero;
                    if (frustumPlanes != null && !BoxInFrustum(frustumPlanes, bucket.Min + offset, bucket.Max + offset))
                        continue;

                    var center = (bucket.Min + bucket.Max) * 0.5f + offset;
                    translucentBucketScratch.Add((bx, by, bucket, offset, Vector3.DistanceSquared(center, eye)));
                }
                translucentBucketScratch.Sort((a, b) => b.DistSq.CompareTo(a.DistSq));
                for (var i = 0; i < translucentBucketScratch.Count; i++)
                {
                    var (_, _, bucket, offset, _) = translucentBucketScratch[i];
                    var model = cameraRelative ? Matrix4x4.CreateTranslation(offset) : Matrix4x4.Identity;
                    gl.UniformMatrix4(uModelLoc, 1, false, (float*)&model);
                    DrawList(bucket.TranslucentDraws, true, null);
                }
            }
            else
            {
                foreach (var ((bx, by), bucket) in blockBuckets)
                {
                    var list = bucket.OpaqueDraws;
                    if (list.Count == 0)
                        continue;

                    var offset = cameraRelative ? renderOrigin.BlockOffset(bx, by) : Vector3.Zero;
                    if (frustumPlanes != null && !BoxInFrustum(frustumPlanes, bucket.Min + offset, bucket.Max + offset))
                        continue;

                    var model = cameraRelative ? Matrix4x4.CreateTranslation(offset) : Matrix4x4.Identity;
                    gl.UniformMatrix4(uModelLoc, 1, false, (float*)&model);
                    DrawList(list, false, null);
                }
            }

            var identity = Matrix4x4.Identity;
            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&identity);
        }

        private static bool BoxInFrustum(Vector4[] planes, Vector3 min, Vector3 max)
        {
            for (var i = 0; i < planes.Length; i++)
            {
                var p = planes[i];
                var x = p.X >= 0f ? max.X : min.X;
                var y = p.Y >= 0f ? max.Y : min.Y;
                var z = p.Z >= 0f ? max.Z : min.Z;
                if (p.X * x + p.Y * y + p.Z * z + p.W < 0f)
                    return false;
            }
            return true;
        }

        public void ClearPortalTunnel()
        {
            portalTunnelObject = null;
            PruneAnimatedCache();
        }

        /// <summary>
        /// Clears cached character-creation preview references and prunes their GPU entries.
        /// </summary>
        public void ClearCharacterPreview()
        {
            previewCharacterObject = null;
            previewBackgroundObject = null;
            PruneAnimatedCache();
        }

        /// <summary>
        /// Right-handed OpenGL perspective projection mapping [near, far] to NDC [-1, +1] (full depth buffer precision).
        /// </summary>
        public static Matrix4x4 CreateOpenGlPerspective(float fovY, float aspect, float near, float far)
        {
            var yScale = 1f / MathF.Tan(fovY * 0.5f);
            var xScale = yScale / aspect;
            var range = near - far;
            return new Matrix4x4(
                xScale, 0f, 0f, 0f,
                0f, yScale, 0f, 0f,
                0f, 0f, (far + near) / range, -1f,
                0f, 0f, 2f * far * near / range, 0f);
        }

        /// <summary>
        /// Renders the 3D Character Creation preview turntable inside the currently active GL viewport/scissor box.
        /// </summary>
        public void RenderCharacterPreview(AnimatedObject character, AnimatedObject background, Vector3 cameraPos, float headingDegrees, float vfovRadians, float aspect)
        {
            if (character == null || animatedBuilder == null)
                return;

            previewCharacterObject = character;
            previewBackgroundObject = background;

            var view = Matrix4x4.CreateLookAt(cameraPos, cameraPos + Vector3.UnitY, Vector3.UnitZ);
            var proj = CreateOpenGlPerspective(vfovRadians, Math.Max(0.1f, aspect), 0.1f, 200f);
            var viewProj = view * proj;
            // Retail gmCG3DView::Update / CreatureMode::CreatureMode lighting: ambient 0.30 white, directional light (0.3, -1.9, 0.65) intensity 2.0 white.
            var previewSky = new SkyState
            {
                AmbientLevel = 0.3f,
                AmbientColor = Vector3.One,
                SunVector = Vector3.Normalize(new Vector3(0.30f, -1.90f, 0.65f)) * 2f,
                SunColor = Vector3.One,
                FogStart = 0f,
                FogEnd = 0f,
                FogColor = Vector3.Zero
            };

            // Retail Frame::set_heading uses clockwise-from-North heading: positive heading rotates CW from above (-angle around +Z).
            var rot = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -headingDegrees * (MathF.PI / 180f));
            Begin(viewProj, cameraPos, previewSky, skyPass: false, indoorOnly: false, overrideLights: Array.Empty<PointLight>(), applySunAmbientBoost: false);
            gl.Enable(EnableCap.DepthTest);
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            if (background != null)
                DrawAnimatedObject(background, Vector3.Zero, Quaternion.Identity, translucent: false);
            DrawAnimatedObject(character, Vector3.Zero, rot, translucent: false);

            gl.Enable(EnableCap.Blend);
            gl.DepthMask(false);
            stateBlendValid = false;
            if (background != null)
                DrawAnimatedObject(background, Vector3.Zero, Quaternion.Identity, translucent: true);
            DrawAnimatedObject(character, Vector3.Zero, rot, translucent: true);
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            gl.Disable(EnableCap.CullFace);

            var identity = Matrix4x4.Identity;
            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&identity);
            gl.Uniform2(uUvOffsetLoc, 0f, 0f);
            gl.Uniform1(uForceFarDepthLoc, 0);
        }

        /// <summary>
        /// Draws the 3D retail Portal Space tunnel (0x02000306 / 0x030005AC) using retail's CreatureMode camera at (0.24, -2.7, 0.88) looking +Y,
        /// rolled by <paramref name="rollDegrees"/> around +Y with retail CreatureMode directional light (0.3, -1.9, 0.65) intensity 2.0.
        /// </summary>
        public void RenderPortalTunnel(AnimatedObject tunnel, float vfovRadians, float aspect, float zNear = 0.1f, float rollDegrees = 0f)
        {
            if (tunnel == null || animatedBuilder == null)
                return;

            portalTunnelObject = tunnel;
            var eyePos = new Vector3(0.24f, -2.7f, 0.88f);
            var rollRad = rollDegrees * (MathF.PI / 180f);
            var up = new Vector3(-MathF.Sin(rollRad), 0f, MathF.Cos(rollRad));
            var view = Matrix4x4.CreateLookAt(eyePos, eyePos + Vector3.UnitY, up);
            var proj = CreateOpenGlPerspective(vfovRadians, aspect, MathF.Max(0.0002f, zNear), 2000f);
            var viewProj = view * proj;
            var portalSky = new SkyState
            {
                AmbientLevel = 0.3f,
                AmbientColor = Vector3.One,
                SunVector = Vector3.Normalize(new Vector3(0.3f, -1.9f, 0.65f)) * 2f,
                SunColor = Vector3.One,
                FogStart = 0f,
                FogEnd = 0f,
                FogColor = Vector3.Zero
            };

            Begin(viewProj, eyePos, portalSky, skyPass: false, indoorOnly: false, overrideLights: Array.Empty<PointLight>(), applySunAmbientBoost: false);
            gl.Disable(EnableCap.CullFace);
            DrawAnimatedObject(tunnel, Vector3.Zero, Quaternion.Identity, translucent: false);

            gl.Enable(EnableCap.Blend);
            gl.DepthMask(false);
            stateBlendValid = false;
            DrawAnimatedObject(tunnel, Vector3.Zero, Quaternion.Identity, translucent: true);
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);

            var identity = Matrix4x4.Identity;
            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&identity);
            gl.Uniform2(uUvOffsetLoc, 0f, 0f);
            gl.Uniform1(uForceFarDepthLoc, 0);
        }

        /// <summary>
        /// Draws the portal-clipped indoor scene (retail PView::DrawCells): stamps visible outside-exit portals into depth after the SeenOutside Z clear,
        /// renders reached rooms in reverse order scissored to their portal views with PVS-scoped lights and retained indoor fog, and draws indoor animated entities and particles.
        /// </summary>
        public void RenderViewerIndoorScene(
            Matrix4x4 viewProjection,
            RenderOrigin cameraOrigin,
            SkyState sky,
            SkyState indoorFog,
            bool indoorOnly,
            int viewportW,
            int viewportH,
            PortalVisibilityResult visibility,
            IEnumerable<ParticleEmitter> indoorEmitters = null,
            Vector3? playerRelPos = null)
        {
            if (uploadedIndoorCells.Count == 0 || visibility == null || visibility.VisibleCells.Count == 0)
                return;

            var fogState = indoorFog ?? sky;
            var indoorSky = new SkyState
            {
                AmbientLevel = sky.AmbientLevel,
                AmbientColor = sky.AmbientColor,
                SunVector = sky.SunVector,
                SunColor = sky.SunColor,
                FogStart = fogState.FogStart,
                FogEnd = fogState.FogEnd,
                FogColor = fogState.FogColor,
                FogEnabled = fogState.FogEnabled
            };

            // Collect lights from the viewer cell's full static PVS (not frustum-clipped portals) so off-screen/overhead lights never pop.
            pvsLightScratch.Clear();
            foreach (var cell in uploadedIndoorCells.Values)
                pvsLightScratch.AddRange(cell.Lights);

            var viewerLightPos = playerRelPos.HasValue ? playerRelPos.Value + new Vector3(0f, 0f, ViewerLightHeight) : Vector3.Zero;
            Func<uint, bool> pvsCellFilter = cellId => cellId == 0 || uploadedIndoorCells.ContainsKey(cellId);
            Begin(viewProjection, Vector3.Zero, indoorSky, false, indoorOnly, pvsLightScratch, includeViewerLight: true, cameraOrigin: cameraOrigin, viewerLightOrigin: viewerLightPos, visibleCellFilter: pvsCellFilter);
            var blockModel = Matrix4x4.CreateTranslation(cameraOrigin.BlockOffset(viewerIndoorBlockX, viewerIndoorBlockY));

            // Retail PView::DrawCells: stamp visible non-dummy outside-exit portals into depth only so walls behind doorways cannot overwrite outdoor scenery.
            if (!indoorOnly && visibility.VisibleOutsidePortals.Count > 0)
            {
                gl.ColorMask(false, false, false, false);
                gl.DepthMask(true);
                gl.Disable(EnableCap.CullFace);
                gl.Disable(EnableCap.Blend);
                gl.Uniform1(uClipLoc, 0);
                gl.Uniform1(uAlphaLoc, 1f);
                gl.UniformMatrix4(uModelLoc, 1, false, (float*)&blockModel);
                gl.Enable(EnableCap.ScissorTest);

                foreach (var (cellId, portal, clipRect) in visibility.VisibleOutsidePortals)
                {
                    if (portal.IsCellBoundaryDummy || !uploadedIndoorCells.TryGetValue(cellId, out var cell) || !cell.PortalMeshes.TryGetValue(portal.PortalIndex, out var mesh))
                        continue;

                    ApplyScissor(clipRect, viewportW, viewportH);
                    gl.BindVertexArray(mesh.Vao);
                    gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)mesh.Count);
                }

                gl.Disable(EnableCap.ScissorTest);
                gl.ColorMask(true, true, true, true);
            }

            var cellRects = new Dictionary<uint, ScreenRect>(visibility.VisibleCells.Count);
            foreach (var (cellId, rect) in visibility.VisibleCells)
                cellRects[cellId] = rect;

            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            gl.Enable(EnableCap.ScissorTest);

            // Opaque pass: reverse traversal order (far-to-near) clipped per cell view rect.
            for (var i = visibility.VisibleCells.Count - 1; i >= 0; i--)
            {
                var (cellId, rect) = visibility.VisibleCells[i];
                if (!uploadedIndoorCells.TryGetValue(cellId, out var cell))
                    continue;

                ApplyScissor(rect, viewportW, viewportH);
                if (cell.OpaqueDraws.Count > 0)
                {
                    gl.UniformMatrix4(uModelLoc, 1, false, (float*)&blockModel);
                    DrawList(cell.OpaqueDraws, false, null);
                }
                DrawDynamic(cell.DynamicObjects, false);
            }

            var viewerSceneOffset = cameraOrigin.BlockOffset(viewerIndoorBlockX, viewerIndoorBlockY);
            DrawIndoorAnimatedList(staticAnimatedObjects, false, activeViewerIndoorScene?.Cells, activeViewerIndoorScene?.BlockPrefix ?? 0u, viewerSceneOffset, cellRects, viewportW, viewportH);
            DrawIndoorAnimatedList(animatedObjects, false, activeViewerIndoorScene?.Cells, activeViewerIndoorScene?.BlockPrefix ?? 0u, viewerSceneOffset, cellRects, viewportW, viewportH);

            gl.Enable(EnableCap.Blend);
            gl.DepthMask(false);
            stateBlendValid = false;
            gl.Enable(EnableCap.ScissorTest);

            for (var i = visibility.VisibleCells.Count - 1; i >= 0; i--)
            {
                var (cellId, rect) = visibility.VisibleCells[i];
                if (!uploadedIndoorCells.TryGetValue(cellId, out var cell))
                    continue;

                ApplyScissor(rect, viewportW, viewportH);
                if (cell.TranslucentDraws.Count > 0)
                {
                    gl.UniformMatrix4(uModelLoc, 1, false, (float*)&blockModel);
                    DrawList(cell.TranslucentDraws, true, null);
                }
                DrawDynamic(cell.DynamicObjects, true);
            }

            DrawIndoorAnimatedList(staticAnimatedObjects, true, activeViewerIndoorScene?.Cells, activeViewerIndoorScene?.BlockPrefix ?? 0u, viewerSceneOffset, cellRects, viewportW, viewportH);
            DrawIndoorAnimatedList(animatedObjects, true, activeViewerIndoorScene?.Cells, activeViewerIndoorScene?.BlockPrefix ?? 0u, viewerSceneOffset, cellRects, viewportW, viewportH);
            gl.Disable(EnableCap.ScissorTest);
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            gl.Disable(EnableCap.CullFace);

            if (indoorEmitters != null)
                RenderParticles(indoorEmitters, viewProjection, Vector3.Zero, indoorSky, indoorOnly, e => e.Indoor && (e.CellId == 0 || visibility.ContainsCell(e.CellId)), pvsLightScratch, cameraOrigin, viewerLightPos, pvsCellFilter);
        }

        /// <summary>
        /// Draws exterior buildings' interior EnvCells strictly through their visible doorway/window portals using stencil masking and
        /// retail's far-plane depth reset inside each visible opening, returning true when at least one building portal was drawn.
        /// </summary>
        public bool RenderOutdoorBuildingInteriors(
            Matrix4x4 viewProjection,
            RenderOrigin cameraOrigin,
            SkyState sky,
            SkyState indoorFog,
            int viewportW,
            int viewportH,
            IReadOnlySet<uint> skipCells = null,
            IEnumerable<ParticleEmitter> indoorEmitters = null,
            Vector3? playerRelPos = null)
        {
            if (uploadedBlockBuildings.Count == 0 || viewportW <= 0 || viewportH <= 0)
                return false;

            const float PlaneBand = 0.0002f;

            var fogState = indoorFog ?? sky;
            var indoorSky = new SkyState
            {
                AmbientLevel = sky.AmbientLevel,
                AmbientColor = sky.AmbientColor,
                SunVector = sky.SunVector,
                SunColor = sky.SunColor,
                FogStart = fogState.FogStart,
                FogEnd = fogState.FogEnd,
                FogColor = fogState.FogColor,
                FogEnabled = fogState.FogEnabled
            };

            var viewerLightPos = playerRelPos.HasValue ? playerRelPos.Value + new Vector3(0f, 0f, ViewerLightHeight) : Vector3.Zero;

            var stencilRef = 0;
            var usedStencil = false;
            var pvsLights = pvsLightScratch;
            var visibleBuildings = visibleBuildingsScratch;

            foreach (var ((bx, by), block) in uploadedBlockBuildings)
            {
                var viewerInBlock = new Vector3((cameraOrigin.BlockX - bx) * RenderOrigin.BlockLength + cameraOrigin.Local.X, (cameraOrigin.BlockY - by) * RenderOrigin.BlockLength + cameraOrigin.Local.Y, cameraOrigin.Local.Z);
                var blockModel = Matrix4x4.CreateTranslation(cameraOrigin.BlockOffset(bx, by));
                var blockViewProj = blockModel * viewProjection;

                foreach (var pooled in visibleBuildings.Values)
                {
                    pooled.Reset();
                    buildingGroupPool.Push(pooled);
                }
                visibleBuildings.Clear();
                foreach (var (portal, vao, _, count) in block.Portals)
                {
                    if (skipCells != null && skipCells.Contains(portal.OtherCellId))
                        continue;

                    var dist = Vector3.Dot(viewerInBlock, portal.PlaneNormal) + portal.PlaneD;
                    if (portal.OutgoingFromPositiveSide ? dist <= PlaneBand : dist >= -PlaneBand)
                        continue;

                    var clippedPoly = PortalVisibility.ProjectPolygonVerticesNdc(portal.WorldVertices, in blockViewProj);
                    var clipped = clippedPoly != null ? PortalVisibility.BoundsOfPolygon(clippedPoly) : ScreenRect.Empty;
                    if (clipped.IsEmpty)
                        continue;

                    var vis = PortalVisibility.ComputeFromEntry(
                        block.Scene.Cells,
                        block.Scene.BlockPrefix,
                        portal.OtherCellId,
                        portal.OtherPortalIndex,
                        portal.StabCells,
                        clipped,
                        viewerInBlock,
                        in blockViewProj,
                        clippedPoly);
                    if (vis.VisibleCells.Count == 0)
                        continue;

                    if (!visibleBuildings.TryGetValue(portal.BuildingIndex, out var group))
                    {
                        group = buildingGroupPool.Count > 0 ? buildingGroupPool.Pop() : new BuildingPortalGroup();
                        visibleBuildings[portal.BuildingIndex] = group;
                    }

                    group.Portals.Add((vao, count, clipped));
                    group.UnionClip = group.UnionClip.Union(clipped);
                    foreach (var (cellId, rect) in vis.VisibleCells)
                    {
                        if (group.CellRects.TryGetValue(cellId, out var existing))
                            group.CellRects[cellId] = existing.Union(rect);
                        else
                        {
                            group.CellRects[cellId] = rect;
                            group.CellOrder.Add(cellId);
                        }
                    }
                }

                // Group openings per building so Pass B resets depth once across all visible doorways/windows without clobbering sibling portals.
                foreach (var (buildingIndex, group) in visibleBuildings)
                {
                    if (++stencilRef > 255)
                    {
                        gl.Disable(EnableCap.ScissorTest);
                        gl.StencilMask(0xFF);
                        gl.Clear(ClearBufferMask.StencilBufferBit);
                        stencilRef = 1;
                    }

                    usedStencil = true;
                    pvsLights.Clear();
                    var buildingPvs = block.BuildingCells.TryGetValue(buildingIndex, out var fullCells) && fullCells.Count > 0 ? fullCells : null;
                    if (buildingPvs != null)
                    {
                        foreach (var cellId in buildingPvs)
                            if (block.Cells.TryGetValue(cellId, out var c))
                                pvsLights.AddRange(c.Lights);
                    }
                    else
                    {
                        foreach (var cellId in group.CellOrder)
                            if (block.Cells.TryGetValue(cellId, out var c))
                                pvsLights.AddRange(c.Lights);
                    }

                    Func<uint, bool> buildingCellFilter = buildingPvs != null
                        ? cellId => cellId != 0 && buildingPvs.Contains(cellId)
                        : cellId => cellId != 0 && group.CellRects.ContainsKey(cellId);
                    Begin(viewProjection, Vector3.Zero, indoorSky, false, false, pvsLights, includeViewerLight: true, cameraOrigin: cameraOrigin, viewerLightOrigin: viewerLightPos, visibleCellFilter: buildingCellFilter);
                    gl.Enable(EnableCap.StencilTest);
                    gl.Enable(EnableCap.ScissorTest);

                    // Pass A: mark unoccluded pixels of all visible doorway/window openings of this building into stencil.
                    gl.ColorMask(false, false, false, false);
                    gl.DepthMask(false);
                    gl.DepthFunc(DepthFunction.Lequal);
                    gl.Disable(EnableCap.CullFace);
                    gl.Disable(EnableCap.Blend);
                    gl.Uniform1(uClipLoc, 0);
                    gl.Uniform1(uAlphaLoc, 1f);
                    gl.UniformMatrix4(uModelLoc, 1, false, (float*)&blockModel);
                    gl.StencilMask(0xFF);
                    gl.StencilFunc(StencilFunction.Always, stencilRef, 0xFF);
                    gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Replace);
                    foreach (var (vao, count, clip) in group.Portals)
                    {
                        ApplyScissor(clip, viewportW, viewportH);
                        gl.BindVertexArray(vao);
                        gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)count);
                    }

                    // Pass B: reset depth to far plane (0.999999) inside visible opening pixels so outdoor terrain behind doorways never hides basements.
                    gl.DepthMask(true);
                    gl.DepthFunc(DepthFunction.Always);
                    gl.StencilMask(0x00);
                    gl.StencilFunc(StencilFunction.Equal, stencilRef, 0xFF);
                    gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Keep);
                    gl.Uniform1(uForceFarDepthLoc, 1);
                    foreach (var (vao, count, clip) in group.Portals)
                    {
                        ApplyScissor(clip, viewportW, viewportH);
                        gl.BindVertexArray(vao);
                        gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)count);
                    }
                    gl.Uniform1(uForceFarDepthLoc, 0);

                    // Pass C: draw portal-clipped interior cells and indoor objects once inside the building's stenciled openings.
                    gl.ColorMask(true, true, true, true);
                    gl.DepthFunc(DepthFunction.Lequal);
                    gl.Enable(EnableCap.CullFace);
                    gl.CullFace(TriangleFace.Back);
                    InvalidateDrawState();

                    for (var i = group.CellOrder.Count - 1; i >= 0; i--)
                    {
                        var cellId = group.CellOrder[i];
                        if (!block.Cells.TryGetValue(cellId, out var cell))
                            continue;

                        ApplyScissor(group.CellRects[cellId], viewportW, viewportH);
                        if (cell.OpaqueDraws.Count > 0)
                        {
                            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&blockModel);
                            DrawList(cell.OpaqueDraws, false, null);
                        }
                        DrawDynamic(cell.DynamicObjects, false);
                    }

                    ApplyScissor(group.UnionClip, viewportW, viewportH);
                    var bldgOffset = cameraOrigin.BlockOffset(bx, by);
                    Func<AnimatedObject, bool> portalAnimFilter = obj =>
                        obj.Indoor && obj.CellId != 0
                        && TryResolveIndoorObjectRect(obj, ResolveAnimatedOrigin(obj), block.Scene.Cells, block.Scene.BlockPrefix, bldgOffset, group.CellRects, out _);
                    DrawAnimatedList(staticAnimatedObjects, false, portalAnimFilter);
                    DrawAnimatedList(animatedObjects, false, portalAnimFilter);

                    gl.Enable(EnableCap.Blend);
                    gl.DepthMask(false);
                    InvalidateDrawState();
                    for (var i = group.CellOrder.Count - 1; i >= 0; i--)
                    {
                        var cellId = group.CellOrder[i];
                        if (!block.Cells.TryGetValue(cellId, out var cell))
                            continue;

                        ApplyScissor(group.CellRects[cellId], viewportW, viewportH);
                        if (cell.TranslucentDraws.Count > 0)
                        {
                            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&blockModel);
                            DrawList(cell.TranslucentDraws, true, null);
                        }
                        DrawDynamic(cell.DynamicObjects, true);
                    }

                    ApplyScissor(group.UnionClip, viewportW, viewportH);
                    DrawAnimatedList(staticAnimatedObjects, true, portalAnimFilter);
                    DrawAnimatedList(animatedObjects, true, portalAnimFilter);
                    gl.DepthMask(true);
                    gl.Disable(EnableCap.Blend);
                    gl.Disable(EnableCap.CullFace);

                    if (indoorEmitters != null)
                        RenderParticles(indoorEmitters, viewProjection, Vector3.Zero, indoorSky, false, e => e.Indoor && e.CellId != 0 && group.CellRects.ContainsKey(e.CellId), pvsLights, cameraOrigin, viewerLightPos, buildingCellFilter);
                }
            }

            if (usedStencil)
            {
                gl.Disable(EnableCap.ScissorTest);
                gl.Disable(EnableCap.StencilTest);
                gl.StencilMask(0xFF);
                gl.DepthFunc(DepthFunction.Lequal);
                gl.ColorMask(true, true, true, true);
                gl.DepthMask(true);
            }

            return usedStencil;
        }

        private void ApplyScissor(in ScreenRect rect, int viewportW, int viewportH)
        {
            var x0 = Math.Clamp((int)MathF.Floor((rect.MinX * 0.5f + 0.5f) * viewportW) - 1, 0, viewportW);
            var y0 = Math.Clamp((int)MathF.Floor((rect.MinY * 0.5f + 0.5f) * viewportH) - 1, 0, viewportH);
            var x1 = Math.Clamp((int)MathF.Ceiling((rect.MaxX * 0.5f + 0.5f) * viewportW) + 1, 0, viewportW);
            var y1 = Math.Clamp((int)MathF.Ceiling((rect.MaxY * 0.5f + 0.5f) * viewportH) + 1, 0, viewportH);
            gl.Scissor(x0, y0, (uint)Math.Max(0, x1 - x0), (uint)Math.Max(0, y1 - y0));
        }

        // Retail get_degrade (0x51EFC0) + calc_draw_frame billboarding (modes 2..5).
        private static (DegradeBand Band, Vector3 Target) SelectDegradeBand(DegradeBand[] bands, Vector3 renderOrigin, Vector3 eye, float scaleZ, bool indoor, Vector3 cellOriginOffset = default)
        {
            const float DegradeDistance = 50f;
            const float Bias = 1f;

            // Retail viewer_heading points away from the viewer (obj - eye) so billboard front faces (-Y) face the camera.
            var fromEye = renderOrigin - eye;
            var rawDist = fromEye.Length();
            var target = rawDist > 0.0002f ? fromEye / rawDist : Vector3.UnitZ;
            if (!indoor)
            {
                // Outdoors past 50 m, retail uses the 2D horizontal distance and level heading to the 24 m land cell center.
                var worldLocalX = renderOrigin.X + cellOriginOffset.X;
                var worldLocalY = renderOrigin.Y + cellOriginOffset.Y;
                var dx = MathF.Floor(worldLocalX / 24f) * 24f + 12f - (eye.X + cellOriginOffset.X);
                var dy = MathF.Floor(worldLocalY / 24f) * 24f + 12f - (eye.Y + cellOriginOffset.Y);
                var d2d = MathF.Sqrt(dx * dx + dy * dy);
                if (d2d > DegradeDistance)
                {
                    rawDist = d2d;
                    target = new Vector3(dx / d2d, dy / d2d, 0f);
                }
            }

            var scaledDist = scaleZ > 0.001f ? rawDist / scaleZ : rawDist;
            var d = MathF.Abs(scaledDist) - DegradeDistance;
            if (d < 0f)
                d = 0f;

            var band = bands[bands.Length - 1];
            for (var i = 0; i < bands.Length; i++)
            {
                var b = bands[i];
                var threshold = Bias < 0f ? b.IdealDist + (b.IdealDist - b.MinDist) * Bias : b.IdealDist - (b.IdealDist - b.MaxDist) * Bias;
                if (d < threshold)
                {
                    band = b;
                    break;
                }
            }

            return (band, target);
        }

        private static bool SphereInFrustum(Vector4[] planes, Vector3 center, float radius)
        {
            for (var i = 0; i < planes.Length; i++)
            {
                var p = planes[i];
                if (p.X * center.X + p.Y * center.Y + p.Z * center.Z + p.W < -radius)
                    return false;
            }
            return true;
        }

        private void DrawDynamic(List<DynamicObject> objects, bool translucent, Vector4[] frustumPlanes = null)
        {
            if (objects.Count == 0)
                return;

            var cellOffset = cameraRelative ? renderOrigin.Local : Vector3.Zero;
            var uploadedModel = false;
            if (translucent)
            {
                translucentDynamicScratch.Clear();
                for (var i = 0; i < objects.Count; i++)
                {
                    var obj = objects[i];
                    var pos = cameraRelative
                        ? (obj.HasLocalOrigin ? renderOrigin.ToRelative(obj.BlockX, obj.BlockY, obj.LocalOrigin) : renderOrigin.ToRelativeWorld(obj.WorldOrigin))
                        : obj.WorldOrigin;
                    var (band, _) = SelectDegradeBand(obj.Bands, pos, eye, obj.Scale.Z, obj.Indoor, cellOffset);
                    if (band.GfxId == 0 || !sharedGfxMeta.TryGetValue(band.GfxId, out var meta) || !meta.HasTranslucent)
                        continue;

                    if (frustumPlanes != null)
                    {
                        var maxScale = MathF.Max(MathF.Abs(obj.Scale.X), MathF.Max(MathF.Abs(obj.Scale.Y), MathF.Abs(obj.Scale.Z)));
                        if (!SphereInFrustum(frustumPlanes, pos, meta.BoundRadius * maxScale))
                            continue;
                    }

                    translucentDynamicScratch.Add((obj, pos, Vector3.DistanceSquared(pos, eye)));
                }
                if (translucentDynamicScratch.Count == 0)
                    return;

                translucentDynamicScratch.Sort((a, b) => b.DistSq.CompareTo(a.DistSq));
                for (var i = 0; i < translucentDynamicScratch.Count; i++)
                {
                    var (obj, pos, _) = translucentDynamicScratch[i];
                    var (band, target) = SelectDegradeBand(obj.Bands, pos, eye, obj.Scale.Z, obj.Indoor, cellOffset);
                    if (band.GfxId == 0 || !sharedGfxDraws.TryGetValue(band.GfxId, out var meshDraws) || meshDraws.Count == 0)
                        continue;

                    var model = BuildBillboardMatrix(pos, obj.WorldOrientation, obj.Scale, band.Mode, target);
                    gl.UniformMatrix4(uModelLoc, 1, false, (float*)&model);
                    uploadedModel = true;
                    for (var j = 0; j < meshDraws.Count; j++)
                    {
                        var draw = meshDraws[j];
                        draw.Indoor = obj.Indoor;
                        DrawOne(draw, true, null, useDetailOverride: obj.IsBuilding && !draw.BaseBlend);
                    }
                }
            }
            else
            {
                for (var i = 0; i < objects.Count; i++)
                {
                    var obj = objects[i];
                    var pos = cameraRelative
                        ? (obj.HasLocalOrigin ? renderOrigin.ToRelative(obj.BlockX, obj.BlockY, obj.LocalOrigin) : renderOrigin.ToRelativeWorld(obj.WorldOrigin))
                        : obj.WorldOrigin;
                    var (band, target) = SelectDegradeBand(obj.Bands, pos, eye, obj.Scale.Z, obj.Indoor, cellOffset);
                    if (band.GfxId == 0 || !sharedGfxMeta.TryGetValue(band.GfxId, out var meta) || !meta.HasOpaque)
                        continue;

                    if (frustumPlanes != null)
                    {
                        var maxScale = MathF.Max(MathF.Abs(obj.Scale.X), MathF.Max(MathF.Abs(obj.Scale.Y), MathF.Abs(obj.Scale.Z)));
                        if (!SphereInFrustum(frustumPlanes, pos, meta.BoundRadius * maxScale))
                            continue;
                    }

                    if (!sharedGfxDraws.TryGetValue(band.GfxId, out var meshDraws) || meshDraws.Count == 0)
                        continue;

                    var model = BuildBillboardMatrix(pos, obj.WorldOrientation, obj.Scale, band.Mode, target);
                    gl.UniformMatrix4(uModelLoc, 1, false, (float*)&model);
                    uploadedModel = true;
                    for (var j = 0; j < meshDraws.Count; j++)
                    {
                        var draw = meshDraws[j];
                        draw.Indoor = obj.Indoor;
                        DrawOne(draw, false, null, useDetailOverride: obj.IsBuilding && !draw.BaseBlend);
                    }
                }
            }

            if (uploadedModel)
            {
                var identity = Matrix4x4.Identity;
                gl.UniformMatrix4(uModelLoc, 1, false, (float*)&identity);
            }
        }

        private static Matrix4x4 BuildBillboardMatrix(Vector3 origin, Quaternion orientation, Vector3 scale, int mode, Vector3 target)
        {
            var rot = Matrix4x4.CreateFromQuaternion(orientation);
            if (mode == 2)
            {
                // Full billboard: align local +Y away from viewer so front faces (-Y) face the camera, keeping +Z upright.
                var y = target;
                var x = Vector3.Cross(y, Vector3.UnitZ);
                if (x.LengthSquared() < 1e-6f)
                    x = Vector3.UnitX;
                else
                    x = Vector3.Normalize(x);
                var z = Vector3.Cross(x, y);
                rot = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
            }
            else if (mode >= 3 && mode <= 5)
            {
                // Retail rotate_around_axis_to_vector (axis 0=X, 1=Y, 2=Z; mode 5 = upright foliage card).
                var r0 = new Vector3(rot.M11, rot.M12, rot.M13);
                var r1 = new Vector3(rot.M21, rot.M22, rot.M23);
                var r2 = new Vector3(rot.M31, rot.M32, rot.M33);
                var a = mode == 3 ? r0 : mode == 4 ? r1 : r2;
                var p = target - a * Vector3.Dot(a, target);
                if (p.LengthSquared() > 1e-8f)
                {
                    p = Vector3.Normalize(p);
                    if (MathF.Abs(Vector3.Dot(p, a)) <= 0.001f)
                    {
                        var cross = Vector3.Cross(p, a);
                        if (mode == 3)
                        {
                            r2 = p;
                            r1 = cross;
                        }
                        else if (mode == 4)
                        {
                            r0 = p;
                            r2 = cross;
                        }
                        else
                        {
                            r1 = p;
                            r0 = cross;
                        }
                        rot = new Matrix4x4(
                            r0.X, r0.Y, r0.Z, 0,
                            r1.X, r1.Y, r1.Z, 0,
                            r2.X, r2.Y, r2.Z, 0,
                            0, 0, 0, 1);
                    }
                }
            }

            return Matrix4x4.CreateScale(scale) * rot * Matrix4x4.CreateTranslation(origin);
        }

        private void Begin(Matrix4x4 viewProjection, Vector3 eye, SkyState sky, bool skyPass, bool indoorOnly = false, IReadOnlyList<PointLight> overrideLights = null, bool includeViewerLight = false, RenderOrigin? cameraOrigin = null, Vector3? viewerLightOrigin = null, Func<uint, bool> visibleCellFilter = null, bool applySunAmbientBoost = true)
        {
            cameraRelative = cameraOrigin.HasValue;
            renderOrigin = cameraOrigin ?? default;
            var shaderEye = cameraRelative ? Vector3.Zero : eye;
            var ambient = indoorOnly
                ? new Vector3(0.2f)
                : (applySunAmbientBoost ? sky.AmbientColor * (sky.AmbientLevel + sky.SunVector.Length() * 0.2f) : sky.AmbientColor * sky.AmbientLevel);
            gl.UseProgram(program);
            gl.VertexAttrib3(3, 0f, 0f, 0f);
            gl.UniformMatrix4(uViewProjLoc, 1, false, (float*)&viewProjection);
            gl.Uniform3(uEyeLoc, shaderEye.X, shaderEye.Y, shaderEye.Z);
            gl.Uniform3(uSunVectorLoc, indoorOnly ? 0f : sky.SunVector.X, indoorOnly ? 0f : sky.SunVector.Y, indoorOnly ? 0f : sky.SunVector.Z);
            gl.Uniform3(uSunColorLoc, sky.SunColor.X, sky.SunColor.Y, sky.SunColor.Z);
            gl.Uniform3(uAmbientLoc, ambient.X, ambient.Y, ambient.Z);
            gl.Uniform2(uFogRangeLoc, sky.FogStart, skyPass || !sky.FogEnabled ? 0f : sky.FogEnd);
            gl.Uniform3(uFogColorLoc, sky.FogColor.X, sky.FogColor.Y, sky.FogColor.Z);
            gl.Uniform1(uTextureLoc, 0);
            gl.Uniform1(uDetailLoc, 1);
            gl.Uniform1(uDetailTilingLoc, detailTiling);
            gl.Uniform1(uDetailEnabledLoc, 0);
            boundDetailTexture = detailTexture;
            boundDetailTiling = detailTiling;
            if (detailTexture != 0)
            {
                gl.ActiveTexture(TextureUnit.Texture1);
                gl.BindTexture(TextureTarget.Texture2D, detailTexture);
            }
            gl.ActiveTexture(TextureUnit.Texture0);
            InvalidateDrawState();
            skyMode = skyPass;
            var identity = Matrix4x4.Identity;
            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&identity);
            gl.Uniform2(uUvOffsetLoc, 0f, 0f);
            gl.Uniform1(uForceFarDepthLoc, 0);
            activeDynamicLightCount = 0;
            activeTotalLightCount = 0;

            // Retail outdoors uses sun + ambient only (zero outdoor point lights); indoors shares an 8-light D3DLIGHT_POINT budget (dynamic lights first, then nearest static PVS lights for unbaked meshes).
            if (!skyPass && (indoorOnly || includeViewerLight || overrideLights != null))
            {
                activeLightBuffer.Clear();
                if (indoorOnly || includeViewerLight)
                {
                    activeLightBuffer.Add(new PointLight
                    {
                        Position = viewerLightOrigin ?? shaderEye,
                        Color = Vector3.One,
                        Intensity = ViewerLightIntensity,
                        Falloff = ViewerLightFalloff
                    });

                    // Collect hardware dynamic point lights from live indoor animated objects and their held children (e.g. torches, glowing creatures/items).
                    if (animatedObjects.Count > 0)
                    {
                        lightScratch.Clear();
                        for (var i = 0; i < animatedObjects.Count; i++)
                        {
                            var obj = animatedObjects[i];
                            if (!obj.Indoor || obj.Hidden)
                                continue;
                            if (visibleCellFilter != null && !visibleCellFilter(obj.CellId))
                                continue;

                            var rootRel = ResolveAnimatedOrigin(obj);
                            CollectAnimatedDynamicLights(obj, rootRel, obj.WorldOrientation, shaderEye);
                        }
                        if (lightScratch.Count > 0)
                        {
                            lightScratch.Sort((a, b) => a.DistSq.CompareTo(b.DistSq));
                            var dynTake = Math.Min(MaxDynamicLights - activeLightBuffer.Count, lightScratch.Count);
                            for (var i = 0; i < dynTake; i++)
                                activeLightBuffer.Add(lightScratch[i].Light);
                        }
                    }
                }

                activeDynamicLightCount = activeLightBuffer.Count;

                // Append nearest in-range static PVS lights into remaining hardware slots (up to 8 total) for unbaked indoor meshes.
                var sourceLights = overrideLights ?? (indoorOnly ? pointLights : null);
                var remaining = MaxShaderLights - activeDynamicLightCount;
                if (remaining > 0 && sourceLights != null && sourceLights.Count > 0)
                {
                    lightScratch.Clear();
                    for (var i = 0; i < sourceLights.Count; i++)
                    {
                        var l = sourceLights[i];
                        var relPos = cameraRelative ? renderOrigin.ToRelativeWorld(l.Position) : l.Position;
                        var distSq = Vector3.DistanceSquared(relPos, shaderEye);
                        var maxRange = l.Falloff * 1.5f + 32f;
                        if (distSq <= maxRange * maxRange)
                            lightScratch.Add((new PointLight { Position = relPos, Color = l.Color, Intensity = l.Intensity, Falloff = l.Falloff }, distSq));
                    }
                    lightScratch.Sort((a, b) => a.DistSq.CompareTo(b.DistSq));
                    var take = Math.Min(remaining, lightScratch.Count);
                    for (var i = 0; i < take; i++)
                        activeLightBuffer.Add(lightScratch[i].Light);
                }

                activeTotalLightCount = activeLightBuffer.Count;
                for (var i = 0; i < activeTotalLightCount; i++)
                {
                    var light = activeLightBuffer[i];
                    gl.Uniform3(uLightPosLoc[i], light.Position.X, light.Position.Y, light.Position.Z);
                    gl.Uniform3(uLightColorLoc[i], light.Color.X, light.Color.Y, light.Color.Z);
                    gl.Uniform1(uLightIntensityLoc[i], light.Intensity);
                    gl.Uniform1(uLightFalloffLoc[i], light.Falloff);
                }
            }
            this.eye = shaderEye;
        }

        private bool skyMode;
        private int activeDynamicLightCount;
        private int activeTotalLightCount;
        private Vector3 eye;
        private bool cameraRelative;
        private RenderOrigin renderOrigin;

        private Vector3 ResolveAnimatedOrigin(AnimatedObject obj)
        {
            if (!cameraRelative)
                return obj.WorldOrigin;

            return obj.HasLocalOrigin
                ? renderOrigin.ToRelative(obj.CellId, obj.LocalOrigin)
                : renderOrigin.ToRelativeWorld(obj.WorldOrigin);
        }

        private void CollectAnimatedDynamicLights(AnimatedObject obj, Vector3 rootOrigin, Quaternion rootOrientation, Vector3 shaderEye)
        {
            if (obj == null || obj.Hidden)
                return;

            if (!obj.EffectiveNoDraw && obj.EffectiveLightsEnabled && obj.SetupLights != null)
                foreach (var info in obj.SetupLights)
                {
                    if (info.Falloff <= 0f || info.Intensity <= 0f)
                        continue;

                    var lPos = rootOrigin + Vector3.Transform(info.ViewerSpaceLocation.Origin, rootOrientation);
                    var distSq = Vector3.DistanceSquared(lPos, shaderEye);
                    var maxRange = info.Falloff * 1.5f + 32f;
                    if (distSq <= maxRange * maxRange)
                    {
                        var c = info.Color;
                        lightScratch.Add((new PointLight
                        {
                            Position = lPos,
                            Color = new Vector3((c >> 16 & 0xFF) / 255f, (c >> 8 & 0xFF) / 255f, (c & 0xFF) / 255f),
                            Intensity = info.Intensity,
                            Falloff = info.Falloff
                        }, distSq));
                    }
                }

            foreach (var attached in obj.Children)
            {
                var (childOrigin, childRot) = obj.GetChildWorldTransform(attached.Location, rootOrigin, rootOrientation, obj.Scale);
                CollectAnimatedDynamicLights(attached.Child, childOrigin, childRot, shaderEye);
            }
        }

        private bool TryResolveIndoorObjectRect(
            AnimatedObject obj,
            Vector3 cameraRelOrigin,
            IReadOnlyDictionary<uint, IndoorCellData> sceneCells,
            uint blockPrefix,
            Vector3 sceneBlockOffset,
            Dictionary<uint, ScreenRect> cellRects,
            out ScreenRect rect)
        {
            rect = ScreenRect.Empty;
            if (!obj.Indoor)
                return false;
            if (obj.CellId == 0)
                return true;

            var matched = cellRects.TryGetValue(obj.CellId, out rect);
            if (!matched)
                rect = ScreenRect.Empty;

            if (sceneCells != null && sceneCells.ContainsKey(obj.CellId))
            {
                var originInScene = cameraRelOrigin - sceneBlockOffset;
                var (sphereCenter, sphereRadius) = obj.GetSelectionSphere(originInScene);
                PortalVisibility.CollectShadowCells(sceneCells, blockPrefix, obj.CellId, sphereCenter, MathF.Max(0.5f, sphereRadius), shadowCellScratch);
                for (var i = 0; i < shadowCellScratch.Count; i++)
                    if (cellRects.TryGetValue(shadowCellScratch[i], out var shadowRect))
                    {
                        matched = true;
                        rect = rect.Union(shadowRect);
                    }
            }

            return matched;
        }

        private void DrawIndoorAnimatedList(
            List<AnimatedObject> objects,
            bool translucent,
            IReadOnlyDictionary<uint, IndoorCellData> sceneCells,
            uint blockPrefix,
            Vector3 sceneBlockOffset,
            Dictionary<uint, ScreenRect> cellRects,
            int viewportW,
            int viewportH)
        {
            if (objects.Count == 0 || animatedBuilder == null)
                return;

            if (translucent)
            {
                translucentAnimatedScratch.Clear();
                for (var i = 0; i < objects.Count; i++)
                {
                    var obj = objects[i];
                    var origin = ResolveAnimatedOrigin(obj);
                    if (!TryResolveIndoorObjectRect(obj, origin, sceneCells, blockPrefix, sceneBlockOffset, cellRects, out _))
                        continue;
                    translucentAnimatedScratch.Add((obj, origin, Vector3.DistanceSquared(origin, eye)));
                }
                translucentAnimatedScratch.Sort((a, b) => b.DistSq.CompareTo(a.DistSq));
                for (var i = 0; i < translucentAnimatedScratch.Count; i++)
                {
                    var (obj, origin, _) = translucentAnimatedScratch[i];
                    if (obj.CellId != 0 && TryResolveIndoorObjectRect(obj, origin, sceneCells, blockPrefix, sceneBlockOffset, cellRects, out var rect) && !rect.IsEmpty)
                    {
                        gl.Enable(EnableCap.ScissorTest);
                        ApplyScissor(rect, viewportW, viewportH);
                    }
                    else
                        gl.Disable(EnableCap.ScissorTest);

                    DrawAnimatedObject(obj, origin, obj.WorldOrientation, true);
                }
            }
            else
            {
                foreach (var obj in objects)
                {
                    var origin = ResolveAnimatedOrigin(obj);
                    if (!TryResolveIndoorObjectRect(obj, origin, sceneCells, blockPrefix, sceneBlockOffset, cellRects, out var rect))
                        continue;

                    if (obj.CellId != 0 && !rect.IsEmpty)
                    {
                        gl.Enable(EnableCap.ScissorTest);
                        ApplyScissor(rect, viewportW, viewportH);
                    }
                    else
                        gl.Disable(EnableCap.ScissorTest);

                    DrawAnimatedObject(obj, origin, obj.WorldOrientation, false);
                }
            }

            var identity = Matrix4x4.Identity;
            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&identity);
            gl.Uniform2(uUvOffsetLoc, 0f, 0f);
            gl.Uniform1(uForceFarDepthLoc, 0);
        }

        private void DrawAnimatedList(List<AnimatedObject> objects, bool translucent, Func<AnimatedObject, bool> filter = null, Vector4[] frustumPlanes = null)
        {
            if (objects.Count == 0 || animatedBuilder == null)
                return;

            if (translucent)
            {
                translucentAnimatedScratch.Clear();
                for (var i = 0; i < objects.Count; i++)
                {
                    var obj = objects[i];
                    if (filter != null && !filter(obj))
                        continue;

                    var rootOrigin = ResolveAnimatedOrigin(obj);
                    if (frustumPlanes != null && !obj.IsLocalPlayer && !SphereInFrustum(frustumPlanes, obj, rootOrigin))
                        continue;

                    translucentAnimatedScratch.Add((obj, rootOrigin, Vector3.DistanceSquared(rootOrigin, eye)));
                }
                translucentAnimatedScratch.Sort((a, b) => b.DistSq.CompareTo(a.DistSq));
                for (var i = 0; i < translucentAnimatedScratch.Count; i++)
                {
                    var (obj, rootOrigin, _) = translucentAnimatedScratch[i];
                    DrawAnimatedObject(obj, rootOrigin, obj.WorldOrientation, true);
                }
            }
            else
            {
                foreach (var obj in objects)
                {
                    if (filter != null && !filter(obj))
                        continue;

                    var rootOrigin = ResolveAnimatedOrigin(obj);
                    if (frustumPlanes != null && !obj.IsLocalPlayer && !SphereInFrustum(frustumPlanes, obj, rootOrigin))
                        continue;

                    DrawAnimatedObject(obj, rootOrigin, obj.WorldOrientation, false);
                }
            }

            var identity = Matrix4x4.Identity;
            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&identity);
            gl.Uniform2(uUvOffsetLoc, 0f, 0f);
            gl.Uniform1(uForceFarDepthLoc, 0);
        }

        private static bool SphereInFrustum(Vector4[] planes, AnimatedObject obj, Vector3 rootOrigin)
        {
            var (center, radius) = obj.GetSelectionSphere(rootOrigin);
            var pad = MathF.Max(radius, 1f) + 2f;
            for (var i = 0; i < planes.Length; i++)
            {
                var p = planes[i];
                var len = MathF.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z);
                if (p.X * center.X + p.Y * center.Y + p.Z * center.Z + p.W < -pad * len)
                    return false;
            }
            return true;
        }

        private void DrawAnimatedObject(AnimatedObject obj, Vector3 rootOrigin, Quaternion rootOrientation, bool translucent, float inheritedFadeAlpha = 1f)
        {
            if (obj.Hidden)
                return;

            var hooks = obj.Sequencer.Hooks;
            var effectiveFade = Math.Clamp(obj.LocalFadeAlpha * inheritedFadeAlpha, 0f, 1f);
            var localFadeTrans = 1f - effectiveFade;
            var objTranslucency = Math.Clamp(MathF.Max(MathF.Max(obj.Translucency, hooks.CurrentTranslucency), localFadeTrans), 0f, 1f);

            // Retail CPartArray::SetNoDrawInternal and SetTranslucencyInternal are non-hierarchical; children still draw when only parent NoDraw/translucency hides the parent.
            if (!obj.EffectiveNoDraw && objTranslucency < 1f)
            {
                var effectiveScale = obj.EffectiveScale;
                var entry = EnsureAnimatedEntry(obj);
                for (var i = 0; i < obj.Parts.Count; i++)
                {
                    var partEntry = entry.Parts[i];
                    if (partEntry == null)
                        continue;

                    var partTrans = hooks.PartTranslucency.TryGetValue(i, out var pTr) && pTr.Active ? Math.Clamp(MathF.Max(objTranslucency, pTr.Value), 0f, 1f) : objTranslucency;
                    if (partTrans >= 1f)
                        continue;

                    float? emissiveOverride = hooks.PartLuminous.TryGetValue(i, out var pLum) && pLum.Active ? pLum.Value : hooks.CurrentLuminous;
                    float? diffuseOverride = hooks.PartDiffuse.TryGetValue(i, out var pDiff) && pDiff.Active ? pDiff.Value : hooks.CurrentDiffuse;
                    var hasPartUv = hooks.PartTexOffset.TryGetValue(i, out var pUv);
                    var uvOffset = hasPartUv ? pUv : hooks.TexOffset;
                    var forceWrap = uvOffset != Vector2.Zero || hooks.TexVelocity != Vector2.Zero || hooks.PartTexVelocity.ContainsKey(i);

                    List<Draw> partDraws;
                    Matrix4x4 model;
                    if (partEntry.Bands != null)
                    {
                        var part = obj.Parts[i];
                        var (partPos, partRot) = obj.GetPartWorldPose(i, rootOrigin, rootOrientation, obj.Scale);
                        var (band, target) = SelectDegradeBand(partEntry.Bands, partPos, eye, part.DefaultScale.Z * effectiveScale, obj.Indoor, cameraRelative ? renderOrigin.Local : Vector3.Zero);
                        if (band.GfxId == 0)
                            continue;

                        partDraws = GetOrCreateAnimatedBandDraws(obj, part, partEntry, band.GfxId);
                        if (partDraws == null || partDraws.Count == 0)
                            continue;

                        var meshScale = part.DefaultScale * effectiveScale;
                        model = band.Mode != 1
                            ? BuildBillboardMatrix(partPos, partRot, meshScale, band.Mode, target)
                            : Matrix4x4.CreateScale(meshScale) * Matrix4x4.CreateFromQuaternion(partRot) * Matrix4x4.CreateTranslation(partPos);
                    }
                    else
                    {
                        partDraws = partEntry.DefaultDraws;
                        if (partDraws == null || partDraws.Count == 0)
                            continue;

                        model = obj.GetPartWorldMatrix(i, rootOrigin, rootOrientation, obj.Scale);
                    }

                    gl.UniformMatrix4(uModelLoc, 1, false, (float*)&model);
                    gl.Uniform2(uUvOffsetLoc, uvOffset.X, uvOffset.Y);

                    foreach (var draw in partDraws)
                    {
                        draw.Indoor = obj.Indoor;
                        DrawOne(draw, translucent, null, partTrans > 0f ? 1f - partTrans : null, emissiveOverride, diffuseOverride, forceWrap: forceWrap);
                    }
                }
            }

            foreach (var attached in obj.Children)
            {
                var (childOrigin, childRot) = obj.GetChildWorldTransform(attached.Location, rootOrigin, rootOrientation, obj.Scale);
                DrawAnimatedObject(attached.Child, childOrigin, childRot, translucent, effectiveFade);
            }
        }

        private List<Draw> GetOrCreateAnimatedBandDraws(AnimatedObject obj, ResolvedPart part, AnimatedPartEntry partEntry, uint bandGfxId)
        {
            partEntry.BandDraws ??= new Dictionary<uint, List<Draw>>();
            if (partEntry.BandDraws.TryGetValue(bandGfxId, out var cached))
                return cached;

            var list = new List<Draw>();
            foreach (var d in animatedBuilder.BuildGfxDraws(bandGfxId, part.TextureMap, obj.Appearance.PaletteId, obj.CompositePalette))
            {
                var created = CreateDraw(d, null);
                if (created != null)
                    list.Add(created);
            }
            partEntry.BandDraws[bandGfxId] = list;
            return list;
        }

        private AnimatedEntry EnsureAnimatedEntry(AnimatedObject obj)
        {
            if (animatedCache.TryGetValue(obj, out var entry) && entry.Version == obj.AppearanceVersion && entry.IsLocalPlayer == obj.IsLocalPlayer)
                return entry;

            if (entry != null)
                DeleteAnimatedEntry(entry);

            var parts = new AnimatedPartEntry[obj.Parts.Count];
            for (var i = 0; i < obj.Parts.Count; i++)
            {
                var part = obj.Parts[i];
                if (part.GfxId == 0)
                    continue;

                var bands = !obj.IsLocalPlayer ? animatedBuilder.GetDegradeBandsPublic(part.GfxId) : null;
                if (bands != null && (bands.Length > 1 || bands[0].Mode != 1))
                {
                    parts[i] = new AnimatedPartEntry { Bands = bands };
                    continue;
                }

                var list = new List<Draw>();
                foreach (var d in animatedBuilder.BuildGfxDraws(part.GfxId, part.TextureMap, obj.Appearance.PaletteId, obj.CompositePalette))
                {
                    var created = CreateDraw(d, null);
                    if (created != null)
                        list.Add(created);
                }
                parts[i] = new AnimatedPartEntry { DefaultDraws = list };
            }

            entry = new AnimatedEntry { Version = obj.AppearanceVersion, IsLocalPlayer = obj.IsLocalPlayer, Parts = parts };
            animatedCache[obj] = entry;
            return entry;
        }

        private void DeleteAnimatedEntry(AnimatedEntry entry)
        {
            foreach (var part in entry.Parts)
            {
                if (part == null)
                    continue;
                if (part.DefaultDraws != null)
                    DeleteDraws(part.DefaultDraws);
                if (part.BandDraws != null)
                    foreach (var list in part.BandDraws.Values)
                        DeleteDraws(list);
            }
        }

        // translucent: null draws everything (sky pass), false the depth-writing surfaces, true the translucent ones.
        private void DrawList(List<Draw> list, bool? translucent, bool? skyAfter)
        {
            foreach (var draw in list)
                DrawOne(draw, translucent, skyAfter);
        }

        private void InvalidateDrawState()
        {
            stateBlendValid = false;
            stateUniformsValid = false;
            stateTexture = 0;
            stateVao = 0;
        }

        private void DrawOne(Draw draw, bool? translucent, bool? skyAfter, float? alphaOverride = null, float? emissiveOverride = null, float? diffuseOverride = null, bool? useDetailOverride = null, bool forceWrap = false)
        {
            var surface = draw.Surface;
            var piece = draw.Piece;
            if (skyAfter != null && piece != null && piece.After != skyAfter.Value)
                return;
            if (piece == null && surface.Alpha <= 0f)
                return;

            var alpha = surface.Alpha;
            var blend = draw.BaseBlend;
            var src = draw.BaseSrc;
            var dst = draw.BaseDst;
            var alphaTest = draw.BaseAlphaTest;
            if (alphaOverride.HasValue)
            {
                alpha *= alphaOverride.Value;
                if (!blend || alphaTest)
                {
                    src = BlendingFactor.SrcAlpha;
                    dst = BlendingFactor.OneMinusSrcAlpha;
                    blend = true;
                    alphaTest = false;
                }
            }

            // Retail GameSky::UseTime (0x508010): scheduled sky transparency enables alpha blending while preserving additive dst when flagged.
            if (piece != null && piece.Transparent >= 0f)
            {
                alpha = Math.Clamp(1f - piece.Transparent * 0.01f, 0f, 1f);
                src = BlendingFactor.SrcAlpha;
                dst = draw.HasAdditive ? BlendingFactor.One : BlendingFactor.OneMinusSrcAlpha;
                blend = true;
                alphaTest = false;
            }

            var depthWrite = alphaTest || !blend;
            if (translucent != null && depthWrite == translucent.Value)
                return;

            if (!stateBlendValid || blend != stateBlend)
            {
                if (blend)
                    gl.Enable(EnableCap.Blend);
                else
                    gl.Disable(EnableCap.Blend);
                stateBlend = blend;
                if (blend)
                {
                    gl.BlendFunc(src, dst);
                    stateSrc = src;
                    stateDst = dst;
                }
                stateBlendValid = true;
            }
            else if (blend && (src != stateSrc || dst != stateDst))
            {
                gl.BlendFunc(src, dst);
                stateSrc = src;
                stateDst = dst;
            }

            if (piece != null)
            {
                // Retail GameSky::Draw: non-weather sky sits at the viewer landblock origin (0,0,0), keeping the star layer's Z=0 rim below elevated terrain horizons; weather follows viewer XY at fixed Z=-120 unless bit 3 pins viewer Z.
                Vector3 origin;
                if (piece.IsWeather)
                    origin = piece.DropWeather
                        ? (cameraRelative ? new Vector3(0f, 0f, -120f - renderOrigin.Local.Z) : new Vector3(eye.X, eye.Y, -120f))
                        : eye;
                else
                    origin = cameraRelative ? -renderOrigin.Local : new Vector3(MathF.Floor(eye.X / RenderOrigin.BlockLength) * RenderOrigin.BlockLength, MathF.Floor(eye.Y / RenderOrigin.BlockLength) * RenderOrigin.BlockLength, 0f);
                var model = Matrix4x4.CreateFromQuaternion(piece.Rotation) * Matrix4x4.CreateTranslation(origin);
                gl.UniformMatrix4(uModelLoc, 1, false, (float*)&model);
                var uvOffset = piece.TexVelocity != Vector2.Zero && texTotals.TryGetValue(piece.ModelId, out var t) ? t : Vector2.Zero;
                gl.Uniform2(uUvOffsetLoc, uvOffset.X, uvOffset.Y);
            }

            var wantDetail = !skyMode && BuildingDetailEnabled && (useDetailOverride ?? draw.UseDetail);
            var targetDetailTex = draw.IsEnvCell && envDetailTexture != 0 ? envDetailTexture : detailTexture;
            var targetDetailTiling = draw.IsEnvCell && envDetailTexture != 0 ? envDetailTiling : detailTiling;
            if (wantDetail && targetDetailTex != 0)
            {
                if (boundDetailTexture != targetDetailTex)
                {
                    gl.ActiveTexture(TextureUnit.Texture1);
                    gl.BindTexture(TextureTarget.Texture2D, targetDetailTex);
                    gl.ActiveTexture(TextureUnit.Texture0);
                    boundDetailTexture = targetDetailTex;
                }
                if (boundDetailTiling != targetDetailTiling)
                {
                    gl.Uniform1(uDetailTilingLoc, targetDetailTiling);
                    boundDetailTiling = targetDetailTiling;
                }
            }

            // Retail D3DPolyRender::RenderMeshSubset: baked EnvCells skip surface luminosity, surface.Emissive > 0 overrides CMaterial.Emissive, and surface.Diffuse is ignored without CMaterial.
            var emissive = draw.HasBakedLights
                ? 0f
                : (surface.Emissive > 0f ? surface.Emissive : (emissiveOverride ?? (piece != null && piece.Luminosity > 0f ? piece.Luminosity * 0.01f : 0f)));
            var diffuse = diffuseOverride ?? (piece != null && piece.MaxBright > 0f ? piece.MaxBright * 0.01f : 1f);

            var useSun = draw.Indoor ? 0 : 1;
            var dynLights = skyMode ? 0 : activeDynamicLightCount;
            var totalLights = skyMode ? 0 : activeTotalLightCount;
            var useStaticLights = !skyMode && draw.Indoor && !draw.HasBakedLights ? 1 : 0;
            var detailEnabled = wantDetail && targetDetailTex != 0 ? 1 : 0;
            var clip = alphaTest ? 1 : 0;
            var alphaTestRef = draw.AlphaTestRef;
            var fogEnabled = !skyMode && !draw.HasAdditive ? 1 : 0;

            if (!stateUniformsValid)
            {
                gl.Uniform1(uUseSunLoc, useSun);
                gl.Uniform1(uDynamicLightCountLoc, dynLights);
                gl.Uniform1(uLightCountLoc, totalLights);
                gl.Uniform1(uUseStaticLightsLoc, useStaticLights);
                gl.Uniform1(uDetailEnabledLoc, detailEnabled);
                gl.Uniform1(uAlphaLoc, alpha);
                gl.Uniform1(uClipLoc, clip);
                gl.Uniform1(uAlphaTestRefLoc, alphaTestRef);
                gl.Uniform1(uFogEnabledLoc, fogEnabled);
                gl.Uniform1(uEmissiveLoc, emissive);
                gl.Uniform1(uDiffuseLoc, diffuse);
                stateUseSun = useSun;
                stateDynLights = dynLights;
                stateTotalLights = totalLights;
                stateUseStaticLights = useStaticLights;
                stateDetailEnabled = detailEnabled;
                stateAlpha = alpha;
                stateClip = clip;
                stateAlphaTestRef = alphaTestRef;
                stateFogEnabled = fogEnabled;
                stateEmissive = emissive;
                stateDiffuse = diffuse;
                stateUniformsValid = true;
            }
            else
            {
                if (useSun != stateUseSun) { gl.Uniform1(uUseSunLoc, useSun); stateUseSun = useSun; }
                if (dynLights != stateDynLights) { gl.Uniform1(uDynamicLightCountLoc, dynLights); stateDynLights = dynLights; }
                if (totalLights != stateTotalLights) { gl.Uniform1(uLightCountLoc, totalLights); stateTotalLights = totalLights; }
                if (useStaticLights != stateUseStaticLights) { gl.Uniform1(uUseStaticLightsLoc, useStaticLights); stateUseStaticLights = useStaticLights; }
                if (detailEnabled != stateDetailEnabled) { gl.Uniform1(uDetailEnabledLoc, detailEnabled); stateDetailEnabled = detailEnabled; }
                if (alpha != stateAlpha) { gl.Uniform1(uAlphaLoc, alpha); stateAlpha = alpha; }
                if (clip != stateClip) { gl.Uniform1(uClipLoc, clip); stateClip = clip; }
                if (alphaTestRef != stateAlphaTestRef) { gl.Uniform1(uAlphaTestRefLoc, alphaTestRef); stateAlphaTestRef = alphaTestRef; }
                if (fogEnabled != stateFogEnabled) { gl.Uniform1(uFogEnabledLoc, fogEnabled); stateFogEnabled = fogEnabled; }
                if (emissive != stateEmissive) { gl.Uniform1(uEmissiveLoc, emissive); stateEmissive = emissive; }
                if (diffuse != stateDiffuse) { gl.Uniform1(uDiffuseLoc, diffuse); stateDiffuse = diffuse; }
            }

            if (draw.Texture != stateTexture)
            {
                gl.BindTexture(TextureTarget.Texture2D, draw.Texture);
                stateTexture = draw.Texture;
            }
            var wantWrap = forceWrap || draw.Tiled || (piece != null && piece.TexVelocity != Vector2.Zero);
            if (!textureWrap.TryGetValue(draw.Texture, out var isWrap) || isWrap != wantWrap)
            {
                var wrap = wantWrap ? TextureWrapMode.Repeat : TextureWrapMode.ClampToEdge;
                gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)wrap);
                gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)wrap);
                textureWrap[draw.Texture] = wantWrap;
            }
            if (draw.Vao != stateVao)
            {
                gl.BindVertexArray(draw.Vao);
                stateVao = draw.Vao;
            }
            gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)draw.Count);
            currentFrameDrawCalls++;
        }

        private uint Upload(ObjectSurface surface)
        {
            var id = gl.GenTexture();
            gl.BindTexture(TextureTarget.Texture2D, id);
            fixed (byte* p = surface.Rgba)
                gl.TexImage2D(TextureTarget.Texture2D, 0, (int)InternalFormat.Rgba8, (uint)surface.Width, (uint)surface.Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, p);

            gl.GenerateMipmap(TextureTarget.Texture2D);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)(trilinear ? TextureMinFilter.LinearMipmapLinear : TextureMinFilter.LinearMipmapNearest));
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            textureWrap[id] = false;
            SurfaceCache.ApplyAnisotropicFiltering(gl, TextureTarget.Texture2D);
            return id;
        }

        private void Attribute(uint index, int components, int floatOffset, uint stride)
        {
            gl.VertexAttribPointer(index, components, VertexAttribPointerType.Float, false, stride, (void*)(floatOffset * sizeof(float)));
            gl.EnableVertexAttribArray(index);
        }

        private uint Compile(ShaderType type, string source)
        {
            var id = gl.CreateShader(type);
            gl.ShaderSource(id, source);
            gl.CompileShader(id);
            gl.GetShader(id, ShaderParameterName.CompileStatus, out var compiled);
            if (compiled == 0)
                throw new InvalidOperationException($"Object {type} compile failed: " + gl.GetShaderInfoLog(id));
            return id;
        }

        public void Dispose()
        {
            CommitBlockChanges();
            ClearUploadedIndoorCells();
            foreach (var block in uploadedBlockBuildings.Values)
                DeleteBlockBuildings(block);
            uploadedBlockBuildings.Clear();
            outdoorBuildingCellIds.Clear();
            foreach (var draw in draws.Concat(skyDraws).Concat(sharedGfxDraws.Values.SelectMany(l => l)))
            {
                gl.DeleteVertexArray(draw.Vao);
                gl.DeleteBuffer(draw.Vbo);
            }

            foreach (var entry in animatedCache.Values)
                DeleteAnimatedEntry(entry);

            foreach (var texEntry in textures.Values)
                gl.DeleteTexture(texEntry.Handle);
            textures.Clear();
            textureWrap.Clear();
            if (detailTexture != 0)
            {
                gl.DeleteTexture(detailTexture);
                detailTexture = 0;
            }
            if (envDetailTexture != 0)
            {
                gl.DeleteTexture(envDetailTexture);
                envDetailTexture = 0;
            }

            gl.DeleteProgram(program);
        }
    }
}
