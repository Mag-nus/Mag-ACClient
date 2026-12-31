using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

using Silk.NET.Core;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;

using ACE.Entity.Enum;
using Mag_ACClient.Assets;
using Mag_ACClient.Audio;
using Mag_ACClient.Mods;
using Mag_ACClient.Physics;
using Mag_ACClient.UI;

namespace Mag_ACClient.Render
{
    /// <summary>
    /// Draws landblock terrain in a window with a free-fly camera (WASD, Q/E, shift, hold the right mouse button to look).
    /// </summary>
    public sealed unsafe partial class GameWindow
    {
        private const string VertexShader = @"#version 330 core
layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec2 aUv;
layout(location = 3) in float aLayer;
uniform mat4 uViewProj;
uniform vec3 uBlockOffset;
uniform vec3 uForward;
uniform vec3 uSunVector;
uniform vec3 uSunColor;
uniform vec3 uAmbient;
uniform vec2 uFogRange;
out float vDepth;
out float vFog;
out vec3 vLight;
out vec2 vUv;
flat out float vLayer;
void main()
{
    // Retail lights and fogs the ground per vertex (D3DRS_FOGVERTEXMODE=LINEAR + D3DRS_RANGEFOGENABLE=1); the sun vector's length is its brightness.
    vec3 rel = aPosition + uBlockOffset;
    vLight = min(uSunColor * max(dot(aNormal, uSunVector), 0.0) + uAmbient, vec3(1.0));
    vFog = uFogRange.y > 0.0 ? clamp((uFogRange.y - length(rel)) / max(uFogRange.y - uFogRange.x, 1e-4), 0.0, 1.0) : 1.0;
    vDepth = dot(rel, uForward);
    vUv = aUv;
    vLayer = aLayer;
    gl_Position = uViewProj * vec4(rel, 1.0);
}";

        private const string FragmentShader = @"#version 330 core
in float vDepth;
in float vFog;
in vec3 vLight;
in vec2 vUv;
flat in float vLayer;
uniform sampler2DArray uMerged;
uniform sampler2DArray uMergedWrapped;
uniform sampler1D uSlotMap;
uniform sampler2D uDetail;
uniform float uLodBias;
uniform float uDetailTiling;
uniform bool uDetailEnabled;
uniform vec3 uFogColor;
uniform float uBrightnessScale;
out vec4 oColor;

void main()
{
    // a negative layer is a cell of one texture, sampled wrapping
    bool wrapped = vLayer < 0.0;
    vec3 merged = vec3(vUv, texelFetch(uSlotMap, wrapped ? int(-vLayer) - 1 : int(vLayer), 0).r);
    vec3 lit = (wrapped ? texture(uMergedWrapped, merged, uLodBias) : texture(uMerged, merged, uLodBias)).rgb * vLight;

    // Retail single-pass detail (TEXOP_PREMODULATE + TEXOP_BLENDCURRENTALPHA): blends unlit detail over lit terrain with 0.85 fade cap between 10 m and 50 m.
    if (uDetailEnabled)
    {
        vec4 detail = texture(uDetail, vUv * uDetailTiling, uLodBias);
        lit = mix(lit, detail.rgb, detail.a * clamp(1.0 - (vDepth - 10.0) * 0.025, 0.0, 1.0) * 0.85);
    }

    oColor = vec4(clamp(mix(uFogColor, lit, vFog) * uBrightnessScale, 0.0, 1.0), 1.0);
}";
        private readonly GameWindowOptions options;

        private IWindow window;
        private GL gl;
        private IInputContext input;
        private uint program;
        private TerrainBuilder builder;
        private ObjectBuilder objectBuilder;
        private ObjectLayer objectLayer;
        private WorldOverlayLayer worldOverlayLayer;
        private UiLayer uiLayer;
        private IAudioBackend audioBackend;
        private bool ownsAudioBackend;
        private AudioTriggerController audioTriggers;
        private AmbientSoundScheduler ambientScheduler;
        private readonly UiDrawList uiDrawList = new UiDrawList();
        private SurfaceCache fullCache;
        private SurfaceCache coarseCache;
        private WorldStreamer worldStreamer;
        private bool worldInitialized;
        private bool objectLayerInitialized;
        private bool reported;
        private uint screenshotBuffer;
        private uint screenshotColorBuffer;
        private uint screenshotDepthBuffer;
        private uint detailTexture;
        private int viewProjLocation;
        private int blockOffsetLocation;
        private int forwardLocation;
        private int detailEnabledLocation;
        private int sunVectorLocation;
        private int sunColorLocation;
        private int ambientLocation;
        private int fogRangeLocation;
        private int fogColorLocation;
        private int brightnessScaleLocation;
        private int lodBiasLocation;
        private bool sharpFiltering;
        private bool hasDetail;
        private bool indoorOnly;
        private double indoorOnlyEnteredAt = -1.0;
        private uint currentIndoorCell;
        private IndoorScene viewerIndoorScene;
        private PortalVisibilityResult lastIndoorVisibility;
        private SkyState retainedIndoorFog = SkyState.DefaultIndoorFog;
        private SkyOverrideState skyOverride;
        private float? lastSkyLightingTime;
        private double nextFogTick;
        private double nextLightTick;
        private Vector2D<int>? pendingClientSize;
        private int pendingResizeRetries;
        private bool inPortalSpace;
        private bool uiHidden;
        private float? viewDistanceOverride;
        private float portalRollDegrees;
        private bool prewarmStalled;
        private AnimatedObject portalTunnel;
        private sealed class InlinePreviewSlot
        {
            public CharacterPreviewState State;
            public AnimatedObject Character;
            public AnimatedObject Background;
            public uint SetupId;
            public uint MotionTableId;
            public uint AnimationId;
            public float AnimationFps = -1f;
            public int AppearanceVersion = -1;
            public uint BackgroundSetupId;
        }

        private CharacterPreviewState characterPreview;
        private AnimatedObject previewCharacter;
        private AnimatedObject previewBackground;
        private uint previewCharacterSetupId;
        private uint previewCharacterMotionTableId;
        private uint previewAnimationId;
        private float previewAnimationFps = -1f;
        private int previewAppearanceVersion = -1;
        private uint previewBackgroundSetupId;
        private readonly Dictionary<uint, InlinePreviewSlot> inlinePreviews = new Dictionary<uint, InlinePreviewSlot>();
        private Matrix4x4 lastView = Matrix4x4.Identity;
        private Matrix4x4 lastProjection = Matrix4x4.Identity;
        private RenderOrigin lastRenderOrigin;
        // the parts of the screen the world outside was last seen through
        private readonly List<ScreenRect> outdoorViews = new List<ScreenRect>();
        private readonly Vector4[] landViewPlanes = new Vector4[6];
        // where in the window the world was last drawn
        private UiRect lastWorldView;

        // retail: gmSmartBoxUI, both by enum from the dat's UI assets
        private static uint PortalTunnelSetupId => ItemIconComposite.ResolveUiAssetId(0x10000001u);
        private static uint PortalTunnelAnimId => ItemIconComposite.ResolveUiAssetId(0x10000002u);
        private const float PortalTunnelFps = 40f;
        private const double PortalUploadBudgetMs = 8.0;
        private const double InWorldUploadBudgetMs = 2.5;
        private const double IndoorOutdoorEvictDelaySeconds = 10.0;
        private const int MaxCachedIndoorCells = 128;
        private const int HysteresisRing = 1;
        private int streamedBlockX = int.MinValue;
        private int streamedBlockY = int.MinValue;
        private int streamedRecords;
        private readonly HashSet<(int X, int Y)> blocksWithoutRecords = new HashSet<(int X, int Y)>();
        private bool indoorCellWithoutRecords;
        private readonly Dictionary<(int X, int Y), DrawBlock> terrainBlocks = new Dictionary<(int X, int Y), DrawBlock>();
        private readonly Dictionary<(int X, int Y), DrawBlock> pendingTerrainBlocks = new Dictionary<(int X, int Y), DrawBlock>();
        private readonly List<(int X, int Y)> readyPendingKeysScratch = new List<(int X, int Y)>();
        private readonly Dictionary<(int X, int Y), (int LodDiv, BlockSides Stitch)> desiredTerrainTargets = new Dictionary<(int X, int Y), (int, BlockSides)>();
        private readonly Dictionary<(int X, int Y), bool> objectBlocks = new Dictionary<(int X, int Y), bool>();
        private readonly HashSet<(int X, int Y)> desiredObjectTargets = new HashSet<(int X, int Y)>();
        private readonly Dictionary<uint, (Vector2 Velocity, Vector2 Offset)> gfxTexScroll = new Dictionary<uint, (Vector2, Vector2)>();
        private uint lightsCellId;
        private bool visibleLightsDirty = true;
        private readonly HashSet<uint> visibleCells = new HashSet<uint>();
        private readonly List<PointLight> visibleLights = new List<PointLight>();
        private readonly Dictionary<(int X, int Y), BlockBuildingScene> blockBuildingScenes = new Dictionary<(int X, int Y), BlockBuildingScene>();
        private readonly Dictionary<(int X, int Y), List<AnimatedObject>> blockAnimated = new Dictionary<(int X, int Y), List<AnimatedObject>>();
        private readonly Dictionary<(int X, int Y), List<(PhysicsScriptRunner Runner, StaticScriptPlacement Placement)>> blockScripts = new Dictionary<(int X, int Y), List<(PhysicsScriptRunner, StaticScriptPlacement)>>();
        private readonly Dictionary<uint, IndoorCellData> cachedIndoorCells = new Dictionary<uint, IndoorCellData>();
        private readonly Dictionary<uint, List<AnimatedObject>> indoorCellAnimated = new Dictionary<uint, List<AnimatedObject>>();
        private readonly Dictionary<uint, List<(PhysicsScriptRunner Runner, StaticScriptPlacement Placement)>> indoorCellScripts = new Dictionary<uint, List<(PhysicsScriptRunner, StaticScriptPlacement)>>();
        private readonly List<AnimatedObject> indoorAnimated = new List<AnimatedObject>();
        private readonly List<(PhysicsScriptRunner Runner, StaticScriptPlacement Placement)> indoorScripts = new List<(PhysicsScriptRunner, StaticScriptPlacement)>();
        private readonly List<(PhysicsScriptRunner Runner, SkyPiece Piece)> weatherScripts = new List<(PhysicsScriptRunner, SkyPiece)>();
        private readonly List<uint> sceneShadowCellScratch = new List<uint>();
        private readonly List<AnimatedObject> combinedStaticAnimated = new List<AnimatedObject>();
        private readonly HashSet<AnimatedObject> combinedStaticAnimSet = new HashSet<AnimatedObject>();
        private readonly List<DrawBlock> blocks = new List<DrawBlock>();
        private readonly List<DrawBlock> sortedBlocks = new List<DrawBlock>();
        private readonly DrawBlockDistanceComparer blockDistanceComparer = new DrawBlockDistanceComparer();
        private readonly List<DrawBlock> visibleBlocks = new List<DrawBlock>();
        private readonly HashSet<(int X, int Y)> blocksInView = new HashSet<(int X, int Y)>();
        private readonly Vector4[] frustumPlanes = new Vector4[6];
        private readonly List<ParticleEmitter> allEmittersScratch = new List<ParticleEmitter>();
        private readonly Dictionary<uint, List<ParticleEmitter>> beforeSkyEmittersScratch = new Dictionary<uint, List<ParticleEmitter>>();
        private readonly HashSet<uint> skipBuildingCellsScratch = new HashSet<uint>();
        private readonly List<int> missingSurfacesScratch = new List<int>();
        private readonly List<(int X, int Y)> staleBlockKeysScratch = new List<(int X, int Y)>();
        private readonly List<uint> staleIndoorCellScratch = new List<uint>();
        private readonly Func<AnimatedObject, bool> outdoorAnimFilter;
        private readonly Func<ParticleEmitter, bool> outdoorParticleFilter;
        private readonly PortalVisibilityResult viewerIndoorVisScratch = new PortalVisibilityResult();
        private readonly Func<int, (Vector3 Origin, Quaternion Orientation)?> cachedStaticPartPoseResolver;
        private readonly Func<int, (Vector3 Origin, Quaternion Orientation)?> cachedWeatherPartPoseResolver;
        private readonly Action<UiViewportSlot> cachedRenderInlineViewport;
        private Func<uint, (int Width, int Height)> cachedUiGetTextureSize;
        private Func<ItemIconSpec, uint> cachedUiResolveIcon;
        private (Vector3 Origin, Quaternion Orientation)[] activeStaticPartPoses;
        private (Vector3 Origin, Quaternion Orientation)[] activeWeatherPartPoses;
        private Vector3 activeWeatherAnchor;
        private Quaternion activeWeatherRotation;
        private int inlineViewportW;
        private int inlineViewportH;

        private sealed class DrawBlockDistanceComparer : IComparer<DrawBlock>
        {
            public RenderOrigin Origin;

            public int Compare(DrawBlock a, DrawBlock b) =>
                BlockDistanceSq(a, Origin).CompareTo(BlockDistanceSq(b, Origin));
        }

        private sealed class DrawBlock
        {
            public uint Vao;
            public uint Vbo;
            public int Count;
            public int BlockX;
            public int BlockY;
            public int LodDiv;
            public BlockSides Stitch;
            public bool Coarse;
            public int[] Surfaces;
            public Vector3 Min;
            public Vector3 Max;
        }

