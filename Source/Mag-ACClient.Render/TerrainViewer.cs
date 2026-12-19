using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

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
        PreviousSelection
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
        public bool Weather;

        /// <summary>
        /// Debugging: draws only the sky pieces with these indexes (of those that pass the weather test).
        /// </summary>
        public HashSet<int> SkyOnly;
        public float SkyTime = 0.5f;

        /// <summary>
        /// The most GPU memory the merged ground textures of each size may take, in MB; the retail client's Medium texture setting uses a similar fixed pool.
        /// </summary>
        public int TextureBudgetMb = 512;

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
        public ViewerSweepHandler OnViewerSweep;
        public Action<Vector3, Vector3, WorldClickKind> OnWorldClick;
        public Action<SelectionKeyAction> OnSelectionKey;
        public Action OnExamineSelected;
        public Action OnUseSelected;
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
        public double ElapsedSeconds => viewer.ElapsedSeconds;
        public bool IsFirstPerson => viewer.IsFirstPerson;
        public bool InPortalSpace => viewer.InPortalSpace;

        public void SetScreen(IUiScreen screen, bool renderWorld, HudController activeHud = null) =>
            viewer.SetActiveScreen(screen, renderWorld, activeHud);

        public void SetPortalSpace(bool active) =>
            viewer.SetPortalSpace(active);

        public void SetCharacterPreview(CharacterPreviewState preview) =>
            viewer.SetCharacterPreview(preview);

        public void ResetWorld() =>
            viewer.ResetWorld();

        public bool IsObjectAdmittedInScene(AnimatedObject obj) =>
            viewer.IsObjectAdmittedInScene(obj);

        public TargetIndicatorState ProjectTargetIndicator(Vector3 worldCenter, float worldRadius, UiColor tint) =>
            viewer.ProjectTargetIndicator(worldCenter, worldRadius, tint);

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

        public void PlaySoundWave(uint waveId, float volume = 1f, Vector3? position = null) =>
            viewer.PlaySoundWave(waveId, volume, position);

        public void PlaySoundTable(uint soundTableId, Sound soundType, Vector3? position = null) =>
            viewer.PlaySoundTable(soundTableId, soundType, position);

        public void SpawnScript(uint scriptId, Func<Vector3> getOrigin, Func<Quaternion> getOrientation, bool indoor, Func<uint> getCellId = null) =>
            viewer.SpawnScript(scriptId, getOrigin, getOrientation, indoor, getCellId);

        public void SpawnScriptFromTable(uint scriptTableId, PlayScript scriptType, float modIntensity, Func<Vector3> getOrigin, Func<Quaternion> getOrientation, bool indoor, Func<uint> getCellId = null) =>
            viewer.SpawnScriptFromTable(scriptTableId, scriptType, modIntensity, getOrigin, getOrientation, indoor, getCellId);

        public void RequestScreenshot(string path) =>
            viewer.RequestScreenshot(path);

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
uniform vec3 uEye;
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
    vLight = min(uSunColor * max(dot(aNormal, uSunVector), 0.0) + uAmbient, vec3(1.0));
    vFog = uFogRange.y > 0.0 ? clamp((uFogRange.y - length(aPosition - uEye)) / (uFogRange.y - uFogRange.x), 0.0, 1.0) : 1.0;
    vDepth = dot(aPosition - uEye, uForward);
    vUv = aUv;
    vLayer = aLayer;
    gl_Position = uViewProj * vec4(aPosition, 1.0);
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
    vec3 color = texture(uMerged, vec3(vUv, texelFetch(uSlotMap, int(vLayer), 0).r)).rgb;

    // The detail texture is alpha blended over the ground and fades out between 10 m and 50 m from the camera.
    if (uDetailEnabled)
    {
        vec4 detail = texture(uDetail, vUv * uDetailTiling);
        color = mix(color, detail.rgb, detail.a * clamp(1.0 - (vDepth - 10.0) * 0.025, 0.0, 1.0));
    }

    oColor = vec4(mix(uFogColor, color * vLight, vFog), 1.0);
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
        private readonly UiDrawList uiDrawList = new UiDrawList();
        private SurfaceCache fullCache;
        private SurfaceCache coarseCache;
        private bool worldInitialized;
        private bool reported;
        private uint screenshotBuffer;
        private uint detailTexture;
        private int viewProjLocation;
        private int eyeLocation;
        private int forwardLocation;
        private int detailEnabledLocation;
        private bool hasDetail;
        private bool indoorOnly;
        private uint currentIndoorCell;
        private IndoorScene viewerIndoorScene;
        private PortalVisibilityResult lastIndoorVisibility;
        private SkyState retainedIndoorFog = SkyState.DefaultIndoorFog;
        private bool inPortalSpace;
        private AnimatedObject portalTunnel;
        private CharacterPreviewState characterPreview;
        private AnimatedObject previewCharacter;
        private AnimatedObject previewBackground;
        private uint previewCharacterSetupId;
        private int previewAppearanceVersion = -1;
        private uint previewBackgroundSetupId;
        private Matrix4x4 lastView = Matrix4x4.Identity;
        private Matrix4x4 lastProjection = Matrix4x4.Identity;
        private int lastViewportW;
        private int lastViewportH;

        private const uint PortalTunnelSetupId = 0x02000306u;
        private const uint PortalTunnelAnimId = 0x030005ACu;
        private const float PortalTunnelFps = 40f;
        private int streamedBlockX = int.MinValue;
        private int streamedBlockY = int.MinValue;
        private readonly Dictionary<(int X, int Y), DrawBlock> terrainBlocks = new Dictionary<(int X, int Y), DrawBlock>();
        private readonly Dictionary<(int X, int Y), bool> objectBlocks = new Dictionary<(int X, int Y), bool>();
        private readonly Dictionary<(int X, int Y), List<AnimatedObject>> blockAnimated = new Dictionary<(int X, int Y), List<AnimatedObject>>();
        private readonly Dictionary<(int X, int Y), List<(PhysicsScriptRunner Runner, StaticScriptPlacement Placement)>> blockScripts = new Dictionary<(int X, int Y), List<(PhysicsScriptRunner, StaticScriptPlacement)>>();
        private readonly List<AnimatedObject> indoorAnimated = new List<AnimatedObject>();
        private readonly List<(PhysicsScriptRunner Runner, StaticScriptPlacement Placement)> indoorScripts = new List<(PhysicsScriptRunner, StaticScriptPlacement)>();
        private readonly List<DrawBlock> blocks = new List<DrawBlock>();

        private sealed class DrawBlock
        {
            public uint Vao;
            public uint Vbo;
            public int Count;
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
        private bool rightMouseDown;
        private bool rightDragActive;
        private bool middleMouseDown;
        private Vector2 rightPressPos;
        private IMouse lookMouse;
        private Vector2 lastLeftClickPos;
        private double lastLeftClickTime = -10.0;
        private bool windowFocused = true;
        private bool runByDefault = true;
        private bool autoRun;
        private bool toggleAutoRunPending;
        private bool cancelJumpPending;
        private float mouseTurnSpeed;
        private double lastMouseTurnTime = -10.0;
        private int lastFwdDir;
        private int lastStrafeDir;
        private int lastTurnDir;
        private bool wasFwdPos, wasFwdNeg, wasStrafePos, wasStrafeNeg, wasTurnPos, wasTurnNeg;
        private bool screenshotTaken;
        private string pendingScreenshotPath;
        private DatWorldCollision worldCollision;
        private PlayerMovementController playerController;
        private FollowCamera followCamera;
        private TerrainViewerContext hostContext;
        private double elapsedSeconds;

        internal Vector3 CameraPosition => position;
        internal Vector3 CameraForward => Forward;
        internal double ElapsedSeconds => elapsedSeconds;
        internal bool IsFirstPerson => followCamera != null && followCamera.FirstPerson;
        internal bool InPortalSpace => inPortalSpace;

        private int worldWidth;
        private int worldHeight;

        private IUiScreen ActiveScreen => options.Screen ?? options.Hud;

        public TerrainViewer(TerrainViewerOptions options)
        {
            this.options = options;
            worldWidth = options.Width;
            worldHeight = options.Height;
        }

        public void Run()
        {
            var pregame = options.SkipWorldRender && options.ScreenshotPath == null;
            var initialWidth = pregame ? 800 : options.Width;
            var initialHeight = pregame ? 600 : options.Height;
            var borderless = options.Features != null && options.Features.BorderlessWorldWindow && !options.SkipWorldRender && options.ScreenshotPath == null;
            var windowOptions = WindowOptions.Default with
            {
                Size = new Vector2D<int>(initialWidth, initialHeight),
                Title = "Mag-ACClient",
                API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.ForwardCompatible, new APIVersion(3, 3)),
                PreferredDepthBufferBits = 24,
                IsVisible = options.ScreenshotPath == null,
                WindowBorder = pregame ? WindowBorder.Fixed : borderless ? WindowBorder.Hidden : WindowBorder.Resizable,
                VSync = true
            };

            window = Window.Create(windowOptions);
            window.Load += OnLoad;
            window.Update += OnUpdate;
            window.Render += OnRender;
            window.Closing += OnClosing;
            window.FocusChanged += focused =>
            {
                windowFocused = focused;
                if (!focused)
                {
                    autoRun = false;
                    EndMouseLook();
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
            if (options.Verbose)
                Console.WriteLine($"sky state: ambient {options.Sky.AmbientLevel} {options.Sky.AmbientColor}, sun {options.Sky.SunVector} {options.Sky.SunColor}, fog {options.Sky.FogStart}-{options.Sky.FogEnd} {options.Sky.FogColor}");
            var fog = options.SkyObjects && options.Sky.FogEnd > 0f ? options.Sky.FogColor : new Vector3(0.45f, 0.62f, 0.85f);
            gl.ClearColor(fog.X, fog.Y, fog.Z, 1f);

            // A screenshot is drawn into a buffer of exactly the size asked for: a window is clamped to the screen and its decorations.
            if (options.ScreenshotPath != null)
            {
                screenshotBuffer = gl.GenFramebuffer();
                gl.BindFramebuffer(FramebufferTarget.Framebuffer, screenshotBuffer);
                var color = gl.GenRenderbuffer();
                gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, color);
                gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.Rgba8, (uint)options.Width, (uint)options.Height);
                gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, RenderbufferTarget.Renderbuffer, color);
                var depth = gl.GenRenderbuffer();
                gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depth);
                gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.DepthComponent24, (uint)options.Width, (uint)options.Height);
                gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, depth);
                if (gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
                    throw new InvalidOperationException("The screenshot buffer is incomplete.");
            }

            var features = options.Features ?? ClientFeatureFlags.CreateRetail();
            if (options.Audio != null)
                audioBackend = options.Audio;
            else if (options.ScreenshotPath == null)
            {
                audioBackend = new OpenAlAudioEngine();
                ownsAudioBackend = true;
            }
            if (audioBackend != null)
                audioTriggers = new AudioTriggerController(audioBackend);

            if (!options.SkipWorldRender)
            {
                EnsureWorldInitialized();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var initialCell = options.CameraCell != 0 ? options.CameraCell : (uint)(options.BlockX << 24 | options.BlockY << 16 | 1);
                Vector3? indoorOrigin = null;
                if ((initialCell & 0xFFFF) >= 0x0100)
                    indoorOrigin = StreamIndoorCell(initialCell);

                StreamTerrainAndObjects(options.BlockX, options.BlockY, (initialCell & 0xFFFF) >= 0x0100);
                if (!indoorOnly && options.Sky.FogEnd > 0f)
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

            if (options.ScreenshotPath == null)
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

            if (options.Hud != null && options.Hud.ChatFocused)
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
                return;
            }

            if (options.Hud != null && !options.SkipWorldRender)
            {
                var kb = input != null && input.Keyboards.Count > 0 ? input.Keyboards[0] : null;
                var altHeld = kb != null && (kb.IsKeyPressed(Key.AltLeft) || kb.IsKeyPressed(Key.AltRight));
                if (altHeld && key >= Key.Number0 && key <= Key.Number4)
                {
                    options.Hud.Chat.SelectTab((int)(key - Key.Number0));
                    return;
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

                cancelJumpPending = true;
                autoRun = false;
                if (options.Hud != null && options.Hud.ShowExaminePanel)
                    options.Hud.ShowExaminePanel = false;
                else if (options.Hud != null && options.Hud.ShowPanelsDock)
                    options.Hud.ShowPanelsDock = false;
                else if (options.OnHostUpdate == null)
                    window.Close();
                return;
            }

            if (options.PlayerBody != null && followCamera != null)
            {
                switch (key)
                {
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

        private void EnsureWorldInitialized()
        {
            if (worldInitialized)
                return;

            worldInitialized = true;
            var features = options.Features ?? ClientFeatureFlags.CreateRetail();
            program = CreateProgram();
            viewProjLocation = gl.GetUniformLocation(program, "uViewProj");
            eyeLocation = gl.GetUniformLocation(program, "uEye");
            forwardLocation = gl.GetUniformLocation(program, "uForward");

            builder = new TerrainBuilder { TextureDetail = options.TextureDetail, Use2005TextureRescaling = features.Use2005TextureDetailMenu };
            objectBuilder = new ObjectBuilder(builder);
            var textures = builder.GetTextures();
            UploadTextures(textures, reserveCapacity: true);

            if (options.Objects)
            {
                objectLayer = new ObjectLayer(gl, options.Trilinear);
                objectLayer.SetObjectBuilder(objectBuilder);
            }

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
                runner.SoundTableTriggered = st => audioTriggers.PlaySoundTableAt(AudioTriggerController.EorUiSoundTableId, st, getOrigin());
            }
        }

        private void UpdateClearColor()
        {
            if (options.SkipWorldRender || indoorOnly || inPortalSpace)
            {
                gl.ClearColor(0f, 0f, 0f, 1f);
                return;
            }

            var fog = options.SkyObjects && options.Sky.FogEnd > 0f ? options.Sky.FogColor : new Vector3(0.45f, 0.62f, 0.85f);
            gl.ClearColor(fog.X, fog.Y, fog.Z, 1f);
        }

        internal void SetPortalSpace(bool active)
        {
            inPortalSpace = active;
            if (active && portalTunnel == null && ACE.DatLoader.DatManager.PortalDat != null && ACE.DatLoader.DatManager.PortalDat.AllFiles.ContainsKey(PortalTunnelSetupId))
            {
                portalTunnel = new AnimatedObject(PortalTunnelSetupId) { IsLocalPlayer = true };
                if (ACE.DatLoader.DatManager.PortalDat.AllFiles.ContainsKey(PortalTunnelAnimId))
                {
                    var anim = ACE.DatLoader.DatManager.PortalDat.ReadFromDat<ACE.DatLoader.FileTypes.Animation>(PortalTunnelAnimId);
                    if (anim.PartFrames.Count > 0)
                    {
                        portalTunnel.Sequencer.Clear();
                        portalTunnel.Sequencer.Append(new AnimSequenceNode(PortalTunnelAnimId, anim.PartFrames, anim.PosFrames, 0, -1, PortalTunnelFps, cyclic: true));
                    }
                }
            }
            if (worldInitialized)
                UpdateClearColor();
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
                    previewBackgroundSetupId = 0;
                    previewAppearanceVersion = -1;
                    objectLayer?.ClearCharacterPreview();
                }
                return;
            }

            EnsureWorldInitialized();
            if (preview.SetupId != previewCharacterSetupId)
            {
                previewCharacterSetupId = preview.SetupId;
                previewAppearanceVersion = preview.AppearanceVersion;
                previewCharacter = preview.SetupId != 0 && ACE.DatLoader.DatManager.PortalDat != null && ACE.DatLoader.DatManager.PortalDat.AllFiles.ContainsKey(preview.SetupId)
                    ? new AnimatedObject(preview.SetupId, appearance: preview.Appearance) { IsLocalPlayer = true }
                    : null;
            }
            else if (preview.AppearanceVersion != previewAppearanceVersion && previewCharacter != null)
            {
                previewAppearanceVersion = preview.AppearanceVersion;
                previewCharacter.SetAppearance(preview.Appearance);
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
            characterPreview = default;
            previewCharacter = null;
            previewBackground = null;
            previewCharacterSetupId = 0;
            previewBackgroundSetupId = 0;
            previewAppearanceVersion = -1;
            objectLayer?.ClearCharacterPreview();
            autoRun = false;
            toggleAutoRunPending = false;
            cancelJumpPending = false;
            mouseTurnSpeed = 0f;
            leftMouseDown = false;
            rightMouseDown = false;
            rightDragActive = false;
            middleMouseDown = false;
            EndMouseLook();
            audioBackend?.StopAll();

            if (worldInitialized)
            {
                EvictOutdoorBlocks();
                currentIndoorCell = 0;
                viewerIndoorScene = null;
                lastIndoorVisibility = null;
                indoorOnly = false;
                indoorAnimated.Clear();
                indoorScripts.Clear();
                objectLayer?.SetViewerIndoorScene(null, null);
                objectLayer?.ClearSky(resetScroll: true);
                objectLayer?.SyncAnimatedObjects(null);
                objectLayer?.SetStaticAnimatedObjects(null);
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
        }

        internal bool IsObjectAdmittedInScene(AnimatedObject obj)
        {
            if (obj == null || inPortalSpace)
                return false;

            if (viewerIndoorScene == null)
                return true;

            var vis = lastIndoorVisibility;
            if (indoorOnly)
                return obj.Indoor && (obj.CellId == 0 || (vis != null && vis.ContainsCell(obj.CellId)));

            if (obj.Indoor && (obj.CellId == 0 || viewerIndoorScene.Cells.ContainsKey(obj.CellId)))
                return obj.CellId == 0 || (vis != null && vis.ContainsCell(obj.CellId));

            return vis == null || vis.SeesOutside;
        }

        internal TargetIndicatorState ProjectTargetIndicator(Vector3 worldCenter, float worldRadius, UiColor tint)
        {
            if (inPortalSpace || options.SkipWorldRender || lastViewportW <= 0 || lastViewportH <= 0)
                return default;

            return TargetIndicator.Project(worldCenter, worldRadius, in lastView, in lastProjection, lastViewportW, lastViewportH, tint);
        }

        internal void SetActiveScreen(IUiScreen screen, bool renderWorld, HudController activeHud)
        {
            options.Screen = screen;
            if (activeHud != null)
                options.Hud = activeHud;
            options.SkipWorldRender = !renderWorld;
            if (window != null && options.ScreenshotPath == null)
            {
                if (renderWorld)
                {
                    var borderless = options.Features != null && options.Features.BorderlessWorldWindow;
                    window.WindowBorder = borderless ? WindowBorder.Hidden : WindowBorder.Resizable;
                    window.Size = new Vector2D<int>(worldWidth, worldHeight);
                }
                else
                {
                    window.WindowBorder = WindowBorder.Fixed;
                    window.Size = new Vector2D<int>(800, 600);
                }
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
            followCamera.CustomViewerSweep = options.OnViewerSweep;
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
            viewerIndoorScene = objectBuilder.BuildIndoorScene(cellId);
            indoorOnly = viewerIndoorScene != null && !viewerIndoorScene.RootSeenOutside;
            indoorAnimated.Clear();
            indoorScripts.Clear();
            if (viewerIndoorScene != null)
                foreach (var cell in viewerIndoorScene.Cells.Values)
                {
                    if (cell.AnimatedObjects.Count > 0)
                        indoorAnimated.AddRange(cell.AnimatedObjects);
                    foreach (var placement in cell.StaticScripts)
                        AddStaticScript(indoorScripts, placement);
                }

            objectLayer?.SetViewerIndoorScene(viewerIndoorScene, objectBuilder.BuildGfxDraws);
            SyncStaticAnimatedObjects();
            if (wasIndoorOnly && !indoorOnly && objectLayer != null && options.SkyGroup != null && options.SkyObjects)
                RebuildSkyObjects(options.SkyGroup.Value, options.SkyTime);
            UpdateClearColor();
            return viewerIndoorScene?.RootOrigin;
        }

        private static void AddStaticScript(List<(PhysicsScriptRunner Runner, StaticScriptPlacement Placement)> target, StaticScriptPlacement placement)
        {
            var runner = new PhysicsScriptRunner();
            if (!runner.QueueScript(placement.ScriptId))
                return;

            // Advance one tiny step so initial emitters materialize even on single-frame headless screenshots.
            runner.Update(0.016, placement.Origin, placement.Orientation, placement.Indoor, placement.CellId, ResolveStaticPartPose(placement));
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
            if (objectLayer == null)
                return;

            var combined = new List<AnimatedObject>(indoorAnimated.Count);
            foreach (var list in blockAnimated.Values)
                combined.AddRange(list);
            combined.AddRange(indoorAnimated);
            objectLayer.SetStaticAnimatedObjects(combined);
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
                streamedBlockX = int.MinValue;
                streamedBlockY = int.MinValue;
            }

            if (objectLayer != null && objectBlocks.Count > 0)
            {
                foreach (var key in objectBlocks.Keys)
                    objectLayer.RemoveBlockObjects(key.X, key.Y);
                objectBlocks.Clear();
                blockAnimated.Clear();
                blockScripts.Clear();
                SyncStaticAnimatedObjects();
            }
        }

        private void StreamTerrainAndObjects(int centerX, int centerY, bool isIndoor)
        {
            if (indoorOnly)
            {
                EvictOutdoorBlocks();
                return;
            }

            var radius = Math.Max(0, options.Radius);
            if (centerX != streamedBlockX || centerY != streamedBlockY || terrainBlocks.Count == 0)
            {
                streamedBlockX = centerX;
                streamedBlockY = centerY;
                options.BlockX = centerX;
                options.BlockY = centerY;

                var desiredTerrain = new HashSet<(int X, int Y)>();
                for (var x = centerX - radius; x <= centerX + radius; x++)
                    for (var y = centerY - radius; y <= centerY + radius; y++)
                        if (x >= 0 && x < 255 && y >= 0 && y < 255)
                            desiredTerrain.Add((x, y));

                List<(int X, int Y)> staleTerrain = null;
                foreach (var key in terrainBlocks.Keys)
                    if (!desiredTerrain.Contains(key))
                        (staleTerrain ??= new List<(int, int)>()).Add(key);

                if (staleTerrain != null)
                    foreach (var key in staleTerrain)
                    {
                        var old = terrainBlocks[key];
                        gl.DeleteVertexArray(old.Vao);
                        gl.DeleteBuffer(old.Vbo);
                        terrainBlocks.Remove(key);
                    }

                foreach (var (x, y) in desiredTerrain)
                {
                    var (lodDiv, stitch) = options.Lod ? TerrainBuilder.GetLod(x - centerX, y - centerY) : (1, BlockSides.None);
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

                blocks.Clear();
                blocks.AddRange(terrainBlocks.Values);
            }

            if (!options.Objects || objectLayer == null)
                return;

            var objRadius = Math.Max(0, options.ObjectRadius);
            var desiredObjects = new HashSet<(int X, int Y)>();
            for (var x = centerX - objRadius; x <= centerX + objRadius; x++)
                for (var y = centerY - objRadius; y <= centerY + objRadius; y++)
                    if (x >= 0 && x < 255 && y >= 0 && y < 255)
                        desiredObjects.Add((x, y));

            List<(int X, int Y)> staleObjects = null;
            foreach (var key in objectBlocks.Keys)
                if (!desiredObjects.Contains(key))
                    (staleObjects ??= new List<(int, int)>()).Add(key);

            var staticAnimChanged = false;
            if (staleObjects != null)
                foreach (var key in staleObjects)
                {
                    objectLayer.RemoveBlockObjects(key.X, key.Y);
                    objectBlocks.Remove(key);
                    if (blockAnimated.Remove(key))
                        staticAnimChanged = true;
                    blockScripts.Remove(key);
                }

            foreach (var (x, y) in desiredObjects)
            {
                var includeEnvCells = !(isIndoor && x == centerX && y == centerY);
                if (objectBlocks.TryGetValue((x, y), out var prevInclude) && prevInclude == includeEnvCells)
                    continue;

                var dynStart = objectBuilder.DynamicObjects.Count;
                var lightStart = objectBuilder.Lights.Count;
                var animStart = objectBuilder.StaticAnimatedObjects.Count;
                var scriptStart = objectBuilder.StaticScripts.Count;
                var draws = objectBuilder.Build(x, y, includeEnvCells);
                var blockDyn = SliceAndTrim(objectBuilder.DynamicObjects, dynStart);
                var blockLights = SliceAndTrim(objectBuilder.Lights, lightStart);
                var blockAnims = SliceAndTrim(objectBuilder.StaticAnimatedObjects, animStart);
                var blockStaticScripts = SliceAndTrim(objectBuilder.StaticScripts, scriptStart);
                objectLayer.SetBlockObjects(x, y, draws, blockDyn, blockLights, objectBuilder.BuildGfxDraws);
                objectBlocks[(x, y)] = includeEnvCells;

                if (blockAnims != null && blockAnims.Count > 0)
                {
                    blockAnimated[(x, y)] = blockAnims;
                    staticAnimChanged = true;
                }
                else if (blockAnimated.Remove((x, y)))
                    staticAnimChanged = true;

                if (blockStaticScripts != null && blockStaticScripts.Count > 0)
                {
                    var runners = new List<(PhysicsScriptRunner, StaticScriptPlacement)>(blockStaticScripts.Count);
                    foreach (var placement in blockStaticScripts)
                        AddStaticScript(runners, placement);
                    if (runners.Count > 0)
                        blockScripts[(x, y)] = runners;
                    else
                        blockScripts.Remove((x, y));
                }
                else
                    blockScripts.Remove((x, y));
            }

            if (staticAnimChanged)
                SyncStaticAnimatedObjects();
        }

        private static List<T> SliceAndTrim<T>(List<T> list, int startIndex)
        {
            var count = list.Count - startIndex;
            if (count <= 0)
                return null;

            var slice = list.GetRange(startIndex, count);
            list.RemoveRange(startIndex, count);
            return slice;
        }

        internal void UpdateSky(int dayGroup, float timeOfDay, float? lightingTimeOfDay = null)
        {
            options.SkyGroup = dayGroup;
            options.SkyTime = timeOfDay;
            if (ACE.DatLoader.DatManager.PortalDat?.RegionDesc == null)
                return;

            options.Sky = SkyState.Get(ACE.DatLoader.DatManager.PortalDat.RegionDesc, dayGroup, timeOfDay, options.Sky, lightingTimeOfDay);
            if (!indoorOnly && options.Sky.FogEnd > 0f)
                retainedIndoorFog = options.Sky;
            if (worldInitialized && objectLayer != null && !indoorOnly && options.SkyObjects)
                RebuildSkyObjects(dayGroup, timeOfDay);
            UpdateClearColor();
        }

        private void RebuildSkyObjects(int dayGroup, float timeOfDay)
        {
            objectLayer.ClearSky();
            if (ACE.DatLoader.DatManager.PortalDat?.RegionDesc == null)
                return;

            var pieceIndex = -1;
            foreach (var piece in SkyBuilder.Get(ACE.DatLoader.DatManager.PortalDat.RegionDesc, dayGroup, timeOfDay))
            {
                if (piece.IsWeather && !options.Weather)
                    continue;

                pieceIndex++;
                if (options.SkyOnly != null && !options.SkyOnly.Contains(pieceIndex))
                    continue;

                if (options.Verbose)
                    Console.WriteLine($"sky piece {piece.ModelId:X8} rot {piece.Rotation} transparent {piece.Transparent} luminosity {piece.Luminosity} maxbright {piece.MaxBright} after {piece.After} tex {piece.TexVelocity}");
                foreach (var draw in objectBuilder.BuildModel(piece.ModelId))
                {
                    if (options.Verbose)
                        Console.WriteLine("    " + draw.Surface.Description + " verts " + draw.VertexCount);
                    objectLayer.AddSky(draw, piece);
                }
            }
        }

        internal void PlaySoundWave(uint waveId, float volume, Vector3? pos)
        {
            if (audioBackend == null)
                return;

            audioBackend.PlayWave(waveId, volume, pos);
        }

        internal void PlaySoundTable(uint soundTableId, Sound soundType, Vector3? pos)
        {
            if (audioTriggers == null)
                return;

            if (pos is Vector3 p)
                audioTriggers.PlaySoundTableAt(soundTableId, soundType, p);
            else
                audioTriggers.PlayUiMediaSound(soundTableId, (uint)soundType);
        }

        internal void SpawnScript(uint scriptId, Func<Vector3> getOrigin, Func<Quaternion> getOrientation, bool indoor, Func<uint> getCellId = null)
        {
            var runner = new PhysicsScriptRunner();
            if (!runner.QueueScript(scriptId))
                return;

            AttachScriptRunner(runner, getOrigin, getOrientation, indoor, getCellId);
        }

        internal void SpawnScriptFromTable(uint scriptTableId, PlayScript scriptType, float modIntensity, Func<Vector3> getOrigin, Func<Quaternion> getOrientation, bool indoor, Func<uint> getCellId = null)
        {
            var runner = new PhysicsScriptRunner();
            if (!runner.QueueFromTable(scriptTableId, scriptType, modIntensity))
                return;

            AttachScriptRunner(runner, getOrigin, getOrientation, indoor, getCellId);
        }

        private void AttachScriptRunner(PhysicsScriptRunner runner, Func<Vector3> getOrigin, Func<Quaternion> getOrientation, bool indoor, Func<uint> getCellId)
        {
            if (audioTriggers != null)
            {
                runner.SoundTriggered = (waveId, vol) => audioTriggers.PlayWaveAt(waveId, vol, getOrigin());
                runner.SoundTableTriggered = st => audioTriggers.PlaySoundTableAt(AudioTriggerController.EorUiSoundTableId, st, getOrigin());
            }
            options.ScriptRunners.Add((runner, getOrigin, getOrientation, indoor, getCellId));
        }

        internal void RequestScreenshot(string path)
        {
            pendingScreenshotPath = path;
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

        private (Vector3 Origin, Vector3 Direction) ScreenPointToWorldRay(float fbX, float fbY)
        {
            var size = window.FramebufferSize;
            var w = Math.Max(1f, size.X);
            var h = Math.Max(1f, size.Y);
            var clampedX = Math.Clamp(fbX, 0f, w - 1f);
            var clampedY = Math.Clamp(fbY, 0f, h - 1f);
            var ndcX = 2f * clampedX / w - 1f;
            var ndcY = 1f - 2f * clampedY / h;

            var aspect = w / h;
            var view = Matrix4x4.CreateLookAt(position, position + Forward, Up);
            var projection = Matrix4x4.CreatePerspectiveFieldOfView(GetVerticalFovRadians(aspect), aspect, 0.1f, 4000f);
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
            options.OnHostClosing?.Invoke();
            foreach (var block in blocks)
            {
                gl.DeleteVertexArray(block.Vao);
                gl.DeleteBuffer(block.Vbo);
            }
            objectLayer?.Dispose();
            uiLayer?.Dispose();
            if (ownsAudioBackend)
                audioBackend?.Dispose();
            fullCache?.Dispose();
            coarseCache?.Dispose();
            if (detailTexture != 0)
                gl.DeleteTexture(detailTexture);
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
                if (followCamera != null && options.PlayerBody != null)
                {
                    // Retail mouse-look steers body yaw strictly via TurnLeft/TurnRight rate so client and server headings stay synced.
                    followCamera.YawOffset = 0f;
                    followCamera.AdjustPitch(-dy * 0.004f);
                    if (MathF.Abs(dx) > 0.25f)
                    {
                        mouseTurnSpeed = Math.Clamp(dx * 0.06f, -1.5f, 1.5f);
                        lastMouseTurnTime = elapsedSeconds;
                    }
                }
                else if (followCamera != null)
                {
                    followCamera.YawOffset -= dx * 0.004f;
                    followCamera.AdjustPitch(-dy * 0.004f);
                }
                else
                {
                    yaw -= dx * 0.004f;
                    pitch = Math.Clamp(pitch - dy * 0.004f, -1.55f, 1.55f);
                }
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
            elapsedSeconds += deltaTime;
            var keyboard = input != null && input.Keyboards.Count > 0 ? input.Keyboards[0] : null;
            var chatFocused = options.Hud != null && (options.Hud.ChatFocused || options.Hud.HasActiveConfirmation);

            if (options.OnHostPlayerInput != null && !options.SkipWorldRender && keyboard != null)
            {
                var hasFocus = !chatFocused && windowFocused;
                if (!hasFocus)
                    mouseTurnSpeed = 0f;
                else if (elapsedSeconds - lastMouseTurnTime > 0.2)
                    mouseTurnSpeed = 0f;

                options.OnHostPlayerInput(new HostPlayerInput
                {
                    HasKeyboardFocus = hasFocus,
                    WalkForward = hasFocus && (keyboard.IsKeyPressed(Key.W) || keyboard.IsKeyPressed(Key.Up)),
                    WalkBackwards = hasFocus && (keyboard.IsKeyPressed(Key.S) || keyboard.IsKeyPressed(Key.Down) || keyboard.IsKeyPressed(Key.X)),
                    TurnLeft = hasFocus && (keyboard.IsKeyPressed(Key.A) || keyboard.IsKeyPressed(Key.Left)),
                    TurnRight = hasFocus && (keyboard.IsKeyPressed(Key.D) || keyboard.IsKeyPressed(Key.Right)),
                    SideStepLeft = hasFocus && keyboard.IsKeyPressed(Key.Z),
                    SideStepRight = hasFocus && keyboard.IsKeyPressed(Key.C),
                    HoldRun = hasFocus && (keyboard.IsKeyPressed(Key.ShiftLeft) || keyboard.IsKeyPressed(Key.ShiftRight)),
                    HoldSidestep = hasFocus && (keyboard.IsKeyPressed(Key.AltLeft) || keyboard.IsKeyPressed(Key.AltRight)),
                    ToggleAutoRunPressed = hasFocus && toggleAutoRunPending,
                    JumpHeld = hasFocus && keyboard.IsKeyPressed(Key.Space),
                    CancelJumpPressed = cancelJumpPending,
                    MouseLookActive = hasFocus && (rightDragActive || middleMouseDown),
                    MouseLeftDown = hasFocus && leftMouseDown,
                    MouseTurnSpeed = hasFocus && (rightDragActive || middleMouseDown) ? mouseTurnSpeed : 0f
                });
                toggleAutoRunPending = false;
                cancelJumpPending = false;
            }

            options.OnHostUpdate?.Invoke(deltaTime, hostContext);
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
            foreach (var list in blockAnimated.Values)
                foreach (var animated in list)
                    animated.Update(deltaTime);
            foreach (var animated in indoorAnimated)
                animated.Update(deltaTime);
            foreach (var list in blockScripts.Values)
                foreach (var (runner, placement) in list)
                    runner.Update(deltaTime, placement.Origin, placement.Orientation, placement.Indoor, placement.CellId, ResolveStaticPartPose(placement));
            foreach (var (runner, placement) in indoorScripts)
                runner.Update(deltaTime, placement.Origin, placement.Orientation, placement.Indoor, placement.CellId, ResolveStaticPartPose(placement));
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
                    {
                        options.PlayerVisual.WorldOrigin = options.PlayerBody.WorldOrigin;
                        options.PlayerVisual.WorldOrientation = options.PlayerBody.Orientation;
                        options.PlayerVisual.CellId = options.PlayerBody.CellId;
                        options.PlayerVisual.Indoor = DatWorldCollision.IsIndoor(options.PlayerBody.CellId);
                    }

                    followCamera.CustomViewerSweep = options.OnViewerSweep;
                    followCamera.Update(options.PlayerBody, worldCollision, (float)deltaTime);
                    var streamCell = followCamera.ViewerCellId != 0 ? followCamera.ViewerCellId : options.PlayerBody.CellId;
                    if (options.EnableDynamicStreaming || options.OnHostUpdate != null)
                        StreamWorldAround(streamCell, followCamera.Position);

                    if (options.PlayerVisual != null)
                        options.PlayerVisual.NoDraw = followCamera.HideLocalRig;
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
                    options.PlayerVisual.WorldOrigin = options.PlayerBody.WorldOrigin;
                    options.PlayerVisual.WorldOrientation = options.PlayerBody.Orientation;
                    options.PlayerVisual.CellId = options.PlayerBody.CellId;
                    options.PlayerVisual.Indoor = DatWorldCollision.IsIndoor(options.PlayerBody.CellId);
                    if (sync.SendMoveToState && options.PlayerVisual.Motion != null)
                        options.PlayerVisual.Motion.ApplyInterpretedState(sync.Stance, sync.ForwardCommand, sync.ForwardSpeed, sync.SidestepCommand, sync.SidestepSpeed, sync.TurnCommand, sync.TurnSpeed);
                }

                followCamera.Update(options.PlayerBody, worldCollision, (float)deltaTime);
                var offlineStreamCell = followCamera.ViewerCellId != 0 ? followCamera.ViewerCellId : options.PlayerBody.CellId;
                if (options.EnableDynamicStreaming || options.OnHostUpdate != null)
                    StreamWorldAround(offlineStreamCell, followCamera.Position);

                if (options.PlayerVisual != null)
                    options.PlayerVisual.NoDraw = followCamera.HideLocalRig;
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
            if (keyboard.IsKeyPressed(Key.Keypad4))
                followCamera.YawOffset += 1.6f * camRate;
            if (keyboard.IsKeyPressed(Key.Keypad6))
                followCamera.YawOffset -= 1.6f * camRate;
            if (keyboard.IsKeyPressed(Key.Keypad8))
                followCamera.AdjustPitch(-1.2f * camRate);
            if (keyboard.IsKeyPressed(Key.Keypad2))
                followCamera.AdjustPitch(1.2f * camRate);
            if (keyboard.IsKeyPressed(Key.KeypadSubtract))
                followCamera.ZoomStep(-6f * camRate);
            if (keyboard.IsKeyPressed(Key.KeypadAdd))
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

        private void OnRender(double deltaTime)
        {
            var size = options.ScreenshotPath != null ? new Silk.NET.Maths.Vector2D<int>(options.Width, options.Height) : window.FramebufferSize;
            gl.Viewport(0, 0, (uint)size.X, (uint)size.Y);
            gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

            if (!options.SkipWorldRender)
            {
                var aspect = size.X / (float)Math.Max(1, size.Y);
                var vfov = GetVerticalFovRadians(aspect);
                lastViewportW = size.X;
                lastViewportH = size.Y;

                if (inPortalSpace)
                {
                    lastIndoorVisibility = null;
                    objectLayer?.RenderPortalTunnel(portalTunnel, vfov, aspect);
                }
                else
                {
                    var view = Matrix4x4.CreateLookAt(position, position + Forward, Up);
                    var projection = Matrix4x4.CreatePerspectiveFieldOfView(vfov, aspect, 0.1f, 4000f);
                    lastView = view;
                    lastProjection = projection;
                    var viewProjection = view * projection;
                    // Retail multiplies zfar by 4 for the sky pass so wide cloud decks (~16 km) are not clipped.
                    var skyViewProjection = view * Matrix4x4.CreatePerspectiveFieldOfView(vfov, aspect, 0.1f, 16000f);

                    PortalVisibilityResult indoorVis = null;
                    if (viewerIndoorScene != null)
                        indoorVis = PortalVisibility.Compute(viewerIndoorScene, position, viewProjection);
                    lastIndoorVisibility = indoorVis;

                    var allEmitters = CollectAllEmitters();
                    var renderOutdoor = !indoorOnly && (indoorVis == null || indoorVis.SeesOutside);
                    if (renderOutdoor)
                    {
                        objectLayer?.RenderSky(skyViewProjection, position, options.Sky, false);

                        gl.UseProgram(program);
                        gl.UniformMatrix4(viewProjLocation, 1, false, (float*)&viewProjection);
                        gl.Uniform3(eyeLocation, position.X, position.Y, position.Z);
                        var forward = Forward;
                        gl.Uniform3(forwardLocation, forward.X, forward.Y, forward.Z);
                        SetSkyUniforms();
                        gl.ActiveTexture(TextureUnit.Texture1);
                        gl.BindTexture(TextureTarget.Texture2D, detailTexture);

                        // Surfaces are merged when a visible block first needs them; a screenshot has one frame, so it gets them all at once.
                        var budget = options.ScreenshotPath != null ? int.MaxValue : MergesPerFrame;
                        fullCache.BeginFrame();
                        coarseCache.BeginFrame();
                        var planes = GetFrustumPlanes(viewProjection);
                        var visible = new List<DrawBlock>();
                        var culled = 0;
                        var waiting = 0;
                        var clock = System.Diagnostics.Stopwatch.StartNew();
                        foreach (var block in blocks)
                        {
                            if (!InFrustum(planes, block))
                                culled++;
                            else if (!(block.Coarse ? coarseCache : fullCache).Ensure(block.Surfaces, ref budget))
                                waiting++;
                            else
                                visible.Add(block);
                        }

                        fullCache.Flush();
                        coarseCache.Flush();
                        gl.ActiveTexture(TextureUnit.Texture0);

                        foreach (var block in visible)
                        {
                            var cache = block.Coarse ? coarseCache : fullCache;
                            gl.Uniform1(detailEnabledLocation, hasDetail && !block.Coarse ? 1 : 0);
                            gl.BindTexture(TextureTarget.Texture2DArray, cache.Array);
                            gl.ActiveTexture(TextureUnit.Texture2);
                            gl.BindTexture(TextureTarget.Texture1D, cache.SlotMap);
                            gl.ActiveTexture(TextureUnit.Texture0);
                            gl.BindVertexArray(block.Vao);
                            gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)block.Count);
                        }

                        if (options.Verbose && !reported)
                        {
                            reported = true;
                            gl.Finish();
                            Console.WriteLine($"first frame: {visible.Count} blocks drawn, {culled} outside the view, {waiting} waiting for textures; {fullCache.Merges} full and {coarseCache.Merges} coarse surfaces merged and uploaded in {clock.ElapsedMilliseconds} ms, {(fullCache.Merges * (long)builder.MergeSize * builder.MergeSize + coarseCache.Merges * (long)Math.Max(8, builder.MergeSize / 4) * Math.Max(8, builder.MergeSize / 4)) * 4 / 1048576} MB resident");
                        }

                        var outdoorAnimFilter = viewerIndoorScene != null
                            ? (Func<AnimatedObject, bool>)(obj => !(obj.Indoor && (obj.CellId == 0 || viewerIndoorScene.Cells.ContainsKey(obj.CellId))))
                            : null;
                        objectLayer?.Render(viewProjection, position, options.Sky, false, outdoorAnimFilter);
                        if (allEmitters != null)
                        {
                            var outdoorParticleFilter = viewerIndoorScene != null
                                ? (Func<ParticleEmitter, bool>)(e => !(e.Indoor && (e.CellId == 0 || viewerIndoorScene.Cells.ContainsKey(e.CellId))))
                                : null;
                            objectLayer?.RenderParticles(allEmitters, viewProjection, position, options.Sky, false, outdoorParticleFilter);
                        }
                        objectLayer?.RenderSky(skyViewProjection, position, options.Sky, true);
                    }

                    if (viewerIndoorScene != null)
                    {
                        // Retail PView::DrawCells: when standing inside a SeenOutside building, clear Z before stamping outside portals and drawing the viewer's own rooms so terrain never covers basements.
                        if (renderOutdoor)
                            gl.Clear(ClearBufferMask.DepthBufferBit);

                        objectLayer?.RenderViewerIndoorScene(viewProjection, position, options.Sky, retainedIndoorFog, indoorOnly, size.X, size.Y, indoorVis, allEmitters);
                    }
                }
            }

            if (ActiveScreen != null && uiLayer != null)
            {
                ActiveScreen.Layout(size.X, size.Y);
                ActiveScreen.BuildDrawList(uiDrawList, uiLayer.GetTextureSize, null, uiLayer.ResolveItemIconTexture);
                uiLayer.Render(uiDrawList, size.X, size.Y);
                if (ActiveScreen is CharGenController cg)
                    SetCharacterPreview(cg.GetPreviewState());
            }

            if (characterPreview.Visible && previewCharacter != null && objectLayer != null)
            {
                var vp = characterPreview.Viewport.Intersect(new UiRect(0, 0, size.X, size.Y));
                if (vp.Width > 0 && vp.Height > 0)
                {
                    var glY = size.Y - vp.Bottom;
                    gl.Enable(EnableCap.ScissorTest);
                    gl.Scissor(vp.X, glY, (uint)vp.Width, (uint)vp.Height);
                    gl.Viewport(vp.X, glY, (uint)vp.Width, (uint)vp.Height);
                    gl.Clear(ClearBufferMask.DepthBufferBit);

                    var previewAspect = (float)vp.Width / vp.Height;
                    objectLayer.RenderCharacterPreview(previewCharacter, previewBackground, characterPreview.CameraPosition, characterPreview.HeadingDegrees, 45f * (MathF.PI / 180f), previewAspect);

                    gl.Disable(EnableCap.ScissorTest);
                    gl.Viewport(0, 0, (uint)size.X, (uint)size.Y);
                }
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
        }

        private const int MergesPerFrame = 4;

        private List<ParticleEmitter> CollectAllEmitters()
        {
            List<ParticleEmitter> list = null;
            foreach (var r in options.ScriptRunners)
                AddEmitters(ref list, r.Runner);
            foreach (var group in blockScripts.Values)
                foreach (var (runner, _) in group)
                    AddEmitters(ref list, runner);
            foreach (var (runner, _) in indoorScripts)
                AddEmitters(ref list, runner);
            foreach (var anim in options.AnimatedObjects)
                CollectAnimatedEmitters(ref list, anim);
            foreach (var group in blockAnimated.Values)
                foreach (var anim in group)
                    CollectAnimatedEmitters(ref list, anim);
            foreach (var anim in indoorAnimated)
                CollectAnimatedEmitters(ref list, anim);
            return list;
        }

        private static void CollectAnimatedEmitters(ref List<ParticleEmitter> list, AnimatedObject obj)
        {
            if (obj == null)
                return;

            AddEmitters(ref list, obj.ScriptRunner);
            foreach (var child in obj.Children)
                CollectAnimatedEmitters(ref list, child.Child);
        }

        private static void AddEmitters(ref List<ParticleEmitter> list, PhysicsScriptRunner runner)
        {
            if (runner == null || runner.Emitters.Count == 0)
                return;

            list ??= new List<ParticleEmitter>();
            list.AddRange(runner.Emitters);
        }

        // Left, right, bottom and top planes of the view frustum (a, b, c, d with the normal pointing in), from the row-vector view projection.
        private static Vector4[] GetFrustumPlanes(Matrix4x4 m)
        {
            var w = new Vector4(m.M14, m.M24, m.M34, m.M44);
            var x = new Vector4(m.M11, m.M21, m.M31, m.M41);
            var y = new Vector4(m.M12, m.M22, m.M32, m.M42);
            return new[] { w + x, w - x, w + y, w - y };
        }

        private static bool InFrustum(Vector4[] planes, DrawBlock block)
        {
            foreach (var plane in planes)
            {
                var x = plane.X >= 0 ? block.Max.X : block.Min.X;
                var y = plane.Y >= 0 ? block.Max.Y : block.Min.Y;
                var z = plane.Z >= 0 ? block.Max.Z : block.Min.Z;
                if (plane.X * x + plane.Y * y + plane.Z * z + plane.W < 0)
                    return false;
            }

            return true;
        }

        private void SetSkyUniforms()
        {
            var sky = options.Sky;
            var ambient = sky.AmbientColor * sky.AmbientLevel;
            gl.Uniform3(gl.GetUniformLocation(program, "uSunVector"), sky.SunVector.X, sky.SunVector.Y, sky.SunVector.Z);
            gl.Uniform3(gl.GetUniformLocation(program, "uSunColor"), sky.SunColor.X, sky.SunColor.Y, sky.SunColor.Z);
            gl.Uniform3(gl.GetUniformLocation(program, "uAmbient"), ambient.X, ambient.Y, ambient.Z);
            gl.Uniform2(gl.GetUniformLocation(program, "uFogRange"), sky.FogStart, sky.FogEnd);
            gl.Uniform3(gl.GetUniformLocation(program, "uFogColor"), sky.FogColor.X, sky.FogColor.Y, sky.FogColor.Z);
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

        private void UploadTextures(TerrainTextures textures, bool reserveCapacity)
        {
            var capacity = (int)Math.Max(1, options.TextureBudgetMb * 1048576L / ((long)textures.MergedSize * textures.MergedSize * 4));
            var coarseCapacity = (int)Math.Max(1, options.TextureBudgetMb * 1048576L / ((long)textures.MergedLodSize * textures.MergedLodSize * 4));
            fullCache = new SurfaceCache(gl, textures.MergedSize, builder.FullSurfaceCount, capacity, i => builder.MergeSurface(false, i), options.Trilinear, reserveCapacity);
            coarseCache = new SurfaceCache(gl, textures.MergedLodSize, builder.CoarseSurfaceCount, coarseCapacity, i => builder.MergeSurface(true, i), options.Trilinear, reserveCapacity);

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

            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            var surfaces = new HashSet<int>();
            for (var i = 0; i < block.Vertices.Length; i += TerrainBlock.FloatsPerVertex)
            {
                var point = new Vector3(block.Vertices[i], block.Vertices[i + 1], block.Vertices[i + 2]);
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
                surfaces.Add((int)block.Vertices[i + 8]);
            }

            return new DrawBlock { Vao = vao, Vbo = vbo, Count = block.VertexCount, LodDiv = lodDiv, Stitch = stitch, Coarse = block.LodDiv > 1, Surfaces = surfaces.ToArray(), Min = min, Max = max };
        }

        private void Attribute(uint index, int components, int floatOffset, uint stride)
        {
            gl.VertexAttribPointer(index, components, VertexAttribPointerType.Float, false, stride, (void*)(floatOffset * sizeof(float)));
            gl.EnableVertexAttribArray(index);
        }
    }
}
