using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Silk.NET.OpenGL;

using ACE.Entity.Enum;
using Mag_ACClient.Assets;

namespace Mag_ACClient.Render
{
    /// <summary>
    /// Draws the static objects of the landblocks (placed objects and buildings): one vertex buffer per surface and landblock, lit per vertex like the ground
    /// and fogged the same way, opaque surfaces first and then the translucent ones.
    /// </summary>
    public sealed unsafe partial class ObjectLayer : IDisposable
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
uniform float uEmissive;
uniform float uDiffuse;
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
out vec3 vLight;
out vec2 vUv;
void main()
{
    vec3 world = (uModel * vec4(aPosition, 1.0)).xyz;
    vec3 nraw = transpose(inverse(mat3(uModel))) * aNormal;
    float nlen = length(nraw);
    vec3 normal = nlen > 1e-6 ? nraw / nlen : vec3(0.0, 0.0, 1.0);
    vec3 sun = uUseSun ? uSunColor * max(dot(normal, uSunVector), 0.0) : vec3(0.0);

    // Retail shared 8-light D3DLIGHT_POINT budget: baked EnvCells use dynamic slots only; unbaked indoor meshes also include static PVS lights up to 8 total.
    vec3 dynLight = vec3(0.0);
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
            dynLight += uLightColor[i] * (uLightIntensity[i] * atten * ndotl);
        }
    }

    // Retail D3D9 fixed-function T&L clamps per-vertex lighting to [0, 1] before Gouraud interpolation.
    vLight = clamp(vec3(uEmissive) + aBakedLight + uAmbient + uDiffuse * (sun + dynLight), 0.0, 1.0);
    vFog = uFogRange.y > 0.0 ? clamp((uFogRange.y - length(world - uEye)) / (uFogRange.y - uFogRange.x), 0.0, 1.0) : 1.0;
    vUv = aUv + uUvOffset;
    gl_Position = uViewProj * vec4(world, 1.0);
    if (uForceFarDepth)
        gl_Position.z = gl_Position.w * 0.999999;
}";

        private const string FragmentShader = @"#version 330 core