        private Vector3 position;
        private float yaw;
        private float pitch;
        private Vector2 lastMouse;
        private bool leftMouseDown;
        private Vector2 leftPressPos;
        private bool leftWorldDragPending;
        private double lastWorldHoverPickTime = -1.0;
        private bool rightMouseDown;
        private bool rightLookActive;
        // The key or button that holds mouse look, null when none does.
        private string mouseLookBinding;
        private IMouse lookMouse;
        private readonly Dictionary<uint, RawImage> cursorImageCache = new Dictionary<uint, RawImage>();
        private (uint TextureId, int HotspotX, int HotspotY) defaultCursor;
        private uint lastCursorTextureId;
        private int lastCursorHotspotX;
        private int lastCursorHotspotY;
        private Vector2 lastLeftClickPos;
        private double lastLeftClickTime = -10.0;
        private bool windowFocused = true;
        internal bool IsWindowFocused => windowFocused;
        internal (int X, int Y) MousePosition => ((int)lastMouse.X, (int)lastMouse.Y);
        internal ModKeyModifiers HeldModifiers => GetCurrentKeyModifiers();
        internal void SetWindowTitle(string title)
        {
            if (window != null)
                window.Title = title ?? string.Empty;
        }
        private readonly HashSet<string> heldAttackKeys = new HashSet<string>();
        private readonly HashSet<string> heldMouseBinds = new HashSet<string>();
        // The button pressed while a keyboard page cell waited, which binds on its release.
        private MouseButton? capturedButton;
        private Key? heldEditKey;
        private double heldEditKeyElapsed;
        private double heldEditKeyNextRepeat;
        private bool runByDefault = true;
        private bool syncToRefresh;
        private float cameraStiffness = FollowCamera.DefaultStiffness;
        private float cameraAdjustmentSpeed = FollowCamera.DefaultAdjustmentSpeed;
        private bool alignCameraToSlope = true;
        private float mouseLookSensitivity = 0.55f;
        private bool invertMouseY;
        private bool turnWithTheMouse;
        private bool userFogDisabled;
        private bool preferencesApplied;
        private float degradeDistance = 50f;
        private bool automaticDegrades;
        private float graphicsPerformance;
        private float autoDegradeBias;
        internal float DegradeBias => objectLayer?.DegradeBias ?? 0f;
        private double degradeFpsAccumSeconds;
        private int degradeFpsAccumFrames;
        private float measuredFps;
        private readonly float[] degradeBiasHistory = new float[29];
        private int degradeBiasHistoryIndex;
        private bool multiPassAlpha;
        private int envTextureMipSkip;
        private float brightnessScale = 1f;
        private bool anisotropicFiltering = true;
        private bool autoRun;
        private bool offlineWasGrounded = true;
        private bool toggleAutoRunPending;
        private bool cameraArrows;
        private bool stopMovementPending;
        private bool cancelJumpPending;
        private bool wasJumpHeld;
        private double jumpChargeStartTime;
        private float mouseTurnSpeed;
        private int pendingHeadStep;
        private HostPlayerInput lastHostKeys;
        private Vector2 pendingLookDelta;
        private Vector2 lastFilteredDelta;
        private int mouseLookExtentX;
        private int mouseLookExtentY;
        private double lastMouseInputTime = -10.0;
        private double lastMouseLookStep = -10.0;
        private float mouseLookSmoothing;
        private double lastMouseFilterTime = -10.0;
        private int lastFwdDir;
        private int lastStrafeDir;
        private int lastTurnDir;
        private bool wasFwdPos, wasFwdNeg, wasStrafePos, wasStrafeNeg, wasTurnPos, wasTurnNeg;
        private bool screenshotTaken;
        private string pendingScreenshotPath;
        private string announcedScreenshotPath;
        private int offscreenWidth;
        private int offscreenHeight;
        private long renderFrameCount;
        private const int ProfileWindowSize = 120;
        private readonly double[] profUpdateMs = new double[ProfileWindowSize];
        private readonly double[] profStreamMs = new double[ProfileWindowSize];
        private readonly double[] profSkyMs = new double[ProfileWindowSize];
        private readonly double[] profTerrainMs = new double[ProfileWindowSize];
        private readonly double[] profOutdoorStaticMs = new double[ProfileWindowSize];
        private readonly double[] profBuildingsMs = new double[ProfileWindowSize];
        private readonly double[] profAnimatedMs = new double[ProfileWindowSize];
        private readonly double[] profTranslucentMs = new double[ProfileWindowSize];
        private readonly double[] profIndoorMs = new double[ProfileWindowSize];
        private readonly double[] profUiMs = new double[ProfileWindowSize];
        private readonly double[] profTotalRenderMs = new double[ProfileWindowSize];
        private readonly double[] profAllocKb = new double[ProfileWindowSize];
        private readonly double[] profUpdateAllocKb = new double[ProfileWindowSize];
        private readonly double[] profRenderAllocKb = new double[ProfileWindowSize];
        private int profCursor;
        private int profCount;
        private double lastUpdateMs;
        private long lastUpdateAllocBytes;
        private int lastTerrainDrawCalls;

        private bool UseOffscreenBuffer => options.ScreenshotPath != null || options.HeadlessWindow;
        internal (int Width, int Height) ViewportSize => UseOffscreenBuffer
            ? (offscreenWidth, offscreenHeight)
            : window != null ? (window.FramebufferSize.X, window.FramebufferSize.Y) : (options.Width, options.Height);
        // the borderless full screen window reaches a row past the desktop, which the UI stays out of
        internal (int Width, int Height) UiViewportSize
        {
            get
            {
                var (width, height) = ViewportSize;
                // a minimised window has no size: the HUD keeps its own, to avoid being laid out at nothing
                if ((width <= 0 || height <= 0) && ActiveScreen is HudController hud)
                    return (hud.ViewportWidth, hud.ViewportHeight);
                return !UseOffscreenBuffer && !options.SkipWorldRender && options.FullScreen && window != null
                    ? (width, Math.Min(height, GetDesktopBounds().Size.Y))
                    : (width, height);
            }
        }
        internal bool HasPendingScreenshot => pendingScreenshotPath != null;
        internal long RenderFrameCount => renderFrameCount;

        internal (int Width, int Height) GetUiTextureSize(uint textureId) =>
            uiLayer != null ? uiLayer.GetTextureSize(textureId) : (0, 0);
        private string burstDirectory;
        private int burstRemaining;
        private int burstIndex;
        private bool burstCloseOnComplete;
        private StreamWriter burstCsv;
        private DatWorldCollision worldCollision;
        private PlayerMovementController playerController;
        private FollowCamera followCamera;
        private GameWindowContext hostContext;
        private double elapsedSeconds;

        internal Vector3 CameraPosition => position;
        internal Vector3 CameraForward => Forward;
        internal uint CurrentCameraCell => currentIndoorCell != 0
            ? currentIndoorCell
            : ((uint)(lastRenderOrigin.BlockX & 0xFF) << 24) | ((uint)(lastRenderOrigin.BlockY & 0xFF) << 16) | 1u;
        internal Quaternion CurrentCameraOrientation => options.Orientation ?? Quaternion.CreateFromYawPitchRoll(0f, pitch, yaw);
        internal float CurrentFieldOfViewDegrees => options.FovDegrees ?? options.GameFovDegrees;
        internal SkyState CurrentSkyState => options.Sky;
        internal int? CurrentSkyGroup => options.SkyGroup;
        internal float CurrentSkyTime => options.SkyTime;
        internal bool UiHidden
        {
            get => uiHidden;
            set => uiHidden = value;
        }
        internal double ElapsedSeconds => elapsedSeconds;
        // When a key or the mouse was last used
        internal double LastInputSeconds { get; private set; }
        internal bool IsFirstPerson => followCamera != null && followCamera.FirstPerson;
        internal bool InPortalSpace => inPortalSpace;
        internal uint PortalAnimFrame => portalTunnel != null ? (uint)portalTunnel.Sequencer.CurrentFrameIndex : 1u;

        internal bool HasPendingTerrainMerges
        {
            get
            {
                if (indoorOnly || fullCache == null || blocks.Count == 0 || prewarmStalled)
                    return false;

                foreach (var block in blocks)
                    if (!block.Coarse && !fullCache.IsResident(block.Surfaces))
                        return true;
                return false;
            }
        }

        internal bool HasPendingWorldLoad
        {
            get
            {
                if (!worldInitialized)
                    return false;

                // there is none while a patch writes it
                if (ACE.DatLoader.DatManager.CellDat == null)
                    return true;

                if (worldStreamer == null)
                    return HasPendingTerrainMerges;

                // The land the character stands on may still be coming from the server.
                if (options.PlayerBody != null && ACE.DatLoader.DatManager.CellDat.AwaitsLandblock(options.PlayerBody.CellId))
                    return true;

                var viewerWorld = options.PlayerBody != null ? options.PlayerBody.WorldOrigin : position;
                if (indoorOnly)
                    return objectLayer != null && objectLayer.HasPendingAnimatedPrewarm(streamedBlockX, streamedBlockY, viewerWorld, indoorOnly: true);

                if (desiredTerrainTargets.Count == 0)
                    return false;

                // retail: LScape::PreFetchCells, portal space holds for the records of every landblock in view
                // All are looked at, as asking is what requests the missing records.
                var awaitsRecords = false;
                foreach (var key in desiredTerrainTargets.Keys)
                    awaitsRecords |= ACE.DatLoader.DatManager.CellDat.AwaitsLandblock((uint)(key.X << 24 | key.Y << 16 | 0xFFFF));
                if (awaitsRecords)
                    return true;

                foreach (var (key, target) in desiredTerrainTargets)
                {
                    if (Math.Abs(key.X - streamedBlockX) > 1 || Math.Abs(key.Y - streamedBlockY) > 1)
                        continue;

                    if (!terrainBlocks.TryGetValue(key, out var block) || block.LodDiv != target.LodDiv || block.Stitch != target.Stitch)
                        return true;

                    if (!block.Coarse && !prewarmStalled && fullCache != null && !fullCache.IsResident(block.Surfaces))
                        return true;
                }

                if (options.Objects && objectLayer != null)
                    foreach (var key in desiredObjectTargets)
                        if (Math.Abs(key.X - streamedBlockX) <= 1 && Math.Abs(key.Y - streamedBlockY) <= 1 && !objectBlocks.ContainsKey(key))
                            return true;

                if (objectLayer != null && objectLayer.HasPendingAnimatedPrewarm(streamedBlockX, streamedBlockY, viewerWorld, indoorOnly: false))
                    return true;

                return false;
            }
        }

        internal float GetGameViewDistance()
        {
            var (screenW, screenH) = ViewportSize;
            var aspect = ViewAspect(lastWorldView.Height > 0 ? lastWorldView : new UiRect(0, 0, options.Width, options.Height), screenW, screenH);
            return TeleportAnim.ViewDistanceFromFov(GetVerticalFovRadians(aspect));
        }

        private int worldWidth;
        private int worldHeight;
        private (int Width, int Height)? sizeWithoutResolution;
        // the window part of the preferences last applied: applying again must not undo a size change made since
        private (bool FullScreen, string Resolution)? appliedWindowPreferences;

        internal IUiScreen ActiveScreen => options.Screen ?? options.Hud;

        internal void TypeChar(char c)
        {
            if (options.OnModChar != null && options.OnModChar(c))
                return;
            ActiveScreen?.HandleChar(c);
        }

        public GameWindow(GameWindowOptions options)
        {
            this.options = options;
            worldWidth = options.Width;
            worldHeight = options.Height;
            outdoorAnimFilter = obj =>
            {
                if (!obj.Indoor)
                    return true;
                if (viewerIndoorScene != null && viewerIndoorScene.Cells.ContainsKey(obj.CellId) && OverlapsViewerOutsidePortal(obj))
                    return true;
                return !((viewerIndoorScene != null && (obj.CellId == 0 || viewerIndoorScene.Cells.ContainsKey(obj.CellId)))
                    || (objectLayer != null && objectLayer.ContainsOutdoorBuildingCell(obj.CellId)));
            };
            outdoorParticleFilter = e =>
                !(e.Indoor && (
                    (viewerIndoorScene != null && (e.CellId == 0 || viewerIndoorScene.Cells.ContainsKey(e.CellId)))
                    || (objectLayer != null && objectLayer.ContainsOutdoorBuildingCell(e.CellId))));
            cachedStaticPartPoseResolver = partIndex =>
                activeStaticPartPoses != null && partIndex >= 0 && partIndex < activeStaticPartPoses.Length ? activeStaticPartPoses[partIndex] : null;
            cachedWeatherPartPoseResolver = partIndex =>
            {
                if (activeWeatherPartPoses == null || partIndex < 0 || partIndex >= activeWeatherPartPoses.Length)
                    return null;
                var local = activeWeatherPartPoses[partIndex];
                return (Vector3.Transform(local.Origin, activeWeatherRotation) + activeWeatherAnchor, Quaternion.Concatenate(local.Orientation, activeWeatherRotation));
            };
            cachedRenderInlineViewport = slot => RenderInlineUiViewport(slot, inlineViewportW, inlineViewportH);
        }

