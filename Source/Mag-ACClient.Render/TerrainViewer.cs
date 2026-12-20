using System;
using System.Collections.Generic;
using System.Globalization;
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
using Mag_ACClient.Physics;
using Mag_ACClient.UI;

namespace Mag_ACClient.Render
{
    public readonly record struct FrameProfileSnapshot(
        int SampleCount,
        double UpdateAvgMs,
        double StreamAvgMs,
        double SkyAvgMs,
        double TerrainAvgMs,
        double OutdoorStaticAvgMs,
        double BuildingsAvgMs,
        double AnimatedAvgMs,
        double TranslucentAvgMs,
        double IndoorAvgMs,
        double UiAvgMs,
        double TotalRenderAvgMs,
        double TotalRenderP95Ms,
        double TotalRenderMaxMs,
        double AllocKbPerFrame,
        int LastTerrainDraws,
        int LastObjectDraws,
        int LastUiBatches,
        int LastUiQuads,
        int FullCacheCapacity,
        int FullCacheSize,
        int CoarseCacheCapacity,
        int CoarseCacheSize,
        int FullSurfaceCount,
        int CoarseSurfaceCount);

    public readonly record struct RenderResourceSnapshot(
        int TerrainBlocks,
        int ObjectBlocks,
        int BuildingBlocks,
        int CachedIndoorCells,
        int IndoorCellCacheCount,
        int UploadedIndoorCells,
        int ObjectDraws,
        int SkyDraws,
        int SharedGfxCount,
        int SharedGfxDraws,
        int AnimatedCacheCount,
        int ObjectTextures,
        int ZeroRefObjectTextures,
        int UiTextures,
        int UiCompositeIcons,
        int UiReplaceBlackTextures,
        int BuilderGfxMeshes,
        int BuilderSurfaces,
        int BuilderCustomSurfaces,
        int PortalDatCache,
        int CellDatCache);

    public enum WorldClickKind
    {
        Select,
        Use,
        RightExamine
    }

    public enum SelectionKeyAction
    {
        ClosestCompassItem,
        NextCompassItem,
        PreviousCompassItem,
        ClosestItem,
        NextItem,
        PreviousItem,
        ClosestMonster,
        NextMonster,
        PreviousMonster,
        ClosestPlayer,
        NextPlayer,
        PreviousPlayer,
        PreviousSelection,
        ClosestUnopenedCorpse
    }

    public sealed class TerrainViewerOptions
    {
        public int BlockX;
        public int BlockY;
        public uint CameraCell;
        public int Radius = 1;

        /// <summary>
        /// When set, the viewer renders one frame from the initial camera, saves it as a PNG and exits.
        /// </summary>
        public string ScreenshotPath;

        /// <summary>
        /// Runs the viewer into a hidden window backed by a resizable offscreen framebuffer (for automated UI/live testing without stealing focus).
        /// </summary>
        public bool HeadlessWindow;

        public Vector3? CameraPosition;
        public float Yaw;
        public float Pitch = -0.5f;

        /// <summary>
        /// Rotates the client's local axes (x right, y forward, z up) to the world's, as the retail camera frame does; it replaces yaw and pitch.
        /// </summary>
        public Quaternion? Orientation;

        /// <summary>
        /// Draws the landscape detail texture over the ground near the camera, as the retail client does when its Landscape Detail Textures option is on.
        /// </summary>
        public bool LandscapeDetail;

        /// <summary>
        /// Draws the retail building and environment multiplicative detail texture (0x05001787) on buildings and EnvCell structures.
        /// </summary>
        public bool BuildingDetail = true;

        /// <summary>
        /// The landscape texture detail setting: 0 Full, 1 half, 2 quarter, 3 sixteenth of the region's merge size.
        /// </summary>
        public int TextureDetail;

        /// <summary>
        /// Prints how long loading the blocks and merging the textures took.
        /// </summary>
        public bool Verbose;

        /// <summary>
        /// Draws the landblocks away from the camera with fewer cells and smaller textures, as the retail client does.
        /// </summary>
        public bool Lod = true;

        /// <summary>
        /// Draws the static objects, buildings and scenery of the full-detail landblocks within <see cref="ObjectRadius"/> blocks of the camera's (retail uses 1: the 3x3 ring).
        /// </summary>
        public bool Objects = true;
        public int ObjectRadius = 1;

        /// <summary>
        /// The day group and time of day whose sky objects are drawn; none when the group is not set.
        /// </summary>
        public int? SkyGroup;

        /// <summary>
        /// Draws the sky objects (when a day group is known) and clears to the fog colour. The texture scrolling of the cloud layers is not applied yet.
        /// </summary>
        public bool SkyObjects = true;

        /// <summary>
        /// The client's weather effects option (off when the character has Disable Most Weather Effects): the sky's weather objects are only drawn when it is on.
        /// </summary>
        public bool Weather = true;

        /// <summary>
        /// Debugging: draws only the sky pieces with these indexes (of those that pass the weather test).
        /// </summary>
        public HashSet<int> SkyOnly;
        public float SkyTime = 0.5f;

        /// <summary>
        /// The most GPU memory the merged ground textures may take, in MB; default 1024 MB keeps a full 3x3 high-detail ring resident without slot starvation.
        /// </summary>
        public int TextureBudgetMb = 1024;

        /// <summary>
        /// The client's texture filtering preference: Bilinear picks a mip level by distance without blending between levels, Trilinear blends them.
        /// </summary>
        public bool Trilinear = true;

        /// <summary>
        /// The light and fog of the moment drawn; the client's own default lighting without fog when not set.
        /// </summary>
        public SkyState Sky = SkyState.Default;

        /// <summary>
        /// Explicit vertical FOV override (used by --fov / compare_retail.py); null computes retail m_fGameFOV / (aspect - 0.1).
        /// </summary>
        public float? FovDegrees;

        /// <summary>
        /// Retail Render.FieldOfView preference in degrees (10..160, default 90).
        /// </summary>
        public float GameFovDegrees = 90f;
        public int Width = 1280;
        public int Height = 720;

        /// <summary>
        /// Animated characters or creatures placed in the scene, ticked on every frame.
        /// </summary>
        public List<AnimatedObject> AnimatedObjects { get; } = new List<AnimatedObject>();

        /// <summary>
        /// Optional playable character controlled with WASD/QE/Shift/Space and followed by <see cref="FollowCamera"/>.
        /// </summary>
        public AnimatedObject PlayerVisual;
        public PhysicsBody PlayerBody;

        /// <summary>
        /// Optional retail HUD controller drawn over the 3D scene via <see cref="UiLayer"/>.
        /// </summary>
        public HudController Hud;

        /// <summary>
        /// Active UI screen (Login, Character Select, or HUD). Falls back to <see cref="Hud"/> when null.
        /// </summary>
        public IUiScreen Screen;

        /// <summary>
        /// Skips 3D terrain/object loading and rendering (used for full-screen pregame layouts such as Login and Character Select).
        /// </summary>
        public bool SkipWorldRender;

        /// <summary>
        /// Named feature flags controlling retail vs CustomDM client patches (retail End-of-Retail by default).
        /// </summary>
        public ClientFeatureFlags Features = ClientFeatureFlags.CreateRetail();

        /// <summary>
        /// Optional audio backend; interactive sessions create an <see cref="OpenAlAudioEngine"/> automatically if unset.
        /// </summary>
        public IAudioBackend Audio;

        /// <summary>
        /// Active PhysicsScript runners (particles, visual hooks, sound triggers) attached to world positions.
        /// </summary>
        public List<(PhysicsScriptRunner Runner, Func<Vector3> Origin, Func<Quaternion> Orientation, bool Indoor, Func<uint> CellId)> ScriptRunners { get; } = new List<(PhysicsScriptRunner, Func<Vector3>, Func<Quaternion>, bool, Func<uint>)>();

        /// <summary>
        /// Streams terrain and object landblocks dynamically as the player or camera moves across Dereth.
        /// </summary>
        public bool EnableDynamicStreaming;

        /// <summary>
        /// Optional host lifecycle hooks so an application layer (e.g. a live network session) can drive screens, entities, movement, and audio without coupling Render to Networking.
        /// </summary>
        public Action<TerrainViewerContext> OnHostLoad;
        public Action<double, TerrainViewerContext> OnHostUpdate;
        public Action OnHostClosing;
        public Action<MovementSyncEvent, PhysicsBody> OnMovementSync;
        public Action<HostPlayerInput> OnHostPlayerInput;
        public Func<(bool Visible, double ChargeSeconds)> OnQueryJumpState;
        public ViewerSweepHandler OnViewerSweep;
        public LocalViewerSweepHandler OnLocalViewerSweep;
        public Action<Vector3, Vector3, WorldClickKind> OnWorldClick;
        public Action<Vector3, Vector3> OnWorldHover;
        public Action<Vector3, Vector3, int, int> OnWorldDragStart;
        public Action<SelectionKeyAction> OnSelectionKey;
        public Action OnExamineSelected;
        public Action OnUseSelected;
        public Action OnCombatToggle;
        public Action OnCancelAttack;
        public Action OnSelectLastAttacker;
        public Action OnSelectSelf;
        public Action<bool> OnSelectFellow;
        public Action<string> OnBoundEmote;
        public Action<AttackHeight, bool> OnAttackKey;
        public Action OnLogoffRequested;
    }

    /// <summary>
    /// Network-free control handle passed to <see cref="TerrainViewerOptions"/> host callbacks.
    /// </summary>
    public sealed class TerrainViewerContext
    {
        private readonly TerrainViewer viewer;

        internal TerrainViewerContext(TerrainViewer viewer)
        {
            this.viewer = viewer;
        }

        public Vector3 CameraPosition => viewer.CameraPosition;
        public Vector3 CameraForward => viewer.CameraForward;
        public uint CameraCell => viewer.CurrentCameraCell;
        public Quaternion CameraOrientation => viewer.CurrentCameraOrientation;
        public float FieldOfViewDegrees => viewer.CurrentFieldOfViewDegrees;
        public SkyState CurrentSky => viewer.CurrentSkyState;
        public int? SkyGroup => viewer.CurrentSkyGroup;
        public float SkyTime => viewer.CurrentSkyTime;
        public bool UiHidden
        {
            get => viewer.UiHidden;
            set => viewer.UiHidden = value;
        }
        public double ElapsedSeconds => viewer.ElapsedSeconds;
        public bool IsFirstPerson => viewer.IsFirstPerson;
        public bool InPortalSpace => viewer.InPortalSpace;
        public float GameViewDistance => viewer.GetGameViewDistance();
        public uint PortalAnimFrame => viewer.PortalAnimFrame;
        public bool HasPendingTerrainMerges => viewer.HasPendingTerrainMerges;
        public bool HasPendingWorldLoad => viewer.HasPendingWorldLoad;
        public IUiScreen ActiveScreen => viewer.ActiveScreen;
        public (int Width, int Height) ViewportSize => viewer.ViewportSize;
        public bool HasPendingScreenshot => viewer.HasPendingScreenshot;
        public long RenderFrameCount => viewer.RenderFrameCount;

        public (int Width, int Height) GetUiTextureSize(uint textureId) =>
            viewer.GetUiTextureSize(textureId);

        public bool DispatchRightClick(int x, int y) =>
            viewer.DispatchRightClick(x, y);

        public bool DispatchSpecialKey(string keyName) =>
            viewer.DispatchSpecialKey(keyName);

        public void SetScreen(IUiScreen screen, bool renderWorld, HudController activeHud = null) =>
            viewer.SetActiveScreen(screen, renderWorld, activeHud);

        public void SetPortalSpace(bool active) =>
            viewer.SetPortalSpace(active);

        public void SetPortalTransition(bool portalSpaceVisible, float? viewDistanceOverride, float rollDegrees) =>
            viewer.SetPortalTransition(portalSpaceVisible, viewDistanceOverride, rollDegrees);

        public void StartPortalTunnelAnimation() =>
            viewer.StartPortalTunnelAnimation();

        public void ClearPortalTunnelAnimation() =>
            viewer.ClearPortalTunnelAnimation();

        public void SetCharacterPreview(CharacterPreviewState preview) =>
            viewer.SetCharacterPreview(preview);

        public void ResetWorld() =>
            viewer.ResetWorld();

        public bool IsObjectAdmittedInScene(AnimatedObject obj) =>
            viewer.IsObjectAdmittedInScene(obj);

        public TargetIndicatorState ProjectTargetIndicator(Vector3 worldCenter, float worldRadius, UiColor tint) =>
            viewer.ProjectTargetIndicator(worldCenter, worldRadius, tint);

        public (Vector3 Origin, Vector3 Direction) ScreenPointToWorldRay(int x, int y) =>
            viewer.ScreenPointToWorldRay(x, y);

        public void TrackWorldTarget(Vector3 playerWorld, Quaternion playerOrientation, Vector3 targetWorld, float dt) =>
            viewer.TrackWorldTarget(playerWorld, playerOrientation, targetWorld, dt);

        public void StreamWorldAround(uint cellId, Vector3 worldOrigin) =>
            viewer.StreamWorldAround(cellId, worldOrigin);

        public void SetPlayer(PhysicsBody body, AnimatedObject visual) =>
            viewer.SetPlayer(body, visual);

        public void UpdateMovementStats(uint runSkill, uint jumpSkill, int currentStamina, float burdenLoad, MotionStance stance, bool runByDefault) =>
            viewer.UpdateMovementStats(runSkill, jumpSkill, currentStamina, burdenLoad, stance, runByDefault);

        public void SyncPlayerPosition(PhysicsBody body) =>
            viewer.SyncPlayerPosition(body);

        public void ResetPlayerMovementAndCamera(PhysicsBody body) =>
            viewer.ResetPlayerMovementAndCamera(body);

        public void ReseedCameraIfFar(PhysicsBody body, Vector3 previousWorldOrigin, bool indoor) =>
            viewer.ReseedCameraIfFar(body, previousWorldOrigin, indoor);

        public void SyncAnimatedObjects(IEnumerable<AnimatedObject> liveObjects) =>
            viewer.SyncAnimatedObjects(liveObjects);

        public void UpdateSky(int dayGroup, float timeOfDay, float? lightingTimeOfDay = null) =>
            viewer.UpdateSky(dayGroup, timeOfDay, lightingTimeOfDay);

        public void SetWeatherEnabled(bool enabled) =>
            viewer.SetWeatherEnabled(enabled);

        public void PlaySoundWave(uint waveId, float volume = 1f, Vector3? position = null) =>
            viewer.PlaySoundWave(waveId, volume, position);

        public int PlayUiWaveHandle(uint waveId, float volume = 1f) =>
            viewer.PlayUiWaveHandle(waveId, volume);

        public void StopAudioVoice(int voiceHandle) =>
            viewer.StopAudioVoice(voiceHandle);

        public void PlaySoundEvent(uint soundTableId, Sound soundType, Vector3? position, float volume) =>
            viewer.PlaySoundEvent(soundTableId, soundType, position, volume);

        public void PlaySoundTable(uint soundTableId, Sound soundType, Vector3? position = null) =>
            viewer.PlaySoundTable(soundTableId, soundType, position);

        public void PlayPortalEnter() =>
            viewer.PlayPortalEnter();

        public void PlayPortalExit() =>
            viewer.PlayPortalExit();

        public void PlayEnvironSound(int environId) =>
            viewer.PlayEnvironSound(environId);

        public void PlayFootstep(uint soundTableId, Vector3 position) =>
            viewer.PlayFootstep(soundTableId, position);

        public void PlayCombatSwing(uint soundTableId, Sound attackSound, Vector3 position) =>
            viewer.PlayCombatSwing(soundTableId, attackSound, position);

        public void UpdateAmbientAudio(uint cellId, Vector3 listenerPos, double dt) =>
            viewer.UpdateAmbientAudio(cellId, listenerPos, dt);

        public void StopAmbientAudio() =>
            viewer.StopAmbientAudio();

        public void ApplyPreferences(ClientPreferencesStore prefs) =>
            viewer.ApplyPreferences(prefs);

        public void SetCursor(uint textureId, int hotspotX, int hotspotY) =>
            viewer.SetCursor(textureId, hotspotX, hotspotY);

        public RenderResourceSnapshot GetResourceSnapshot() =>
            viewer.GetResourceSnapshot();

        public FrameProfileSnapshot GetFrameProfileSnapshot() =>
            viewer.GetFrameProfileSnapshot();

        public void ResetFrameProfile() =>
            viewer.ResetFrameProfile();

        public void SpawnScript(uint scriptId, Func<Vector3> getOrigin, Func<Quaternion> getOrientation, bool indoor, Func<uint> getCellId = null, uint soundTableId = 0) =>
            viewer.SpawnScript(scriptId, getOrigin, getOrientation, indoor, getCellId, soundTableId);

        public void SpawnScriptFromTable(uint scriptTableId, PlayScript scriptType, float modIntensity, Func<Vector3> getOrigin, Func<Quaternion> getOrientation, bool indoor, Func<uint> getCellId = null, uint soundTableId = 0) =>
            viewer.SpawnScriptFromTable(scriptTableId, scriptType, modIntensity, getOrigin, getOrientation, indoor, getCellId, soundTableId);

        public void RequestScreenshot(string path) =>
            viewer.RequestScreenshot(path);

        public void StartCaptureBurst(string directory, int frameCount, bool closeWhenDone = false) =>
            viewer.StartCaptureBurst(directory, frameCount, closeWhenDone);

        public void Close() =>
            viewer.RequestClose();
    }

    /// <summary>
    /// Draws landblock terrain in a window with a free-fly camera (WASD, Q/E, shift, hold the right mouse button to look).
    /// </summary>
    public sealed unsafe class TerrainViewer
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
    // Retail lights the ground per vertex (the sun vector's length is its brightness) and fogs it per vertex, linearly over the distance to the eye.
    vec3 rel = aPosition + uBlockOffset;
    vLight = min(uSunColor * max(dot(aNormal, uSunVector), 0.0) + uAmbient, vec3(1.0));
    vFog = uFogRange.y > 0.0 ? clamp((uFogRange.y - length(rel)) / (uFogRange.y - uFogRange.x), 0.0, 1.0) : 1.0;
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
uniform sampler1D uSlotMap;
uniform sampler2D uDetail;
uniform float uDetailTiling;
uniform bool uDetailEnabled;
uniform vec3 uFogColor;
out vec4 oColor;

void main()
{
    vec3 lit = texture(uMerged, vec3(vUv, texelFetch(uSlotMap, int(vLayer), 0).r)).rgb * vLight;

    // Retail single-pass detail (TEXOP_PREMODULATE + TEXOP_BLENDCURRENTALPHA): blends unlit detail over lit terrain with 0.85 fade cap between 10 m and 50 m.
    if (uDetailEnabled)
    {
        vec4 detail = texture(uDetail, vUv * uDetailTiling);
        lit = mix(lit, detail.rgb, detail.a * clamp(1.0 - (vDepth - 10.0) * 0.025, 0.0, 1.0) * 0.85);
    }

    oColor = vec4(mix(uFogColor, lit, vFog), 1.0);
}";
        private readonly TerrainViewerOptions options;