in float vFog;
in vec3 vLight;
in vec2 vUv;
uniform sampler2D uTexture;
uniform sampler2D uDetail;
uniform float uDetailTiling;
uniform bool uDetailEnabled;
uniform vec3 uFogColor;
uniform float uAlpha;
uniform int uClip;
uniform float uAlphaTestRef;
uniform bool uFogEnabled;
uniform float uBrightnessScale;
out vec4 oColor;
void main()
{
    vec4 texel = texture(uTexture, vUv);
    if (uClip == 1 && texel.a < uAlphaTestRef)
        discard;
    if (uClip == 2 && (texel.a >= uAlphaTestRef || texel.a <= 0.0))
        discard;
    vec3 color = texel.rgb * vLight;
    if (uFogEnabled)
        color = mix(uFogColor, color, vFog);
    // Retail 2-pass Building/Environment detail (D3DBLEND_DESTCOLOR, D3DBLEND_INVSRCALPHA) runs with FFLighting and FFFogEnable active.
    if (uDetailEnabled)
    {
        vec4 detail = texture(uDetail, vUv * uDetailTiling);
        vec3 detailLit = detail.rgb * vLight;
        vec3 detailSrc = uFogEnabled ? mix(uFogColor, detailLit, vFog) : detailLit;
        color = clamp(color * (detailSrc + vec3(1.0 - detail.a)), 0.0, 1.0);
    }
    oColor = vec4(clamp(color * uBrightnessScale, 0.0, 1.0), uAlpha * texel.a);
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
            public bool IsClipMap;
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
            public Vector3 SortCenter;
        }

        private sealed class AnimatedEntry
        {
            public int Version;
            public bool IsLocalPlayer;
            public AnimatedPartEntry[] Parts;
            public int NextPrewarmPart;
            public bool Prewarmed;
            public bool BandsPrewarmed;
        }

        private static readonly IComparer<Draw> OpaqueDrawStateComparer = Comparer<Draw>.Create((a, b) =>
        {
            var cmp = a.Texture.CompareTo(b.Texture);
            if (cmp != 0)
                return cmp;
            cmp = a.BaseAlphaTest.CompareTo(b.BaseAlphaTest);
            if (cmp != 0)
                return cmp;
            cmp = a.UseDetail.CompareTo(b.UseDetail);
            if (cmp != 0)
                return cmp;
            return a.Tiled.CompareTo(b.Tiled);
        });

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
            public Vector3 Min = new Vector3(float.PositiveInfinity);
            public Vector3 Max = new Vector3(float.NegativeInfinity);
        }

        private const float ViewerLightFalloff = 10f;
        private const float ViewerLightIntensity = 2.25f;
        private const float ViewerLightHeight = 2f;
        private const int MaxDynamicLights = 8;
        private const int MaxShaderLights = 8;
        private const int MaxFrameStaticLights = 64;
        private readonly List<PointLight> frameDynamicLights = new List<PointLight>(MaxDynamicLights);
        private readonly List<PointLight> frameStaticLights = new List<PointLight>(MaxFrameStaticLights);
        private readonly List<PointLight> frameDefaultLights = new List<PointLight>(MaxShaderLights);
        private readonly List<(PointLight Light, float DistSq)> objectLightScratch = new List<(PointLight, float)>(MaxFrameStaticLights);
        private int frameDefaultDynamicCount;
        private int frameDefaultTotalCount;
        private bool indoorLightPoolActive;
        private bool lightsOverriddenForObject;
        private const long TextureEvictDelayFrames = 180;
        private const int MaxTextureDeletesPerFrame = 8;

        private readonly GL gl;
        private bool trilinear;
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
        private readonly int uBrightnessScaleLoc;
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
        public bool MultiPassAlpha { get; set; }
        public float BrightnessScale { get; set; } = 1f;
        public bool UserFogDisabled { get; set; }
        public bool SuppressFog { get; set; }
        public bool SuppressDegrades { get; set; }
        private bool anisotropicFiltering = true;
        private int envTextureMipSkip;
        private bool skyFogOverrideActive;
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
            public bool IsStraddled;
            public readonly List<uint> CellOrder = new List<uint>();
            public readonly Dictionary<uint, ScreenRect> CellRects = new Dictionary<uint, ScreenRect>();

            public void Reset()
            {
                Portals.Clear();
                UnionClip = ScreenRect.Empty;
                IsStraddled = false;
                CellOrder.Clear();
                CellRects.Clear();
            }
        }

        private readonly Dictionary<uint, List<Draw>> sharedGfxDraws = new Dictionary<uint, List<Draw>>();
        public float DegradeDistance { get; set; } = 50f;
        public float DegradeBias { get; set; } = 1f;

        private readonly Dictionary<uint, (float BoundRadius, bool HasOpaque, bool HasTranslucent, Vector3 SortCenter)> sharedGfxMeta = new Dictionary<uint, (float, bool, bool, Vector3)>();
        private readonly Dictionary<int, BuildingPortalGroup> visibleBuildingsScratch = new Dictionary<int, BuildingPortalGroup>();
        private readonly Stack<BuildingPortalGroup> buildingGroupPool = new Stack<BuildingPortalGroup>();
        private readonly Dictionary<uint, ScreenRect> cellRectsScratch = new Dictionary<uint, ScreenRect>();
        private readonly PortalVisibilityResult buildingPortalVisScratch = new PortalVisibilityResult();
        private readonly Func<uint, bool> cachedPvsCellFilter;
        private readonly Func<uint, bool> cachedBuildingCellFilter;
        private readonly Func<ParticleEmitter, bool> cachedIndoorParticleFilter;
        private readonly Func<AnimatedObject, bool> cachedPortalAnimFilter;
        private readonly Func<ParticleEmitter, bool> cachedBuildingParticleFilter;
        private HashSet<uint> activeBuildingPvs;
        private Dictionary<uint, ScreenRect> activeBuildingCellRects;
        private BlockBuildingScene activeBuildingScene;
        private Vector3 activeBuildingOffset;
        private PortalVisibilityResult activeIndoorVis;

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
        private readonly List<AnimatedObject> indoorStaticAnimScratch = new List<AnimatedObject>();
        private readonly List<AnimatedObject> indoorLiveAnimScratch = new List<AnimatedObject>();
        private readonly List<AnimatedObject> buildingPortalStaticScratch = new List<AnimatedObject>();
        private readonly List<AnimatedObject> buildingPortalLiveScratch = new List<AnimatedObject>();
        private readonly List<AnimatedObject> doorwayStraddleStaticScratch = new List<AnimatedObject>();
        private readonly List<AnimatedObject> doorwayStraddleLiveScratch = new List<AnimatedObject>();
        private AnimatedObject portalTunnelObject;
        private readonly HashSet<AnimatedObject> previewObjects = new HashSet<AnimatedObject>();
        private readonly Dictionary<AnimatedObject, AnimatedEntry> animatedCache = new Dictionary<AnimatedObject, AnimatedEntry>();
        private readonly Dictionary<uint, DegradeBand[]> particleBands = new Dictionary<uint, DegradeBand[]>();
        private ObjectBuilder animatedBuilder;
        private readonly Dictionary<ObjectSurface, (uint Handle, int RefCount, long UnusedSinceFrame, int MaxMipLevel)> textures = new Dictionary<ObjectSurface, (uint, int, long, int)>();
        private readonly Dictionary<uint, bool> textureWrap = new Dictionary<uint, bool>();
        private readonly List<ObjectSurface> unusedTextureScratch = new List<ObjectSurface>();
        private readonly Dictionary<uint, Vector2> texTotals = new Dictionary<uint, Vector2>();
        private readonly Dictionary<uint, Vector2> texVelocities = new Dictionary<uint, Vector2>();
        private readonly List<PointLight> staticPointLights = new List<PointLight>();
        private readonly List<PointLight> pointLights = new List<PointLight>();
        private readonly List<(PointLight Light, float DistSq)> lightScratch = new List<(PointLight, float)>();
        private static readonly IComparer<(PointLight Light, float DistSq)> LightDistAscComparer =
            Comparer<(PointLight Light, float DistSq)>.Create((a, b) => a.DistSq.CompareTo(b.DistSq));
        private static readonly IComparer<(int BlockX, int BlockY, BlockBucket Bucket, Vector3 Offset, float DistSq)> BucketDistDescComparer =
            Comparer<(int BlockX, int BlockY, BlockBucket Bucket, Vector3 Offset, float DistSq)>.Create((a, b) => b.DistSq.CompareTo(a.DistSq));
        private static readonly IComparer<(DynamicObject Obj, Vector3 Pos, float DistSq)> DynamicDistDescComparer =
            Comparer<(DynamicObject Obj, Vector3 Pos, float DistSq)>.Create((a, b) => b.DistSq.CompareTo(a.DistSq));
        private static readonly IComparer<(AnimatedObject Obj, Vector3 Origin, float DistSq)> AnimatedDistDescComparer =
            Comparer<(AnimatedObject Obj, Vector3 Origin, float DistSq)>.Create((a, b) => b.DistSq.CompareTo(a.DistSq));
        private static readonly IComparer<(uint GfxId, int Mode, bool Indoor, Vector3 RenderPos, Quaternion Orientation, float Scale, float Trans, Vector3 Target, float DistSq)> ParticleDistDescComparer =
            Comparer<(uint GfxId, int Mode, bool Indoor, Vector3 RenderPos, Quaternion Orientation, float Scale, float Trans, Vector3 Target, float DistSq)>.Create((a, b) => b.DistSq.CompareTo(a.DistSq));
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

        private const float PrewarmBandRadiusSq = 64f * 64f;

        public bool HasPendingAnimatedPrewarm(int centerBlockX, int centerBlockY, Vector3 viewerWorldOrigin, bool indoorOnly)
        {
            if (animatedBuilder == null)
                return false;

            for (var i = 0; i < animatedObjects.Count; i++)
            {
                var obj = animatedObjects[i];
                if (IsPrewarmCandidate(obj, centerBlockX, centerBlockY, viewerWorldOrigin, indoorOnly, out var prewarmBands) && HasPendingAnimatedTreePrewarm(obj, prewarmBands))
                    return true;
            }
            for (var i = 0; i < staticAnimatedObjects.Count; i++)
            {
                var obj = staticAnimatedObjects[i];
                if (IsPrewarmCandidate(obj, centerBlockX, centerBlockY, viewerWorldOrigin, indoorOnly, out var prewarmBands) && HasPendingAnimatedTreePrewarm(obj, prewarmBands))
                    return true;
            }
            return false;
        }

        private bool HasPendingAnimatedTreePrewarm(AnimatedObject obj, bool requirePrimaryBands)
        {
            if (obj == null)
                return false;

            if (!animatedCache.TryGetValue(obj, out var entry) || !entry.Prewarmed || (requirePrimaryBands && !entry.BandsPrewarmed) || entry.Version != obj.AppearanceVersion || entry.IsLocalPlayer != obj.IsLocalPlayer)
                return true;

            for (var i = 0; i < obj.Children.Count; i++)
                if (HasPendingAnimatedTreePrewarm(obj.Children[i].Child, requirePrimaryBands))
                    return true;
            return false;
        }

        private bool IsPrewarmCandidate(AnimatedObject obj, int centerBlockX, int centerBlockY, Vector3 viewerWorldOrigin, bool indoorOnly, out bool prewarmPrimaryBands)
        {
            prewarmPrimaryBands = false;
            if (obj == null)
                return false;
            if (obj.IsLocalPlayer)
            {
                prewarmPrimaryBands = true;
                return true;
            }

            if (indoorOnly)
            {
                var inScene = obj.Indoor && (obj.CellId == 0 || (activeViewerIndoorScene != null && activeViewerIndoorScene.Cells.ContainsKey(obj.CellId)));
                prewarmPrimaryBands = inScene;
                return inScene;
            }

            if (centerBlockX == int.MinValue)
                return true;

            var dx = obj.WorldOrigin.X - viewerWorldOrigin.X;
            var dy = obj.WorldOrigin.Y - viewerWorldOrigin.Y;
            if (dx * dx + dy * dy <= PrewarmBandRadiusSq)
            {
                prewarmPrimaryBands = true;
                return true;
            }

            return false;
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
                        if (created.IsClipMap)
                            hasTranslucent = true;
                    }
                }
                sharedGfxDraws[band.GfxId] = list;
                sharedGfxMeta[band.GfxId] = (maxRadius, hasOpaque, hasTranslucent, ReadGfxSortCenter(band.GfxId));
            }
            return bands;
        }

        private static Vector3 ReadGfxSortCenter(uint gfxId)
        {
            if (gfxId != 0 && ACE.DatLoader.DatManager.PortalDat != null && ACE.DatLoader.DatManager.PortalDat.AllFiles.ContainsKey(gfxId))
                return ACE.DatLoader.DatManager.PortalDat.ReadFromDat<ACE.DatLoader.FileTypes.GfxObj>(gfxId)?.SortCenter ?? Vector3.Zero;
            return Vector3.Zero;
        }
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
            uBrightnessScaleLoc = gl.GetUniformLocation(program, "uBrightnessScale");
            for (var i = 0; i < MaxShaderLights; i++)
            {
                uLightPosLoc[i] = gl.GetUniformLocation(program, $"uLightPos[{i}]");
                uLightColorLoc[i] = gl.GetUniformLocation(program, $"uLightColor[{i}]");
                uLightIntensityLoc[i] = gl.GetUniformLocation(program, $"uLightIntensity[{i}]");
                uLightFalloffLoc[i] = gl.GetUniformLocation(program, $"uLightFalloff[{i}]");
            }

            cachedPvsCellFilter = cellId => cellId == 0 || uploadedIndoorCells.ContainsKey(cellId);
            cachedBuildingCellFilter = cellId =>
                cellId != 0 && (activeBuildingPvs != null ? activeBuildingPvs.Contains(cellId) : activeBuildingCellRects != null && activeBuildingCellRects.ContainsKey(cellId));
            cachedIndoorParticleFilter = e => e.Indoor && (e.CellId == 0 || (activeIndoorVis != null && activeIndoorVis.ContainsCell(e.CellId)));
            cachedPortalAnimFilter = obj =>
                obj.Indoor && obj.CellId != 0 && activeBuildingScene != null && activeBuildingCellRects != null
                && TryResolveIndoorObjectRect(obj, ResolveAnimatedOrigin(obj), activeBuildingScene.Cells, activeBuildingScene.BlockPrefix, activeBuildingOffset, activeBuildingCellRects, out _);
            cachedBuildingParticleFilter = e => e.Indoor && e.CellId != 0 && activeBuildingCellRects != null && activeBuildingCellRects.ContainsKey(e.CellId);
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
            SurfaceCache.ApplyAnisotropicFiltering(gl, TextureTarget.Texture2D, anisotropicFiltering);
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
                var packedCount = draw.VertexCount * BakedFloatsPerVertex;
                var packed = ArrayPool<float>.Shared.Rent(packedCount);
                try
                {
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
                        gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(packedCount * sizeof(float)), p, BufferUsageARB.StaticDraw);
                }
                finally
                {
                    ArrayPool<float>.Shared.Return(packed);
                }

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
                textures[draw.Surface] = (texture, texEntry.RefCount + 1, 0, texEntry.MaxMipLevel);
            }
            else
            {
                texture = Upload(draw.Surface, out var maxMip);
                textures[draw.Surface] = (texture, 1, 0, maxMip);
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
                    // Non-premultiplied DXT5 foliage edges (texel.a in 200..254) must weight source by SrcAlpha rather than One to avoid an additive bright sky halo.
                    src = BlendingFactor.SrcAlpha;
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
                IsClipMap = flags.HasFlag(SurfaceType.Base1ClipMap) && !flags.HasFlag(SurfaceType.Translucent) && !hasAdditive,
                HasAdditive = hasAdditive,
                HasBakedLights = hasBaked,
                UseDetail = (draw.IsBuilding || draw.IsEnvCell) && !blend,
                Tiled = draw.Tiled || flags.HasFlag(SurfaceType.Stippled),
                AlphaTestRef = surface.Paletted ? 100f / 255f : 200f / 255f
            };
        }

        public void SetTextureFiltering(bool enableTrilinear, bool enableAnisotropic)
        {
            trilinear = enableTrilinear;
            anisotropicFiltering = enableAnisotropic;
            var minFilter = (int)(trilinear ? TextureMinFilter.LinearMipmapLinear : TextureMinFilter.LinearMipmapNearest);
            foreach (var entry in textures.Values)
            {
                gl.BindTexture(TextureTarget.Texture2D, entry.Handle);
                gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, minFilter);
                SurfaceCache.ApplyAnisotropicFiltering(gl, TextureTarget.Texture2D, anisotropicFiltering);
            }
            if (detailTexture != 0)
            {
                gl.BindTexture(TextureTarget.Texture2D, detailTexture);
                gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, minFilter);
                SurfaceCache.ApplyAnisotropicFiltering(gl, TextureTarget.Texture2D, anisotropicFiltering);
            }
        }

        public void SetEnvironmentTextureDetail(int mipSkip)
        {
            var clamped = Math.Clamp(mipSkip, 0, 3);
            if (clamped == envTextureMipSkip)
                return;

            envTextureMipSkip = clamped;
            foreach (var entry in textures.Values)
            {
                gl.BindTexture(TextureTarget.Texture2D, entry.Handle);
                gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureBaseLevel, Math.Min(envTextureMipSkip, entry.MaxMipLevel));
            }
        }

        // Retail get_degrade (0x51EFC0) + calc_draw_frame billboarding (modes 2..5).
        private (DegradeBand Band, Vector3 Target) SelectDegradeBand(DegradeBand[] bands, Vector3 renderOrigin, Vector3 eye, float scaleZ, bool indoor, Vector3 cellOriginOffset = default)
        {
            var degradeDistance = DegradeDistance;
            var bias = DegradeBias;

            // Retail viewer_heading points away from the viewer (obj - eye) so billboard front faces (-Y) face the camera.
            var fromEye = renderOrigin - eye;
            var rawDist = fromEye.Length();
            var target = rawDist > 0.0002f ? fromEye / rawDist : Vector3.UnitZ;
            if (SuppressDegrades)
                return (bands[0], target);
            if (!indoor)
            {
                // Outdoors past DegradeDistance, retail uses the 2D horizontal distance and level heading to the 24 m land cell center.
                var worldLocalX = renderOrigin.X + cellOriginOffset.X;
                var worldLocalY = renderOrigin.Y + cellOriginOffset.Y;
                var dx = MathF.Floor(worldLocalX / 24f) * 24f + 12f - (eye.X + cellOriginOffset.X);
                var dy = MathF.Floor(worldLocalY / 24f) * 24f + 12f - (eye.Y + cellOriginOffset.Y);
                var d2d = MathF.Sqrt(dx * dx + dy * dy);
                if (d2d > degradeDistance)
                {
                    rawDist = d2d;
                    target = new Vector3(dx / d2d, dy / d2d, 0f);
                }
            }

            var scaledDist = scaleZ > 0.001f ? rawDist / scaleZ : rawDist;
            var d = MathF.Abs(scaledDist) - degradeDistance;
            if (d < 0f)
                d = 0f;

            var band = bands[bands.Length - 1];
            for (var i = 0; i < bands.Length; i++)
            {
                var b = bands[i];
                var threshold = bias < 0f ? b.IdealDist + (b.IdealDist - b.MinDist) * bias : b.IdealDist - (b.IdealDist - b.MaxDist) * bias;
                if (d < threshold)
                {
                    band = b;
                    break;
                }
            }

            return (band, target);
        }

        private void Begin(Matrix4x4 viewProjection, Vector3 eye, SkyState sky, bool skyPass, bool indoorOnly = false, IReadOnlyList<PointLight> overrideLights = null, bool includeViewerLight = false, RenderOrigin? cameraOrigin = null, Vector3? viewerLightOrigin = null, Func<uint, bool> visibleCellFilter = null, bool applySunAmbientBoost = true, bool skyFogOverride = false)
        {
            cameraRelative = cameraOrigin.HasValue;
            renderOrigin = cameraOrigin ?? default;
            skyFogOverrideActive = skyPass && skyFogOverride;
            var shaderEye = cameraRelative ? Vector3.Zero : eye;
            var ambient = indoorOnly
                ? new Vector3(0.2f)
                : (applySunAmbientBoost ? sky.AmbientColor * (sky.AmbientLevel + sky.SunVector.Length() * 0.2f) : sky.AmbientColor * sky.AmbientLevel);
            var allowFog = sky.FogEnabled && !UserFogDisabled && !SuppressFog && (!skyPass || skyFogOverride);
            gl.UseProgram(program);
            gl.VertexAttrib3(3, 0f, 0f, 0f);
            gl.UniformMatrix4(uViewProjLoc, 1, false, (float*)&viewProjection);
            gl.Uniform3(uEyeLoc, shaderEye.X, shaderEye.Y, shaderEye.Z);
            gl.Uniform3(uSunVectorLoc, indoorOnly ? 0f : sky.SunVector.X, indoorOnly ? 0f : sky.SunVector.Y, indoorOnly ? 0f : sky.SunVector.Z);
            gl.Uniform3(uSunColorLoc, sky.SunColor.X, sky.SunColor.Y, sky.SunColor.Z);
            gl.Uniform3(uAmbientLoc, ambient.X, ambient.Y, ambient.Z);
            gl.Uniform2(uFogRangeLoc, sky.FogStart, allowFog ? sky.FogEnd : 0f);
            gl.Uniform3(uFogColorLoc, sky.FogColor.X, sky.FogColor.Y, sky.FogColor.Z);
            gl.Uniform1(uTextureLoc, 0);
            gl.Uniform1(uDetailLoc, 1);
            gl.Uniform1(uDetailTilingLoc, detailTiling);
            gl.Uniform1(uDetailEnabledLoc, 0);
            gl.Uniform1(uBrightnessScaleLoc, BrightnessScale);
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
            indoorLightPoolActive = false;
            lightsOverriddenForObject = false;

            // Retail outdoors uses sun + ambient only (zero outdoor point lights); indoors shares an 8-light D3DLIGHT_POINT budget with per-object selection.
            if (!skyPass && (indoorOnly || includeViewerLight || overrideLights != null))
                UploadPointLights(shaderEye, indoorOnly, overrideLights, includeViewerLight, viewerLightOrigin, visibleCellFilter);
            this.eye = shaderEye;
        }

        private void UploadPointLights(Vector3 shaderEye, bool indoorOnly, IReadOnlyList<PointLight> overrideLights, bool includeViewerLight, Vector3? viewerLightOrigin, Func<uint, bool> visibleCellFilter, List<AnimatedObject> indoorAnimSource = null)
        {
            var sortOrigin = viewerLightOrigin ?? shaderEye;
            frameDynamicLights.Clear();
            frameStaticLights.Clear();
            activeLightBuffer.Clear();
            if (indoorOnly || includeViewerLight)
            {
                frameDynamicLights.Add(new PointLight
                {
                    Position = sortOrigin,
                    Color = Vector3.One,
                    Intensity = ViewerLightIntensity,
                    Falloff = ViewerLightFalloff
                });

                // Collect hardware dynamic point lights from live indoor animated objects and their held children (e.g. torches, glowing creatures/items).
                var animList = indoorAnimSource ?? animatedObjects;
                if (animList.Count > 0)
                {
                    lightScratch.Clear();
                    for (var i = 0; i < animList.Count; i++)
                    {
                        var obj = animList[i];
                        if (!obj.Indoor)
                            continue;
                        if (visibleCellFilter != null && !visibleCellFilter(obj.CellId))
                            continue;

                        var rootRel = ResolveAnimatedOrigin(obj);
                        CollectAnimatedDynamicLights(obj, rootRel, obj.WorldOrientation, sortOrigin);
                    }
                    if (lightScratch.Count > 0)
                    {
                        lightScratch.Sort(LightDistAscComparer);
                        var dynTake = Math.Min(MaxDynamicLights - frameDynamicLights.Count, lightScratch.Count);
                        for (var i = 0; i < dynTake; i++)
                            frameDynamicLights.Add(lightScratch[i].Light);
                    }
                }
            }

            // Collect static PVS lights sorted from the player (retail Render::insert_light) so per-object selection can pick the closest in-range lights per mesh.
            var sourceLights = overrideLights ?? (indoorOnly ? pointLights : null);
            if (sourceLights != null && sourceLights.Count > 0)
            {
                lightScratch.Clear();
                for (var i = 0; i < sourceLights.Count; i++)
                {
                    var l = sourceLights[i];
                    var relPos = cameraRelative ? renderOrigin.ToRelativeWorld(l.Position) : l.Position;
                    var distSq = Vector3.DistanceSquared(relPos, sortOrigin);
                    var maxRange = l.Falloff * 1.5f + 64f;
                    if (distSq <= maxRange * maxRange)
                        lightScratch.Add((new PointLight { Position = relPos, Color = l.Color, Intensity = l.Intensity, Falloff = l.Falloff }, distSq));
                }
                lightScratch.Sort(LightDistAscComparer);
                var staticTake = Math.Min(MaxFrameStaticLights, lightScratch.Count);
                for (var i = 0; i < staticTake; i++)
                    frameStaticLights.Add(lightScratch[i].Light);
            }

            for (var i = 0; i < frameDynamicLights.Count; i++)
                activeLightBuffer.Add(frameDynamicLights[i]);
            activeDynamicLightCount = activeLightBuffer.Count;

            var defaultStaticTake = Math.Min(MaxShaderLights - activeDynamicLightCount, frameStaticLights.Count);
            for (var i = 0; i < defaultStaticTake; i++)
                activeLightBuffer.Add(frameStaticLights[i]);

            activeTotalLightCount = activeLightBuffer.Count;
            frameDefaultDynamicCount = activeDynamicLightCount;
            frameDefaultTotalCount = activeTotalLightCount;
            frameDefaultLights.Clear();
            for (var i = 0; i < activeTotalLightCount; i++)
                frameDefaultLights.Add(activeLightBuffer[i]);

            indoorLightPoolActive = frameDynamicLights.Count > 0 || frameStaticLights.Count > 0;
            lightsOverriddenForObject = false;
            UploadLightUniforms(activeLightBuffer, activeDynamicLightCount, activeTotalLightCount);
        }

        /// <summary>
        /// Retail Render::minimize_object_lighting (0x54D3D0): selects up to 8 in-range indoor lights closest to the object being drawn
        /// so nearby room lights are not evicted by camera-sorted distant lights.
        /// </summary>
        private void BindLightsForObject(Vector3 objRelPos, float objRadius)
        {
            if (!indoorLightPoolActive || frameStaticLights.Count == 0)
                return;

            activeLightBuffer.Clear();
            var padRadius = MathF.Max(0.5f, objRadius);
            for (var i = 0; i < frameDynamicLights.Count && activeLightBuffer.Count < MaxShaderLights; i++)
            {
                var l = frameDynamicLights[i];
                var range = l.Falloff * 1.5f + padRadius;
                if (Vector3.DistanceSquared(l.Position, objRelPos) <= range * range)
                    activeLightBuffer.Add(l);
            }

            var dynCount = activeLightBuffer.Count;
            var remaining = MaxShaderLights - dynCount;
            if (remaining > 0)
            {
                objectLightScratch.Clear();
                for (var i = 0; i < frameStaticLights.Count; i++)
                {
                    var l = frameStaticLights[i];
                    var range = l.Falloff * 1.5f + padRadius;
                    var distSq = Vector3.DistanceSquared(l.Position, objRelPos);
                    if (distSq <= range * range)
                        objectLightScratch.Add((l, distSq));
                }
                if (objectLightScratch.Count > 1)
                    objectLightScratch.Sort(LightDistAscComparer);

                var take = Math.Min(remaining, objectLightScratch.Count);
                for (var i = 0; i < take; i++)
                    activeLightBuffer.Add(objectLightScratch[i].Light);
            }

            lightsOverriddenForObject = true;
            UploadLightUniforms(activeLightBuffer, dynCount, activeLightBuffer.Count);
        }

        private void RestoreFrameDefaultLights()
        {
            if (!lightsOverriddenForObject)
                return;

            lightsOverriddenForObject = false;
            UploadLightUniforms(frameDefaultLights, frameDefaultDynamicCount, frameDefaultTotalCount);
        }

        private void UploadLightUniforms(List<PointLight> lights, int dynCount, int totalCount)
        {
            activeDynamicLightCount = dynCount;
            activeTotalLightCount = totalCount;
            for (var i = 0; i < totalCount; i++)
            {
                var light = lights[i];
                gl.Uniform3(uLightPosLoc[i], light.Position.X, light.Position.Y, light.Position.Z);
                gl.Uniform3(uLightColorLoc[i], light.Color.X, light.Color.Y, light.Color.Z);
                gl.Uniform1(uLightIntensityLoc[i], light.Intensity);
                gl.Uniform1(uLightFalloffLoc[i], light.Falloff);
            }
            stateUniformsValid = false;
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

            // Retail GameSky::UseTime (0x508010) -> CMaterial::SetTranslucencySimple + D3DPolyRender::SetSurface (0x59D520):
            // CMaterial.Diffuse.a = 1 - trans; has_alpha only forces SrcAlpha/OneMinusSrcAlpha when (!blend || alphaTest) and never flips Translucent+Base1ClipMap back to Additive.
            if (piece != null && piece.Transparent >= 0f)
            {
                alpha = Math.Clamp(1f - piece.Transparent * 0.01f, 0f, 1f);
                if (alpha < 1f && (!blend || alphaTest))
                {
                    src = BlendingFactor.SrcAlpha;
                    dst = BlendingFactor.OneMinusSrcAlpha;
                    blend = true;
                    alphaTest = false;
                }
            }

            var depthWrite = alphaTest || !blend;
            var clip = alphaTest ? 1 : 0;
            // Retail D3DPolyRender (byte_81EF96 MultiPassAlpha): clip-mapped meshes draw a depth-writing alpha-tested core in pass 1 (a >= ref) and soft alpha-blended fringe in pass 2 (0 < a < ref).
            if (MultiPassAlpha && draw.IsClipMap && translucent == true && !alphaOverride.HasValue && (piece == null || piece.Transparent < 0f))
            {
                clip = 2;
                blend = true;
                src = BlendingFactor.SrcAlpha;
                dst = BlendingFactor.OneMinusSrcAlpha;
                depthWrite = false;
            }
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
                // Center non-weather sky horizontally on the viewer while keeping world Z=0 so the star rim stays below elevated terrain horizons without 192 m landblock-crossing jumps.
                Vector3 origin;
                if (piece.IsWeather)
                    origin = piece.DropWeather
                        ? (cameraRelative ? new Vector3(0f, 0f, -120f - renderOrigin.Local.Z) : new Vector3(eye.X, eye.Y, -120f))
                        : eye;
                else
                    origin = cameraRelative ? new Vector3(0f, 0f, -renderOrigin.Local.Z) : new Vector3(eye.X, eye.Y, 0f);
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

            // Retail D3DPolyRender::RenderMeshSubset (0x59DA60): baked EnvCells skip surface luminosity; otherwise surface.Emissive > 0 temporarily overrides CMaterial.Emissive (piece.Luminosity).
            var emissive = draw.HasBakedLights
                ? 0f
                : (surface.Emissive > 0f
                    ? surface.Emissive
                    : (piece != null && piece.Luminosity >= 0f ? piece.Luminosity * 0.01f : (emissiveOverride ?? 0f)));
            var diffuse = diffuseOverride ?? (piece != null && piece.MaxBright > 0f ? piece.MaxBright * 0.01f : 1f);

            var useSun = draw.Indoor ? 0 : 1;
            var dynLights = skyMode ? 0 : activeDynamicLightCount;
            var totalLights = skyMode ? 0 : activeTotalLightCount;
            var useStaticLights = !skyMode && draw.Indoor && !draw.HasBakedLights ? 1 : 0;
            var detailEnabled = wantDetail && targetDetailTex != 0 ? 1 : 0;
            var alphaTestRef = draw.AlphaTestRef;
            var fogEnabled = (!skyMode || skyFogOverrideActive) && !draw.HasAdditive && !UserFogDisabled && !SuppressFog ? 1 : 0;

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

        private uint Upload(ObjectSurface surface, out int maxMipLevel)
        {
            var id = gl.GenTexture();
            gl.BindTexture(TextureTarget.Texture2D, id);
            fixed (byte* p = surface.Rgba)
                gl.TexImage2D(TextureTarget.Texture2D, 0, (int)InternalFormat.Rgba8, (uint)surface.Width, (uint)surface.Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, p);

            var maxDim = Math.Max(1, Math.Max(surface.Width, surface.Height));
            maxMipLevel = BitOperations.Log2((uint)maxDim);
            gl.GenerateMipmap(TextureTarget.Texture2D);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureBaseLevel, Math.Min(envTextureMipSkip, maxMipLevel));
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)(trilinear ? TextureMinFilter.LinearMipmapLinear : TextureMinFilter.LinearMipmapNearest));
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            textureWrap[id] = false;
            SurfaceCache.ApplyAnisotropicFiltering(gl, TextureTarget.Texture2D, anisotropicFiltering);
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
            CancelPendingBlockUpload();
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