        private bool OverlapsViewerOutsidePortal(AnimatedObject obj)
        {
            if (viewerIndoorScene == null || lastIndoorVisibility == null || lastIndoorVisibility.VisibleOutsidePortals.Count == 0 || obj.CellId == 0)
                return false;

            var scenePrefix = viewerIndoorScene.BlockPrefix;
            Vector3 originInScene;
            if (obj.HasLocalOrigin && (obj.CellId & 0xFFFF0000u) == scenePrefix)
                originInScene = obj.LocalOrigin;
            else
            {
                var sceneBX = (int)(scenePrefix >> 24);
                var sceneBY = (int)(scenePrefix >> 16 & 0xFFu);
                originInScene = obj.WorldOrigin - new Vector3(sceneBX * RenderOrigin.BlockLength, sceneBY * RenderOrigin.BlockLength, 0f);
            }

            var (center, radius) = obj.GetSelectionSphere(originInScene);
            var testRadius = MathF.Max(1.0f, radius);
            var radiusSq = testRadius * testRadius;
            var portals = lastIndoorVisibility.VisibleOutsidePortals;
            for (var i = 0; i < portals.Count; i++)
            {
                var (_, portal, _) = portals[i];
                if (portal.IsCellBoundaryDummy || portal.WorldVertices == null || portal.WorldVertices.Length < 3)
                    continue;

                var signedDist = Vector3.Dot(center, portal.PlaneNormal) + portal.PlaneD;
                if (MathF.Abs(signedDist) > testRadius)
                    continue;

                var sliceRadiusSq = MathF.Max(0f, radiusSq - signedDist * signedDist);
                var projected = center - portal.PlaneNormal * signedDist;
                if (PortalVisibility.IsPointWithinPolygonDistanceSq(projected, portal.WorldVertices, portal.PlaneNormal, sliceRadiusSq))
                    return true;
            }
            return false;
        }

        public void Run()
        {
            var pregame = options.SkipWorldRender && options.ScreenshotPath == null;
            var initialWidth = pregame ? 800 : options.Width;
            var initialHeight = pregame ? 600 : options.Height;
            var borderlessFullscreen = !pregame && options.FullScreen && !UseOffscreenBuffer;
            var windowOptions = WindowOptions.Default with
            {
                Size = new Vector2D<int>(initialWidth, initialHeight),
                Title = "Mag-ACClient",
                API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.ForwardCompatible, new APIVersion(3, 3)),
                PreferredDepthBufferBits = 24,
                PreferredStencilBufferBits = 8,
                IsVisible = !UseOffscreenBuffer,
                // retail: the framed window is a fixed size, without resize edges or a maximise button
                WindowBorder = borderlessFullscreen ? WindowBorder.Hidden : WindowBorder.Fixed,
                VSync = syncToRefresh = !options.HeadlessWindow
            };

            window = Window.Create(windowOptions);
            window.Load += OnLoad;
            window.Update += OnUpdate;
            window.Render += OnRender;
            window.Closing += OnClosing;
            window.FocusChanged += focused =>
            {
                windowFocused = focused;
                if (audioBackend != null)
                    audioBackend.WindowActive = focused;
                if (!focused)
                {
                    heldEditKey = null;
                    autoRun = false;
                    mouseLookBinding = null;
                    heldMouseBinds.Clear();
                    EndMouseLook();
                    options.Hud?.CancelItemDrag();

                    // retail: CInputManager_WIN32::Activate releases every held key and button, as their releases would not arrive.
                    foreach (var keyName in heldAttackKeys.ToArray())
                        ReleaseBinding(keyName);
                    rightMouseDown = false;
                    rightLookActive = false;
                    if (leftMouseDown)
                    {
                        leftMouseDown = false;
                        leftWorldDragPending = false;
                        ActiveScreen?.HandleMouseUp();
                    }
                }
            };
            window.Run();
            input?.Dispose();
            window.Dispose();
        }

        private void OnLoad()
        {
            gl = window.CreateOpenGL();
            gl.Enable(EnableCap.DepthTest);
            // retail: zfuncVal, D3DCMP_LESS.
            // Of two surfaces in one place the first drawn stays, and the second pass of a clip-mapped one leaves the core of the first.
            gl.DepthFunc(DepthFunction.Less);
            if (options.Verbose)
            {
                gl.GetFramebufferAttachmentParameter(FramebufferTarget.Framebuffer, (FramebufferAttachment)GLEnum.Depth, FramebufferAttachmentParameterName.DepthSize, out var depthBits);
                gl.GetFramebufferAttachmentParameter(FramebufferTarget.Framebuffer, (FramebufferAttachment)GLEnum.Stencil, FramebufferAttachmentParameterName.StencilSize, out var stencilBits);
                Console.WriteLine($"gl framebuffer: depth {depthBits} bits, stencil {stencilBits} bits");
                Console.WriteLine($"sky state: ambient {options.Sky.AmbientLevel} {options.Sky.AmbientColor}, sun {options.Sky.SunVector} {options.Sky.SunColor}, fog {options.Sky.FogStart}-{options.Sky.FogEnd} {options.Sky.FogColor}");
            }
            // Offscreen modes draw into a framebuffer of the exact requested size so hidden windows never read an empty swapchain.
            if (UseOffscreenBuffer)
            {
                var initW = options.SkipWorldRender && options.ScreenshotPath == null ? 800 : options.Width;
                var initH = options.SkipWorldRender && options.ScreenshotPath == null ? 600 : options.Height;
                EnsureOffscreenBuffer(initW, initH);
            }
            else if (options.FullScreen && !options.SkipWorldRender)
                ApplyWindowPresentation(renderWorld: true, options.Hud);
            if (!UseOffscreenBuffer && options.Hud != null)
                options.Hud.DisplayResolutions = GetDisplayResolutions();

            if (options.Audio != null)
                audioBackend = options.Audio;
            else if (!UseOffscreenBuffer)
            {
                audioBackend = new OpenAlAudioEngine();
                ownsAudioBackend = true;
            }
            if (audioBackend != null)
            {
                audioTriggers = new AudioTriggerController(audioBackend);
                ambientScheduler = new AmbientSoundScheduler(audioBackend);
            }

            if (!options.SkipWorldRender)
            {
                EnsureWorldInitialized();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var initialCell = options.CameraCell != 0 ? options.CameraCell : (uint)(options.BlockX << 24 | options.BlockY << 16 | 1);
                Vector3? indoorOrigin = null;
                if ((initialCell & 0xFFFF) >= 0x0100)
                    indoorOrigin = StreamIndoorCell(initialCell);

                StreamTerrainAndObjects(options.BlockX, options.BlockY, (initialCell & 0xFFFF) >= 0x0100);
                if (!indoorOnly && (!options.Sky.FogEnabled || options.Sky.FogEnd > 0f))
                    retainedIndoorFog = options.Sky;
                var loaded = clock.ElapsedMilliseconds;
                if (objectLayer != null)
                {
                    if (options.AnimatedObjects.Count > 0)
                        objectLayer.AddAnimatedObjects(options.AnimatedObjects, objectBuilder);
                    if (!indoorOnly && options.SkyGroup != null && options.SkyObjects)
                        RebuildSkyObjects(options.SkyGroup.Value, options.SkyTime);
                    if (options.Verbose)
                        Console.WriteLine($"{objectLayer.DrawCount} object draws, {objectLayer.TextureCount} object textures, objects built in {clock.ElapsedMilliseconds - loaded} ms");
                }
                if (options.Verbose)
                {
                    var textures = builder.GetTextures();
                    Console.WriteLine($"{blocks.Count} landblocks in {loaded} ms (including the source textures read), {builder.FullSurfaceCount} full and {builder.CoarseSurfaceCount} coarse surfaces, {fullCache.Capacity} and {coarseCache.Capacity} texture layers of {textures.MergedSize} and {textures.MergedLodSize} px reserved");
                }

                position = options.CameraPosition ?? (indoorOrigin is Vector3 io ? io + new Vector3(0f, 0f, 1.5f) : new Vector3((options.BlockX + 0.5f) * TerrainBuilder.BlockLength, (options.BlockY - 0.2f) * TerrainBuilder.BlockLength, 150f));
                yaw = options.Yaw;
                pitch = options.Pitch;

                if (options.PlayerBody != null)
                    SetPlayer(options.PlayerBody, options.PlayerVisual);
            }

            WireAudioCallbacks();

            if (ActiveScreen != null)
                EnsureUiLayerBound(ActiveScreen);

            hostContext = new GameWindowContext(this);
            options.OnHostLoad?.Invoke(hostContext);

            if (!UseOffscreenBuffer)
            {
                input = window.CreateInput();
                var glfw = Silk.NET.GLFW.GlfwProvider.GLFW.Value;
                // the main block's keys: the window library also names the keypad's, as the digits they share with it
                var characterKeys = Enum.GetValues<Key>().Where(key => key is >= Key.Apostrophe and <= Key.World2).Distinct().ToDictionary(FormatBindKeyName);
                // asked by key, so each platform's own scan code is looked up
                HudKeyActions.LayoutKeyName = name => characterKeys.TryGetValue(name, out var key) ? glfw.GetKeyName((int)key, 0) : null;
                foreach (var mouse in input.Mice.Append(automationMouse))
                {
                    mouse.MouseDown += (m, button) =>
                    {
                        LastInputSeconds = elapsedSeconds;
                        lastMouse = m.Position;
                        var (mx, my) = ToFramebufferPoint(m.Position);
                        var mods = GetCurrentKeyModifiers();
                        if (options.Hud != null)
                            options.Hud.CurrentKeyModifiers = mods;
                        if (ActiveScreen != null)
                            ActiveScreen.CurrentKeyModifiers = mods;
                        // a keyboard page cell that waits takes the button, on its release
                        // any other press forgets one whose release never came
                        capturedButton = options.Hud != null && options.Hud.IsAwaitingKeybind && MouseBindName(button) != null ? button : null;
                        if (capturedButton != null)
                            return;
                        if (TryMapMouseButton(button, out var modBtn) && options.OnModMouseDown != null && options.OnModMouseDown(mx, my, modBtn, mods))
                            return;

                        // retail: the help sees a press first, and takes the keyboard by one on it or gives it up by one elsewhere
                        var onHelp = ActiveScreen?.Help?.FocusAt(mx, my) == true;

                        // retail: a binding's input map is above the one the interface's clicks come from, so it takes the button wherever
                        // the pointer is, and only target mode is above it
                        if (!onHelp && !inPortalSpace && options.Hud?.IsUseTargetMode != true && MouseBindName(button) is string bound && TryPressMouseBinding(bound))
                            return;

                        if (button == MouseButton.Left)
                        {
                            if (ActiveScreen != null && (ActiveScreen.HandleMouseDown(mx, my) || ActiveScreen.ContainsPoint(mx, my)))
                                return;

                            leftMouseDown = true;
                            leftPressPos = m.Position;
                            leftWorldDragPending = !options.SkipWorldRender && options.OnWorldDragStart != null && !(rightLookActive || mouseLookBinding != null);
                            if (!options.SkipWorldRender && options.OnWorldClick != null && !(rightLookActive || mouseLookBinding != null))
                            {
                                var isDouble = elapsedSeconds - lastLeftClickTime <= InputSettings.DoubleClickSeconds
                                    && MathF.Abs(m.Position.X - lastLeftClickPos.X) <= InputSettings.DoubleClickWidth / 2f
                                    && MathF.Abs(m.Position.Y - lastLeftClickPos.Y) <= InputSettings.DoubleClickHeight / 2f;
                                lastLeftClickTime = isDouble ? -10.0 : elapsedSeconds;
                                lastLeftClickPos = m.Position;
                                var (rayOrigin, rayDir) = ScreenPointToWorldRay(mx, my);
                                options.OnWorldClick(rayOrigin, rayDir, isDouble ? WorldClickKind.Use : WorldClickKind.Select);
                            }
                            return;
                        }

                        if (button == MouseButton.Right)
                        {
                            if (options.Hud != null && (options.Hud.IsUseTargetMode || options.Hud.IsDraggingItem || options.Hud.ContainsPoint(mx, my)))
                            {
                                options.Hud.HandleRightClick(mx, my);
                                return;
                            }
                            if (ActiveScreen != null && ActiveScreen.ContainsPoint(mx, my))
                                return;
                            if (inPortalSpace)
                                return;

                            // retail: with mouse turning the button looks and turns at once, and without it only examines
                            rightMouseDown = true;
                            rightLookActive = turnWithTheMouse;
                            lookMouse = m;
                            if (turnWithTheMouse)
                                SetCursorLocked(m, true);
                            return;
                        }
                    };
                    mouse.MouseUp += (m, button) =>
                    {
                        LastInputSeconds = elapsedSeconds;
                        var (mx, my) = ToFramebufferPoint(m.Position);
                        var mods = GetCurrentKeyModifiers();
                        if (options.Hud != null)
                            options.Hud.CurrentKeyModifiers = mods;
                        if (ActiveScreen != null)
                            ActiveScreen.CurrentKeyModifiers = mods;
                        var taken = false;
                        if (MouseBindName(button) is string released)
                        {
                            taken = heldMouseBinds.Contains(released);
                            ReleaseBinding(released);
                            if (capturedButton == button)
                            {
                                capturedButton = null;
                                options.Hud?.HandleKeyboardBindInput(WithHeldModifiers(released));
                                return;
                            }
                        }
                        var modHandled = TryMapMouseButton(button, out var modBtn) && options.OnModMouseUp != null && options.OnModMouseUp(mx, my, modBtn, mods);
                        // the interface didn't get the press a binding took, so it doesn't get the release
                        if (taken)
                            return;

                        if (button == MouseButton.Left)
                        {
                            leftMouseDown = false;
                            leftWorldDragPending = false;
                            if (!modHandled)
                                ActiveScreen?.HandleMouseUp();
                        }
                        else if (button == MouseButton.Right)
                        {
                            var wasClick = rightMouseDown && !rightLookActive;
                            rightMouseDown = false;
                            rightLookActive = false;
                            if (mouseLookBinding == null)
                                EndMouseLook();
                            if (!modHandled && wasClick && !options.SkipWorldRender && options.OnWorldClick != null)
                            {
                                var (rayOrigin, rayDir) = ScreenPointToWorldRay(mx, my);
                                options.OnWorldClick(rayOrigin, rayDir, WorldClickKind.RightExamine);
                            }
                        }
                    };
                    mouse.MouseMove += OnMouseMove;
                    mouse.Scroll += (m, scroll) =>
                    {
                        LastInputSeconds = elapsedSeconds;
                        var (mx, my) = ToFramebufferPoint(m.Position);
                        var mods = GetCurrentKeyModifiers();
                        var delta = (int)MathF.Sign(scroll.Y);
                        if (options.OnModScroll != null && options.OnModScroll(mx, my, delta, mods))
                            return;
                        if (options.Hud != null && options.Hud.IsAwaitingKeybind && delta != 0)
                        {
                            options.Hud.HandleKeyboardBindInput(WithHeldModifiers(delta > 0 ? "MouseWheelUp" : "MouseWheelDown"));
                            return;
                        }
                        if (ActiveScreen != null && (ActiveScreen.HandleScroll(mx, my, delta) || ActiveScreen.ContainsPoint(mx, my)))
                            return;
                        if (inPortalSpace)
                            return;
                        if (options.Hud != null && delta != 0)
                        {
                            var held = GetBindModifiers();
                            var wheelKey = delta > 0 ? "MouseWheelUp" : "MouseWheelDown";
                            var shift = (held & ModKeyModifiers.Shift) != 0;
                            var ctrl = (held & ModKeyModifiers.Control) != 0;
                            var alt = (held & ModKeyModifiers.Alt) != 0;
                            if (options.Hud.Keyboard.TryResolveAction(wheelKey, shift, ctrl, alt, out var wheelAction))
                            {
                                // retail: a notch is one frame of the camera key
                                if (wheelAction == "CameraZoomIn")
                                {
                                    followCamera?.Zoom(-MathF.Abs(scroll.Y) * followCamera.AdjustmentSpeed / 60f);
                                    return;
                                }
                                if (wheelAction == "CameraZoomOut")
                                {
                                    followCamera?.Zoom(MathF.Abs(scroll.Y) * followCamera.AdjustmentSpeed / 60f);
                                    return;
                                }
                                if (DispatchKeyboardAction(wheelKey, wheelAction))
                                {
                                    ReleaseBinding(wheelKey);
                                    return;
                                }
                            }
                        }
                    };
                }
                foreach (var kb in input.Keyboards)
                {
                    kb.KeyChar += (_, c) => TypeChar(c);
                    kb.KeyDown += (_, key, _) =>
                    {
                        LastInputSeconds = elapsedSeconds;
                        OnKeyDown(key);
                    };
                    kb.KeyUp += (_, key, _) =>
                    {
                        LastInputSeconds = elapsedSeconds;
                        OnKeyUp(key);
                    };
                }
            }
        }