        private IWindow window;
        private GL gl;
        private IInputContext input;
        private uint program;
        private TerrainBuilder builder;
        private ObjectBuilder objectBuilder;
        private ObjectLayer objectLayer;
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
        private bool hasDetail;
        private bool indoorOnly;
        private double indoorOnlyEnteredAt = -1.0;
        private uint currentIndoorCell;
        private IndoorScene viewerIndoorScene;
        private PortalVisibilityResult lastIndoorVisibility;
        private SkyState retainedIndoorFog = SkyState.DefaultIndoorFog;
        private Vector2D<int>? pendingClientSize;
        private int pendingResizeRetries;
        private bool inPortalSpace;
        private bool uiHidden;
        private float? viewDistanceOverride;
        private float portalRollDegrees;
        private bool prewarmStalled;
        private AnimatedObject portalTunnel;
        private CharacterPreviewState characterPreview;
        private AnimatedObject previewCharacter;
        private AnimatedObject previewBackground;
        private uint previewCharacterSetupId;
        private uint previewCharacterMotionTableId;
        private uint previewAnimationId;
        private float previewAnimationFps = -1f;
        private int previewAppearanceVersion = -1;
        private uint previewBackgroundSetupId;
        private Matrix4x4 lastView = Matrix4x4.Identity;
        private Matrix4x4 lastProjection = Matrix4x4.Identity;
        private RenderOrigin lastRenderOrigin;
        private int lastViewportW;
        private int lastViewportH;

        private const uint PortalTunnelSetupId = 0x02000306u;
        private const uint PortalTunnelAnimId = 0x030005ACu;
        private const float PortalTunnelFps = 40f;
        private const double PortalUploadBudgetMs = 8.0;
        private const double InWorldUploadBudgetMs = 2.5;
        private const double IndoorOutdoorEvictDelaySeconds = 10.0;
        private const int MaxCachedIndoorCells = 128;
        private const int HysteresisRing = 1;
        private int streamedBlockX = int.MinValue;
        private int streamedBlockY = int.MinValue;
        private readonly Dictionary<(int X, int Y), DrawBlock> terrainBlocks = new Dictionary<(int X, int Y), DrawBlock>();
        private readonly Dictionary<(int X, int Y), (int LodDiv, BlockSides Stitch)> desiredTerrainTargets = new Dictionary<(int X, int Y), (int, BlockSides)>();
        private readonly Dictionary<(int X, int Y), bool> objectBlocks = new Dictionary<(int X, int Y), bool>();
        private readonly HashSet<(int X, int Y)> desiredObjectTargets = new HashSet<(int X, int Y)>();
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
        private readonly List<DrawBlock> visibleBlocks = new List<DrawBlock>();
        private readonly Vector4[] frustumPlanes = new Vector4[6];
        private readonly List<ParticleEmitter> allEmittersScratch = new List<ParticleEmitter>();
        private readonly HashSet<uint> skipBuildingCellsScratch = new HashSet<uint>();
        private readonly List<int> missingSurfacesScratch = new List<int>();
        private readonly List<(int X, int Y)> staleBlockKeysScratch = new List<(int X, int Y)>();
        private readonly List<uint> staleIndoorCellScratch = new List<uint>();
        private readonly Func<AnimatedObject, bool> outdoorAnimFilter;
        private readonly Func<ParticleEmitter, bool> outdoorParticleFilter;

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
        private bool rightDragActive;
        private bool middleMouseDown;
        private Vector2 rightPressPos;
        private IMouse lookMouse;
        private readonly Dictionary<uint, RawImage> cursorImageCache = new Dictionary<uint, RawImage>();
        private uint lastCursorTextureId;
        private int lastCursorHotspotX;
        private int lastCursorHotspotY;
        private Vector2 lastLeftClickPos;
        private double lastLeftClickTime = -10.0;
        private bool windowFocused = true;
        private bool runByDefault = true;
        private float cameraStiffness = FollowCamera.DefaultStiffness;
        private float cameraAdjustmentSpeed = FollowCamera.DefaultAdjustmentSpeed;
        private bool alignCameraToSlope = true;
        private float mouseLookSensitivity = 0.55f;
        private bool invertMouseY;
        private bool turnWithTheMouse;
        private bool autoRun;
        private bool offlineWasGrounded = true;
        private bool toggleAutoRunPending;
        private bool cancelJumpPending;
        private bool wasJumpHeld;
        private double jumpChargeStartTime;
        private float mouseTurnSpeed;
        private double lastMouseTurnTime = -10.0;
        private int lastFwdDir;
        private int lastStrafeDir;
        private int lastTurnDir;
        private bool wasFwdPos, wasFwdNeg, wasStrafePos, wasStrafeNeg, wasTurnPos, wasTurnNeg;
        private bool screenshotTaken;
        private string pendingScreenshotPath;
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
        private int profCursor;
        private int profCount;
        private double lastUpdateMs;
        private long lastUpdateAllocBytes;
        private int lastTerrainDrawCalls;

        private bool UseOffscreenBuffer => options.ScreenshotPath != null || options.HeadlessWindow;
        internal (int Width, int Height) ViewportSize => UseOffscreenBuffer
            ? (offscreenWidth, offscreenHeight)
            : window != null ? (window.FramebufferSize.X, window.FramebufferSize.Y) : (options.Width, options.Height);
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
        private TerrainViewerContext hostContext;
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
        internal bool IsFirstPerson => followCamera != null && followCamera.FirstPerson;
        internal bool InPortalSpace => inPortalSpace;
        internal uint PortalAnimFrame => portalTunnel != null ? (uint)portalTunnel.Sequencer.CurrentFrameIndex + 1u : 1u;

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

                if (worldStreamer == null)
                    return HasPendingTerrainMerges;

                if (indoorOnly)
                    return objectLayer != null && objectLayer.HasPendingAnimatedPrewarm;

                if (desiredTerrainTargets.Count == 0)
                    return false;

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

                if (objectLayer != null && objectLayer.HasPendingAnimatedPrewarm)
                    return true;