        private (int X, int Y) ToFramebufferPoint(Vector2 pos)
        {
            if (window == null || window.Size.X <= 0 || window.Size.Y <= 0)
                return ((int)pos.X, (int)pos.Y);

            var scaleX = (float)window.FramebufferSize.X / window.Size.X;
            var scaleY = (float)window.FramebufferSize.Y / window.Size.Y;
            return ((int)MathF.Round(pos.X * scaleX), (int)MathF.Round(pos.Y * scaleY));
        }

        private static string FormatBindKeyName(Key key) => key switch
        {
            Key.GraveAccent => "`",
            Key.ShiftLeft => "Shift",
            Key.ShiftRight => "RightShift",
            Key.ControlLeft => "Ctrl",
            Key.ControlRight => "RightCtrl",
            Key.AltLeft => "Alt",
            Key.AltRight => "RightAlt",
            Key.Keypad0 => "Num0",
            Key.Keypad1 => "Num1",
            Key.Keypad2 => "Num2",
            Key.Keypad3 => "Num3",
            Key.Keypad4 => "Num4",
            Key.Keypad5 => "Num5",
            Key.Keypad6 => "Num6",
            Key.Keypad7 => "Num7",
            Key.Keypad8 => "Num8",
            Key.Keypad9 => "Num9",
            Key.KeypadAdd => "NumAdd",
            Key.KeypadSubtract => "NumSubtract",
            Key.KeypadDecimal => "NumDecimal",
            Key.KeypadEnter => "NumEnter",
            Key.KeypadMultiply => "NumMultiply",
            Key.KeypadDivide => "NumDivide",
            Key.Number0 => "0",
            Key.Number1 => "1",
            Key.Number2 => "2",
            Key.Number3 => "3",
            Key.Number4 => "4",
            Key.Number5 => "5",
            Key.Number6 => "6",
            Key.Number7 => "7",
            Key.Number8 => "8",
            Key.Number9 => "9",
            _ => key.ToString()
        };

        private void EnsureObjectLayerInitialized()
        {
            if (objectLayerInitialized)
                return;

            objectLayerInitialized = true;
            builder ??= new TerrainBuilder { TextureDetail = options.TextureDetail };
            objectBuilder ??= new ObjectBuilder(builder);
            var textures = builder.GetTextures();
            if (options.Objects && objectLayer == null)
            {
                objectLayer = new ObjectLayer(gl, options.Trilinear)
                {
                    BuildingDetailEnabled = options.BuildingDetail,
                    DegradeDistance = degradeDistance,
                    DrawnBlocks = desiredObjectTargets,
                    BlocksInView = blocksInView,
                    GfxTexScroll = gfxTexScroll,
                    DegradeBias = preferencesApplied ? (automaticDegrades ? autoDegradeBias : graphicsPerformance) : 1f,
                    MultiPassAlpha = multiPassAlpha,
                    BrightnessScale = brightnessScale,
                    UserFogDisabled = userFogDisabled
                };
                objectLayer.SetTextureFiltering(options.Trilinear, anisotropicFiltering);
                objectLayer.SharpFiltering = sharpFiltering;
                objectLayer.SetEnvironmentTextureDetail(envTextureMipSkip);
                objectLayer.SetObjectBuilder(objectBuilder);
                if (textures.BuildingDetail != null)
                    objectLayer.SetDetailTexture(textures.BuildingDetailWidth, textures.BuildingDetailHeight, textures.BuildingDetail, textures.BuildingDetailTiling);
                if (textures.EnvironmentDetail != null)
                    objectLayer.SetEnvironmentDetailTexture(textures.EnvironmentDetailWidth, textures.EnvironmentDetailHeight, textures.EnvironmentDetail, textures.EnvironmentDetailTiling);
            }
        }

        private void EnsureWorldInitialized()
        {
            if (worldInitialized)
                return;

            EnsureObjectLayerInitialized();
            worldInitialized = true;
            program = CreateProgram();
            viewProjLocation = gl.GetUniformLocation(program, "uViewProj");
            blockOffsetLocation = gl.GetUniformLocation(program, "uBlockOffset");
            forwardLocation = gl.GetUniformLocation(program, "uForward");
            sunVectorLocation = gl.GetUniformLocation(program, "uSunVector");
            sunColorLocation = gl.GetUniformLocation(program, "uSunColor");
            ambientLocation = gl.GetUniformLocation(program, "uAmbient");
            fogRangeLocation = gl.GetUniformLocation(program, "uFogRange");
            fogColorLocation = gl.GetUniformLocation(program, "uFogColor");
            brightnessScaleLocation = gl.GetUniformLocation(program, "uBrightnessScale");
            lodBiasLocation = gl.GetUniformLocation(program, "uLodBias");

            var textures = builder.GetTextures();
            UploadTextures(textures, reserveCapacity: true);

            if (options.ScreenshotPath == null)
                worldStreamer = new WorldStreamer(builder, objectBuilder);
        }

        internal void PlayUiSound(uint tableOrWaveId, uint soundType) =>
            audioTriggers?.PlayUiMediaSound(tableOrWaveId, soundType);

        private void EnsureUiLayerBound(IUiScreen screen)
        {
            if (uiLayer == null)
            {
                uiLayer = new UiLayer(gl);
                cachedUiGetTextureSize = uiLayer.GetTextureSize;
                cachedUiResolveIcon = uiLayer.ResolveItemIconTexture;
            }
            uiLayer.BrightnessScale = brightnessScale;
            if (audioTriggers != null && screen != null)
                screen.UiSoundTriggered = (tableOrWave, st) => audioTriggers.PlayUiMediaSound(tableOrWave, st);
            if (screen is HudController hudScreen)
                hudScreen.Help.ImageUploader = uiLayer.UploadDynamicTexture;
            if (screen is CharGenController charGenScreen)
                charGenScreen.Help.ImageUploader = uiLayer.UploadDynamicTexture;
            if (screen is IMoviePlaybackScreen movieScreen)
            {
                movieScreen.DynamicTextureUploader = uiLayer.UploadDynamicTexture;
                movieScreen.DynamicTextureReleaser = uiLayer.ReleaseDynamicTexture;
                movieScreen.MovieAudioStart = audioBackend != null
                    ? (data, fmt, ch, rate, bits) => audioBackend.PlayRawAudio(data, fmt, ch, rate, bits, 1f, AudioCategory.Interface)
                    : null;
                movieScreen.MovieAudioStop = audioBackend != null
                    ? voice => audioBackend.StopVoice(voice)
                    : null;
            }
        }

        private void WireAudioCallbacks()
        {
            if (audioTriggers == null)
                return;

            foreach (var anim in options.AnimatedObjects)
                WireAnimatedAudio(anim);
            foreach (var (runner, piece) in weatherScripts)
                WireWeatherAudio(runner, piece);
            foreach (var (runner, getOrigin, _, _, _) in options.ScriptRunners)
            {
                runner.SoundTriggered = (waveId, vol) => audioTriggers.PlayHookWave(waveId, vol, getOrigin());
                runner.SoundTableTriggered = null;
            }
            if (portalTunnel != null)
                WirePortalTunnelAudio();
            foreach (var anim in combinedStaticAnimated)
                WireAnimatedAudio(anim);
            foreach (var list in blockScripts.Values)
                foreach (var (runner, placement) in list)
                    WireStaticScriptAudio(runner, placement);
            foreach (var (runner, placement) in indoorScripts)
                WireStaticScriptAudio(runner, placement);
        }

        // heard at the viewer, on the effects channel like any hook's sound
        private void WirePortalTunnelAudio()
        {
            portalTunnel.SoundTriggered = (waveId, vol, _) => audioTriggers.PlayHookWave(waveId, vol, null);
            portalTunnel.SoundTableTriggered = (tableId, st, _) =>
            {
                if (tableId != 0)
                    audioBackend.PlaySoundTable(tableId, st);
            };
        }

        internal void WireAnimatedAudio(AnimatedObject anim)
        {
            if (audioTriggers == null || anim == null)
                return;

            if (anim.SoundTriggered == null)
            {
                anim.SoundTriggered = (waveId, vol, pos) => audioTriggers.PlayHookWave(waveId, vol, pos);
                anim.SoundTableTriggered = (tableId, st, pos) => audioTriggers.PlaySoundTableAt(tableId, st, pos);
            }
            foreach (var child in anim.Children)
                WireAnimatedAudio(child.Child);
        }

        private void WireStaticScriptAudio(PhysicsScriptRunner runner, StaticScriptPlacement placement)
        {
            if (audioTriggers == null)
                return;

            var origin = placement.Origin;
            var tableId = placement.SoundTableId;
            runner.SoundTriggered = (waveId, vol) => audioTriggers.PlayHookWave(waveId, vol, origin);
            if (tableId != 0)
                runner.SoundTableTriggered = st => audioTriggers.PlaySoundTableAt(tableId, st, origin);
        }

        internal void SetPortalSpace(bool active)
        {
            inPortalSpace = active;
            prewarmStalled = false;
            if (active)
                EnsurePortalTunnel(restartAnimation: portalTunnel == null);
            else
            {
                viewDistanceOverride = null;
                portalRollDegrees = 0f;
            }
        }

        internal void SetPortalTransition(bool portalSpaceVisible, float? vdistOverride, float rollDegrees)
        {
            var changedVisibility = inPortalSpace != portalSpaceVisible;
            inPortalSpace = portalSpaceVisible;
            viewDistanceOverride = vdistOverride;
            portalRollDegrees = rollDegrees;
            if (changedVisibility && portalSpaceVisible)
                prewarmStalled = false;
            if (portalSpaceVisible && portalTunnel == null)
                EnsurePortalTunnel(restartAnimation: true);
        }

        internal void StartPortalTunnelAnimation() => EnsurePortalTunnel(restartAnimation: true);

        internal void ClearPortalTunnelAnimation()
        {
            portalTunnel?.Sequencer.Clear();
        }

        private void EnsurePortalTunnel(bool restartAnimation)
        {
            if (portalTunnel == null && ACE.DatLoader.DatManager.PortalDat != null && ACE.DatLoader.DatManager.PortalDat.AllFiles.ContainsKey(PortalTunnelSetupId))
            {
                portalTunnel = new AnimatedObject(PortalTunnelSetupId) { IsLocalPlayer = true };
                if (audioTriggers != null)
                    WirePortalTunnelAudio();
            }

            if (restartAnimation && portalTunnel != null && ACE.DatLoader.DatManager.PortalDat != null && ACE.DatLoader.DatManager.PortalDat.AllFiles.ContainsKey(PortalTunnelAnimId))
            {
                var anim = ACE.DatLoader.DatManager.PortalDat.ReadFromDat<ACE.DatLoader.FileTypes.Animation>(PortalTunnelAnimId);
                if (anim.PartFrames.Count > 0)
                {
                    portalTunnel.Sequencer.Clear();
                    // retail: gmSmartBoxUI::UseTime, set_sequence_animation with start frame 1, so the loop leaves out frame 0
                    portalTunnel.Sequencer.Append(new AnimSequenceNode(PortalTunnelAnimId, anim.PartFrames, anim.PosFrames, 1, -1, PortalTunnelFps, cyclic: true));
                }
            }
        }

        /// <summary>
        /// Configures or clears a standalone or inline 3D preview turntable.
        /// </summary>
        internal void SetCharacterPreview(CharacterPreviewState preview)
        {
            if (preview.InlineElementId != 0)
            {
                SetInlineCharacterPreview(preview.InlineElementId, preview);
                return;
            }

            characterPreview = preview;
            if (!preview.Visible)
            {
                if (previewCharacter != null || previewBackground != null)
                {
                    objectLayer?.RemoveCharacterPreview(previewCharacter);
                    objectLayer?.RemoveCharacterPreview(previewBackground);
                    previewCharacter = null;
                    previewBackground = null;
                    previewCharacterSetupId = 0;
                    previewCharacterMotionTableId = 0;
                    previewBackgroundSetupId = 0;
                    previewAppearanceVersion = -1;
                }
                return;
            }

            EnsureObjectLayerInitialized();
            SyncPreviewObject(
                preview,
                ref previewCharacter,
                ref previewBackground,
                ref previewCharacterSetupId,
                ref previewCharacterMotionTableId,
                ref previewAnimationId,
                ref previewAnimationFps,
                ref previewAppearanceVersion,
                ref previewBackgroundSetupId);
        }

        /// <summary>
        /// Configures or clears a specific inline UI 3D viewport (Paperdoll, Examine Creature, Barber) independently so multiple viewports render simultaneously.
        /// </summary>
        internal void SetInlineCharacterPreview(uint elementId, CharacterPreviewState preview)
        {
            if (elementId == 0)
            {
                SetCharacterPreview(preview);
                return;
            }

            if (!preview.Visible)
            {
                if (inlinePreviews.Remove(elementId, out var removed))
                {
                    objectLayer?.RemoveCharacterPreview(removed.Character);
                    objectLayer?.RemoveCharacterPreview(removed.Background);
                }
                return;
            }

            EnsureObjectLayerInitialized();
            if (!inlinePreviews.TryGetValue(elementId, out var slot))
            {
                slot = new InlinePreviewSlot();
                inlinePreviews[elementId] = slot;
            }

            slot.State = preview with { InlineElementId = elementId };
            SyncPreviewObject(
                slot.State,
                ref slot.Character,
                ref slot.Background,
                ref slot.SetupId,
                ref slot.MotionTableId,
                ref slot.AnimationId,
                ref slot.AnimationFps,
                ref slot.AppearanceVersion,
                ref slot.BackgroundSetupId);
        }

        private void SyncPreviewObject(
            CharacterPreviewState preview,
            ref AnimatedObject character,
            ref AnimatedObject background,
            ref uint setupId,
            ref uint motionTableId,
            ref uint animationId,
            ref float animationFps,
            ref int appearanceVersion,
            ref uint backgroundSetupId)
        {
            if (preview.SetupId != setupId || preview.MotionTableId != motionTableId)
            {
                objectLayer?.RemoveCharacterPreview(character);
                setupId = preview.SetupId;
                motionTableId = preview.MotionTableId;
                appearanceVersion = preview.AppearanceVersion;
                animationId = 0;
                animationFps = -1f;
                character = preview.SetupId != 0 && ACE.DatLoader.DatManager.PortalDat != null && ACE.DatLoader.DatManager.PortalDat.AllFiles.ContainsKey(preview.SetupId)
                    ? new AnimatedObject(preview.SetupId, preview.MotionTableId != 0 ? preview.MotionTableId : null, appearance: preview.Appearance) { IsLocalPlayer = true }
                    : null;
                WireAnimatedAudio(character);
            }
            else if (preview.AppearanceVersion != appearanceVersion && character != null)
            {
                appearanceVersion = preview.AppearanceVersion;
                character.SetAppearance(preview.Appearance);
            }

            if (character != null && (preview.AnimationId != animationId || MathF.Abs(preview.AnimationFps - animationFps) > 1e-3f))
            {
                animationId = preview.AnimationId;
                animationFps = preview.AnimationFps;
                if (preview.AnimationId != 0 && ACE.DatLoader.DatManager.PortalDat != null && ACE.DatLoader.DatManager.PortalDat.AllFiles.ContainsKey(preview.AnimationId))
                {
                    var anim = ACE.DatLoader.DatManager.PortalDat.ReadFromDat<ACE.DatLoader.FileTypes.Animation>(preview.AnimationId);
                    if (anim.PartFrames.Count > 0)
                    {
                        character.Sequencer.Clear();
                        if (preview.AnimationFps <= 0f)
                        {
                            // retail: gmPaperDollUI::RedressCreature holds frame 1, gmCG3DView::StopAnimation frame 0
                            var staticFrame = Math.Min(preview.StillFrame, anim.PartFrames.Count - 1);
                            character.Sequencer.Append(new AnimSequenceNode(preview.AnimationId, anim.PartFrames, anim.PosFrames, staticFrame, staticFrame, 0f, cyclic: false));
                        }
                        else
                            character.Sequencer.Append(new AnimSequenceNode(preview.AnimationId, anim.PartFrames, anim.PosFrames, 0, -1, preview.AnimationFps, cyclic: true));
                    }
                }
            }

            if (preview.BackgroundSetupId != backgroundSetupId)
            {
                objectLayer?.RemoveCharacterPreview(background);
                backgroundSetupId = preview.BackgroundSetupId;
                background = preview.BackgroundSetupId != 0 && ACE.DatLoader.DatManager.PortalDat != null && ACE.DatLoader.DatManager.PortalDat.AllFiles.ContainsKey(preview.BackgroundSetupId)
                    ? new AnimatedObject(preview.BackgroundSetupId) { IsLocalPlayer = true }
                    : null;
                WireAnimatedAudio(background);
            }
        }

        private void UnloadWorldGraphics()
        {
            worldStreamer?.Dispose();
            worldStreamer = null;
            EvictOutdoorBlocks();
            desiredTerrainTargets.Clear();
            desiredObjectTargets.Clear();
            currentIndoorCell = 0;
            viewerIndoorScene = null;
            lastIndoorVisibility = null;
            indoorOnly = false;
            indoorOnlyEnteredAt = -1.0;
            cachedIndoorCells.Clear();
            indoorCellAnimated.Clear();
            indoorCellScripts.Clear();
            indoorAnimated.Clear();
            indoorScripts.Clear();
            weatherScripts.Clear();
            combinedStaticAnimated.Clear();
            combinedStaticAnimSet.Clear();
            objectLayer?.SetViewerIndoorScene(null, null);
            objectLayer?.SyncAnimatedObjects(null);
            objectLayer?.SetStaticAnimatedObjects(null);
            objectLayer?.Dispose();
            objectLayer = null;
            visibleLightsDirty = true;
            fullCache?.Dispose();
            fullCache = null;
            coarseCache?.Dispose();
            coarseCache = null;
            if (detailTexture != 0)
            {
                gl.DeleteTexture(detailTexture);
                detailTexture = 0;
            }
            if (program != 0)
            {
                gl.DeleteProgram(program);
                program = 0;
            }
            objectBuilder?.ClearTransientCaches();
            objectBuilder = null;
            builder = null;
            worldInitialized = false;
            objectLayerInitialized = false;
        }

        // retail: Render::ShouldDropHighDetail keeps them for Very High, and Render::UpdateFromPreferences reloads the textures
        private void SetHighResTextures(bool use)
        {
            if (use == TerrainBuilder.UseHighResTextures)
                return;

            var reloadWorld = worldInitialized && ACE.DatLoader.DatManager.HighResDat != null;
            if (objectLayerInitialized && ACE.DatLoader.DatManager.HighResDat != null)
                UnloadWorldGraphics();
            TerrainBuilder.UseHighResTextures = use;
            if (!reloadWorld)
                return;

            EnsureWorldInitialized();
            objectLayer?.SyncAnimatedObjects(options.AnimatedObjects);
            if (options.SkyGroup != null && options.SkyObjects)
                RebuildSkyObjects(options.SkyGroup.Value, options.SkyTime);
        }

        /// <summary>
        /// Releases all streamed world geometry, indoor scenes, sky layers, entities, scripts, camera/controller state, and playing audio so a second login starts completely clean.
        /// </summary>
        internal void ResetWorld()
        {
            heldAttackKeys.Clear();
            inPortalSpace = false;
            viewDistanceOverride = null;
            portalRollDegrees = 0f;
            prewarmStalled = false;
            portalTunnel = null;
            objectLayer?.ClearPortalTunnel();
            characterPreview = default;
            previewCharacter = null;
            previewBackground = null;
            previewCharacterSetupId = 0;
            previewCharacterMotionTableId = 0;
            previewBackgroundSetupId = 0;
            previewAppearanceVersion = -1;
            inlinePreviews.Clear();
            objectLayer?.ClearCharacterPreview();
            autoRun = false;
            toggleAutoRunPending = false;
            stopMovementPending = false;
            cancelJumpPending = false;
            mouseTurnSpeed = 0f;
            leftMouseDown = false;
            leftWorldDragPending = false;
            rightMouseDown = false;
            rightLookActive = false;
            mouseLookBinding = null;
            heldMouseBinds.Clear();
            EndMouseLook();
            ambientScheduler?.Reset();
            audioBackend?.StopAll();

            if (worldInitialized || objectLayerInitialized)
            {
                UnloadWorldGraphics();
                gfxTexScroll.Clear();
                worldCollision?.ClearCaches();
                ACE.DatLoader.DatManager.CellDat?.TrimFileCache(0);
                ACE.DatLoader.DatManager.PortalDat?.TrimFileCache(0);
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            }

            retainedIndoorFog = SkyState.DefaultIndoorFog;
            skyOverride = default;
            userFogDisabled = false;
            options.SkyGroup = null;
            options.Sky = SkyState.Default;
            skyLooks.Clear();
            options.Hud = null;
            options.AnimatedObjects.Clear();
            options.ScriptRunners.Clear();
            options.PlayerBody = null;
            options.PlayerVisual = null;
            options.CameraCell = 0;
            playerController = null;
            followCamera = null;
            SetCursor(0u, 0, 0);
        }

        internal void ResetFrameProfile()
        {
            profCursor = 0;
            profCount = 0;
        }

        internal FrameProfileSnapshot GetFrameProfileSnapshot()
        {
            var n = profCount;
            if (n == 0)
                return new FrameProfileSnapshot(
                    0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                    lastTerrainDrawCalls, objectLayer?.LastFrameDrawCalls ?? 0, uiLayer?.LastFrameBatches ?? 0, uiLayer?.LastFrameQuads ?? 0,
                    fullCache?.Capacity ?? 0, fullCache?.Size ?? 0, coarseCache?.Capacity ?? 0, coarseCache?.Size ?? 0,
                    builder?.FullSurfaceCount ?? 0, builder?.CoarseSurfaceCount ?? 0);

            double Avg(double[] arr)
            {
                var sum = 0.0;
                for (var i = 0; i < n; i++)
                    sum += arr[i];
                return sum / n;
            }

            var sorted = new double[n];
            Array.Copy(profTotalRenderMs, sorted, n);
            Array.Sort(sorted);
            var p95 = sorted[(int)((n - 1) * 0.95)];
            var max = sorted[n - 1];

            return new FrameProfileSnapshot(
                SampleCount: n,
                UpdateAvgMs: Avg(profUpdateMs),
                StreamAvgMs: Avg(profStreamMs),
                SkyAvgMs: Avg(profSkyMs),
                TerrainAvgMs: Avg(profTerrainMs),
                OutdoorStaticAvgMs: Avg(profOutdoorStaticMs),
                BuildingsAvgMs: Avg(profBuildingsMs),
                AnimatedAvgMs: Avg(profAnimatedMs),
                TranslucentAvgMs: Avg(profTranslucentMs),
                IndoorAvgMs: Avg(profIndoorMs),
                UiAvgMs: Avg(profUiMs),
                TotalRenderAvgMs: Avg(profTotalRenderMs),
                TotalRenderP95Ms: p95,
                TotalRenderMaxMs: max,
                AllocKbPerFrame: Avg(profAllocKb),
                UpdateAllocKbPerFrame: Avg(profUpdateAllocKb),
                RenderAllocKbPerFrame: Avg(profRenderAllocKb),
                LastTerrainDraws: lastTerrainDrawCalls,
                LastObjectDraws: objectLayer?.LastFrameDrawCalls ?? 0,
                LastUiBatches: uiLayer?.LastFrameBatches ?? 0,
                LastUiQuads: uiLayer?.LastFrameQuads ?? 0,
                FullCacheCapacity: fullCache?.Capacity ?? 0,
                FullCacheSize: fullCache?.Size ?? 0,
                CoarseCacheCapacity: coarseCache?.Capacity ?? 0,
                CoarseCacheSize: coarseCache?.Size ?? 0,
                FullSurfaceCount: builder?.FullSurfaceCount ?? 0,
                CoarseSurfaceCount: builder?.CoarseSurfaceCount ?? 0);
        }