                return false;
            }
        }

        internal float GetGameViewDistance()
        {
            var aspect = lastViewportH > 0 ? lastViewportW / (float)lastViewportH : options.Width / (float)Math.Max(1, options.Height);
            return TeleportAnim.ViewDistanceFromFov(GetVerticalFovRadians(aspect));
        }

        private int worldWidth;
        private int worldHeight;

        internal IUiScreen ActiveScreen => options.Screen ?? options.Hud;

        public TerrainViewer(TerrainViewerOptions options)
        {
            this.options = options;
            worldWidth = options.Width;
            worldHeight = options.Height;
            outdoorAnimFilter = obj =>
                !(obj.Indoor && (
                    (viewerIndoorScene != null && (obj.CellId == 0 || viewerIndoorScene.Cells.ContainsKey(obj.CellId)))
                    || (objectLayer != null && objectLayer.ContainsOutdoorBuildingCell(obj.CellId))));
            outdoorParticleFilter = e =>
                !(e.Indoor && (
                    (viewerIndoorScene != null && (e.CellId == 0 || viewerIndoorScene.Cells.ContainsKey(e.CellId)))
                    || (objectLayer != null && objectLayer.ContainsOutdoorBuildingCell(e.CellId))));
        }

        public void Run()
        {
            var pregame = options.SkipWorldRender && options.ScreenshotPath == null;
            var initialWidth = pregame ? 800 : options.Width;
            var initialHeight = pregame ? 600 : options.Height;
            var borderless = options.Features != null && options.Features.BorderlessWorldWindow && !options.SkipWorldRender && !UseOffscreenBuffer;
            var windowOptions = WindowOptions.Default with
            {
                Size = new Vector2D<int>(initialWidth, initialHeight),
                Title = "Mag-ACClient",
                API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.ForwardCompatible, new APIVersion(3, 3)),
                PreferredDepthBufferBits = 24,
                PreferredStencilBufferBits = 8,
                IsVisible = !UseOffscreenBuffer,
                WindowBorder = pregame ? WindowBorder.Fixed : borderless ? WindowBorder.Hidden : WindowBorder.Resizable,
                VSync = !options.HeadlessWindow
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
                    autoRun = false;
                    EndMouseLook();
                    options.Hud?.CancelItemDrag();
                    options.Hud?.CancelAttackCharge();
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
            gl.DepthFunc(DepthFunction.Lequal);
            if (options.Verbose)
            {
                gl.GetFramebufferAttachmentParameter(FramebufferTarget.Framebuffer, (FramebufferAttachment)GLEnum.Depth, FramebufferAttachmentParameterName.DepthSize, out var depthBits);
                gl.GetFramebufferAttachmentParameter(FramebufferTarget.Framebuffer, (FramebufferAttachment)GLEnum.Stencil, FramebufferAttachmentParameterName.StencilSize, out var stencilBits);
                Console.WriteLine($"gl framebuffer: depth {depthBits} bits, stencil {stencilBits} bits");
                Console.WriteLine($"sky state: ambient {options.Sky.AmbientLevel} {options.Sky.AmbientColor}, sun {options.Sky.SunVector} {options.Sky.SunColor}, fog {options.Sky.FogStart}-{options.Sky.FogEnd} {options.Sky.FogColor}");
            }
            // Retail always clears the framebuffer to opaque black; sky dome and fog cover the viewport.
            gl.ClearColor(0f, 0f, 0f, 1f);

            // Offscreen modes draw into a framebuffer of the exact requested size so hidden windows never read an empty swapchain.
            if (UseOffscreenBuffer)
            {
                var initW = options.SkipWorldRender && options.ScreenshotPath == null ? 800 : options.Width;
                var initH = options.SkipWorldRender && options.ScreenshotPath == null ? 600 : options.Height;
                EnsureOffscreenBuffer(initW, initH);
            }

            var features = options.Features ?? ClientFeatureFlags.CreateRetail();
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
            else
                gl.ClearColor(0f, 0f, 0f, 1f);

            WireAudioCallbacks();

            if (ActiveScreen != null)
                EnsureUiLayerBound(ActiveScreen);

            hostContext = new TerrainViewerContext(this);
            options.OnHostLoad?.Invoke(hostContext);

            if (!UseOffscreenBuffer)
            {
                input = window.CreateInput();
                foreach (var mouse in input.Mice)
                {
                    mouse.MouseDown += (m, button) =>
                    {
                        lastMouse = m.Position;
                        var (mx, my) = ToFramebufferPoint(m.Position);
                        if (button == MouseButton.Left)
                        {
                            if (ActiveScreen != null && (ActiveScreen.HandleMouseDown(mx, my) || ActiveScreen.ContainsPoint(mx, my)))
                                return;

                            leftMouseDown = true;
                            leftPressPos = m.Position;
                            leftWorldDragPending = !options.SkipWorldRender && options.OnWorldDragStart != null && !(rightDragActive || middleMouseDown);
                            if (!options.SkipWorldRender && options.OnWorldClick != null && !(rightDragActive || middleMouseDown))
                            {
                                var isDouble = elapsedSeconds - lastLeftClickTime <= 0.35
                                    && Vector2.DistanceSquared(m.Position, lastLeftClickPos) <= 36f;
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

                            rightMouseDown = true;
                            rightDragActive = false;
                            rightPressPos = m.Position;
                            lookMouse = m;
                            return;
                        }

                        if (button == MouseButton.Middle)
                        {
                            if (ActiveScreen != null && ActiveScreen.ContainsPoint(mx, my))
                                return;

                            middleMouseDown = true;
                            lookMouse = m;
                            SetCursorLocked(m, true);
                        }
                    };
                    mouse.MouseUp += (m, button) =>
                    {
                        if (button == MouseButton.Left)
                        {
                            leftMouseDown = false;
                            leftWorldDragPending = false;
                            ActiveScreen?.HandleMouseUp();
                        }
                        else if (button == MouseButton.Right)
                        {
                            var wasClick = rightMouseDown && !rightDragActive;
                            rightMouseDown = false;
                            rightDragActive = false;
                            if (!middleMouseDown)
                                EndMouseLook();
                            if (wasClick && !options.SkipWorldRender && options.OnWorldClick != null)
                            {
                                var (mx, my) = ToFramebufferPoint(m.Position);
                                var (rayOrigin, rayDir) = ScreenPointToWorldRay(mx, my);
                                options.OnWorldClick(rayOrigin, rayDir, WorldClickKind.RightExamine);
                            }
                        }
                        else if (button == MouseButton.Middle)
                        {
                            middleMouseDown = false;
                            if (!rightDragActive)
                                EndMouseLook();
                        }
                    };
                    mouse.MouseMove += OnMouseMove;
                    mouse.Scroll += (m, scroll) =>
                    {
                        var (mx, my) = ToFramebufferPoint(m.Position);
                        if (ActiveScreen != null && (ActiveScreen.HandleScroll(mx, my, (int)MathF.Sign(scroll.Y)) || ActiveScreen.ContainsPoint(mx, my)))
                            return;
                        followCamera?.ZoomStep(-scroll.Y);
                    };
                }
                foreach (var kb in input.Keyboards)
                {
                    kb.KeyChar += (_, c) => ActiveScreen?.HandleChar(c);
                    kb.KeyDown += (_, key, _) => OnKeyDown(key);
                    kb.KeyUp += (_, key, _) => OnKeyUp(key);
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

        private void OnKeyDown(Key key)
        {
            if (options.SkipWorldRender)
            {
                if (key == Key.Enter)
                    ActiveScreen?.HandleChar('\r');
                else if (key == Key.Backspace)
                    ActiveScreen?.HandleChar('\b');
                else if (key == Key.Up)
                    ActiveScreen?.HandleChar('\x1E');
                else if (key == Key.Down)
                    ActiveScreen?.HandleChar('\x1F');
                else if (key == Key.Escape && (ActiveScreen == null || !ActiveScreen.HandleChar('\x1B')) && options.OnHostUpdate == null)
                    window.Close();
                return;
            }

            if (options.Hud != null && options.Hud.HasActiveConfirmation)
            {
                if (key == Key.Enter)
                    options.Hud.HandleChar('\r');
                else if (key == Key.Escape)
                    options.Hud.HandleChar('\x1B');
                return;
            }

            if (options.Hud != null && options.Hud.IsAwaitingKeybind)
            {
                var bindName = FormatBindKeyName(key);
                if (!string.IsNullOrEmpty(bindName))
                {
                    var kbBind = input != null && input.Keyboards.Count > 0 ? input.Keyboards[0] : null;
                    var prefix = string.Empty;
                    if (kbBind != null && bindName != "Ctrl" && (kbBind.IsKeyPressed(Key.ControlLeft) || kbBind.IsKeyPressed(Key.ControlRight)))
                        prefix += "Ctrl+";
                    if (kbBind != null && bindName != "Alt" && (kbBind.IsKeyPressed(Key.AltLeft) || kbBind.IsKeyPressed(Key.AltRight)))
                        prefix += "Alt+";
                    if (kbBind != null && bindName != "Shift" && (kbBind.IsKeyPressed(Key.ShiftLeft) || kbBind.IsKeyPressed(Key.ShiftRight)))
                        prefix += "Shift+";
                    options.Hud.HandleKeyboardBindInput(prefix + bindName);
                }
                return;
            }

            if (options.Hud != null && options.Hud.Keyboard.IsOpen)
                return;

            if (options.Hud != null && options.Hud.AnyTextInputFocused)
            {
                if (options.Hud.ChatFocused)
                {
                    switch (key)
                    {
                        case Key.Enter:
                            options.Hud.HandleChatKey(ChatEditKey.Enter);
                            break;
                        case Key.Backspace:
                            options.Hud.HandleChatKey(ChatEditKey.Backspace);
                            break;
                        case Key.Delete:
                            options.Hud.HandleChatKey(ChatEditKey.Delete);
                            break;
                        case Key.Left:
                            options.Hud.HandleChatKey(ChatEditKey.Left);
                            break;
                        case Key.Right:
                            options.Hud.HandleChatKey(ChatEditKey.Right);
                            break;
                        case Key.Home:
                            options.Hud.HandleChatKey(ChatEditKey.Home);
                            break;
                        case Key.End:
                            options.Hud.HandleChatKey(ChatEditKey.End);
                            break;
                        case Key.Up:
                            options.Hud.HandleChatKey(ChatEditKey.Up);
                            break;
                        case Key.Down:
                            options.Hud.HandleChatKey(ChatEditKey.Down);
                            break;
                        case Key.Escape:
                            options.Hud.HandleChatKey(ChatEditKey.Escape);
                            break;
                    }
                }
                else
                {
                    if (key == Key.Enter)
                        options.Hud.HandleChar('\r');
                    else if (key == Key.Escape)
                        options.Hud.HandleChar('\x1B');
                    else if (key == Key.Backspace)
                        options.Hud.HandleChar('\b');
                }
                return;
            }

            if (options.Hud != null && !options.SkipWorldRender)
            {
                var kb = input != null && input.Keyboards.Count > 0 ? input.Keyboards[0] : null;
                var altHeld = kb != null && (kb.IsKeyPressed(Key.AltLeft) || kb.IsKeyPressed(Key.AltRight));
                var ctrlHeld = kb != null && (kb.IsKeyPressed(Key.ControlLeft) || kb.IsKeyPressed(Key.ControlRight));
                if (altHeld && key >= Key.Number0 && key <= Key.Number4)
                {
                    options.Hud.Chat.SelectTab((int)(key - Key.Number0));
                    return;
                }
                if (!altHeld && !inPortalSpace && key >= Key.Number1 && key <= Key.Number9)
                {
                    var idx = (int)(key - Key.Number1);
                    // Retail ID_InputMap_MagicCombat (0x10000005): bare 1..9 casts spellbar quickslots in Magic mode; Ctrl+1..9 still fires toolbar shortcuts.
                    if (!ctrlHeld && options.Hud.CurrentCombatMode == CombatMode.Magic)
                        options.Hud.CastSpellBarQuickSlot(idx);
                    else
                        options.Hud.ActivateShortcut(idx);
                    return;
                }
                if (!altHeld && !ctrlHeld && !inPortalSpace && options.Hud.CurrentCombatMode == CombatMode.Magic)
                {
                    // Retail ID_InputMap_MagicCombat supports 12 quickslots (0x10000065..70): 0, -, = map to slots 10..12.
                    if (key == Key.Number0)
                    {
                        options.Hud.CastSpellBarQuickSlot(9);
                        return;
                    }
                    if (key == Key.Minus)
                    {
                        options.Hud.CastSpellBarQuickSlot(10);
                        return;
                    }
                    if (key == Key.Equal)
                    {
                        options.Hud.CastSpellBarQuickSlot(11);
                        return;
                    }
                }
            }

            if (key == Key.Enter && options.Hud != null && !options.SkipWorldRender)
            {
                options.Hud.ChatFocused = true;
                return;
            }

            if (key == Key.Escape)
            {
                var keyboard = input != null && input.Keyboards.Count > 0 ? input.Keyboards[0] : null;
                var shiftHeld = keyboard != null && (keyboard.IsKeyPressed(Key.ShiftLeft) || keyboard.IsKeyPressed(Key.ShiftRight));
                if (shiftHeld && options.OnLogoffRequested != null)
                {
                    options.OnLogoffRequested();
                    return;
                }

                if (options.Hud != null && options.Hud.HasOpenDropdown)
                {
                    options.Hud.CloseDropdown();
                    return;
                }

                cancelJumpPending = true;
                autoRun = false;
                options.OnCancelAttack?.Invoke();
                if (options.Hud != null && options.Hud.IsChargingAttack)
                {
                    options.Hud.CancelAttackCharge();
                    return;
                }
                if (options.Hud != null && (options.Hud.IsDraggingItem || options.Hud.IsDraggingSpell))
                    options.Hud.CancelItemDrag();
                else if (options.Hud != null && options.Hud.IsUseTargetMode)
                    options.Hud.CancelUseTargetMode();
                else if (options.Hud != null && options.Hud.GroundContainer.IsOpen)
                    options.Hud.CloseGroundContainer(notify: true);
                else if (options.Hud != null && options.Hud.ShowExaminePanel)
                    options.Hud.CloseExaminePanel();
                else if (options.Hud != null && options.Hud.ShowPanelsDock)
                    options.Hud.ShowPanelsDock = false;
                else if (options.OnHostUpdate == null)
                    window.Close();
                return;
            }

            if (options.PlayerBody != null && followCamera != null)
            {
                var combatKb = input != null && input.Keyboards.Count > 0 ? input.Keyboards[0] : null;
                var shiftHeldCombat = combatKb != null && (combatKb.IsKeyPressed(Key.ShiftLeft) || combatKb.IsKeyPressed(Key.ShiftRight));
                var ctrlHeldCombat = combatKb != null && (combatKb.IsKeyPressed(Key.ControlLeft) || combatKb.IsKeyPressed(Key.ControlRight));
                var altHeldCombat = combatKb != null && (combatKb.IsKeyPressed(Key.AltLeft) || combatKb.IsKeyPressed(Key.AltRight));
                var combatMode = options.Hud?.CurrentCombatMode ?? CombatMode.NonCombat;
                var keyName = FormatBindKeyName(key);
                if (options.Hud != null && options.Hud.Keyboard.TryResolveAction(keyName, shiftHeldCombat, ctrlHeldCombat, altHeldCombat, out var boundAction))
                {
                    if (DispatchKeyboardAction(boundAction, pressed: true, combatMode, shiftHeldCombat))
                        return;
                }
                switch (key)
                {
                    case Key.GraveAccent:
                        if (!inPortalSpace)
                            options.OnCombatToggle?.Invoke();
                        break;
                    case Key.PageUp:
                        if (!inPortalSpace)
                        {
                            if (combatMode == CombatMode.Magic)
                            {
                                if (shiftHeldCombat)
                                    options.Hud.SelectLastSpellBarTab();
                                else
                                    options.Hud.StepSpellBarTab(1);
                            }
                            else if (combatMode == CombatMode.Melee || combatMode == CombatMode.Missile)
                                options.Hud?.StepDesiredAttackPower(1);
                        }
                        break;
                    case Key.Insert:
                        if (!inPortalSpace)
                        {
                            if (combatMode == CombatMode.Magic)
                            {
                                if (shiftHeldCombat)
                                    options.Hud.SelectFirstSpellBarTab();
                                else
                                    options.Hud.StepSpellBarTab(-1);
                            }
                            else if (combatMode == CombatMode.Melee || combatMode == CombatMode.Missile)
                                options.Hud?.StepDesiredAttackPower(-1);
                        }
                        break;
                    case Key.PageDown:
                        if (!inPortalSpace)
                        {
                            if (combatMode == CombatMode.Magic)
                            {
                                if (shiftHeldCombat)
                                    options.Hud.SelectLastSpellBarSelection();
                                else
                                    options.Hud.StepSpellBarSelection(1);
                            }
                            else if (combatMode == CombatMode.Melee || combatMode == CombatMode.Missile)
                                options.OnAttackKey?.Invoke(AttackHeight.High, true);
                        }
                        break;
                    case Key.End:
                        if (!inPortalSpace)
                        {
                            if (combatMode == CombatMode.Magic)
                                options.Hud.CastSelectedSpell();
                            else if (combatMode == CombatMode.Melee || combatMode == CombatMode.Missile)
                                options.OnAttackKey?.Invoke(AttackHeight.Medium, true);
                        }
                        break;
                    case Key.Delete:
                        if (!inPortalSpace)
                        {
                            if (combatMode == CombatMode.Magic)
                            {
                                if (shiftHeldCombat)
                                    options.Hud.SelectFirstSpellBarSelection();
                                else
                                    options.Hud.StepSpellBarSelection(-1);
                            }
                            else if (combatMode == CombatMode.Melee || combatMode == CombatMode.Missile)
                                options.OnAttackKey?.Invoke(AttackHeight.Low, true);
                        }
                        break;
                    case Key.Home:
                        if (!inPortalSpace)
                            options.OnSelectLastAttacker?.Invoke();
                        break;
                    case Key.F5:
                        ToggleDockTab(HudPanelTab.Spellbook);
                        break;
                    case Key.F10:
                        ToggleDockTab(HudPanelTab.Map);
                        break;
                    case Key.F11:
                        ToggleDockTab(HudPanelTab.Options);
                        break;
                    case Key.F12:
                        ToggleDockTab(HudPanelTab.Inventory);
                        break;
                    case Key.Q:
                        if (options.OnHostPlayerInput != null)
                            toggleAutoRunPending = true;
                        else
                            autoRun = !autoRun;
                        break;
                    case Key.E:
                        options.OnExamineSelected?.Invoke();
                        break;
                    case Key.R:
                        options.OnUseSelected?.Invoke();
                        break;
                    case Key.T:
                        if (!inPortalSpace && options.Hud != null && options.Hud.SelectedItemStackCount >= 2)
                            options.Hud.FocusStackSplitEntry();
                        break;
                    case Key.Keypad0:
                        followCamera.ResetToDefault();
                        break;
                    case Key.KeypadDecimal:
                        followCamera.EnterInHead();
                        break;
                    case Key.V:
                        if (followCamera.FirstPerson)
                            followCamera.ResetToDefault();
                        else
                            followCamera.EnterInHead();
                        break;
                    case Key.Keypad5:
                        followCamera.ToggleLookDown();
                        break;
                    case Key.Backspace:
                        if (!inPortalSpace)
                            options.OnSelectionKey?.Invoke(SelectionKeyAction.ClosestCompassItem);
                        break;
                    case Key.Minus:
                        if (!inPortalSpace)
                            options.OnSelectionKey?.Invoke(SelectionKeyAction.PreviousCompassItem);
                        break;
                    case Key.Equal:
                        if (!inPortalSpace)
                            options.OnSelectionKey?.Invoke(SelectionKeyAction.NextCompassItem);
                        break;
                    case Key.BackSlash:
                        if (!inPortalSpace)
                            options.OnSelectionKey?.Invoke(SelectionKeyAction.ClosestItem);
                        break;
                    case Key.LeftBracket:
                        if (!inPortalSpace)
                            options.OnSelectionKey?.Invoke(SelectionKeyAction.PreviousItem);
                        break;
                    case Key.RightBracket:
                        if (!inPortalSpace)
                            options.OnSelectionKey?.Invoke(SelectionKeyAction.NextItem);
                        break;
                    case Key.Apostrophe:
                        if (!inPortalSpace)
                            options.OnSelectionKey?.Invoke(SelectionKeyAction.ClosestMonster);
                        break;
                    case Key.L:
                        if (!inPortalSpace)
                            options.OnSelectionKey?.Invoke(SelectionKeyAction.PreviousMonster);
                        break;
                    case Key.Semicolon:
                        if (!inPortalSpace)
                            options.OnSelectionKey?.Invoke(SelectionKeyAction.NextMonster);
                        break;
                    case Key.Slash:
                        if (!inPortalSpace)
                            options.OnSelectionKey?.Invoke(SelectionKeyAction.ClosestPlayer);
                        break;
                    case Key.Comma:
                        if (!inPortalSpace)
                            options.OnSelectionKey?.Invoke(SelectionKeyAction.PreviousPlayer);
                        break;
                    case Key.Period:
                        if (!inPortalSpace)
                            options.OnSelectionKey?.Invoke(SelectionKeyAction.NextPlayer);
                        break;
                    case Key.P:
                        if (!inPortalSpace)
                            options.OnSelectionKey?.Invoke(SelectionKeyAction.PreviousSelection);
                        break;
                }
            }
        }

        private void OnKeyUp(Key key)
        {
            if (options.SkipWorldRender || inPortalSpace || (options.Hud != null && options.Hud.AnyTextInputFocused))
                return;

            if (options.Hud?.CurrentCombatMode == CombatMode.Magic)
                return;

            var kb = input != null && input.Keyboards.Count > 0 ? input.Keyboards[0] : null;
            var shift = kb != null && (kb.IsKeyPressed(Key.ShiftLeft) || kb.IsKeyPressed(Key.ShiftRight));
            var ctrl = kb != null && (kb.IsKeyPressed(Key.ControlLeft) || kb.IsKeyPressed(Key.ControlRight));
            var alt = kb != null && (kb.IsKeyPressed(Key.AltLeft) || kb.IsKeyPressed(Key.AltRight));
            if (options.Hud != null && options.Hud.Keyboard.TryResolveAction(FormatBindKeyName(key), shift, ctrl, alt, out var boundAction))
            {
                if (DispatchKeyboardAction(boundAction, pressed: false, options.Hud.CurrentCombatMode, shift))
                    return;
            }

            switch (key)
            {
                case Key.PageDown:
                    options.OnAttackKey?.Invoke(AttackHeight.High, false);
                    break;
                case Key.End:
                    options.OnAttackKey?.Invoke(AttackHeight.Medium, false);
                    break;
                case Key.Delete:
                    options.OnAttackKey?.Invoke(AttackHeight.Low, false);
                    break;
            }
        }

        private bool DispatchKeyboardAction(string actionKey, bool pressed, CombatMode combatMode, bool shiftHeld)
        {
            if (!pressed)
            {
                switch (actionKey)
                {
                    case "AttackHigh":
                        options.OnAttackKey?.Invoke(AttackHeight.High, false);
                        return true;
                    case "AttackMedium":
                        options.OnAttackKey?.Invoke(AttackHeight.Medium, false);
                        return true;
                    case "AttackLow":
                        options.OnAttackKey?.Invoke(AttackHeight.Low, false);
                        return true;
                    default:
                        return false;
                }
            }

            switch (actionKey)
            {
                case "ToggleCombat":
                    if (!inPortalSpace)
                        options.OnCombatToggle?.Invoke();
                    return true;
                case "AttackHigh":
                    if (!inPortalSpace)
                    {
                        if (combatMode == CombatMode.Magic)
                        {
                            if (shiftHeld)
                                options.Hud?.SelectLastSpellBarSelection();
                            else
                                options.Hud?.StepSpellBarSelection(1);
                        }
                        else if (combatMode == CombatMode.Melee || combatMode == CombatMode.Missile)
                            options.OnAttackKey?.Invoke(AttackHeight.High, true);
                    }
                    return true;
                case "AttackMedium":
                    if (!inPortalSpace)
                    {
                        if (combatMode == CombatMode.Magic)
                            options.Hud?.CastSelectedSpell();
                        else if (combatMode == CombatMode.Melee || combatMode == CombatMode.Missile)
                            options.OnAttackKey?.Invoke(AttackHeight.Medium, true);
                    }
                    return true;
                case "AttackLow":
                    if (!inPortalSpace)
                    {
                        if (combatMode == CombatMode.Magic)
                        {
                            if (shiftHeld)
                                options.Hud?.SelectFirstSpellBarSelection();
                            else
                                options.Hud?.StepSpellBarSelection(-1);
                        }
                        else if (combatMode == CombatMode.Melee || combatMode == CombatMode.Missile)
                            options.OnAttackKey?.Invoke(AttackHeight.Low, true);
                    }
                    return true;
                case "AutoRun":
                    if (options.OnHostPlayerInput != null)
                        toggleAutoRunPending = true;
                    else
                        autoRun = !autoRun;
                    return true;
                case "CameraFirstPerson":
                    if (followCamera != null)
                    {
                        if (followCamera.FirstPerson)
                            followCamera.ResetToDefault();
                        else
                            followCamera.EnterInHead();
                    }
                    return true;
                case "CameraCenter":
                    followCamera?.ResetToDefault();
                    return true;
                case "ClosestEnemy":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.ClosestCompassItem);
                    return true;
                case "NextEnemy":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.NextMonster);
                    return true;
                case "SelectLastAttacker":
                    if (!inPortalSpace)
                        options.OnSelectLastAttacker?.Invoke();
                    return true;
                case "SelectClosestCorpse":
                    if (!inPortalSpace)
                        options.OnSelectionKey?.Invoke(SelectionKeyAction.ClosestUnopenedCorpse);
                    return true;
                case "SelectNextFellow":
                    if (!inPortalSpace)
                        options.OnSelectFellow?.Invoke(true);
                    return true;
                case "SelectPrevFellow":
                    if (!inPortalSpace)
                        options.OnSelectFellow?.Invoke(false);
                    return true;
                case "TargetSelf":
                    if (!inPortalSpace)
                        options.OnSelectSelf?.Invoke();
                    return true;
                case "Examine":
                    options.OnExamineSelected?.Invoke();
                    return true;
                case "UseSelection":
                    options.OnUseSelected?.Invoke();
                    return true;
                case "CastSpell":
                    if (!inPortalSpace)
                        options.Hud?.CastSelectedSpell();
                    return true;
                case "ToggleInventory":
                    ToggleDockTab(HudPanelTab.Inventory);
                    return true;
                case "ToggleCharacter":
                    ToggleDockTab(HudPanelTab.Paperdoll);
                    return true;
                case "ToggleSpellbook":
                    ToggleDockTab(HudPanelTab.Spellbook);
                    return true;
                case "ToggleMap":
                    ToggleDockTab(HudPanelTab.Map);
                    return true;
                case "ToggleQuest":
                    ToggleDockTab(HudPanelTab.Journal);
                    return true;
                case "ToggleSocial":
                    ToggleDockTab(HudPanelTab.Social);
                    return true;
                case "ToggleOptions":
                    ToggleDockTab(HudPanelTab.Options);
                    return true;
                case "Screenshot":
                    RequestScreenshot(Path.Combine(Environment.CurrentDirectory, $"screenshot-{DateTime.Now:yyyyMMdd-HHmmss}.png"));
                    return true;
                case "EmoteWave":
                    options.OnBoundEmote?.Invoke("wave");
                    return true;
                case "EmoteBow":
                    options.OnBoundEmote?.Invoke("bow");
                    return true;
                case "EmoteCheer":
                    options.OnBoundEmote?.Invoke("cheer");
                    return true;
                case "EmoteLaugh":
                    options.OnBoundEmote?.Invoke("laugh");
                    return true;
                case "EmoteSit":
                    options.OnBoundEmote?.Invoke("sit");
                    return true;
                case "EmoteSalute":
                    options.OnBoundEmote?.Invoke("salute");
                    return true;
                default:
                    return false;
            }
        }

        private static string FormatBindKeyName(Key key) => key switch
        {
            Key.GraveAccent => "`",
            Key.ShiftLeft or Key.ShiftRight => "Shift",
            Key.ControlLeft or Key.ControlRight => "Ctrl",
            Key.AltLeft or Key.AltRight => "Alt",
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

        private static bool IsBindKeyPressed(IKeyboard kb, string keyName)
        {
            if (kb == null || string.IsNullOrWhiteSpace(keyName))
                return false;

            if (keyName.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                return kb.IsKeyPressed(Key.ShiftLeft) || kb.IsKeyPressed(Key.ShiftRight);
            if (keyName.Equals("Ctrl", StringComparison.OrdinalIgnoreCase))
                return kb.IsKeyPressed(Key.ControlLeft) || kb.IsKeyPressed(Key.ControlRight);
            if (keyName.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                return kb.IsKeyPressed(Key.AltLeft) || kb.IsKeyPressed(Key.AltRight);

            var key = keyName.ToUpperInvariant() switch
            {
                "`" => Key.GraveAccent,
                "NUM0" => Key.Keypad0,
                "NUM1" => Key.Keypad1,
                "NUM2" => Key.Keypad2,
                "NUM3" => Key.Keypad3,
                "NUM4" => Key.Keypad4,
                "NUM5" => Key.Keypad5,
                "NUM6" => Key.Keypad6,
                "NUM7" => Key.Keypad7,
                "NUM8" => Key.Keypad8,
                "NUM9" => Key.Keypad9,
                "NUMADD" => Key.KeypadAdd,
                "NUMSUBTRACT" => Key.KeypadSubtract,
                "NUMDECIMAL" => Key.KeypadDecimal,
                "0" => Key.Number0,
                "1" => Key.Number1,
                "2" => Key.Number2,
                "3" => Key.Number3,
                "4" => Key.Number4,
                "5" => Key.Number5,
                "6" => Key.Number6,
                "7" => Key.Number7,
                "8" => Key.Number8,
                "9" => Key.Number9,
                _ => Enum.TryParse<Key>(keyName, ignoreCase: true, out var parsed) ? parsed : Key.Unknown
            };
            return key != Key.Unknown && kb.IsKeyPressed(key);
        }

        private bool IsActionHeld(IKeyboard kb, string actionKey, Key fallbackA, Key fallbackB = Key.Unknown)
        {
            if (options.Hud != null)
                return options.Hud.Keyboard.IsActionHeld(actionKey, token => IsBindKeyPressed(kb, token));

            return kb.IsKeyPressed(fallbackA) || (fallbackB != Key.Unknown && kb.IsKeyPressed(fallbackB));
        }

        private void ToggleDockTab(HudPanelTab tab)
        {
            if (options.Hud == null)
                return;
            if (options.Hud.ShowPanelsDock && options.Hud.ActiveTab == tab)
                options.Hud.ShowPanelsDock = false;
            else
            {
                options.Hud.ShowPanelsDock = true;
                options.Hud.SelectTab(tab);
            }
        }

        internal void TrackWorldTarget(Vector3 playerWorld, Quaternion playerOrientation, Vector3 targetWorld, float dt)
        {
            if (followCamera == null || rightDragActive || middleMouseDown)
                return;

            var delta = targetWorld - playerWorld;
            var horizSq = delta.X * delta.X + delta.Y * delta.Y;
            if (horizSq < 0.04f)
                return;

            var playerFwd = Vector3.Transform(Vector3.UnitY, playerOrientation);
            var playerYaw = MathF.Atan2(playerFwd.X, playerFwd.Y);
            var targetYaw = MathF.Atan2(delta.X, delta.Y);
            var desiredOffset = MathF.IEEERemainder(targetYaw - playerYaw, MathF.Tau);
            var blend = Math.Clamp(dt * 8f, 0f, 1f);
            followCamera.YawOffset += MathF.IEEERemainder(desiredOffset - followCamera.YawOffset, MathF.Tau) * blend;
        }

        private void EnsureWorldInitialized()
        {
            if (worldInitialized)
                return;

            worldInitialized = true;
            var features = options.Features ?? ClientFeatureFlags.CreateRetail();
            program = CreateProgram();
            viewProjLocation = gl.GetUniformLocation(program, "uViewProj");
            blockOffsetLocation = gl.GetUniformLocation(program, "uBlockOffset");
            forwardLocation = gl.GetUniformLocation(program, "uForward");
            sunVectorLocation = gl.GetUniformLocation(program, "uSunVector");
            sunColorLocation = gl.GetUniformLocation(program, "uSunColor");
            ambientLocation = gl.GetUniformLocation(program, "uAmbient");
            fogRangeLocation = gl.GetUniformLocation(program, "uFogRange");
            fogColorLocation = gl.GetUniformLocation(program, "uFogColor");

            builder = new TerrainBuilder { TextureDetail = options.TextureDetail, Use2005TextureRescaling = features.Use2005TextureDetailMenu };
            objectBuilder = new ObjectBuilder(builder);
            var textures = builder.GetTextures();
            UploadTextures(textures, reserveCapacity: true);

            if (options.Objects)
            {
                objectLayer = new ObjectLayer(gl, options.Trilinear)
                {
                    BuildingDetailEnabled = options.BuildingDetail
                };
                objectLayer.SetObjectBuilder(objectBuilder);
                if (textures.BuildingDetail != null)
                    objectLayer.SetDetailTexture(textures.BuildingDetailWidth, textures.BuildingDetailHeight, textures.BuildingDetail, textures.BuildingDetailTiling);
                if (textures.EnvironmentDetail != null)
                    objectLayer.SetEnvironmentDetailTexture(textures.EnvironmentDetailWidth, textures.EnvironmentDetailHeight, textures.EnvironmentDetail, textures.EnvironmentDetailTiling);
            }

            if (options.ScreenshotPath == null)
                worldStreamer = new WorldStreamer(builder, objectBuilder);

            UpdateClearColor();
        }

        private void EnsureUiLayerBound(IUiScreen screen)
        {
            uiLayer ??= new UiLayer(gl);
            if (audioTriggers != null && screen != null)
                screen.UiSoundTriggered = (tableOrWave, st) => audioTriggers.PlayUiMediaSound(tableOrWave, st);
        }

        private void WireAudioCallbacks()
        {
            if (audioTriggers == null)
                return;

            foreach (var anim in options.AnimatedObjects)
            {
                anim.SoundTriggered = (waveId, vol, pos) => audioTriggers.PlayWaveAt(waveId, vol, pos);
                anim.SoundTableTriggered = (tableId, st, pos) => audioTriggers.PlaySoundTableAt(tableId, st, pos);
            }
            foreach (var (runner, getOrigin, _, _, _) in options.ScriptRunners)
            {
                runner.SoundTriggered = (waveId, vol) => audioTriggers.PlayWaveAt(waveId, vol, getOrigin());
                runner.SoundTableTriggered = null;
            }
            if (portalTunnel != null)
            {
                portalTunnel.SoundTriggered = (waveId, vol, _) => audioBackend?.PlayWave(waveId, vol, null, AudioCategory.Interface);
                portalTunnel.SoundTableTriggered = (tableId, st, _) =>
                {
                    if (tableId != 0)
                        audioBackend?.PlaySoundTable(tableId, st, null, AudioCategory.Interface);
                };
            }
            foreach (var anim in combinedStaticAnimated)
                WireStaticAnimatedAudio(anim);
            foreach (var list in blockScripts.Values)
                foreach (var (runner, placement) in list)
                    WireStaticScriptAudio(runner, placement);
            foreach (var (runner, placement) in indoorScripts)
                WireStaticScriptAudio(runner, placement);
        }

        private void WireStaticAnimatedAudio(AnimatedObject anim)
        {
            if (audioTriggers == null || anim.SoundTriggered != null)
                return;

            anim.SoundTriggered = (waveId, vol, pos) => audioTriggers.PlayWaveAt(waveId, vol, pos);
            anim.SoundTableTriggered = (tableId, st, pos) => audioTriggers.PlaySoundTableAt(tableId, st, pos);
        }

        private void WireStaticScriptAudio(PhysicsScriptRunner runner, StaticScriptPlacement placement)
        {
            if (audioTriggers == null)
                return;

            var origin = placement.Origin;
            var tableId = placement.SoundTableId;
            runner.SoundTriggered = (waveId, vol) => audioTriggers.PlayWaveAt(waveId, vol, origin);
            if (tableId != 0)
                runner.SoundTableTriggered = st => audioTriggers.PlaySoundTableAt(tableId, st, origin);
        }

        private void UpdateClearColor()
        {
            gl.ClearColor(0f, 0f, 0f, 1f);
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
            if (worldInitialized)
                UpdateClearColor();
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
            if (changedVisibility && worldInitialized)
                UpdateClearColor();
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
                if (audioBackend != null)
                {
                    portalTunnel.SoundTriggered = (waveId, vol, _) => audioBackend.PlayWave(waveId, vol, null, AudioCategory.Interface);
                    portalTunnel.SoundTableTriggered = (tableId, st, _) =>
                    {
                        if (tableId != 0)
                            audioBackend.PlaySoundTable(tableId, st, null, AudioCategory.Interface);
                    };
                }
            }

            if (restartAnimation && portalTunnel != null && ACE.DatLoader.DatManager.PortalDat != null && ACE.DatLoader.DatManager.PortalDat.AllFiles.ContainsKey(PortalTunnelAnimId))
            {
                var anim = ACE.DatLoader.DatManager.PortalDat.ReadFromDat<ACE.DatLoader.FileTypes.Animation>(PortalTunnelAnimId);
                if (anim.PartFrames.Count > 0)
                {
                    portalTunnel.Sequencer.Clear();
                    // Retail starts the portal tunnel sequence at frame 1 (index 0) and 40 fps.
                    portalTunnel.Sequencer.Append(new AnimSequenceNode(PortalTunnelAnimId, anim.PartFrames, anim.PosFrames, 0, -1, PortalTunnelFps, cyclic: true));
                }
            }
        }

        /// <summary>
        /// Configures or clears the 3D Character Creation preview turntable objects.
        /// </summary>
        internal void SetCharacterPreview(CharacterPreviewState preview)
        {
            characterPreview = preview;
            if (!preview.Visible)
            {
                if (previewCharacter != null || previewBackground != null)
                {
                    previewCharacter = null;
                    previewBackground = null;
                    previewCharacterSetupId = 0;
                    previewCharacterMotionTableId = 0;
                    previewBackgroundSetupId = 0;
                    previewAppearanceVersion = -1;
                    objectLayer?.ClearCharacterPreview();
                }
                return;
            }

            EnsureWorldInitialized();
            if (preview.SetupId != previewCharacterSetupId || preview.MotionTableId != previewCharacterMotionTableId)
            {
                previewCharacterSetupId = preview.SetupId;
                previewCharacterMotionTableId = preview.MotionTableId;
                previewAppearanceVersion = preview.AppearanceVersion;
                previewAnimationId = 0;
                previewAnimationFps = -1f;
                previewCharacter = preview.SetupId != 0 && ACE.DatLoader.DatManager.PortalDat != null && ACE.DatLoader.DatManager.PortalDat.AllFiles.ContainsKey(preview.SetupId)
                    ? new AnimatedObject(preview.SetupId, preview.MotionTableId, appearance: preview.Appearance) { IsLocalPlayer = true }
                    : null;
            }
            else if (preview.AppearanceVersion != previewAppearanceVersion && previewCharacter != null)
            {
                previewAppearanceVersion = preview.AppearanceVersion;
                previewCharacter.SetAppearance(preview.Appearance);
            }

            if (previewCharacter != null && (preview.AnimationId != previewAnimationId || MathF.Abs(preview.AnimationFps - previewAnimationFps) > 1e-3f))
            {
                previewAnimationId = preview.AnimationId;
                previewAnimationFps = preview.AnimationFps;
                if (preview.AnimationId != 0 && ACE.DatLoader.DatManager.PortalDat != null && ACE.DatLoader.DatManager.PortalDat.AllFiles.ContainsKey(preview.AnimationId))
                {
                    var anim = ACE.DatLoader.DatManager.PortalDat.ReadFromDat<ACE.DatLoader.FileTypes.Animation>(preview.AnimationId);
                    if (anim.PartFrames.Count > 0)
                    {
                        previewCharacter.Sequencer.Clear();
                        previewCharacter.Sequencer.Append(new AnimSequenceNode(preview.AnimationId, anim.PartFrames, anim.PosFrames, 0, -1, preview.AnimationFps, cyclic: preview.AnimationFps > 0f));
                    }
                }
            }

            if (preview.BackgroundSetupId != previewBackgroundSetupId)
            {
                previewBackgroundSetupId = preview.BackgroundSetupId;
                previewBackground = preview.BackgroundSetupId != 0 && ACE.DatLoader.DatManager.PortalDat != null && ACE.DatLoader.DatManager.PortalDat.AllFiles.ContainsKey(preview.BackgroundSetupId)
                    ? new AnimatedObject(preview.BackgroundSetupId) { IsLocalPlayer = true }
                    : null;
            }
        }

        /// <summary>
        /// Releases all streamed world geometry, indoor scenes, sky layers, entities, scripts, camera/controller state, and playing audio so a second login starts completely clean.
        /// </summary>
        internal void ResetWorld()
        {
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
            objectLayer?.ClearCharacterPreview();
            autoRun = false;
            toggleAutoRunPending = false;
            cancelJumpPending = false;
            mouseTurnSpeed = 0f;
            leftMouseDown = false;
            leftWorldDragPending = false;
            rightMouseDown = false;
            rightDragActive = false;
            middleMouseDown = false;
            EndMouseLook();
            ambientScheduler?.Reset();
            audioBackend?.StopAll();

            if (worldInitialized)
            {
                worldStreamer?.Reset();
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
                objectLayer?.ResetWorldResources();
                objectBuilder?.ClearTransientCaches();
                ACE.DatLoader.DatManager.CellDat?.TrimFileCache(0);
                UpdateClearColor();
            }

            retainedIndoorFog = SkyState.DefaultIndoorFog;
            options.SkyGroup = null;
            options.Sky = SkyState.Default;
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
                    0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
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

        internal void SetCursor(uint textureId, int hotspotX, int hotspotY)
        {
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

        internal bool IsObjectAdmittedInScene(AnimatedObject obj)
        {
            if (obj == null || inPortalSpace)
                return false;

            if (viewerIndoorScene == null)
                return true;

            var vis = lastIndoorVisibility;
            if (indoorOnly)
                return obj.Indoor && (obj.CellId == 0 || IsIndoorObjectVisibleWithShadows(obj, vis));

            if (obj.Indoor && (obj.CellId == 0 || viewerIndoorScene.Cells.ContainsKey(obj.CellId)))
                return obj.CellId == 0 || IsIndoorObjectVisibleWithShadows(obj, vis);

            return vis == null || vis.SeesOutside;
        }

        private bool IsIndoorObjectVisibleWithShadows(AnimatedObject obj, PortalVisibilityResult vis)
        {
            if (vis == null)
                return false;
            if (vis.ContainsCell(obj.CellId))
                return true;
            if (viewerIndoorScene == null || !viewerIndoorScene.Cells.ContainsKey(obj.CellId))
                return false;

            var sceneBX = (int)(viewerIndoorScene.BlockPrefix >> 24);
            var sceneBY = (int)(viewerIndoorScene.BlockPrefix >> 16 & 0xFFu);
            var originInScene = obj.WorldOrigin - new Vector3(sceneBX * RenderOrigin.BlockLength, sceneBY * RenderOrigin.BlockLength, 0f);
            var (sphereCenter, sphereRadius) = obj.GetSelectionSphere(originInScene);
            PortalVisibility.CollectShadowCells(viewerIndoorScene.Cells, viewerIndoorScene.BlockPrefix, obj.CellId, sphereCenter, MathF.Max(0.5f, sphereRadius), sceneShadowCellScratch);
            for (var i = 0; i < sceneShadowCellScratch.Count; i++)
                if (vis.ContainsCell(sceneShadowCellScratch[i]))
                    return true;
            return false;
        }

        internal TargetIndicatorState ProjectTargetIndicator(Vector3 worldCenter, float worldRadius, UiColor tint)
        {
            if (inPortalSpace || options.SkipWorldRender || lastViewportW <= 0 || lastViewportH <= 0)
                return default;

            return TargetIndicator.Project(lastRenderOrigin.ToRelativeWorld(worldCenter), worldRadius, in lastView, in lastProjection, lastViewportW, lastViewportH, tint);
        }

        internal void SetActiveScreen(IUiScreen screen, bool renderWorld, HudController activeHud)
        {
            options.Screen = screen;
            if (activeHud != null)
                options.Hud = activeHud;
            options.SkipWorldRender = !renderWorld;
            if (options.HeadlessWindow && gl != null)
                EnsureOffscreenBuffer(renderWorld ? worldWidth : 800, renderWorld ? worldHeight : 600);
            else if (window != null && options.ScreenshotPath == null)
            {
                var borderless = renderWorld && options.Features != null && options.Features.BorderlessWorldWindow;
                var targetBorder = renderWorld
                    ? (borderless ? WindowBorder.Hidden : WindowBorder.Resizable)
                    : WindowBorder.Fixed;
                var targetSize = renderWorld ? new Vector2D<int>(worldWidth, worldHeight) : new Vector2D<int>(800, 600);
                // Avoid re-applying WindowBorder when unchanged: GLFW's Win32 style reset shrinks Fixed client height by 19 px.
                if (window.WindowBorder != targetBorder)
                    window.WindowBorder = targetBorder;
                if (window.FramebufferSize != targetSize)
                    window.Size = targetSize;
                pendingClientSize = targetSize;
                pendingResizeRetries = 0;
            }
            if (screen != null)
                EnsureUiLayerBound(screen);
            if (renderWorld)
            {
                EnsureWorldInitialized();
                if (objectLayer != null && !indoorOnly && options.SkyGroup != null && options.SkyObjects)
                    RebuildSkyObjects(options.SkyGroup.Value, options.SkyTime);
            }
            UpdateClearColor();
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

            var features = options.Features ?? ClientFeatureFlags.CreateRetail();
            if (options.OnHostPlayerInput == null)
            {
                body.UseFixed30HzGate = true;
                body.UseAcePhysicsWorld = true;
                if (visual != null)
                    body.SetupModelId = visual.SetupId;
            }
            worldCollision ??= new DatWorldCollision();
            playerController ??= new PlayerMovementController
            {
                RunRateDivisor = features.RunRateDivisor,
                JumpHeightDivisor = features.JumpHeightDivisor,
                LiveRunRateReissue = features.LiveRunRateReissue
            };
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
                    if (audioTriggers != null && anim.SoundTriggered == null)
                    {
                        anim.SoundTriggered = (waveId, vol, pos) => audioTriggers.PlayWaveAt(waveId, vol, pos);
                        anim.SoundTableTriggered = (tableId, st, pos) => audioTriggers.PlaySoundTableAt(tableId, st, pos);
                    }
                }
            }

            objectLayer?.SyncAnimatedObjects(options.AnimatedObjects);
        }

        internal void StreamWorldAround(uint cellId, Vector3 worldOrigin)
        {
            EnsureWorldInitialized();
            options.CameraCell = cellId;
            var blockX = cellId != 0 ? (int)(cellId >> 24) : (int)MathF.Floor(worldOrigin.X / TerrainBuilder.BlockLength);
            var blockY = cellId != 0 ? (int)((cellId >> 16) & 0xFF) : (int)MathF.Floor(worldOrigin.Y / TerrainBuilder.BlockLength);
            var isIndoor = (cellId & 0xFFFF) >= 0x0100;

            if (isIndoor)
            {
                if (cellId != currentIndoorCell)
                    StreamIndoorCell(cellId);
            }
            else if (currentIndoorCell != 0)
            {
                var wasIndoorOnly = indoorOnly;
                currentIndoorCell = 0;
                viewerIndoorScene = null;
                indoorOnly = false;
                indoorOnlyEnteredAt = -1.0;
                indoorCellAnimated.Clear();
                indoorCellScripts.Clear();
                indoorAnimated.Clear();
                indoorScripts.Clear();
                objectLayer?.SetViewerIndoorScene(null, null);
                SyncStaticAnimatedObjects();
                if (wasIndoorOnly && objectLayer != null && options.SkyGroup != null && options.SkyObjects)
                    RebuildSkyObjects(options.SkyGroup.Value, options.SkyTime);
                UpdateClearColor();
            }

            StreamTerrainAndObjects(blockX, blockY, isIndoor);
        }

        private Vector3? StreamIndoorCell(uint cellId)
        {
            var wasIndoorOnly = indoorOnly;
            currentIndoorCell = cellId;

            // Seed the cell cache from any already-built outdoor building in the same landblock so doorway entry reuses CPU+GPU cells.
            var bx = (int)(cellId >> 24);
            var by = (int)(cellId >> 16 & 0xFFu);
            if (blockBuildingScenes.TryGetValue((bx, by), out var bldScene) && bldScene != null)
                foreach (var (cId, cData) in bldScene.Cells)
                    cachedIndoorCells.TryAdd(cId, cData);

            viewerIndoorScene = objectBuilder.BuildIndoorScene(cellId, localToBlock: true, existingCells: cachedIndoorCells);
            indoorOnly = viewerIndoorScene != null && !viewerIndoorScene.RootSeenOutside;
            if (!indoorOnly)
                indoorOnlyEnteredAt = -1.0;
            else if (indoorOnlyEnteredAt < 0.0)
                indoorOnlyEnteredAt = elapsedSeconds;

            if (viewerIndoorScene != null)
            {
                foreach (var (cId, cData) in viewerIndoorScene.Cells)
                    cachedIndoorCells[cId] = cData;

                // Preserve active animateds and script runners for cells that remain in PVS across doorway steps.
                staleIndoorCellScratch.Clear();
                foreach (var existingId in indoorCellAnimated.Keys)
                    if (!viewerIndoorScene.Cells.ContainsKey(existingId))
                        staleIndoorCellScratch.Add(existingId);
                for (var i = 0; i < staleIndoorCellScratch.Count; i++)
                    indoorCellAnimated.Remove(staleIndoorCellScratch[i]);

                staleIndoorCellScratch.Clear();
                foreach (var existingId in indoorCellScripts.Keys)
                    if (!viewerIndoorScene.Cells.ContainsKey(existingId))
                        staleIndoorCellScratch.Add(existingId);
                for (var i = 0; i < staleIndoorCellScratch.Count; i++)
                    indoorCellScripts.Remove(staleIndoorCellScratch[i]);

                foreach (var (cId, cell) in viewerIndoorScene.Cells)
                {
                    if (cell.AnimatedObjects.Count > 0 && !indoorCellAnimated.ContainsKey(cId))
                        indoorCellAnimated[cId] = cell.AnimatedObjects;

                    if (cell.StaticScripts.Count > 0 && !indoorCellScripts.ContainsKey(cId) && !IsCellInResidentBlockBuildings(cId))
                    {
                        var runners = new List<(PhysicsScriptRunner, StaticScriptPlacement)>(cell.StaticScripts.Count);
                        foreach (var placement in cell.StaticScripts)
                            AddStaticScript(runners, placement);
                        if (runners.Count > 0)
                            indoorCellScripts[cId] = runners;
                    }
                }

                TrimCachedIndoorCells();
            }
            else
            {
                indoorCellAnimated.Clear();
                indoorCellScripts.Clear();
            }

            RebuildIndoorLists();
            objectLayer?.SetViewerIndoorScene(viewerIndoorScene, objectBuilder.BuildGfxDraws);
            SyncStaticAnimatedObjects();
            if (wasIndoorOnly && !indoorOnly && objectLayer != null && options.SkyGroup != null && options.SkyObjects)
                RebuildSkyObjects(options.SkyGroup.Value, options.SkyTime);
            UpdateClearColor();
            if (viewerIndoorScene == null)
                return null;

            return new Vector3(bx * TerrainBuilder.BlockLength, by * TerrainBuilder.BlockLength, 0f) + viewerIndoorScene.RootOrigin;
        }

        private bool IsCellInResidentBlockBuildings(uint cellId)
        {
            var bx = (int)(cellId >> 24);
            var by = (int)(cellId >> 16 & 0xFFu);
            return blockBuildingScenes.TryGetValue((bx, by), out var scene) && scene != null && scene.Cells.ContainsKey(cellId);
        }

        private void RebuildIndoorLists()
        {
            indoorAnimated.Clear();
            foreach (var list in indoorCellAnimated.Values)
                indoorAnimated.AddRange(list);

            indoorScripts.Clear();
            foreach (var list in indoorCellScripts.Values)
                indoorScripts.AddRange(list);
        }

        private void AddStaticScript(List<(PhysicsScriptRunner Runner, StaticScriptPlacement Placement)> target, StaticScriptPlacement placement)
        {
            var runner = new PhysicsScriptRunner();
            if (!runner.QueueScript(placement.ScriptId))
                return;

            // Advance one tiny step so initial emitters materialize even on single-frame headless screenshots.
            runner.Update(0.016, placement.Origin, placement.Orientation, placement.Indoor, placement.CellId, ResolveStaticPartPose(placement));
            WireStaticScriptAudio(runner, placement);
            target.Add((runner, placement));
        }

        private static Func<int, (Vector3 Origin, Quaternion Orientation)?> ResolveStaticPartPose(StaticScriptPlacement placement)
        {
            var poses = placement.PartPoses;
            if (poses == null || poses.Length == 0)
                return null;

            return partIndex => partIndex >= 0 && partIndex < poses.Length ? poses[partIndex] : null;
        }

        private void SyncStaticAnimatedObjects()
        {
            combinedStaticAnimated.Clear();
            combinedStaticAnimSet.Clear();
            foreach (var list in blockAnimated.Values)
                foreach (var anim in list)
                    if (combinedStaticAnimSet.Add(anim))
                    {
                        WireStaticAnimatedAudio(anim);
                        combinedStaticAnimated.Add(anim);
                    }
            foreach (var anim in indoorAnimated)
                if (combinedStaticAnimSet.Add(anim))
                {
                    WireStaticAnimatedAudio(anim);
                    combinedStaticAnimated.Add(anim);
                }

            objectLayer?.SetStaticAnimatedObjects(combinedStaticAnimated);
        }

        private void EvictOutdoorBlocks()
        {
            if (terrainBlocks.Count > 0)
            {
                foreach (var old in terrainBlocks.Values)
                {
                    gl.DeleteVertexArray(old.Vao);
                    gl.DeleteBuffer(old.Vbo);
                }
                terrainBlocks.Clear();
                blocks.Clear();
            }

            if (objectLayer != null && objectBlocks.Count > 0)
            {
                foreach (var key in objectBlocks.Keys)
                {
                    objectLayer.RemoveBlockObjects(key.X, key.Y, deferRebuild: true);
                    objectLayer.RemoveBlockBuildings(key.X, key.Y);
                }
                objectLayer.CommitBlockChanges();
                objectBlocks.Clear();
                blockBuildingScenes.Clear();
                blockAnimated.Clear();
                blockScripts.Clear();
                SyncStaticAnimatedObjects();
            }

            streamedBlockX = int.MinValue;
            streamedBlockY = int.MinValue;
            desiredTerrainTargets.Clear();
            desiredObjectTargets.Clear();
        }

        private void StreamTerrainAndObjects(int centerX, int centerY, bool isIndoor)
        {
            if (indoorOnly)
            {
                if (worldStreamer == null)
                    EvictOutdoorBlocks();
                else if (indoorOnlyEnteredAt < 0.0)
                    indoorOnlyEnteredAt = elapsedSeconds;
                return;
            }

            indoorOnlyEnteredAt = -1.0;
            var radius = Math.Max(0, options.Radius);
            var objRadius = Math.Max(0, options.ObjectRadius);

            if (worldStreamer != null)
            {
                if (centerX == streamedBlockX && centerY == streamedBlockY && desiredTerrainTargets.Count > 0)
                    return;

                if (streamedBlockX != int.MinValue && (Math.Abs(centerX - streamedBlockX) > radius + 2 || Math.Abs(centerY - streamedBlockY) > radius + 2))
                    worldStreamer.Reset();

                streamedBlockX = centerX;
                streamedBlockY = centerY;
                options.BlockX = centerX;
                options.BlockY = centerY;

                desiredTerrainTargets.Clear();
                for (var x = centerX - radius; x <= centerX + radius; x++)
                    for (var y = centerY - radius; y <= centerY + radius; y++)
                        if (x >= 0 && x < 255 && y >= 0 && y < 255)
                        {
                            var (lodDiv, stitch) = options.Lod ? TerrainBuilder.GetLod(x - centerX, y - centerY) : (1, BlockSides.None);
                            desiredTerrainTargets[(x, y)] = (lodDiv, stitch);
                            if (!terrainBlocks.TryGetValue((x, y), out var existing) || existing.LodDiv != lodDiv || existing.Stitch != stitch)
                            {
                                var distSq = (x - centerX) * (x - centerX) + (y - centerY) * (y - centerY);
                                var prio = lodDiv == 1 ? distSq : 100 + distSq;
                                worldStreamer.EnqueueTerrain(x, y, lodDiv, stitch, prio);
                            }
                        }

                RebuildVisibleTerrainBlockList();

                desiredObjectTargets.Clear();
                if (options.Objects && objectLayer != null)
                    for (var x = centerX - objRadius; x <= centerX + objRadius; x++)
                        for (var y = centerY - objRadius; y <= centerY + objRadius; y++)
                            if (x >= 0 && x < 255 && y >= 0 && y < 255)
                            {
                                desiredObjectTargets.Add((x, y));
                                if (!objectBlocks.ContainsKey((x, y)))
                                {
                                    var distSq = (x - centerX) * (x - centerX) + (y - centerY) * (y - centerY);
                                    worldStreamer.EnqueueObjectBlock(x, y, includeBuildings: true, 10 + distSq);
                                }
                            }
                return;
            }

            // Synchronous path used for deterministic headless single-frame screenshots.
            if (centerX != streamedBlockX || centerY != streamedBlockY || terrainBlocks.Count == 0)
            {
                streamedBlockX = centerX;
                streamedBlockY = centerY;
                options.BlockX = centerX;
                options.BlockY = centerY;

                desiredTerrainTargets.Clear();
                for (var x = centerX - radius; x <= centerX + radius; x++)
                    for (var y = centerY - radius; y <= centerY + radius; y++)
                        if (x >= 0 && x < 255 && y >= 0 && y < 255)
                        {
                            var (lodDiv, stitch) = options.Lod ? TerrainBuilder.GetLod(x - centerX, y - centerY) : (1, BlockSides.None);
                            desiredTerrainTargets[(x, y)] = (lodDiv, stitch);
                        }

                staleBlockKeysScratch.Clear();
                foreach (var key in terrainBlocks.Keys)
                    if (!desiredTerrainTargets.ContainsKey(key))
                        staleBlockKeysScratch.Add(key);

                for (var i = 0; i < staleBlockKeysScratch.Count; i++)
                {
                    var key = staleBlockKeysScratch[i];
                    var old = terrainBlocks[key];
                    gl.DeleteVertexArray(old.Vao);
                    gl.DeleteBuffer(old.Vbo);
                    terrainBlocks.Remove(key);
                }

                foreach (var ((x, y), (lodDiv, stitch)) in desiredTerrainTargets)
                {
                    if (terrainBlocks.TryGetValue((x, y), out var existing) && existing.LodDiv == lodDiv && existing.Stitch == stitch)
                        continue;

                    if (existing != null)
                    {
                        gl.DeleteVertexArray(existing.Vao);
                        gl.DeleteBuffer(existing.Vbo);
                    }

                    var built = builder.Build(x, y, lodDiv, stitch);
                    terrainBlocks[(x, y)] = UploadBlock(built, lodDiv, stitch);
                }

                RebuildVisibleTerrainBlockList();
            }

            if (!options.Objects || objectLayer == null)
                return;

            desiredObjectTargets.Clear();
            for (var x = centerX - objRadius; x <= centerX + objRadius; x++)
                for (var y = centerY - objRadius; y <= centerY + objRadius; y++)
                    if (x >= 0 && x < 255 && y >= 0 && y < 255)
                        desiredObjectTargets.Add((x, y));

            staleBlockKeysScratch.Clear();
            foreach (var key in objectBlocks.Keys)
                if (!desiredObjectTargets.Contains(key))
                    staleBlockKeysScratch.Add(key);

            var staticAnimChanged = false;
            var objectChanged = false;
            for (var i = 0; i < staleBlockKeysScratch.Count; i++)
            {
                var key = staleBlockKeysScratch[i];
                objectLayer.RemoveBlockObjects(key.X, key.Y, deferRebuild: true);
                objectLayer.RemoveBlockBuildings(key.X, key.Y);
                objectBlocks.Remove(key);
                blockBuildingScenes.Remove(key);
                if (blockAnimated.Remove(key))
                    staticAnimChanged = true;
                blockScripts.Remove(key);
                objectChanged = true;
            }

            foreach (var (x, y) in desiredObjectTargets)
            {
                if (objectBlocks.ContainsKey((x, y)))
                    continue;

                var payload = objectBuilder.BuildBlockPayload(x, y, includeBuildings: true, localToBlock: true);
                ApplyBuiltObjectBlock(payload, deferRebuild: true, ref staticAnimChanged);
                objectChanged = true;
            }

            if (objectChanged)
                objectLayer.CommitBlockChanges();
            if (staticAnimChanged)
                SyncStaticAnimatedObjects();
        }

        private void ApplyBuiltObjectBlock(BuiltObjectBlock payload, bool deferRebuild, ref bool staticAnimChanged)
        {
            var key = (payload.BlockX, payload.BlockY);
            objectLayer.SetBlockObjects(payload.BlockX, payload.BlockY, payload.Draws, payload.DynamicObjects, payload.Lights, objectBuilder.BuildGfxDraws, deferRebuild);
            objectLayer.SetBlockBuildings(payload.BlockX, payload.BlockY, payload.Buildings, objectBuilder.BuildGfxDraws);

            var blockAnims = payload.StaticAnimatedObjects;
            var blockStaticScripts = payload.StaticScripts;
            var transferredRunners = (List<(PhysicsScriptRunner, StaticScriptPlacement)>)null;

            if (payload.Buildings != null)
            {
                blockBuildingScenes[key] = payload.Buildings;
                var indoorListsDirty = false;
                foreach (var (cId, cell) in payload.Buildings.Cells)
                {
                    cachedIndoorCells.TryAdd(cId, cell);
                    if (indoorCellAnimated.Remove(cId))
                        indoorListsDirty = true;
                    if (cell.AnimatedObjects.Count > 0)
                        (blockAnims ??= new List<AnimatedObject>()).AddRange(cell.AnimatedObjects);

                    if (indoorCellScripts.Remove(cId, out var existingRunners))
                    {
                        (transferredRunners ??= new List<(PhysicsScriptRunner, StaticScriptPlacement)>()).AddRange(existingRunners);
                        indoorListsDirty = true;
                    }
                    else if (cell.StaticScripts.Count > 0)
                        (blockStaticScripts ??= new List<StaticScriptPlacement>()).AddRange(cell.StaticScripts);
                }
                if (indoorListsDirty)
                    RebuildIndoorLists();
                TrimCachedIndoorCells();
            }
            else
                blockBuildingScenes.Remove(key);

            objectBlocks[key] = false;

            if (blockAnims != null && blockAnims.Count > 0)
            {
                blockAnimated[key] = blockAnims;
                staticAnimChanged = true;
            }
            else if (blockAnimated.Remove(key))
                staticAnimChanged = true;

            if ((blockStaticScripts != null && blockStaticScripts.Count > 0) || (transferredRunners != null && transferredRunners.Count > 0))
            {
                var runners = transferredRunners ?? new List<(PhysicsScriptRunner, StaticScriptPlacement)>(blockStaticScripts.Count);
                if (blockStaticScripts != null)
                    foreach (var placement in blockStaticScripts)
                        AddStaticScript(runners, placement);
                if (runners.Count > 0)
                    blockScripts[key] = runners;
                else
                    blockScripts.Remove(key);
            }
            else
                blockScripts.Remove(key);
        }

        private void RebuildVisibleTerrainBlockList()
        {
            blocks.Clear();
            foreach (var key in desiredTerrainTargets.Keys)
                if (terrainBlocks.TryGetValue(key, out var block))
                    blocks.Add(block);
        }

        private void DrainStreamingUploads(double budgetMs)
        {
            objectLayer?.BeginFrame();
            fullCache?.BeginFrame();
            coarseCache?.BeginFrame();

            if (worldStreamer == null)
                return;

            var sw = System.Diagnostics.Stopwatch.StartNew();

            if (indoorOnly)
            {
                if (indoorOnlyEnteredAt < 0.0)
                    indoorOnlyEnteredAt = elapsedSeconds;
                else if ((terrainBlocks.Count > 0 || objectBlocks.Count > 0) && elapsedSeconds - indoorOnlyEnteredAt >= IndoorOutdoorEvictDelaySeconds)
                    EvictOutdoorBlocks();

                while (worldStreamer.TryDequeueSurface(out var discarded))
                    discarded.ReturnToPool();

                if (inPortalSpace && objectLayer != null)
                {
                    var remaining = Math.Max(0.5, budgetMs - sw.Elapsed.TotalMilliseconds);
                    objectLayer.PrewarmAnimatedObjects(remaining);
                }
                return;
            }

            if (inPortalSpace)
                EnqueueMissingPortalSurfaces();

            var terrainChanged = false;
            var objectChanged = false;
            var staticAnimChanged = false;
            var surfaceUploaded = false;

            while (sw.Elapsed.TotalMilliseconds < budgetMs && worldStreamer.TryDequeueTerrain(out var done))
            {
                var key = (done.Block.BlockX, done.Block.BlockY);
                if (!desiredTerrainTargets.TryGetValue(key, out var target) || target.LodDiv != done.LodDiv || target.Stitch != done.Stitch)
                    continue;

                var uploaded = UploadBlock(done.Block, done.LodDiv, done.Stitch);
                if (terrainBlocks.TryGetValue(key, out var old))
                {
                    gl.DeleteVertexArray(old.Vao);
                    gl.DeleteBuffer(old.Vbo);
                }
                terrainBlocks[key] = uploaded;
                terrainChanged = true;

                var cache = uploaded.Coarse ? coarseCache : fullCache;
                if (cache != null)
                {
                    missingSurfacesScratch.Clear();
                    if (!cache.TouchOrCollectMissing(uploaded.Surfaces, missingSurfacesScratch))
                    {
                        var distSq = (uploaded.BlockX - streamedBlockX) * (uploaded.BlockX - streamedBlockX)
                            + (uploaded.BlockY - streamedBlockY) * (uploaded.BlockY - streamedBlockY);
                        var priority = uploaded.Coarse ? 200 + distSq : 20 + distSq;
                        for (var i = 0; i < missingSurfacesScratch.Count; i++)
                            worldStreamer.EnqueueSurface(uploaded.Coarse, missingSurfacesScratch[i], cache.Size, priority);
                    }
                }
            }

            if (fullCache != null || coarseCache != null)
            {
                gl.ActiveTexture(TextureUnit.Texture0);
                // Reserve part of the frame budget for completed object/building blocks so surfaces never starve building uploads.
                var surfaceBudgetMs = worldStreamer.HasCompletedObjects ? budgetMs * 0.65 : budgetMs;
                while (sw.Elapsed.TotalMilliseconds < surfaceBudgetMs && worldStreamer.TryDequeueSurface(out var prepared))
                {
                    var cache = prepared.Coarse ? coarseCache : fullCache;
                    if (cache == null)
                    {
                        prepared.ReturnToPool();
                        continue;
                    }

                    if (cache.UploadPrepared(prepared))
                        surfaceUploaded = true;
                    else if (!prepared.Coarse && inPortalSpace)
                        prewarmStalled = true;
                }

                if (surfaceUploaded)
                {
                    fullCache?.Flush();
                    coarseCache?.Flush();
                }
            }

            if (options.Objects && objectLayer != null)
            {
                var uploadedObjects = 0;
                while ((uploadedObjects == 0 || sw.Elapsed.TotalMilliseconds < budgetMs) && worldStreamer.TryDequeueObjectBlock(out var payload))
                {
                    var key = (payload.BlockX, payload.BlockY);
                    if (!desiredObjectTargets.Contains(key))
                        continue;

                    ApplyBuiltObjectBlock(payload, deferRebuild: true, ref staticAnimChanged);
                    objectChanged = true;
                    uploadedObjects++;
                }
            }

            // Evict blocks outside the +1 hysteresis ring only after draining new uploads so moving across a landblock boundary never leaves a gap.
            if (streamedBlockX != int.MinValue)
            {
                var terrainKeepRadius = Math.Max(0, options.Radius) + HysteresisRing;
                staleBlockKeysScratch.Clear();
                foreach (var key in terrainBlocks.Keys)
                    if (Math.Max(Math.Abs(key.X - streamedBlockX), Math.Abs(key.Y - streamedBlockY)) > terrainKeepRadius)
                        staleBlockKeysScratch.Add(key);

                for (var i = 0; i < staleBlockKeysScratch.Count; i++)
                {
                    var key = staleBlockKeysScratch[i];
                    var old = terrainBlocks[key];
                    gl.DeleteVertexArray(old.Vao);
                    gl.DeleteBuffer(old.Vbo);
                    terrainBlocks.Remove(key);
                    terrainChanged = true;
                }

                if (objectLayer != null && objectBlocks.Count > 0)
                {
                    var objKeepRadius = Math.Max(0, options.ObjectRadius) + HysteresisRing;
                    staleBlockKeysScratch.Clear();
                    foreach (var key in objectBlocks.Keys)
                        if (Math.Max(Math.Abs(key.X - streamedBlockX), Math.Abs(key.Y - streamedBlockY)) > objKeepRadius)
                            staleBlockKeysScratch.Add(key);

                    for (var i = 0; i < staleBlockKeysScratch.Count; i++)
                    {
                        var key = staleBlockKeysScratch[i];
                        objectLayer.RemoveBlockObjects(key.X, key.Y, deferRebuild: true);
                        objectLayer.RemoveBlockBuildings(key.X, key.Y);
                        objectBlocks.Remove(key);
                        blockBuildingScenes.Remove(key);
                        if (blockAnimated.Remove(key))
                            staticAnimChanged = true;
                        blockScripts.Remove(key);
                        objectChanged = true;
                    }
                }
            }

            if (terrainChanged)
                RebuildVisibleTerrainBlockList();
            if (objectChanged)
            {
                objectLayer?.CommitBlockChanges();
                objectBuilder?.TrimCaches();
                ACE.DatLoader.DatManager.CellDat?.TrimFileCache(2048);
            }
            if (staticAnimChanged)
                SyncStaticAnimatedObjects();

            if (inPortalSpace && objectLayer != null)
            {
                var remaining = Math.Max(0.5, budgetMs - sw.Elapsed.TotalMilliseconds);
                objectLayer.PrewarmAnimatedObjects(remaining);
            }
        }

        private void EnqueueMissingPortalSurfaces()
        {
            if (fullCache == null || coarseCache == null || blocks.Count == 0)
                return;

            var prewarmOrigin = followCamera != null && followCamera.ViewerCellId != 0
                ? RenderOrigin.FromCell(followCamera.ViewerCellId, followCamera.LocalPosition)
                : RenderOrigin.FromWorld(position);
            PopulateSortedBlocks(prewarmOrigin);

            for (var i = 0; i < sortedBlocks.Count; i++)
            {
                var block = sortedBlocks[i];
                var cache = block.Coarse ? coarseCache : fullCache;
                missingSurfacesScratch.Clear();
                if (!cache.TouchOrCollectMissing(block.Surfaces, missingSurfacesScratch))
                {
                    var priority = (block.Coarse ? 200 : 20) + i;
                    for (var j = 0; j < missingSurfacesScratch.Count; j++)
                        worldStreamer.EnqueueSurface(block.Coarse, missingSurfacesScratch[j], cache.Size, priority);
                }
            }
        }

        internal void UpdateSky(int dayGroup, float timeOfDay, float? lightingTimeOfDay = null)
        {
            options.SkyGroup = dayGroup;
            options.SkyTime = timeOfDay;
            if (ACE.DatLoader.DatManager.PortalDat?.RegionDesc == null)
                return;

            options.Sky = SkyState.Get(ACE.DatLoader.DatManager.PortalDat.RegionDesc, dayGroup, timeOfDay, options.Sky, lightingTimeOfDay);
            if (!indoorOnly && (!options.Sky.FogEnabled || options.Sky.FogEnd > 0f))
                retainedIndoorFog = options.Sky;
            if (worldInitialized && objectLayer != null && !indoorOnly && options.SkyObjects)
                RebuildSkyObjects(dayGroup, timeOfDay);
            UpdateClearColor();
        }

        internal void SetWeatherEnabled(bool enabled)
        {
            if (options.Weather == enabled)
                return;

            options.Weather = enabled;
            if (worldInitialized && objectLayer != null && !indoorOnly && options.SkyObjects && options.SkyGroup.HasValue)
                RebuildSkyObjects(options.SkyGroup.Value, options.SkyTime);
        }

        private void RebuildSkyObjects(int dayGroup, float timeOfDay)
        {
            if (ACE.DatLoader.DatManager.PortalDat?.RegionDesc == null)
            {
                weatherScripts.Clear();
                objectLayer.ClearSky();
                return;
            }

            var activePieces = new List<SkyPiece>();
            var pieceIndex = -1;
            foreach (var piece in SkyBuilder.Get(ACE.DatLoader.DatManager.PortalDat.RegionDesc, dayGroup, timeOfDay))
            {
                if (piece.IsWeather && !options.Weather)
                    continue;

                pieceIndex++;
                if (options.SkyOnly != null && !options.SkyOnly.Contains(pieceIndex))
                    continue;

                activePieces.Add(piece);
            }

            SyncWeatherScripts(activePieces);

            if (objectLayer.TryUpdateSkyPieces(activePieces))
                return;

            objectLayer.ClearSky();
            foreach (var piece in activePieces)
            {
                if (options.Verbose)
                    Console.WriteLine($"sky piece {piece.ModelId:X8} rot {piece.Rotation} transparent {piece.Transparent} luminosity {piece.Luminosity} maxbright {piece.MaxBright} after {piece.After} tex {piece.TexVelocity}");
                objectLayer.BeginSkyPiece(piece.ModelId);
                foreach (var draw in objectBuilder.BuildModel(piece.ModelId))
                {
                    if (options.Verbose)
                        Console.WriteLine("    " + draw.Surface.Description + " verts " + draw.VertexCount);
                    objectLayer.AddSky(draw, piece);
                }
                objectLayer.EndSkyPiece();
            }
        }

        private void SyncWeatherScripts(List<SkyPiece> activePieces)
        {
            if (!options.Weather)
            {
                weatherScripts.Clear();
                return;
            }

            var next = new List<(PhysicsScriptRunner Runner, SkyPiece Piece)>();
            for (var i = 0; i < activePieces.Count; i++)
            {
                var piece = activePieces[i];
                if (piece.DefaultScriptId == 0)
                    continue;

                var existingIdx = weatherScripts.FindIndex(w => w.Piece.ModelId == piece.ModelId && w.Piece.DefaultScriptId == piece.DefaultScriptId);
                if (existingIdx >= 0)
                {
                    var runner = weatherScripts[existingIdx].Runner;
                    weatherScripts.RemoveAt(existingIdx);
                    next.Add((runner, piece));
                    continue;
                }

                var created = new PhysicsScriptRunner();
                if (!created.QueueScript(piece.DefaultScriptId))
                    continue;

                var anchor = ResolveWeatherAnchorOrigin(piece);
                created.Update(0.016, anchor, piece.Rotation, indoor: false, cellId: 0u, ResolveWeatherPartPose(anchor, piece));
                next.Add((created, piece));
            }

            weatherScripts.Clear();
            weatherScripts.AddRange(next);
        }

        private Vector3 ResolveWeatherAnchorOrigin(SkyPiece piece)
        {
            var eye = followCamera != null ? followCamera.Position : position;
            return new Vector3(eye.X, eye.Y, piece.DropWeather ? -120f : eye.Z);
        }

        private static Func<int, (Vector3 Origin, Quaternion Orientation)?> ResolveWeatherPartPose(Vector3 anchorOrigin, SkyPiece piece)
        {
            var poses = piece.LocalPartPoses;
            if (poses == null || poses.Length == 0)
                return null;

            var rot = piece.Rotation;
            return partIndex =>
            {
                if (partIndex < 0 || partIndex >= poses.Length)
                    return null;
                var local = poses[partIndex];
                return (Vector3.Transform(local.Origin, rot) + anchorOrigin, Quaternion.Concatenate(local.Orientation, rot));
            };
        }

        internal void PlaySoundWave(uint waveId, float volume, Vector3? pos)
        {
            if (audioBackend == null)
                return;

            audioBackend.PlayWave(waveId, volume, pos);
        }

        internal int PlayUiWaveHandle(uint waveId, float volume) =>
            audioBackend?.PlayWaveWithHandle(waveId, volume, null, AudioCategory.Interface) ?? -1;

        internal void StopAudioVoice(int voiceHandle)
        {
            if (voiceHandle >= 0)
                audioBackend?.StopVoice(voiceHandle);
        }

        internal void PlaySoundEvent(uint soundTableId, Sound soundType, Vector3? pos, float volume) =>
            audioTriggers?.PlaySoundEvent(soundTableId, soundType, pos, volume);

        internal void PlaySoundTable(uint soundTableId, Sound soundType, Vector3? pos)
        {
            if (audioTriggers == null)
                return;

            if (pos is Vector3 p)
                audioTriggers.PlaySoundTableAt(soundTableId, soundType, p);
            else
                audioTriggers.PlayUiMediaSound(soundTableId, (uint)soundType);
        }

        internal void PlayPortalEnter() => audioTriggers?.PlayPortalEnter();

        internal void PlayPortalExit() => audioTriggers?.PlayPortalExit();

        internal void PlayEnvironSound(int environId) => audioTriggers?.PlayEnvironSound(environId);

        internal void PlayFootstep(uint soundTableId, Vector3 pos) =>
            audioTriggers?.PlayFootstep(soundTableId, pos);

        internal void PlayCombatSwing(uint soundTableId, Sound attackSound, Vector3 pos) =>
            audioTriggers?.PlayCombatSwing(soundTableId, attackSound, pos);

        internal void UpdateAmbientAudio(uint cellId, Vector3 listenerPos, double dt) =>
            ambientScheduler?.UpdateForPosition(cellId, listenerPos, dt, seenOutside: viewerIndoorScene?.RootSeenOutside ?? false);

        internal void StopAmbientAudio() =>
            ambientScheduler?.Reset();

        internal void ApplyPreferences(ClientPreferencesStore prefs)
        {
            if (prefs == null)
                return;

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
            options.LandscapeDetail = prefs.LandscapeDetailTextures && (options.Features?.LandscapeDetailTextures ?? false);
            hasDetail = options.LandscapeDetail && detailTexture != 0;
            options.BuildingDetail = prefs.BuildingDetailTextures;
            if (objectLayer != null)
                objectLayer.BuildingDetailEnabled = options.BuildingDetail;
            cameraStiffness = prefs.CameraStiffness;
            cameraAdjustmentSpeed = prefs.CameraAdjustmentSpeed;
            alignCameraToSlope = prefs.AlignCameraToSlope;
            mouseLookSensitivity = prefs.MouseLookSensitivity;
            invertMouseY = prefs.InvertMouseY;
            turnWithTheMouse = prefs.TurnWithTheMouse;
            if (followCamera != null)
            {
                followCamera.Stiffness = cameraStiffness;
                followCamera.AdjustmentSpeed = cameraAdjustmentSpeed;
                followCamera.AlignToSlope = alignCameraToSlope;
            }
            runByDefault = prefs.RunByDefault;
            if (options.Hud != null)
            {
                options.Hud.ShowTooltips = prefs.ShowTooltips;
                options.Hud.DefaultTooltipDelay = prefs.TooltipDelay;
            }
        }

        internal void SpawnScript(uint scriptId, Func<Vector3> getOrigin, Func<Quaternion> getOrientation, bool indoor, Func<uint> getCellId = null, uint soundTableId = 0)
        {
            var runner = new PhysicsScriptRunner();
            if (!runner.QueueScript(scriptId))
                return;

            AttachScriptRunner(runner, getOrigin, getOrientation, indoor, getCellId, soundTableId);
        }

        internal void SpawnScriptFromTable(uint scriptTableId, PlayScript scriptType, float modIntensity, Func<Vector3> getOrigin, Func<Quaternion> getOrientation, bool indoor, Func<uint> getCellId = null, uint soundTableId = 0)
        {
            var runner = new PhysicsScriptRunner();
            if (!runner.QueueFromTable(scriptTableId, scriptType, modIntensity))
                return;

            AttachScriptRunner(runner, getOrigin, getOrientation, indoor, getCellId, soundTableId);
        }

        private void AttachScriptRunner(PhysicsScriptRunner runner, Func<Vector3> getOrigin, Func<Quaternion> getOrientation, bool indoor, Func<uint> getCellId, uint soundTableId)
        {
            if (audioTriggers != null)
            {
                runner.SoundTriggered = (waveId, vol) => audioTriggers.PlayWaveAt(waveId, vol, getOrigin());
                if (soundTableId != 0)
                    runner.SoundTableTriggered = st => audioTriggers.PlaySoundTableAt(soundTableId, st, getOrigin());
            }
            options.ScriptRunners.Add((runner, getOrigin, getOrientation, indoor, getCellId));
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

        private float GetVerticalFovRadians(float aspect)
        {
            if (options.FovDegrees.HasValue)
                return Math.Clamp(options.FovDegrees.Value, 10f, 179f) * MathF.PI / 180f;

            // Retail SmartBox::RenderNormalMode (0x453B40): vfov = clamp(gameFov / (aspect - 0.1), 10 deg, 179 deg).
            var denom = MathF.Max(0.25f, aspect - 0.1f);
            var deg = Math.Clamp(options.GameFovDegrees / denom, 10f, 179f);
            return deg * MathF.PI / 180f;
        }

        internal (Vector3 Origin, Vector3 Direction) ScreenPointToWorldRay(float fbX, float fbY)
        {
            var (vpW, vpH) = ViewportSize;
            var w = Math.Max(1f, vpW);
            var h = Math.Max(1f, vpH);
            var clampedX = Math.Clamp(fbX, 0f, w - 1f);
            var clampedY = Math.Clamp(fbY, 0f, h - 1f);
            var ndcX = 2f * clampedX / w - 1f;
            var ndcY = 1f - 2f * clampedY / h;

            var aspect = w / h;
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
            blocks.Clear();
            objectLayer?.Dispose();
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

        private void SetCursorLocked(IMouse mouse, bool locked)
        {
            if (mouse?.Cursor == null)
                return;

            try
            {
                mouse.Cursor.CursorMode = locked ? CursorMode.Raw : CursorMode.Normal;
            }
            catch
            {
                try
                {
                    mouse.Cursor.CursorMode = locked ? CursorMode.Disabled : CursorMode.Normal;
                }
                catch
                {
                    // Ignore platforms that do not expose cursor locking.
                }
            }
        }

        private void EndMouseLook()
        {
            mouseTurnSpeed = 0f;
            if (lookMouse != null)
            {
                SetCursorLocked(lookMouse, false);
                lookMouse = null;
            }
        }

        private void OnMouseMove(IMouse mouse, Vector2 point)
        {
            var (mx, my) = ToFramebufferPoint(point);
            if (options.Hud != null)
            {
                var kb = input != null && input.Keyboards.Count > 0 ? input.Keyboards[0] : null;
                options.Hud.ShiftHeld = kb != null && (kb.IsKeyPressed(Key.ShiftLeft) || kb.IsKeyPressed(Key.ShiftRight));
            }
            ActiveScreen?.HandleMouseMove(mx, my);

            if (rightMouseDown && !rightDragActive && Vector2.DistanceSquared(point, rightPressPos) >= 16f)
            {
                rightDragActive = true;
                SetCursorLocked(mouse, true);
                lastMouse = point;
                return;
            }

            var isLooking = rightDragActive || middleMouseDown;
            if (isLooking)
            {
                var dx = point.X - lastMouse.X;
                var dy = point.Y - lastMouse.Y;
                var sensScale = Math.Clamp(mouseLookSensitivity / 0.55f, 0.05f, 4f);
                var pitchDelta = (invertMouseY ? dy : -dy) * 0.004f * sensScale;
                if (followCamera != null && options.PlayerBody != null)
                {
                    followCamera.AdjustPitch(pitchDelta);
                    if (turnWithTheMouse)
                    {
                        if (MathF.Abs(dx) > 0.25f)
                        {
                            mouseTurnSpeed = Math.Clamp(dx * 0.06f * sensScale, -1.5f, 1.5f);
                            lastMouseTurnTime = elapsedSeconds;
                        }
                    }
                    else
                    {
                        followCamera.YawOffset -= dx * 0.004f * sensScale;
                        mouseTurnSpeed = 0f;
                    }
                }
                else if (followCamera != null)
                {
                    followCamera.YawOffset -= dx * 0.004f * sensScale;
                    followCamera.AdjustPitch(pitchDelta);
                }
                else
                {
                    yaw -= dx * 0.004f * sensScale;
                    pitch = Math.Clamp(pitch + pitchDelta, -1.55f, 1.55f);
                }
            }
            if (leftMouseDown && leftWorldDragPending && !isLooking && Vector2.DistanceSquared(point, leftPressPos) >= 16f)
            {
                leftWorldDragPending = false;
                var (pressX, pressY) = ToFramebufferPoint(leftPressPos);
                var (rayOrigin, rayDir) = ScreenPointToWorldRay(pressX, pressY);
                options.OnWorldDragStart?.Invoke(rayOrigin, rayDir, mx, my);
            }

            if (!isLooking && !options.SkipWorldRender && options.OnWorldHover != null && elapsedSeconds - lastWorldHoverPickTime >= 0.05)
            {
                lastWorldHoverPickTime = elapsedSeconds;
                if (ActiveScreen == null || !ActiveScreen.ContainsPoint(mx, my))
                {
                    var (rayOrigin, rayDir) = ScreenPointToWorldRay(mx, my);
                    options.OnWorldHover(rayOrigin, rayDir);
                }
                else if (options.Hud != null)
                    options.Hud.WorldHoverTooltip = null;
            }
            lastMouse = point;
        }

        private Vector3 Forward => followCamera != null ? followCamera.Forward
            : options.Orientation is Quaternion orientation ? Vector3.Transform(Vector3.UnitY, orientation)
            : new Vector3(MathF.Cos(pitch) * -MathF.Sin(yaw), MathF.Cos(pitch) * MathF.Cos(yaw), MathF.Sin(pitch));

        private Vector3 Up => followCamera != null ? followCamera.Up
            : options.Orientation is Quaternion orientation ? Vector3.Transform(Vector3.UnitZ, orientation)
            : Vector3.UnitZ;

        private void OnUpdate(double deltaTime)
        {
            var updAlloc0 = GC.GetAllocatedBytesForCurrentThread();
            var updTick0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                OnUpdateCore(deltaTime);
            }
            finally
            {
                lastUpdateMs = (System.Diagnostics.Stopwatch.GetTimestamp() - updTick0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                lastUpdateAllocBytes = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - updAlloc0);
            }
        }

        private void OnUpdateCore(double deltaTime)
        {
            // Compensate for Windows Fixed/Resizable border-switch framebuffer size lag so client area matches targetSize.
            if (pendingClientSize.HasValue && pendingResizeRetries < 6 && !options.HeadlessWindow && window != null)
            {
                var target = pendingClientSize.Value;
                var fb = window.FramebufferSize;
                if (fb.X > 0 && fb.Y > 0)
                {
                    if (fb.X == target.X && fb.Y == target.Y)
                        pendingClientSize = null;
                    else
                    {
                        pendingResizeRetries++;
                        window.Size = new Vector2D<int>(window.Size.X + (target.X - fb.X), window.Size.Y + (target.Y - fb.Y));
                    }
                }
            }

            elapsedSeconds += deltaTime;
            var keyboard = input != null && input.Keyboards.Count > 0 ? input.Keyboards[0] : null;
            var chatFocused = options.Hud != null && (options.Hud.AnyTextInputFocused || options.Hud.HasActiveConfirmation);

            if (options.OnHostPlayerInput != null && !options.SkipWorldRender && keyboard != null)
            {
                var hasFocus = !chatFocused && windowFocused && !inPortalSpace;
                if (!hasFocus)
                    mouseTurnSpeed = 0f;
                else if (elapsedSeconds - lastMouseTurnTime > 0.2)
                    mouseTurnSpeed = 0f;

                var jumpHeld = hasFocus && IsActionHeld(keyboard, "Jump", Key.Space);
                if (jumpHeld && !wasJumpHeld)
                    jumpChargeStartTime = elapsedSeconds;
                wasJumpHeld = jumpHeld;
                if (options.Hud != null)
                {
                    var jumpState = options.OnQueryJumpState?.Invoke();
                    var showJump = jumpHeld && !cancelJumpPending && (jumpState == null || jumpState.Value.Visible);
                    var chargeSecs = jumpState != null && jumpState.Value.ChargeSeconds > 0.0 ? jumpState.Value.ChargeSeconds : 1.0;
                    if (showJump)
                        options.Hud.SetJumpPowerBar(true, Math.Clamp((float)((elapsedSeconds - jumpChargeStartTime) / chargeSecs), 0f, 1f));
                    else
                        options.Hud.SetJumpPowerBar(false, 0f);
                }

                options.OnHostPlayerInput(new HostPlayerInput
                {
                    HasKeyboardFocus = hasFocus,
                    WalkForward = hasFocus && IsActionHeld(keyboard, "MoveForward", Key.W, Key.Up),
                    WalkBackwards = hasFocus && IsActionHeld(keyboard, "MoveBackward", Key.S, Key.Down),
                    TurnLeft = hasFocus && IsActionHeld(keyboard, "TurnLeft", Key.A, Key.Left),
                    TurnRight = hasFocus && IsActionHeld(keyboard, "TurnRight", Key.D, Key.Right),
                    SideStepLeft = hasFocus && IsActionHeld(keyboard, "SidestepLeft", Key.Z),
                    SideStepRight = hasFocus && IsActionHeld(keyboard, "SidestepRight", Key.C),
                    HoldRun = hasFocus && IsActionHeld(keyboard, "ToggleRun", Key.ShiftLeft, Key.ShiftRight),
                    HoldSidestep = hasFocus && (keyboard.IsKeyPressed(Key.AltLeft) || keyboard.IsKeyPressed(Key.AltRight)),
                    ToggleAutoRunPressed = hasFocus && toggleAutoRunPending,
                    JumpHeld = jumpHeld,
                    CancelJumpPressed = cancelJumpPending,
                    MouseLookActive = hasFocus && (rightDragActive || middleMouseDown),
                    MouseLeftDown = hasFocus && leftMouseDown,
                    MouseTurnSpeed = hasFocus && (rightDragActive || middleMouseDown) ? mouseTurnSpeed : 0f
                });
                toggleAutoRunPending = false;
                cancelJumpPending = false;
            }

            options.OnHostUpdate?.Invoke(deltaTime, hostContext);
            if (ActiveScreen is CharGenController activeCharGen)
                activeCharGen.Update(deltaTime);
            audioBackend?.SetListener(position, Forward, Up);
            if (inPortalSpace)
                portalTunnel?.Update(deltaTime);
            if (characterPreview.Visible)
            {
                previewCharacter?.Update(deltaTime);
                previewBackground?.Update(deltaTime);
            }
            objectLayer?.Update((float)deltaTime);
            foreach (var animated in options.AnimatedObjects)
                animated.Update(deltaTime);
            for (var i = 0; i < combinedStaticAnimated.Count; i++)
                combinedStaticAnimated[i].Update(deltaTime);
            foreach (var list in blockScripts.Values)
                foreach (var (runner, placement) in list)
                    runner.Update(deltaTime, placement.Origin, placement.Orientation, placement.Indoor, placement.CellId, ResolveStaticPartPose(placement));
            foreach (var (runner, placement) in indoorScripts)
                runner.Update(deltaTime, placement.Origin, placement.Orientation, placement.Indoor, placement.CellId, ResolveStaticPartPose(placement));
            if (options.Weather && viewerIndoorScene == null && !inPortalSpace)
            {
                for (var i = 0; i < weatherScripts.Count; i++)
                {
                    var (runner, piece) = weatherScripts[i];
                    var anchor = ResolveWeatherAnchorOrigin(piece);
                    runner.Update(deltaTime, anchor, piece.Rotation, indoor: false, cellId: 0u, ResolveWeatherPartPose(anchor, piece));
                }
            }
            for (var i = options.ScriptRunners.Count - 1; i >= 0; i--)
            {
                var (runner, getOrigin, getRot, indoor, getCellId) = options.ScriptRunners[i];
                var cellId = getCellId != null ? getCellId() : 0u;
                var isIndoor = cellId != 0 ? DatWorldCollision.IsIndoor(cellId) : indoor;
                runner.Update(deltaTime, getOrigin(), getRot(), isIndoor, cellId);
                if (options.OnHostUpdate != null && !runner.IsActive)
                    options.ScriptRunners.RemoveAt(i);
            }
            if (keyboard == null || options.SkipWorldRender)
                return;

            if (options.PlayerBody != null && playerController != null && followCamera != null)
            {
                if (options.OnHostPlayerInput != null)
                {
                    if (!chatFocused && windowFocused)
                        ApplyCameraNumpadControls(keyboard, (float)deltaTime);

                    if (options.PlayerVisual != null)
                        options.PlayerVisual.SetCellPose(options.PlayerBody.CellId, options.PlayerBody.Origin, options.PlayerBody.Orientation);

                    followCamera.CustomViewerSweep = options.OnViewerSweep;
                    followCamera.LocalViewerSweep = options.OnLocalViewerSweep;
                    followCamera.Update(options.PlayerBody, worldCollision, (float)deltaTime);
                    var streamCell = followCamera.ViewerCellId != 0 ? followCamera.ViewerCellId : options.PlayerBody.CellId;
                    if (options.EnableDynamicStreaming || options.OnHostUpdate != null)
                        StreamWorldAround(streamCell, followCamera.Position);

                    if (options.PlayerVisual != null)
                    {
                        options.PlayerVisual.NoDraw = followCamera.HideLocalRig;
                        options.PlayerVisual.LocalFadeAlpha = followCamera.LocalRigAlpha;
                    }
                    position = followCamera.Position;
                    return;
                }

                MovementInput moveInput;
                if (chatFocused || !windowFocused)
                {
                    moveInput = default;
                    mouseTurnSpeed = 0f;
                }
                else
                {
                    var alt = keyboard.IsKeyPressed(Key.AltLeft) || keyboard.IsKeyPressed(Key.AltRight);
                    var fwdPos = keyboard.IsKeyPressed(Key.W) || keyboard.IsKeyPressed(Key.Up);
                    var fwdNeg = keyboard.IsKeyPressed(Key.S) || keyboard.IsKeyPressed(Key.Down) || keyboard.IsKeyPressed(Key.X);
                    var strafeLeft = keyboard.IsKeyPressed(Key.Z) || (alt && (keyboard.IsKeyPressed(Key.A) || keyboard.IsKeyPressed(Key.Left)));
                    var strafeRight = keyboard.IsKeyPressed(Key.C) || (alt && (keyboard.IsKeyPressed(Key.D) || keyboard.IsKeyPressed(Key.Right)));
                    var turnLeft = !alt && (keyboard.IsKeyPressed(Key.A) || keyboard.IsKeyPressed(Key.Left));
                    var turnRight = !alt && (keyboard.IsKeyPressed(Key.D) || keyboard.IsKeyPressed(Key.Right));

                    if (fwdPos || fwdNeg)
                        autoRun = false;

                    var fwdAxis = ResolveAxis(fwdPos, fwdNeg, ref wasFwdPos, ref wasFwdNeg, ref lastFwdDir);
                    if (fwdAxis == 0 && autoRun)
                        fwdAxis = 1;
                    var strafeAxis = ResolveAxis(strafeRight, strafeLeft, ref wasStrafePos, ref wasStrafeNeg, ref lastStrafeDir);
                    var turnAxis = ResolveAxis(turnRight, turnLeft, ref wasTurnPos, ref wasTurnNeg, ref lastTurnDir);

                    var shift = keyboard.IsKeyPressed(Key.ShiftLeft) || keyboard.IsKeyPressed(Key.ShiftRight);
                    var run = runByDefault ^ shift;

                    ApplyCameraNumpadControls(keyboard, (float)deltaTime);

                    if (elapsedSeconds - lastMouseTurnTime > 0.2)
                        mouseTurnSpeed = 0f;

                    moveInput = new MovementInput
                    {
                        Forward = fwdAxis,
                        Strafe = strafeAxis,
                        Turn = turnAxis,
                        Run = run,
                        JumpHeld = keyboard.IsKeyPressed(Key.Space),
                        CancelJump = cancelJumpPending,
                        MouseTurnSpeed = (rightDragActive || middleMouseDown) ? mouseTurnSpeed : 0f
                    };
                    cancelJumpPending = false;
                }

                var sync = playerController.Update(options.PlayerBody, worldCollision, moveInput, (float)deltaTime, elapsedSeconds);
                options.OnMovementSync?.Invoke(sync, options.PlayerBody);
                if (options.PlayerVisual != null)
                {
                    options.PlayerVisual.SetCellPose(options.PlayerBody.CellId, options.PlayerBody.Origin, options.PlayerBody.Orientation);
                    var groundedChanged = options.PlayerBody.OnWalkable != offlineWasGrounded;
                    offlineWasGrounded = options.PlayerBody.OnWalkable;
                    if ((sync.SendMoveToState || groundedChanged) && options.PlayerVisual.Motion != null)
                    {
                        var forwardCmd = options.PlayerBody.OnWalkable ? sync.ForwardCommand : MotionCommand.Falling;
                        var forwardSpeed = options.PlayerBody.OnWalkable ? sync.ForwardSpeed : 1f;
                        options.PlayerVisual.Motion.ApplyInterpretedState(sync.Stance, forwardCmd, forwardSpeed, sync.SidestepCommand, sync.SidestepSpeed, sync.TurnCommand, sync.TurnSpeed);
                    }
                }

                followCamera.Update(options.PlayerBody, worldCollision, (float)deltaTime);
                var offlineStreamCell = followCamera.ViewerCellId != 0 ? followCamera.ViewerCellId : options.PlayerBody.CellId;
                if (options.EnableDynamicStreaming || options.OnHostUpdate != null)
                    StreamWorldAround(offlineStreamCell, followCamera.Position);

                if (options.PlayerVisual != null)
                {
                    options.PlayerVisual.NoDraw = followCamera.HideLocalRig;
                    options.PlayerVisual.LocalFadeAlpha = followCamera.LocalRigAlpha;
                }
                position = followCamera.Position;
                return;
            }

            if (chatFocused)
                return;

            var forward = Forward;
            var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitZ));
            var speed = (keyboard.IsKeyPressed(Key.ShiftLeft) ? 400f : 60f) * (float)deltaTime;

            if (keyboard.IsKeyPressed(Key.W))
                position += forward * speed;
            if (keyboard.IsKeyPressed(Key.S))
                position -= forward * speed;
            if (keyboard.IsKeyPressed(Key.D))
                position += right * speed;
            if (keyboard.IsKeyPressed(Key.A))
                position -= right * speed;
            if (keyboard.IsKeyPressed(Key.E))
                position += Vector3.UnitZ * speed;
            if (keyboard.IsKeyPressed(Key.Q))
                position -= Vector3.UnitZ * speed;
        }

        private void ApplyCameraNumpadControls(IKeyboard keyboard, float dt)
        {
            if (followCamera == null)
                return;

            var camRate = (followCamera.AdjustmentSpeed / 40f) * dt;
            if (IsActionHeld(keyboard, "CameraLeft", Key.Keypad4))
                followCamera.YawOffset += 1.6f * camRate;
            if (IsActionHeld(keyboard, "CameraRight", Key.Keypad6))
                followCamera.YawOffset -= 1.6f * camRate;
            if (IsActionHeld(keyboard, "CameraUp", Key.Keypad8))
                followCamera.AdjustPitch(-1.2f * camRate);
            if (IsActionHeld(keyboard, "CameraDown", Key.Keypad2))
                followCamera.AdjustPitch(1.2f * camRate);
            if (IsActionHeld(keyboard, "CameraZoomOut", Key.KeypadSubtract))
                followCamera.ZoomStep(-6f * camRate);
            if (IsActionHeld(keyboard, "CameraZoomIn", Key.KeypadAdd))
                followCamera.ZoomStep(6f * camRate);
        }

        private static int ResolveAxis(bool pos, bool neg, ref bool wasPos, ref bool wasNeg, ref int lastDir)
        {
            if (pos && !wasPos)
                lastDir = 1;
            if (neg && !wasNeg)
                lastDir = -1;
            wasPos = pos;
            wasNeg = neg;

            if (pos && neg)
                return lastDir;
            if (pos)
                return 1;
            if (neg)
                return -1;
            return 0;
        }

        private void EnsureOffscreenBuffer(int width, int height)
        {
            width = Math.Max(1, width);
            height = Math.Max(1, height);
            if (screenshotBuffer != 0 && offscreenWidth == width && offscreenHeight == height)
                return;

            if (screenshotBuffer == 0)
            {
                screenshotBuffer = gl.GenFramebuffer();
                screenshotColorBuffer = gl.GenRenderbuffer();
                screenshotDepthBuffer = gl.GenRenderbuffer();
            }

            gl.BindFramebuffer(FramebufferTarget.Framebuffer, screenshotBuffer);
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, screenshotColorBuffer);
            gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.Rgba8, (uint)width, (uint)height);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, RenderbufferTarget.Renderbuffer, screenshotColorBuffer);
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, screenshotDepthBuffer);
            gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.Depth24Stencil8, (uint)width, (uint)height);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment, RenderbufferTarget.Renderbuffer, screenshotDepthBuffer);
            if (gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
                throw new InvalidOperationException("The offscreen framebuffer is incomplete.");

            offscreenWidth = width;
            offscreenHeight = height;
        }

        internal bool DispatchRightClick(int x, int y)
        {
            if (options.Hud != null && ActiveScreen == options.Hud && (options.Hud.IsUseTargetMode || options.Hud.IsDraggingItem || options.Hud.ContainsPoint(x, y)))
            {
                options.Hud.HandleRightClick(x, y);
                return true;
            }
            if (ActiveScreen != null && ActiveScreen.ContainsPoint(x, y))
                return false;

            if (!options.SkipWorldRender && options.OnWorldClick != null)
            {
                var (rayOrigin, rayDir) = ScreenPointToWorldRay(x, y);
                options.OnWorldClick(rayOrigin, rayDir, WorldClickKind.RightExamine);
                return true;
            }
            return false;
        }

        internal bool DispatchSpecialKey(string keyName)
        {
            if (string.IsNullOrEmpty(keyName))
                return false;

            Key? parsed = keyName.ToLowerInvariant() switch
            {
                "enter" or "return" => Key.Enter,
                "escape" or "esc" => Key.Escape,
                "backspace" or "bs" => Key.Backspace,
                "delete" or "del" => Key.Delete,
                "tab" => Key.Tab,
                "space" => Key.Space,
                "up" => Key.Up,
                "down" => Key.Down,
                "left" => Key.Left,
                "right" => Key.Right,
                "home" => Key.Home,
                "end" => Key.End,
                "tilde" or "grave" or "combat" => Key.GraveAccent,
                "0" => Key.Number0,
                "1" => Key.Number1,
                "2" => Key.Number2,
                "3" => Key.Number3,
                "4" => Key.Number4,
                "5" => Key.Number5,
                "6" => Key.Number6,
                "7" => Key.Number7,
                "8" => Key.Number8,
                "9" => Key.Number9,
                _ => Enum.TryParse<Key>(keyName, ignoreCase: true, out var k) ? k : (Key?)null
            };
            if (!parsed.HasValue)
                return false;

            OnKeyDown(parsed.Value);
            OnKeyUp(parsed.Value);
            return true;
        }

        private void OnRender(double deltaTime)
        {
            var freqMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            var renderTick0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var renderAlloc0 = GC.GetAllocatedBytesForCurrentThread();
            double tStream = 0, tSky = 0, tTerrain = 0, tOutStatic = 0, tBuildings = 0, tAnim = 0, tTranslucent = 0, tIndoor = 0, tUi = 0;
            lastTerrainDrawCalls = 0;
            objectLayer?.ResetFrameDrawCalls();

            var size = UseOffscreenBuffer ? new Silk.NET.Maths.Vector2D<int>(offscreenWidth, offscreenHeight) : window.FramebufferSize;
            renderFrameCount++;
            gl.Viewport(0, 0, (uint)size.X, (uint)size.Y);
            gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit | ClearBufferMask.StencilBufferBit);

            if (!options.SkipWorldRender)
            {
                var p0 = System.Diagnostics.Stopwatch.GetTimestamp();
                DrainStreamingUploads(inPortalSpace ? PortalUploadBudgetMs : InWorldUploadBudgetMs);
                tStream = (System.Diagnostics.Stopwatch.GetTimestamp() - p0) * freqMs;

                var aspect = size.X / (float)Math.Max(1, size.Y);
                var vfov = GetVerticalFovRadians(aspect);
                var zNear = TeleportAnim.DefaultZNear;
                if (viewDistanceOverride is float vdist)
                    (vfov, zNear) = TeleportAnim.SetViewDistanceProjection(vdist);
                lastViewportW = size.X;
                lastViewportH = size.Y;

                if (inPortalSpace)
                {
                    lastIndoorVisibility = null;
                    if (worldStreamer == null)
                        PrewarmTerrain(PortalPrewarmMergesPerFrame);
                    objectLayer?.RenderPortalTunnel(portalTunnel, vfov, aspect, zNear, portalRollDegrees);
                }
                else
                {
                    var renderOrigin = followCamera != null && followCamera.ViewerCellId != 0
                        ? RenderOrigin.FromCell(followCamera.ViewerCellId, followCamera.LocalPosition)
                        : RenderOrigin.FromWorld(position);
                    lastRenderOrigin = renderOrigin;
                    var view = Matrix4x4.CreateLookAt(Vector3.Zero, Forward, Up);
                    var projection = ObjectLayer.CreateOpenGlPerspective(vfov, aspect, zNear, 4000f);
                    lastView = view;
                    lastProjection = projection;
                    var viewProjection = view * projection;
                    // Retail multiplies zfar by 4 for the sky pass so wide cloud decks (~16 km) are not clipped.
                    var skyViewProjection = view * ObjectLayer.CreateOpenGlPerspective(vfov, aspect, zNear, 16000f);

                    PortalVisibilityResult indoorVis = null;
                    if (viewerIndoorScene != null)
                    {
                        var sceneBX = (int)(viewerIndoorScene.BlockPrefix >> 24);
                        var sceneBY = (int)(viewerIndoorScene.BlockPrefix >> 16 & 0xFFu);
                        var viewerInScene = new Vector3((renderOrigin.BlockX - sceneBX) * RenderOrigin.BlockLength + renderOrigin.Local.X, (renderOrigin.BlockY - sceneBY) * RenderOrigin.BlockLength + renderOrigin.Local.Y, renderOrigin.Local.Z);
                        var sceneViewProj = Matrix4x4.CreateTranslation(renderOrigin.BlockOffset(sceneBX, sceneBY)) * viewProjection;
                        indoorVis = PortalVisibility.Compute(viewerIndoorScene, viewerInScene, sceneViewProj);
                    }
                    lastIndoorVisibility = indoorVis;

                    Vector3? playerRelPos = options.PlayerBody != null
                        ? renderOrigin.ToRelative(options.PlayerBody.CellId, options.PlayerBody.Origin)
                        : null;
                    var allEmitters = CollectAllEmitters();
                    var renderOutdoor = !indoorOnly && (indoorVis == null || indoorVis.SeesOutside);
                    if (renderOutdoor)
                    {
                        var pSky0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        objectLayer?.RenderSky(skyViewProjection, Vector3.Zero, options.Sky, false, renderOrigin);
                        tSky += (System.Diagnostics.Stopwatch.GetTimestamp() - pSky0) * freqMs;

                        var pTer0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        gl.UseProgram(program);
                        gl.UniformMatrix4(viewProjLocation, 1, false, (float*)&viewProjection);
                        var forward = Forward;
                        gl.Uniform3(forwardLocation, forward.X, forward.Y, forward.Z);
                        SetSkyUniforms();
                        gl.ActiveTexture(TextureUnit.Texture0);

                        // Merge or enqueue nearest-to-camera blocks first so the ground beneath the player never waits behind distant blocks.
                        var budget = options.ScreenshotPath != null ? int.MaxValue : MergesPerFrame;
                        FillFrustumPlanes(viewProjection, frustumPlanes);
                        PopulateSortedBlocks(renderOrigin);
                        visibleBlocks.Clear();
                        var culled = 0;
                        var waiting = 0;
                        var clock = options.Verbose && !reported ? System.Diagnostics.Stopwatch.StartNew() : null;
                        for (var i = 0; i < sortedBlocks.Count; i++)
                        {
                            var block = sortedBlocks[i];
                            if (!InFrustum(frustumPlanes, block, renderOrigin))
                                culled++;
                            else if (worldStreamer != null)
                            {
                                var cache = block.Coarse ? coarseCache : fullCache;
                                missingSurfacesScratch.Clear();
                                if (cache.TouchOrCollectMissing(block.Surfaces, missingSurfacesScratch))
                                    visibleBlocks.Add(block);
                                else
                                {
                                    var priority = (block.Coarse ? 200 : 20) + i;
                                    for (var j = 0; j < missingSurfacesScratch.Count; j++)
                                        worldStreamer.EnqueueSurface(block.Coarse, missingSurfacesScratch[j], cache.Size, priority);
                                    waiting++;
                                }
                            }
                            else if (!(block.Coarse ? coarseCache : fullCache).Ensure(block.Surfaces, ref budget))
                                waiting++;
                            else
                                visibleBlocks.Add(block);
                        }

                        fullCache.Flush();
                        coarseCache.Flush();
                        gl.ActiveTexture(TextureUnit.Texture1);
                        gl.BindTexture(TextureTarget.Texture2D, detailTexture);
                        gl.ActiveTexture(TextureUnit.Texture0);

                        for (var i = 0; i < visibleBlocks.Count; i++)
                        {
                            var block = visibleBlocks[i];
                            var cache = block.Coarse ? coarseCache : fullCache;
                            var offset = renderOrigin.BlockOffset(block.BlockX, block.BlockY);
                            gl.Uniform3(blockOffsetLocation, offset.X, offset.Y, offset.Z);
                            gl.Uniform1(detailEnabledLocation, hasDetail && !block.Coarse ? 1 : 0);
                            gl.BindTexture(TextureTarget.Texture2DArray, cache.Array);
                            gl.ActiveTexture(TextureUnit.Texture2);
                            gl.BindTexture(TextureTarget.Texture1D, cache.SlotMap);
                            gl.ActiveTexture(TextureUnit.Texture0);
                            gl.BindVertexArray(block.Vao);
                            gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)block.Count);
                        }
                        lastTerrainDrawCalls = visibleBlocks.Count;
                        tTerrain = (System.Diagnostics.Stopwatch.GetTimestamp() - pTer0) * freqMs;

                        if (options.Verbose && !reported)
                        {
                            reported = true;
                            gl.Finish();
                            Console.WriteLine($"first frame: {visibleBlocks.Count} blocks drawn, {culled} outside the view, {waiting} waiting for textures; {fullCache.Merges} full and {coarseCache.Merges} coarse surfaces merged and uploaded in {clock?.ElapsedMilliseconds ?? 0} ms, {(fullCache.Merges * (long)builder.MergeSize * builder.MergeSize + coarseCache.Merges * (long)Math.Max(8, builder.MergeSize / 4) * Math.Max(8, builder.MergeSize / 4)) * 4 / 1048576} MB resident");
                        }

                        HashSet<uint> skipBuildingCells = null;
                        if (viewerIndoorScene != null)
                        {
                            skipBuildingCellsScratch.Clear();
                            foreach (var cellKey in viewerIndoorScene.Cells.Keys)
                                skipBuildingCellsScratch.Add(cellKey);
                            skipBuildingCells = skipBuildingCellsScratch;
                        }

                        // Draw outdoor static shells before building portal interiors, then dynamic objects, translucency, particles, and after-sky weather (only when the viewer is outside).
                        var pSt0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        objectLayer?.RenderOutdoorStaticOpaque(viewProjection, renderOrigin, options.Sky, outdoorAnimFilter, frustumPlanes);
                        tOutStatic = (System.Diagnostics.Stopwatch.GetTimestamp() - pSt0) * freqMs;

                        var pBld0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        var outdoorBuildingPortalsDrawn = objectLayer != null && objectLayer.RenderOutdoorBuildingInteriors(viewProjection, renderOrigin, options.Sky, retainedIndoorFog, size.X, size.Y, skipBuildingCells, allEmitters, playerRelPos);
                        tBuildings = (System.Diagnostics.Stopwatch.GetTimestamp() - pBld0) * freqMs;

                        var pAnim0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        objectLayer?.RenderOutdoorDynamicOpaque(viewProjection, renderOrigin, options.Sky, outdoorAnimFilter, frustumPlanes);
                        tAnim = (System.Diagnostics.Stopwatch.GetTimestamp() - pAnim0) * freqMs;

                        var pTr0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        objectLayer?.RenderOutdoorTranslucent(viewProjection, renderOrigin, options.Sky, outdoorAnimFilter, frustumPlanes);
                        if (allEmitters != null)
                            objectLayer?.RenderParticles(allEmitters, viewProjection, Vector3.Zero, options.Sky, false, outdoorParticleFilter, cameraOrigin: renderOrigin);
                        tTranslucent = (System.Diagnostics.Stopwatch.GetTimestamp() - pTr0) * freqMs;

                        if (viewerIndoorScene == null)
                        {
                            var pSky1 = System.Diagnostics.Stopwatch.GetTimestamp();
                            objectLayer?.RenderSky(skyViewProjection, Vector3.Zero, options.Sky, true, renderOrigin);
                            tSky += (System.Diagnostics.Stopwatch.GetTimestamp() - pSky1) * freqMs;
                        }

                        if (viewerIndoorScene != null)
                        {
                            var pInd0 = System.Diagnostics.Stopwatch.GetTimestamp();
                            // Clear Z only when an outdoor building portal drew or the interior has explicit non-dummy doorway/window outside portals, preserving foreground outdoor depth on open-air SeenOutside balconies/courtyards.
                            var hasNonDummyOutsidePortal = false;
                            if (indoorVis != null)
                                for (var i = 0; i < indoorVis.VisibleOutsidePortals.Count; i++)
                                    if (!indoorVis.VisibleOutsidePortals[i].Portal.IsCellBoundaryDummy)
                                    {
                                        hasNonDummyOutsidePortal = true;
                                        break;
                                    }

                            if (outdoorBuildingPortalsDrawn || hasNonDummyOutsidePortal)
                                gl.Clear(ClearBufferMask.DepthBufferBit);

                            objectLayer?.RenderViewerIndoorScene(viewProjection, renderOrigin, options.Sky, retainedIndoorFog, indoorOnly, size.X, size.Y, indoorVis, allEmitters, playerRelPos);
                            tIndoor = (System.Diagnostics.Stopwatch.GetTimestamp() - pInd0) * freqMs;
                        }
                    }
                    else if (viewerIndoorScene != null)
                    {
                        var pInd0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        objectLayer?.RenderViewerIndoorScene(viewProjection, renderOrigin, options.Sky, retainedIndoorFog, indoorOnly, size.X, size.Y, indoorVis, allEmitters, playerRelPos);
                        tIndoor = (System.Diagnostics.Stopwatch.GetTimestamp() - pInd0) * freqMs;
                    }
                }
            }

            if (!uiHidden && ActiveScreen != null && uiLayer != null)
            {
                var pUi0 = System.Diagnostics.Stopwatch.GetTimestamp();
                if (ActiveScreen is not HudController hudScreen || hudScreen.ViewportWidth != size.X || hudScreen.ViewportHeight != size.Y)
                    ActiveScreen.Layout(size.X, size.Y);
                ActiveScreen.BuildDrawList(uiDrawList, uiLayer.GetTextureSize, null, uiLayer.ResolveItemIconTexture);
                if (ActiveScreen is CharGenController cg)
                    SetCharacterPreview(cg.GetPreviewState());
                uiLayer.Render(uiDrawList, size.X, size.Y, slot => RenderInlineUiViewport(slot, size.X, size.Y));
                tUi = (System.Diagnostics.Stopwatch.GetTimestamp() - pUi0) * freqMs;
            }

            if (!inPortalSpace && !options.SkipWorldRender)
            {
                var totalMs = (System.Diagnostics.Stopwatch.GetTimestamp() - renderTick0) * freqMs;
                var renderAlloc = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - renderAlloc0);
                profUpdateMs[profCursor] = lastUpdateMs;
                profStreamMs[profCursor] = tStream;
                profSkyMs[profCursor] = tSky;
                profTerrainMs[profCursor] = tTerrain;
                profOutdoorStaticMs[profCursor] = tOutStatic;
                profBuildingsMs[profCursor] = tBuildings;
                profAnimatedMs[profCursor] = tAnim;
                profTranslucentMs[profCursor] = tTranslucent;
                profIndoorMs[profCursor] = tIndoor;
                profUiMs[profCursor] = tUi;
                profTotalRenderMs[profCursor] = totalMs;
                profAllocKb[profCursor] = (lastUpdateAllocBytes + renderAlloc) / 1024.0;
                profCursor = (profCursor + 1) % ProfileWindowSize;
                if (profCount < ProfileWindowSize)
                    profCount++;
            }

            if (!uiHidden && characterPreview.Visible && characterPreview.InlineElementId == 0 && previewCharacter != null && objectLayer != null)
            {
                var vp = characterPreview.Viewport.Intersect(new UiRect(0, 0, size.X, size.Y));
                if (vp.Width > 0 && vp.Height > 0)
                    RenderCharacterPreviewRegion(vp, vp, size.X, size.Y);
            }

            if (options.ScreenshotPath != null && !screenshotTaken)
            {
                screenshotTaken = true;
                SaveScreenshot(options.ScreenshotPath, size.X, size.Y);
                window.Close();
            }
            else if (pendingScreenshotPath != null)
            {
                var path = pendingScreenshotPath;
                pendingScreenshotPath = null;
                SaveScreenshot(path, size.X, size.Y);
            }

            if (burstRemaining > 0)
            {
                SaveScreenshot(Path.Combine(burstDirectory, $"frame_{burstIndex:D3}.png"), size.X, size.Y);
                WriteBurstTelemetryRow(deltaTime);
                burstIndex++;
                burstRemaining--;
                if (burstRemaining == 0)
                {
                    burstCsv?.Dispose();
                    burstCsv = null;
                    if (burstCloseOnComplete)
                        window.Close();
                }
            }
        }

        private void RenderInlineUiViewport(UiViewportSlot slot, int viewportW, int viewportH)
        {
            if (!characterPreview.Visible || characterPreview.InlineElementId != slot.ElementId || previewCharacter == null || objectLayer == null)
                return;

            var clip = slot.Clip.Intersect(new UiRect(0, 0, viewportW, viewportH));
            if (clip.Width <= 0 || clip.Height <= 0 || slot.Bounds.Width <= 0 || slot.Bounds.Height <= 0)
                return;

            RenderCharacterPreviewRegion(slot.Bounds, clip, viewportW, viewportH);
        }

        private void RenderCharacterPreviewRegion(UiRect bounds, UiRect clip, int viewportW, int viewportH)
        {
            gl.Enable(EnableCap.ScissorTest);
            gl.Scissor(clip.X, viewportH - clip.Bottom, (uint)clip.Width, (uint)clip.Height);
            gl.Viewport(bounds.X, viewportH - bounds.Bottom, (uint)bounds.Width, (uint)bounds.Height);
            gl.Clear(ClearBufferMask.DepthBufferBit);

            var previewAspect = (float)bounds.Width / Math.Max(1, bounds.Height);
            objectLayer.RenderCharacterPreview(previewCharacter, previewBackground, characterPreview.CameraPosition, characterPreview.HeadingDegrees, 45f * (MathF.PI / 180f), previewAspect);

            gl.Disable(EnableCap.ScissorTest);
            gl.Viewport(0, 0, (uint)viewportW, (uint)viewportH);
        }

        private void WriteBurstTelemetryRow(double deltaTime)
        {
            if (burstCsv == null)
                return;

            gl.GetFramebufferAttachmentParameter(GLEnum.Framebuffer, GLEnum.Depth, GLEnum.FramebufferAttachmentDepthSize, out var depthBits);
            var pb = options.PlayerBody;
            var pv = options.PlayerVisual;
            var pPos = pb != null ? pb.Origin : Vector3.Zero;
            var pRot = pb != null ? pb.Orientation : Quaternion.Identity;
            var cPos = followCamera != null ? followCamera.LocalPosition : position;
            var fwd = Forward;
            var dist = followCamera != null ? followCamera.DistanceToPivot : 0f;
            var animFrame = pv != null ? pv.Sequencer.CurrentFrameIndex : -1;
            var p0 = pv != null ? pv.GetPartWorldPose(0, pPos, pRot, pv.Scale).Origin : Vector3.Zero;
            var p9 = pv != null ? pv.GetPartWorldPose(9, pPos, pRot, pv.Scale).Origin : Vector3.Zero;
            burstCsv.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "{0},{1:F6},{2:F6},{3},{4:F6},{5:F6},{6:F6},{7:F6},{8:F6},{9:F6},{10:F6},{11:F6},{12:F6},{13:F6},{14:F6},{15:F6},{16:F6},{17:F6},{18},{19:F6},{20:F6},{21:F6},{22:F6},{23:F6},{24:F6}",
                burstIndex, elapsedSeconds, deltaTime, depthBits,
                pPos.X, pPos.Y, pPos.Z, pRot.X, pRot.Y, pRot.Z, pRot.W,
                cPos.X, cPos.Y, cPos.Z, fwd.X, fwd.Y, fwd.Z, dist, animFrame,
                p0.X, p0.Y, p0.Z, p9.X, p9.Y, p9.Z));
        }

        private const int MergesPerFrame = 8;
        private const int PortalPrewarmMergesPerFrame = 16;

        private void PopulateSortedBlocks(RenderOrigin origin)
        {
            sortedBlocks.Clear();
            sortedBlocks.AddRange(blocks);
            sortedBlocks.Sort((a, b) => BlockDistanceSq(a, origin).CompareTo(BlockDistanceSq(b, origin)));
        }

        private static float BlockDistanceSq(DrawBlock block, RenderOrigin origin)
        {
            var offset = origin.BlockOffset(block.BlockX, block.BlockY);
            var min = block.Min + offset;
            var max = block.Max + offset;
            var cx = Math.Clamp(0f, min.X, max.X);
            var cy = Math.Clamp(0f, min.Y, max.Y);
            var cz = Math.Clamp(0f, min.Z, max.Z);
            return cx * cx + cy * cy + cz * cz;
        }

        private void PrewarmTerrain(int maxMerges)
        {
            if (indoorOnly || fullCache == null || coarseCache == null || blocks.Count == 0)
                return;

            gl.ActiveTexture(TextureUnit.Texture0);
            var prewarmOrigin = followCamera != null && followCamera.ViewerCellId != 0
                ? RenderOrigin.FromCell(followCamera.ViewerCellId, followCamera.LocalPosition)
                : RenderOrigin.FromWorld(position);
            PopulateSortedBlocks(prewarmOrigin);
            var budget = maxMerges;
            var hitSlotLimit = false;
            foreach (var block in sortedBlocks)
            {
                if (budget <= 0)
                    break;
                if (block.Coarse)
                    continue;
                var before = budget;
                if (!fullCache.Ensure(block.Surfaces, ref budget) && budget > 0)
                {
                    hitSlotLimit = true;
                    break;
                }
                if (budget == before && !fullCache.IsResident(block.Surfaces))
                {
                    hitSlotLimit = true;
                    break;
                }
            }
            if (hitSlotLimit)
                prewarmStalled = true;

            foreach (var block in sortedBlocks)
            {
                if (budget <= 0)
                    break;
                if (!block.Coarse)
                    continue;
                coarseCache.Ensure(block.Surfaces, ref budget);
            }

            fullCache.Flush();
            coarseCache.Flush();
        }

        private List<ParticleEmitter> CollectAllEmitters()
        {
            allEmittersScratch.Clear();
            foreach (var r in options.ScriptRunners)
                AddEmitters(allEmittersScratch, r.Runner);
            foreach (var group in blockScripts.Values)
                foreach (var (runner, _) in group)
                    AddEmitters(allEmittersScratch, runner);
            foreach (var (runner, _) in indoorScripts)
                AddEmitters(allEmittersScratch, runner);
            if (options.Weather && viewerIndoorScene == null && !inPortalSpace)
                for (var i = 0; i < weatherScripts.Count; i++)
                    AddEmitters(allEmittersScratch, weatherScripts[i].Runner);
            foreach (var anim in options.AnimatedObjects)
                CollectAnimatedEmitters(allEmittersScratch, anim);
            for (var i = 0; i < combinedStaticAnimated.Count; i++)
                CollectAnimatedEmitters(allEmittersScratch, combinedStaticAnimated[i]);
            return allEmittersScratch.Count > 0 ? allEmittersScratch : null;
        }

        private static void CollectAnimatedEmitters(List<ParticleEmitter> list, AnimatedObject obj)
        {
            if (obj == null)
                return;

            AddEmitters(list, obj.ScriptRunner);
            foreach (var child in obj.Children)
                CollectAnimatedEmitters(list, child.Child);
        }

        private static void AddEmitters(List<ParticleEmitter> list, PhysicsScriptRunner runner)
        {
            if (runner == null || runner.Emitters.Count == 0)
                return;

            list.AddRange(runner.Emitters);
        }

        // Six planes of the OpenGL NDC [-1, +1] view frustum (a, b, c, d with normal pointing in), from the row-vector view projection.
        private static void FillFrustumPlanes(Matrix4x4 m, Vector4[] planes)
        {
            var w = new Vector4(m.M14, m.M24, m.M34, m.M44);
            var x = new Vector4(m.M11, m.M21, m.M31, m.M41);
            var y = new Vector4(m.M12, m.M22, m.M32, m.M42);
            var z = new Vector4(m.M13, m.M23, m.M33, m.M43);
            planes[0] = w + x;
            planes[1] = w - x;
            planes[2] = w + y;
            planes[3] = w - y;
            planes[4] = w + z;
            planes[5] = w - z;
        }

        private static bool InFrustum(Vector4[] planes, DrawBlock block, RenderOrigin origin)
        {
            var offset = origin.BlockOffset(block.BlockX, block.BlockY);
            var min = block.Min + offset;
            var max = block.Max + offset;
            for (var i = 0; i < planes.Length; i++)
            {
                var plane = planes[i];
                var x = plane.X >= 0 ? max.X : min.X;
                var y = plane.Y >= 0 ? max.Y : min.Y;
                var z = plane.Z >= 0 ? max.Z : min.Z;
                if (plane.X * x + plane.Y * y + plane.Z * z + plane.W < 0)
                    return false;
            }

            return true;
        }

        private void SetSkyUniforms()
        {
            var sky = options.Sky;
            var ambient = sky.AmbientColor * sky.AmbientLevel;
            gl.Uniform3(sunVectorLocation, sky.SunVector.X, sky.SunVector.Y, sky.SunVector.Z);
            gl.Uniform3(sunColorLocation, sky.SunColor.X, sky.SunColor.Y, sky.SunColor.Z);
            gl.Uniform3(ambientLocation, ambient.X, ambient.Y, ambient.Z);
            gl.Uniform2(fogRangeLocation, sky.FogStart, sky.FogEnabled ? sky.FogEnd : 0f);
            gl.Uniform3(fogColorLocation, sky.FogColor.X, sky.FogColor.Y, sky.FogColor.Z);
        }

        private void SaveScreenshot(string path, int width, int height)
        {
            if (width == 0 || height == 0)
                throw new InvalidOperationException("The framebuffer is empty, so there is no screenshot to take.");

            var pixels = new byte[width * height * 4];
            fixed (byte* p = pixels)
                gl.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, p);

            var flipped = new byte[pixels.Length];
            for (var y = 0; y < height; y++)
            {
                var srcRow = (height - 1 - y) * width * 4;
                var dstRow = y * width * 4;
                Array.Copy(pixels, srcRow, flipped, dstRow, width * 4);
                for (var x = 3; x < width * 4; x += 4)
                    flipped[dstRow + x] = 255;
            }

            PngWriter.Save(path, width, height, flipped);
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

        private void TrimCachedIndoorCells()
        {
            if (cachedIndoorCells.Count <= MaxCachedIndoorCells)
                return;

            staleIndoorCellScratch.Clear();
            foreach (var cachedId in cachedIndoorCells.Keys)
                if ((viewerIndoorScene == null || !viewerIndoorScene.Cells.ContainsKey(cachedId)) && !IsCellInResidentBlockBuildings(cachedId))
                    staleIndoorCellScratch.Add(cachedId);
            var excess = cachedIndoorCells.Count - MaxCachedIndoorCells;
            for (var i = 0; i < staleIndoorCellScratch.Count && i < excess; i++)
                cachedIndoorCells.Remove(staleIndoorCellScratch[i]);
        }

        private void UploadTextures(TerrainTextures textures, bool reserveCapacity)
        {
            // Account for the 4/3 full mipmap chain so TextureBudgetMb caps actual GPU + WDDM shadow VRAM, and cap coarse layers at 256 (ample for --radius 8).
            var fullLayerBytes = (long)textures.MergedSize * textures.MergedSize * 4 * 4 / 3;
            var coarseLayerBytes = (long)textures.MergedLodSize * textures.MergedLodSize * 4 * 4 / 3;
            var fullBudgetBytes = (long)(options.TextureBudgetMb * 0.85 * 1048576.0);
            var coarseBudgetBytes = (long)(options.TextureBudgetMb * 0.15 * 1048576.0);
            var capacity = (int)Math.Max(1, fullBudgetBytes / Math.Max(1L, fullLayerBytes));
            var coarseCapacity = (int)Math.Clamp(coarseBudgetBytes / Math.Max(1L, coarseLayerBytes), 1, 256);
            fullCache = new SurfaceCache(gl, textures.MergedSize, builder.FullSurfaceCount, capacity, (i, dst) => builder.MergeSurfaceInto(false, i, dst), options.Trilinear, reserveCapacity);
            coarseCache = new SurfaceCache(gl, textures.MergedLodSize, builder.CoarseSurfaceCount, coarseCapacity, (i, dst) => builder.MergeSurfaceInto(true, i, dst), options.Trilinear, reserveCapacity);

            gl.UseProgram(program);
            gl.Uniform1(gl.GetUniformLocation(program, "uMerged"), 0);
            gl.Uniform1(gl.GetUniformLocation(program, "uDetail"), 1);
            gl.Uniform1(gl.GetUniformLocation(program, "uSlotMap"), 2);

            hasDetail = (options.LandscapeDetail || (options.Features != null && options.Features.LandscapeDetailTextures)) && textures.Detail != null;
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
            SurfaceCache.ApplyAnisotropicFiltering(gl, TextureTarget.Texture2D);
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