        internal RenderResourceSnapshot GetResourceSnapshot() => new RenderResourceSnapshot(
            TerrainBlocks: terrainBlocks.Count,
            ObjectBlocks: objectBlocks.Count,
            BuildingBlocks: objectLayer?.BuildingBlockCount ?? 0,
            CachedIndoorCells: cachedIndoorCells.Count,
            IndoorCellCacheCount: objectLayer?.IndoorCellCacheCount ?? 0,
            UploadedIndoorCells: objectLayer?.UploadedIndoorCellCount ?? 0,
            ObjectDraws: objectLayer?.DrawCount ?? 0,
            SkyDraws: objectLayer?.SkyDrawCount ?? 0,
            SharedGfxCount: objectLayer?.SharedGfxCount ?? 0,
            SharedGfxDraws: objectLayer?.SharedGfxDrawCount ?? 0,
            AnimatedCacheCount: objectLayer?.AnimatedCacheCount ?? 0,
            ObjectTextures: objectLayer?.TextureCount ?? 0,
            ZeroRefObjectTextures: objectLayer?.ZeroRefTextureCount ?? 0,
            UiTextures: uiLayer?.TextureCount ?? 0,
            UiCompositeIcons: uiLayer?.CompositeIconCount ?? 0,
            UiReplaceBlackTextures: uiLayer?.ReplaceBlackTextureCount ?? 0,
            BuilderGfxMeshes: objectBuilder?.CachedGfxMeshCount ?? 0,
            BuilderSurfaces: objectBuilder?.CachedSurfaceCount ?? 0,
            BuilderCustomSurfaces: objectBuilder?.CachedCustomSurfaceCount ?? 0,
            PortalDatCache: ACE.DatLoader.DatManager.PortalDat?.FileCache.Count ?? 0,
            CellDatCache: ACE.DatLoader.DatManager.CellDat?.FileCache.Count ?? 0);

        internal uint CursorTextureId => lastCursorTextureId;

        internal void SetCursor(uint textureId, int hotspotX, int hotspotY) => defaultCursor = (textureId, hotspotX, hotspotY);

        private void ApplyCursor()
        {
            var element = ActiveScreen?.ElementCursor;
            var (textureId, hotspotX, hotspotY) = element != null ? (element.File, (int)element.XHotspot, (int)element.YHotspot) : defaultCursor;
            // retail: gmUIFlow sets UICURSOR 1 as the pointer of every screen that sets none
            if (textureId == 0)
                textureId = CursorResolver.ResolveCursorTextureId(1);

            if (textureId == lastCursorTextureId && hotspotX == lastCursorHotspotX && hotspotY == lastCursorHotspotY)
                return;

            lastCursorTextureId = textureId;
            lastCursorHotspotX = hotspotX;
            lastCursorHotspotY = hotspotY;

            if (options.HeadlessWindow || input == null || input.Mice.Count == 0)
                return;

            var cursor = input.Mice[0].Cursor;
            if (cursor == null)
                return;

            try
            {
                if (textureId == 0)
                {
                    cursor.Type = CursorType.Standard;
                    cursor.StandardCursor = StandardCursor.Default;
                    return;
                }

                if (!cursorImageCache.TryGetValue(textureId, out var image))
                {
                    var (rgba, width, height) = CursorResolver.DecodeCursorRgba(textureId);
                    if (rgba == null || width <= 0 || height <= 0)
                    {
                        cursor.Type = CursorType.Standard;
                        cursor.StandardCursor = StandardCursor.Default;
                        return;
                    }
                    image = new RawImage(width, height, rgba);
                    cursorImageCache[textureId] = image;
                }

                cursor.HotspotX = hotspotX;
                cursor.HotspotY = hotspotY;
                cursor.Image = image;
                cursor.Type = CursorType.Custom;
            }
            catch
            {
                // Ignore unsupported platform/headless cursor backends.
            }
        }

        internal TargetIndicatorState ProjectTargetIndicator(Vector3 worldCenter, float worldRadius, UiColor tint)
        {
            if (inPortalSpace || options.SkipWorldRender || lastWorldView.Width <= 0 || lastWorldView.Height <= 0)
                return default;

            return TargetIndicator.Project(lastRenderOrigin.ToRelativeWorld(worldCenter), worldRadius, in lastView, in lastProjection, lastWorldView.Width, lastWorldView.Height, tint);
        }

        internal UiRect LastWorldView => lastWorldView;
        internal Matrix4x4 LastViewMatrix => lastView;
        internal Matrix4x4 LastProjectionMatrix => lastProjection;

        internal bool TryProjectWorldToScreen(Vector3 worldPos, out Vector2 screenPos, out float ndcDepth)
        {
            if (inPortalSpace || options.SkipWorldRender || lastWorldView.Width <= 0 || lastWorldView.Height <= 0)
            {
                screenPos = default;
                ndcDepth = 0f;
                return false;
            }

            var vp = lastView * lastProjection;
            var visible = WorldOverlayLayer.TryProjectWorldToScreen(lastRenderOrigin.ToRelativeWorld(worldPos), in vp, lastWorldView.Width, lastWorldView.Height, out screenPos, out ndcDepth);
            screenPos += new Vector2(lastWorldView.X, lastWorldView.Y);
            return visible;
        }

        // retail: the world is drawn only inside the 3D view element, and the rest of the screen stays black
        private UiRect WorldViewRect(int width, int height)
        {
            var whole = new UiRect(0, 0, width, height);
            var view = ActiveScreen?.WorldView.Intersect(whole) ?? default;
            return view.Width > 0 && view.Height > 0 ? view : whole;
        }

        internal uint UploadDynamicTexture(uint existingId, int width, int height, byte[] rgba) =>
            uiLayer != null ? uiLayer.UploadDynamicTexture(existingId, width, height, rgba) : 0u;

        internal void ReleaseDynamicTexture(uint textureId) =>
            uiLayer?.ReleaseDynamicTexture(textureId);

        internal uint CreateRenderTarget(int width, int height) =>
            uiLayer != null ? uiLayer.CreateRenderTarget(width, height) : 0u;

        internal void RenderToTarget(uint targetTextureId, UiDrawList drawList, UiColor? clearColor = null)
        {
            if (uiLayer == null)
                return;

            var restoreFbo = UseOffscreenBuffer ? screenshotBuffer : 0u;
            var (vw, vh) = ViewportSize;
            uiLayer.RenderToTarget(targetTextureId, drawList, clearColor, vw, vh, restoreFbo);
        }

        internal string GetClipboardText()
        {
            var kb = Keyboard;
            return kb?.ClipboardText ?? string.Empty;
        }

        internal void SetClipboardText(string text)
        {
            var kb = Keyboard;
            if (kb != null)
                kb.ClipboardText = text ?? string.Empty;
        }

        // As bindings count them: retail's keymaps make a modifier of either Ctrl and Alt, but only of the left Shift.
        private ModKeyModifiers GetBindModifiers()
        {
            var mods = GetCurrentKeyModifiers();
            if (Keyboard?.IsKeyPressed(Key.ShiftLeft) != true)
                mods &= ~ModKeyModifiers.Shift;
            return mods;
        }

        private ModKeyModifiers GetCurrentKeyModifiers()
        {
            var kb = Keyboard;
            if (kb == null)
                return ModKeyModifiers.None;

            var mods = ModKeyModifiers.None;
            if (kb.IsKeyPressed(Key.ShiftLeft) || kb.IsKeyPressed(Key.ShiftRight))
                mods |= ModKeyModifiers.Shift;
            if (kb.IsKeyPressed(Key.ControlLeft) || kb.IsKeyPressed(Key.ControlRight))
                mods |= ModKeyModifiers.Control;
            if (kb.IsKeyPressed(Key.AltLeft) || kb.IsKeyPressed(Key.AltRight))
                mods |= ModKeyModifiers.Alt;
            return mods;
        }

        private static bool TryMapMouseButton(MouseButton button, out ModMouseButton mapped)
        {
            switch (button)
            {
                case MouseButton.Left:
                    mapped = ModMouseButton.Left;
                    return true;
                case MouseButton.Right:
                    mapped = ModMouseButton.Right;
                    return true;
                case MouseButton.Middle:
                    mapped = ModMouseButton.Middle;
                    return true;
                case MouseButton.Button4:
                    mapped = ModMouseButton.XButton1;
                    return true;
                case MouseButton.Button5:
                    mapped = ModMouseButton.XButton2;
                    return true;
                default:
                    mapped = default;
                    return false;
            }
        }

        internal void SetActiveScreen(IUiScreen screen, bool renderWorld, HudController activeHud)
        {
            if (options.Screen != screen && options.Screen is IMoviePlaybackScreen prevMovie)
                prevMovie.StopMoviePlayback();
            options.Screen = screen;
            if (activeHud != null)
            {
                options.Hud = activeHud;
                if (window != null && !UseOffscreenBuffer)
                    activeHud.DisplayResolutions ??= GetDisplayResolutions();
            }
            options.SkipWorldRender = !renderWorld;
            if (options.HeadlessWindow && gl != null)
                EnsureOffscreenBuffer(renderWorld ? worldWidth : 800, renderWorld ? worldHeight : 600);
            else if (window != null && options.ScreenshotPath == null)
                ApplyWindowPresentation(renderWorld, activeHud);
            if (screen != null)
                EnsureUiLayerBound(screen);
            if (renderWorld)
            {
                var hudSize = !UseOffscreenBuffer && options.FullScreen && window != null
                    ? GetDesktopBounds().Size
                    : new Vector2D<int>(worldWidth, worldHeight);
                activeHud?.Layout(hudSize.X, hudSize.Y);
                EnsureWorldInitialized();
                if (objectLayer != null && !indoorOnly && options.SkyGroup != null && options.SkyObjects)
                    RebuildSkyObjects(options.SkyGroup.Value, options.SkyTime);
            }
        }

        private string[] GetDisplayResolutions()
        {
            var monitor = window.Monitor ?? Silk.NET.Windowing.Monitor.GetMainMonitor(window);
            return monitor?.GetAllVideoModes()
                .Select(m => m.Resolution.GetValueOrDefault())
                .Where(r => r.X >= 800 && r.Y >= 600)
                .Distinct()
                .OrderBy(r => r.X).ThenBy(r => r.Y)
                .Select(r => $"{r.X}x{r.Y}")
                .ToArray();
        }

        private Rectangle<int> GetDesktopBounds()
        {
            var monitor = window?.Monitor ?? (window != null ? Silk.NET.Windowing.Monitor.GetMainMonitor(window) : null);
            if (monitor != null)
            {
                // Prefer full VideoMode resolution over monitor.Bounds (which returns taskbar-excluded work area on GLFW/Windows).
                var res = monitor.VideoMode.Resolution;
                if (res.HasValue && res.Value.X > 0 && res.Value.Y > 0)
                {
                    var origin = monitor.Index == 0 ? Vector2D<int>.Zero : monitor.Bounds.Origin;
                    return new Rectangle<int>(origin, res.Value);
                }
                var bounds = monitor.Bounds;
                if (bounds.Size.X > 0 && bounds.Size.Y > 0)
                    return bounds;
            }
            return new Rectangle<int>(Vector2D<int>.Zero, new Vector2D<int>(worldWidth, worldHeight));
        }

        private void ApplyWindowPresentation(bool renderWorld, HudController activeHud)
        {
            if (window == null || UseOffscreenBuffer)
                return;

            // FullScreen runs as a desktop-sized borderless window in-world only; pregame stays a framed 800x600 window.
            var borderlessFullscreen = renderWorld && options.FullScreen;
            var wasBorderless = window.WindowBorder == WindowBorder.Hidden;
            var targetBorder = borderlessFullscreen ? WindowBorder.Hidden : WindowBorder.Fixed;

            if (window.WindowState != WindowState.Normal)
                window.WindowState = WindowState.Normal;
            // Avoid re-applying WindowBorder when unchanged: GLFW's Win32 style reset shrinks Fixed client height by 19 px.
            if (window.WindowBorder != targetBorder)
                window.WindowBorder = targetBorder;

            Vector2D<int> targetSize;
            Vector2D<int> hudSize;
            if (borderlessFullscreen)
            {
                var desktop = GetDesktopBounds();
                // Extend 1 px past the bottom edge so Windows OpenGL drivers keep DWM borderless composition instead of promoting to exclusive fullscreen (which blacks out on Alt+Tab).
                targetSize = new Vector2D<int>(desktop.Size.X, desktop.Size.Y + 1);
                hudSize = desktop.Size;
                if (window.Size != targetSize || window.FramebufferSize != targetSize)
                    window.Size = targetSize;
                if (window.Position != desktop.Origin)
                    window.Position = desktop.Origin;
            }
            else
            {
                targetSize = renderWorld ? new Vector2D<int>(worldWidth, worldHeight) : new Vector2D<int>(800, 600);
                hudSize = targetSize;
                if (window.Size != targetSize || window.FramebufferSize != targetSize)
                    window.Size = targetSize;
                if (wasBorderless)
                {
                    var desktop = GetDesktopBounds();
                    window.Position = new Vector2D<int>(
                        desktop.Origin.X + Math.Max(0, (desktop.Size.X - targetSize.X) / 2),
                        desktop.Origin.Y + Math.Max(32, (desktop.Size.Y - targetSize.Y) / 2));
                }
            }

            pendingClientSize = targetSize;
            pendingResizeRetries = 0;

            if (renderWorld)
                activeHud?.Layout(hudSize.X, hudSize.Y);
        }

        internal void SetPlayer(PhysicsBody body, AnimatedObject visual)
        {
            EnsureWorldInitialized();
            options.PlayerBody = body;
            options.PlayerVisual = visual;
            if (body == null)
            {
                playerController = null;
                followCamera = null;
                return;
            }

            if (options.OnHostPlayerInput == null)
            {
                body.UseFixed30HzGate = true;
                body.UseAcePhysicsWorld = true;
                if (visual != null)
                    body.SetupModelId = visual.SetupId;
            }
            worldCollision ??= new DatWorldCollision();
            playerController ??= new PlayerMovementController();
            followCamera ??= new FollowCamera();
            followCamera.Stiffness = cameraStiffness;
            followCamera.AdjustmentSpeed = cameraAdjustmentSpeed;
            followCamera.AlignToSlope = alignCameraToSlope;
            followCamera.CustomViewerSweep = options.OnViewerSweep;
            followCamera.LocalViewerSweep = options.OnLocalViewerSweep;
            followCamera.Update(body, worldCollision, 0f);
            position = followCamera.Position;
        }

        internal void UpdateMovementStats(uint runSkill, uint jumpSkill, int currentStamina, float burdenLoad, MotionStance stance, bool runByDefault)
        {
            this.runByDefault = runByDefault;
            if (playerController == null)
                return;

            playerController.RunSkill = runSkill;
            playerController.JumpSkill = jumpSkill;
            playerController.CurrentStamina = currentStamina;
            playerController.BurdenLoad = burdenLoad;
            playerController.Stance = stance;
        }

        internal void SyncPlayerPosition(PhysicsBody body)
        {
            playerController?.SyncPosition(body);
        }

        internal void ResetPlayerMovementAndCamera(PhysicsBody body)
        {
            autoRun = false;
            playerController?.Reset(body);
            if (followCamera != null && body != null)
            {
                followCamera.Reseed(body);
                followCamera.Update(body, worldCollision, 0f);
                position = followCamera.Position;
            }
        }

        internal void ReseedCameraIfFar(PhysicsBody body, Vector3 previousWorldOrigin, bool indoor)
        {
            if (followCamera == null || body == null)
                return;

            var threshold = indoor ? 25f : 100f;
            if (Vector3.Distance(previousWorldOrigin, body.WorldOrigin) > threshold)
                followCamera.Reseed(body);
        }

        internal void SyncAnimatedObjects(IEnumerable<AnimatedObject> liveObjects)
        {
            options.AnimatedObjects.Clear();
            if (liveObjects != null)
            {
                foreach (var anim in liveObjects)
                {
                    options.AnimatedObjects.Add(anim);
                    WireAnimatedAudio(anim);
                }
            }

            objectLayer?.SyncAnimatedObjects(options.AnimatedObjects);
        }

        private Func<int, (Vector3 Origin, Quaternion Orientation)?> ResolveStaticPartPose(StaticScriptPlacement placement)
        {
            var poses = placement.PartPoses;
            if (poses == null || poses.Length == 0)
                return null;

            activeStaticPartPoses = poses;
            return cachedStaticPartPoseResolver;
        }

        private Func<int, (Vector3 Origin, Quaternion Orientation)?> ResolveWeatherPartPose(Vector3 anchorOrigin, SkyPiece piece)
        {
            var poses = piece.LocalPartPoses;
            if (poses == null || poses.Length == 0)
                return null;

            activeWeatherPartPoses = poses;
            activeWeatherAnchor = anchorOrigin;
            activeWeatherRotation = piece.Rotation;
            return cachedWeatherPartPoseResolver;
        }

        /// <summary>
        /// Retail RenderDeviceD3D::SetGamma (ACRenderDevice.c:1666): clamps brightness to [-0.2, 1.0] and scales RGB linearly by 1 + 2 * brightness.
        /// </summary>
        public static float ComputeBrightnessScale(float brightness) =>
            1f + 2f * Math.Clamp(brightness, -0.2f, 1.0f);

        /// <summary>
        /// Retail Render::UpdateDegradeLevel fuzzy-logic FPS controller (Render.c:1588-1667).
        /// </summary>
        public static float StepAutomaticDegradeBias(float currentBias, float fps, float minFps = 8f, float idealFps = 10f, float maxFps = 20f)
        {
            var lowLow = minFps * 0.75f;
            var medLowHigh = minFps * 0.25f + idealFps * 0.75f;
            var platLow = minFps * 0.5f + idealFps * 0.5f;
            var platHigh = idealFps * 0.5f + maxFps * 0.5f;
            var medHighLow = maxFps * 0.25f + idealFps * 0.75f;
            var highLow = platHigh;
            var highHigh = maxFps * 1.25f;

            var wVeryLow = fps < lowLow
                ? 1f
                : MathF.Max(0f, 1f - MathF.Abs(fps - lowLow) / (platLow - lowLow));
            var twoFps = fps + fps;
            var wMedLow = MathF.Max(0f, 1f - MathF.Abs(twoFps - (medLowHigh + minFps)) / (medLowHigh - minFps));
            var wPlat = MathF.Max(0f, 1f - MathF.Abs(twoFps - (platHigh + platLow)) / (platHigh - platLow));
            var wMedHigh = MathF.Max(0f, 1f - MathF.Abs(twoFps - (maxFps + medHighLow)) / (maxFps - medHighLow));
            var wHigh = fps > highHigh
                ? 1f
                : MathF.Max(0f, 1f - MathF.Abs(fps - highHigh) / (highHigh - highLow));

            var weightSum = wVeryLow + wMedLow + wPlat + wMedHigh + wHigh;
            if (weightSum <= 1e-6f)
                return Math.Clamp(currentBias, -1f, 1f);

            var delta = (-0.15f * wVeryLow - 0.02f * wMedLow + 0.01f * wMedHigh + 0.10f * wHigh) / weightSum;
            return Math.Clamp(currentBias + delta, -1f, 1f);
        }

        private void RebuildLandscapeTextureDetail()
        {
            if (!worldInitialized || builder == null)
                return;

            worldStreamer?.Dispose();
            worldStreamer = null;
            fullCache?.Dispose();
            fullCache = null;
            coarseCache?.Dispose();
            coarseCache = null;
            if (detailTexture != 0)
            {
                gl.DeleteTexture(detailTexture);
                detailTexture = 0;
            }

            builder.TextureDetail = options.TextureDetail;
            var textures = builder.GetTextures();
            UploadTextures(textures, reserveCapacity: true);
            if (options.ScreenshotPath == null)
                worldStreamer = new WorldStreamer(builder, objectBuilder);
            streamedBlockX = int.MinValue;
            streamedBlockY = int.MinValue;
        }

        internal void ApplyPreferences(ClientPreferencesStore prefs)
        {
            if (prefs == null)
                return;

            preferencesApplied = true;
            if (audioBackend != null)
            {
                audioBackend.StereoEnabled = prefs.StereoSound;
                audioBackend.EffectEnabled = prefs.EffectSoundEnabled;
                audioBackend.EffectVolume = prefs.EffectSoundVolume;
                audioBackend.AmbientEnabled = prefs.AmbientSoundEnabled;
                audioBackend.AmbientVolume = prefs.AmbientSoundVolume;
                audioBackend.InterfaceEnabled = prefs.InterfaceSoundEnabled;
                audioBackend.InterfaceVolume = prefs.InterfaceSoundVolume;
                audioBackend.PlayOnlyWhenActive = prefs.PlaySoundOnlyWhenActive;
                audioBackend.WindowActive = windowFocused;
            }

            options.GameFovDegrees = prefs.FieldOfView;
            options.AspectRatio = prefs.AspectRatio;
            options.FullScreen = prefs.FullScreen;
            brightnessScale = ComputeBrightnessScale(prefs.ScreenBrightness);
            if (uiLayer != null)
                uiLayer.BrightnessScale = brightnessScale;

            var newRadius = Math.Clamp(prefs.LandscapeDrawDistance, 2, 25);
            if (newRadius != options.Radius)
            {
                options.Radius = newRadius;
                streamedBlockX = int.MinValue;
                streamedBlockY = int.MinValue;
            }
            var trilinear = !string.Equals(prefs.TextureFiltering, "Bilinear", StringComparison.OrdinalIgnoreCase);
            var aniso = string.Equals(prefs.TextureFiltering, "Anisotropic", StringComparison.OrdinalIgnoreCase);
            sharpFiltering = string.Equals(prefs.TextureFiltering, "Sharp", StringComparison.OrdinalIgnoreCase);
            if (objectLayer != null)
                objectLayer.SharpFiltering = sharpFiltering;
            if (trilinear != options.Trilinear || aniso != anisotropicFiltering)
            {
                options.Trilinear = trilinear;
                anisotropicFiltering = aniso;
                fullCache?.SetFiltering(trilinear, aniso);
                coarseCache?.SetFiltering(trilinear, aniso);
                objectLayer?.SetTextureFiltering(trilinear, aniso);
                if (detailTexture != 0 && gl != null)
                {
                    gl.BindTexture(TextureTarget.Texture2D, detailTexture);
                    gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)(trilinear ? TextureMinFilter.LinearMipmapLinear : TextureMinFilter.LinearMipmapNearest));
                    SurfaceCache.ApplyAnisotropicFiltering(gl, TextureTarget.Texture2D, aniso);
                }
            }

            if (!options.HasExplicitTextureDetail)
            {
                var desiredLandDetail = prefs.LandscapeTextureDetailShift;
                if (desiredLandDetail != options.TextureDetail)
                {
                    options.TextureDetail = desiredLandDetail;
                    if (worldInitialized)
                        RebuildLandscapeTextureDetail();
                    else if (builder != null)
                        builder.TextureDetail = desiredLandDetail;
                }
            }

            envTextureMipSkip = prefs.EnvironmentTextureDetailShift;
            SetHighResTextures(prefs.EnvironmentTextureDetail == "VeryHigh");
            degradeDistance = prefs.DegradeDistance;
            if (!automaticDegrades && prefs.AutomaticDegrades)
                autoDegradeBias = prefs.GraphicsPerformance;
            automaticDegrades = prefs.AutomaticDegrades;
            graphicsPerformance = prefs.GraphicsPerformance;
            multiPassAlpha = prefs.MultiPassAlpha;
            // Retail EoR Render::UpdateFromPreferences (Render.c:2351) always passes 0 for landscape detail texturing; only CLI --detail enables it.
            options.BuildingDetail = prefs.BuildingDetailTextures;
            if (objectLayer != null)
            {
                objectLayer.BuildingDetailEnabled = options.BuildingDetail;
                objectLayer.DegradeDistance = degradeDistance;
                objectLayer.DegradeBias = automaticDegrades ? autoDegradeBias : graphicsPerformance;
                objectLayer.MultiPassAlpha = multiPassAlpha;
                objectLayer.BrightnessScale = brightnessScale;
                objectLayer.SetEnvironmentTextureDetail(envTextureMipSkip);
            }
            var windowPreferences = (prefs.FullScreen, prefs.HasExplicitResolution ? prefs.Resolution : null);
            var windowPreferencesChanged = windowPreferences != appliedWindowPreferences;
            appliedWindowPreferences = windowPreferences;
            if (windowPreferencesChanged)
            {
                if (prefs.HasExplicitResolution && ClientPreferencesStore.TryParseResolution(prefs.Resolution, out var prefW, out var prefH))
                {
                    sizeWithoutResolution ??= (worldWidth, worldHeight);
                    worldWidth = prefW;
                    worldHeight = prefH;
                }
                else if (sizeWithoutResolution is { } size)
                {
                    // A resolution taken back to unset returns the window to the size it had.
                    (worldWidth, worldHeight) = size;
                    sizeWithoutResolution = null;
                }
            }
            if (window != null && !UseOffscreenBuffer)
            {
                syncToRefresh = prefs.SyncToRefresh;
                if (windowPreferencesChanged && !options.SkipWorldRender)
                    ApplyWindowPresentation(renderWorld: true, options.Hud);
            }
            cameraStiffness = prefs.CameraStiffness;
            cameraAdjustmentSpeed = prefs.CameraAdjustmentSpeed;
            alignCameraToSlope = prefs.AlignCameraToSlope;
            mouseLookSensitivity = prefs.MouseLookSensitivity;
            mouseLookSmoothing = prefs.MouseLookSmoothingAmount;
            invertMouseY = prefs.InvertMouseY;
            turnWithTheMouse = prefs.TurnWithTheMouse;
            if (followCamera != null)
            {
                followCamera.Stiffness = cameraStiffness;
                followCamera.AdjustmentSpeed = cameraAdjustmentSpeed;
                followCamera.AlignToSlope = alignCameraToSlope;
            }
            options.Hud?.ApplyDisplayPreferences(prefs);
        }

        // retail: Device::SaveScreenshot takes the first number not in use
        private void RequestNumberedScreenshot(string directory)
        {
            Directory.CreateDirectory(directory);
            var number = 0;
            var path = Path.Combine(directory, "ScreenShot00000.jpg");
            while (number < 99999 && File.Exists(path))
                path = Path.Combine(directory, $"ScreenShot{++number:D5}.jpg");

            announcedScreenshotPath = path;
            RequestScreenshot(path);
        }

        internal void RequestScreenshot(string path)
        {
            pendingScreenshotPath = path;
        }

        internal void StartCaptureBurst(string directory, int frameCount, bool closeWhenDone)
        {
            if (string.IsNullOrEmpty(directory) || frameCount <= 0)
                return;

            burstCsv?.Dispose();
            Directory.CreateDirectory(directory);
            burstDirectory = directory;
            burstRemaining = frameCount;
            burstIndex = 0;
            burstCloseOnComplete = closeWhenDone;
            burstCsv = new StreamWriter(Path.Combine(directory, "frames.csv"));
            burstCsv.WriteLine("frame,elapsed,dt,depthBits,px,py,pz,qx,qy,qz,qw,cx,cy,cz,fx,fy,fz,distToPivot,animFrame,part0x,part0y,part0z,part9x,part9y,part9z");
        }

        internal void RequestClose()
        {
            window?.Close();
        }

        internal (Vector3 Origin, Vector3 Direction) ScreenPointToWorldRay(float fbX, float fbY)
        {
            var (vpW, vpH) = ViewportSize;
            var viewRect = WorldViewRect(vpW, vpH);
            var w = Math.Max(1f, viewRect.Width);
            var h = Math.Max(1f, viewRect.Height);
            var clampedX = Math.Clamp(fbX - viewRect.X, 0f, w - 1f);
            var clampedY = Math.Clamp(fbY - viewRect.Y, 0f, h - 1f);
            var ndcX = 2f * clampedX / w - 1f;
            var ndcY = 1f - 2f * clampedY / h;

            var aspect = ViewAspect(viewRect, vpW, vpH);
            var view = Matrix4x4.CreateLookAt(position, position + Forward, Up);
            var projection = ObjectLayer.CreateOpenGlPerspective(GetVerticalFovRadians(aspect), aspect, 0.1f, 4000f);
            if (!Matrix4x4.Invert(view * projection, out var invViewProj))
                return (position, Forward);

            var near4 = Vector4.Transform(new Vector4(ndcX, ndcY, -1f, 1f), invViewProj);
            var far4 = Vector4.Transform(new Vector4(ndcX, ndcY, 1f, 1f), invViewProj);
            var near = new Vector3(near4.X, near4.Y, near4.Z) / near4.W;
            var far = new Vector3(far4.X, far4.Y, far4.Z) / far4.W;
            var dir = Vector3.Normalize(far - near);
            return (near, dir);
        }

        private void OnClosing()
        {
            if (options.Screen is IMoviePlaybackScreen closingMovie)
                closingMovie.StopMoviePlayback();
            worldStreamer?.Dispose();
            worldStreamer = null;
            burstCsv?.Dispose();
            burstCsv = null;
            options.OnHostClosing?.Invoke();
            foreach (var block in terrainBlocks.Values)
            {
                gl.DeleteVertexArray(block.Vao);
                gl.DeleteBuffer(block.Vbo);
            }
            terrainBlocks.Clear();
            foreach (var block in pendingTerrainBlocks.Values)
            {
                gl.DeleteVertexArray(block.Vao);
                gl.DeleteBuffer(block.Vbo);
            }
            pendingTerrainBlocks.Clear();
            blocks.Clear();
            objectLayer?.Dispose();
            worldOverlayLayer?.Dispose();
            uiLayer?.Dispose();
            if (ownsAudioBackend)
                audioBackend?.Dispose();
            fullCache?.Dispose();
            coarseCache?.Dispose();
            if (detailTexture != 0)
                gl.DeleteTexture(detailTexture);
            if (screenshotColorBuffer != 0)
                gl.DeleteRenderbuffer(screenshotColorBuffer);
            if (screenshotDepthBuffer != 0)
                gl.DeleteRenderbuffer(screenshotDepthBuffer);
            if (screenshotBuffer != 0)
                gl.DeleteFramebuffer(screenshotBuffer);
            if (program != 0)
                gl.DeleteProgram(program);
        }

        // retail: SmartBox::is_player_outside switches the weather, whatever cell the camera is in
        private bool PlayerOutside => options.PlayerBody != null ? !DatWorldCollision.IsIndoor(options.PlayerBody.CellId) : viewerIndoorScene == null;

        // retail: CellManager::ChangePosition keeps the sky and the ambient sounds going in a cell that sees outside, though weather isn't drawn there
        private bool SkyActive => options.PlayerBody != null ? SeesOutside(options.PlayerBody.CellId) : viewerIndoorScene?.RootSeenOutside ?? true;

        private static bool SeesOutside(uint cellId) => !DatWorldCollision.IsIndoor(cellId)
            || ACE.DatLoader.DatManager.CellDat?.ReadFromDat<ACE.DatLoader.FileTypes.EnvCell>(cellId).SeenOutside == true;

        private List<ParticleEmitter> CollectAllEmitters()
        {
            allEmittersScratch.Clear();
            foreach (var r in options.ScriptRunners)
                AddEmitters(allEmittersScratch, r.Runner);
            foreach (var (key, group) in blockScripts)
                foreach (var (runner, _) in RunsBlockScripts(key) ? group : [])
                    AddEmitters(allEmittersScratch, runner);
            foreach (var (runner, _) in indoorScripts)
                AddEmitters(allEmittersScratch, runner);
            if (options.Weather && PlayerOutside && !inPortalSpace)
                for (var i = 0; i < weatherScripts.Count; i++)
                    if (weatherScripts[i].Piece.After)
                        AddEmitters(allEmittersScratch, weatherScripts[i].Runner);
            foreach (var anim in options.AnimatedObjects)
                CollectAnimatedEmitters(allEmittersScratch, anim);
            for (var i = 0; i < combinedStaticAnimated.Count; i++)
                CollectAnimatedEmitters(allEmittersScratch, combinedStaticAnimated[i]);
            return allEmittersScratch.Count > 0 ? allEmittersScratch : null;
        }

        private Dictionary<uint, List<ParticleEmitter>> CollectBeforeSkyEmitters()
        {
            if (inPortalSpace || weatherScripts.Count == 0)
                return null;

            foreach (var list in beforeSkyEmittersScratch.Values)
                list.Clear();

            var any = false;
            for (var i = 0; i < weatherScripts.Count; i++)
            {
                var (runner, piece) = weatherScripts[i];
                if (piece.After || (piece.IsWeather && !options.Weather))
                    continue;

                if (!beforeSkyEmittersScratch.TryGetValue(piece.ModelId, out var list))
                {
                    list = new List<ParticleEmitter>();
                    beforeSkyEmittersScratch[piece.ModelId] = list;
                }
                var before = list.Count;
                AddEmitters(list, runner);
                if (list.Count > before)
                    any = true;
            }
            return any ? beforeSkyEmittersScratch : null;
        }

        private uint CreateProgram()
        {
            var vertex = CompileShader(ShaderType.VertexShader, VertexShader);
            var fragment = CompileShader(ShaderType.FragmentShader, FragmentShader);

            var id = gl.CreateProgram();
            gl.AttachShader(id, vertex);
            gl.AttachShader(id, fragment);
            gl.LinkProgram(id);
            gl.GetProgram(id, ProgramPropertyARB.LinkStatus, out var linked);
            if (linked == 0)
                throw new InvalidOperationException("Shader link failed: " + gl.GetProgramInfoLog(id));

            gl.DeleteShader(vertex);
            gl.DeleteShader(fragment);
            return id;
        }

        private uint CompileShader(ShaderType type, string source)
        {
            var id = gl.CreateShader(type);
            gl.ShaderSource(id, source);
            gl.CompileShader(id);
            gl.GetShader(id, ShaderParameterName.CompileStatus, out var compiled);
            if (compiled == 0)
                throw new InvalidOperationException($"{type} compile failed: " + gl.GetShaderInfoLog(id));
            return id;
        }

        private void UploadTextures(TerrainTextures textures, bool reserveCapacity)
        {
            // Account for the 4/3 full mipmap chain so TextureBudgetMb caps actual GPU + WDDM shadow VRAM.
            var fullLayerBytes = (long)textures.MergedSize * textures.MergedSize * 4 * 4 / 3;
            var coarseLayerBytes = (long)textures.MergedLodSize * textures.MergedLodSize * 4 * 4 / 3;
            var fullBudgetBytes = (long)(options.TextureBudgetMb * 0.85 * 1048576.0);
            var coarseBudgetBytes = (long)(options.TextureBudgetMb * 0.15 * 1048576.0);
            var capacity = (int)Math.Max(1, fullBudgetBytes / Math.Max(1L, fullLayerBytes));
            // long draw distances show more different coarse surfaces than the 256 layers that are enough for --radius 8
            var coarseCapacity = (int)Math.Clamp(coarseBudgetBytes / Math.Max(1L, coarseLayerBytes), 1, Math.Max(256, gl.GetInteger(GetPName.MaxArrayTextureLayers)));
            fullCache = new SurfaceCache(gl, textures.MergedSize, builder.FullSurfaceCount, capacity, (i, dst) => builder.MergeSurfaceInto(false, i, dst), options.Trilinear, reserveCapacity);
            coarseCache = new SurfaceCache(gl, textures.MergedLodSize, builder.CoarseSurfaceCount, coarseCapacity, (i, dst) => builder.MergeSurfaceInto(true, i, dst), options.Trilinear, reserveCapacity);
            // the preferences may have been applied before there was a world to apply them to
            fullCache.SetFiltering(options.Trilinear, anisotropicFiltering);
            coarseCache.SetFiltering(options.Trilinear, anisotropicFiltering);

            gl.UseProgram(program);
            gl.Uniform1(gl.GetUniformLocation(program, "uMerged"), 0);
            gl.Uniform1(gl.GetUniformLocation(program, "uDetail"), 1);
            gl.Uniform1(gl.GetUniformLocation(program, "uSlotMap"), 2);
            gl.Uniform1(gl.GetUniformLocation(program, "uMergedWrapped"), 3);

            hasDetail = options.LandscapeDetail && textures.Detail != null;
            detailEnabledLocation = gl.GetUniformLocation(program, "uDetailEnabled");
            gl.Uniform1(detailEnabledLocation, hasDetail ? 1 : 0);
            gl.Uniform1(gl.GetUniformLocation(program, "uDetailTiling"), textures.DetailTiling);
            if (textures.Detail != null)
                detailTexture = UploadTexture(textures.DetailWidth, textures.DetailHeight, textures.Detail);
        }
        private uint UploadTexture(int width, int height, byte[] rgba)
        {
            var id = gl.GenTexture();
            gl.BindTexture(TextureTarget.Texture2D, id);
            fixed (byte* p = rgba)
                gl.TexImage2D(TextureTarget.Texture2D, 0, (int)InternalFormat.Rgba8, (uint)width, (uint)height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, p);

            gl.GenerateMipmap(TextureTarget.Texture2D);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
            SurfaceCache.ApplyAnisotropicFiltering(gl, TextureTarget.Texture2D, anisotropicFiltering);
            return id;
        }

        private DrawBlock UploadBlock(TerrainBlock block, int lodDiv, BlockSides stitch)
        {
            var vao = gl.GenVertexArray();
            var vbo = gl.GenBuffer();
            gl.BindVertexArray(vao);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
            fixed (float* p = block.Vertices)
                gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(block.Vertices.Length * sizeof(float)), p, BufferUsageARB.StaticDraw);

            var stride = (uint)(TerrainBlock.FloatsPerVertex * sizeof(float));
            Attribute(0, 3, 0, stride);
            Attribute(1, 3, 3, stride);
            Attribute(2, 2, 6, stride);
            Attribute(3, 1, 8, stride);

            var min = block.Min;
            var max = block.Max;
            var surfaces = block.Surfaces;
            if (surfaces == null)
            {
                min = new Vector3(float.MaxValue);
                max = new Vector3(float.MinValue);
                var set = new HashSet<int>();
                for (var i = 0; i < block.Vertices.Length; i += TerrainBlock.FloatsPerVertex)
                {
                    var point = new Vector3(block.Vertices[i], block.Vertices[i + 1], block.Vertices[i + 2]);
                    min = Vector3.Min(min, point);
                    max = Vector3.Max(max, point);
                    set.Add((int)block.Vertices[i + 8]);
                }
                surfaces = set.ToArray();
            }

            return new DrawBlock { Vao = vao, Vbo = vbo, Count = block.VertexCount, BlockX = block.BlockX, BlockY = block.BlockY, LodDiv = lodDiv, Stitch = stitch, Coarse = block.LodDiv > 1, Surfaces = surfaces, Min = min, Max = max };
        }

        private void Attribute(uint index, int components, int floatOffset, uint stride)
        {
            gl.VertexAttribPointer(index, components, VertexAttribPointerType.Float, false, stride, (void*)(floatOffset * sizeof(float)));
            gl.EnableVertexAttribArray(index);
        }
    }
}
