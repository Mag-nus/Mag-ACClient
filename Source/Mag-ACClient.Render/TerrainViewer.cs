using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;

using Mag_ACClient.Assets;
using Mag_ACClient.Audio;
using Mag_ACClient.Physics;
using Mag_ACClient.UI;

namespace Mag_ACClient.Render
{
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

        public float FovDegrees = 60f;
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
        public List<(PhysicsScriptRunner Runner, Func<Vector3> Origin, Func<Quaternion> Orientation, bool Indoor)> ScriptRunners { get; } = new List<(PhysicsScriptRunner, Func<Vector3>, Func<Quaternion>, bool)>();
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
        private ObjectLayer objectLayer;
        private UiLayer uiLayer;
        private IAudioBackend audioBackend;
        private bool ownsAudioBackend;
        private AudioTriggerController audioTriggers;
        private readonly UiDrawList uiDrawList = new UiDrawList();
        private SurfaceCache fullCache;
        private SurfaceCache coarseCache;
        private bool reported;
        private uint screenshotBuffer;
        private uint detailTexture;
        private int viewProjLocation;
        private int eyeLocation;
        private int forwardLocation;
        private int detailEnabledLocation;
        private bool hasDetail;
        private bool indoorOnly;
        private readonly List<DrawBlock> blocks = new List<DrawBlock>();

        private sealed class DrawBlock
        {
            public uint Vao;
            public uint Vbo;
            public int Count;
            public bool Coarse;
            public int[] Surfaces;
            public Vector3 Min;
            public Vector3 Max;
        }

        private Vector3 position;
        private float yaw;
        private float pitch;
        private Vector2 lastMouse;
        private bool looking;
        private bool screenshotTaken;
        private DatWorldCollision worldCollision;
        private PlayerMovementController playerController;
        private FollowCamera followCamera;
        private double elapsedSeconds;
        private bool wasFirstPersonKey;

        private IUiScreen ActiveScreen => options.Screen ?? options.Hud;

        public TerrainViewer(TerrainViewerOptions options)
        {
            this.options = options;
        }

        public void Run()
        {
            var borderless = options.Features != null && options.Features.BorderlessWorldWindow && !options.SkipWorldRender && options.ScreenshotPath == null;
            var windowOptions = WindowOptions.Default with
            {
                Size = new Vector2D<int>(options.Width, options.Height),
                Title = "Mag-ACClient",
                API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.ForwardCompatible, new APIVersion(3, 3)),
                PreferredDepthBufferBits = 24,
                IsVisible = options.ScreenshotPath == null,
                WindowBorder = borderless ? WindowBorder.Hidden : WindowBorder.Resizable,
                VSync = true
            };

            window = Window.Create(windowOptions);
            window.Load += OnLoad;
            window.Update += OnUpdate;
            window.Render += OnRender;
            window.Closing += OnClosing;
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
                program = CreateProgram();
                viewProjLocation = gl.GetUniformLocation(program, "uViewProj");
                eyeLocation = gl.GetUniformLocation(program, "uEye");
                forwardLocation = gl.GetUniformLocation(program, "uForward");

                var clock = System.Diagnostics.Stopwatch.StartNew();
                builder = new TerrainBuilder { TextureDetail = options.TextureDetail, Use2005TextureRescaling = features.Use2005TextureDetailMenu };
                var isIndoor = (options.CameraCell & 0xFFFF) >= 0x0100;
                var objectBuilder = new ObjectBuilder(builder);
                Vector3? indoorOrigin = null;
                List<ObjectDraw> indoorDraws = null;
                if (isIndoor)
                {
                    indoorDraws = objectBuilder.BuildIndoor(options.CameraCell, out var seenOutside, out indoorOrigin);
                    indoorOnly = !seenOutside;
                    if (indoorOnly)
                        gl.ClearColor(0f, 0f, 0f, 1f);
                }

                var terrain = new List<TerrainBlock>();
                if (!indoorOnly)
                    for (var x = options.BlockX - options.Radius; x <= options.BlockX + options.Radius; x++)
                        for (var y = options.BlockY - options.Radius; y <= options.BlockY + options.Radius; y++)
                            if (x >= 0 && x < 255 && y >= 0 && y < 255)
                            {
                                var (lodDiv, stitch) = options.Lod ? TerrainBuilder.GetLod(x - options.BlockX, y - options.BlockY) : (1, BlockSides.None);
                                terrain.Add(builder.Build(x, y, lodDiv, stitch));
                            }

                var loaded = clock.ElapsedMilliseconds;
                var textures = builder.GetTextures();
                UploadTextures(textures);
                foreach (var block in terrain)
                    UploadBlock(block);
                if (options.Objects)
                {
                    objectLayer = new ObjectLayer(gl, options.Trilinear);
                    if (indoorDraws != null)
                        foreach (var draw in indoorDraws)
                            objectLayer.AddViewerIndoor(draw);

                    if (!indoorOnly)
                        for (var x = options.BlockX - options.ObjectRadius; x <= options.BlockX + options.ObjectRadius; x++)
                            for (var y = options.BlockY - options.ObjectRadius; y <= options.BlockY + options.ObjectRadius; y++)
                                if (x >= 0 && x < 255 && y >= 0 && y < 255)
                                    foreach (var draw in objectBuilder.Build(x, y, !(isIndoor && x == options.BlockX && y == options.BlockY)))
                                        objectLayer.Add(draw);

                    objectLayer.AddDynamicObjects(objectBuilder.DynamicObjects, objectBuilder.BuildGfxDraws);
                    objectLayer.AddDynamicObjects(objectBuilder.ViewerIndoorDynamicObjects, objectBuilder.BuildGfxDraws, viewerIndoor: true);
                    objectLayer.SetObjectBuilder(objectBuilder);
                    if (options.AnimatedObjects.Count > 0)
                        objectLayer.AddAnimatedObjects(options.AnimatedObjects, objectBuilder);
                    objectLayer.SetPointLights(objectBuilder.Lights);

                    if (!indoorOnly && options.SkyGroup != null && options.SkyObjects)
                    {
                        var pieceIndex = -1;
                        foreach (var piece in SkyBuilder.Get(ACE.DatLoader.DatManager.PortalDat.RegionDesc, options.SkyGroup.Value, options.SkyTime))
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

                    if (options.Verbose)
                        Console.WriteLine($"{objectLayer.DrawCount} object draws, {objectLayer.TextureCount} object textures, objects built in {clock.ElapsedMilliseconds - loaded} ms");
                }
                if (options.Verbose)
                    Console.WriteLine($"{terrain.Count} landblocks in {loaded} ms (including the source textures read), {builder.FullSurfaceCount} full and {builder.CoarseSurfaceCount} coarse surfaces, {fullCache.Capacity} and {coarseCache.Capacity} texture layers of {textures.MergedSize} and {textures.MergedLodSize} px reserved");

                position = options.CameraPosition ?? (indoorOrigin is Vector3 io ? io + new Vector3(0f, 0f, 1.5f) : new Vector3((options.BlockX + 0.5f) * TerrainBuilder.BlockLength, (options.BlockY - 0.2f) * TerrainBuilder.BlockLength, 150f));
                yaw = options.Yaw;
                pitch = options.Pitch;

                if (options.PlayerBody != null)
                {
                    worldCollision = new DatWorldCollision();
                    playerController = new PlayerMovementController
                    {
                        RunRateDivisor = features.RunRateDivisor,
                        JumpHeightDivisor = features.JumpHeightDivisor,
                        ImmediateHoldRunMoveToState = features.ImmediateHoldRunMoveToState,
                        LiveRunRateReissue = features.LiveRunRateReissue
                    };
                    followCamera = new FollowCamera();
                    followCamera.Update(options.PlayerBody, worldCollision, 0f);
                    position = followCamera.Position;
                }
            }
            else
                gl.ClearColor(0f, 0f, 0f, 1f);

            if (audioTriggers != null)
            {
                foreach (var anim in options.AnimatedObjects)
                {
                    anim.SoundTriggered = (waveId, vol, pos) => audioTriggers.PlayWaveAt(waveId, vol, pos);
                    anim.SoundTableTriggered = (tableId, st, pos) => audioTriggers.PlaySoundTableAt(tableId, st, pos);
                }
                foreach (var (runner, getOrigin, _, _) in options.ScriptRunners)
                {
                    runner.SoundTriggered = (waveId, vol) => audioTriggers.PlayWaveAt(waveId, vol, getOrigin());
                    runner.SoundTableTriggered = st => audioTriggers.PlaySoundTableAt(AudioTriggerController.EorUiSoundTableId, st, getOrigin());
                }
            }

            if (ActiveScreen != null)
            {
                uiLayer = new UiLayer(gl);
                if (audioTriggers != null)
                    ActiveScreen.UiSoundTriggered = (tableOrWave, st) => audioTriggers.PlayUiMediaSound(tableOrWave, st);
            }

            if (options.ScreenshotPath == null)
            {
                input = window.CreateInput();
                foreach (var mouse in input.Mice)
                {
                    mouse.MouseDown += (m, button) =>
                    {
                        if (button == MouseButton.Left && ActiveScreen != null && ActiveScreen.HandleMouseDown((int)m.Position.X, (int)m.Position.Y))
                            return;
                        looking |= button == MouseButton.Right;
                    };
                    mouse.MouseUp += (_, button) =>
                    {
                        if (button == MouseButton.Left)
                            ActiveScreen?.HandleMouseUp();
                        looking &= button != MouseButton.Right;
                    };
                    mouse.MouseMove += OnMouseMove;
                    mouse.Scroll += (m, scroll) =>
                    {
                        if (ActiveScreen != null && ActiveScreen.HandleScroll((int)m.Position.X, (int)m.Position.Y, (int)MathF.Sign(scroll.Y)))
                            return;
                        followCamera?.Zoom(-scroll.Y * 0.5f);
                    };
                }
                foreach (var kb in input.Keyboards)
                {
                    kb.KeyChar += (_, c) => ActiveScreen?.HandleChar(c);
                    kb.KeyDown += (_, key, _) =>
                    {
                        if (options.Hud != null && options.Hud.ChatFocused)
                        {
                            if (key == Key.Enter)
                                options.Hud.HandleChar('\r');
                            else if (key == Key.Backspace)
                                options.Hud.HandleChar('\b');
                        }
                    };
                }
            }
        }

        private void OnClosing()
        {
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

        private void OnMouseMove(IMouse mouse, Vector2 point)
        {
            ActiveScreen?.HandleMouseMove((int)point.X, (int)point.Y);
            if (looking)
            {
                var dx = point.X - lastMouse.X;
                var dy = point.Y - lastMouse.Y;
                if (followCamera != null)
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
            audioBackend?.SetListener(position, Forward, Up);
            objectLayer?.Update((float)deltaTime);
            foreach (var animated in options.AnimatedObjects)
                animated.Update(deltaTime);
            foreach (var (runner, getOrigin, getRot, indoor) in options.ScriptRunners)
                runner.Update(deltaTime, getOrigin(), getRot(), indoor);
            if (input == null)
                return;

            var keyboard = input.Keyboards[0];
            if (keyboard.IsKeyPressed(Key.Escape))
                window.Close();

            if (options.PlayerBody != null && playerController != null && followCamera != null)
            {
                var vDown = keyboard.IsKeyPressed(Key.V);
                if (vDown && !wasFirstPersonKey)
                    followCamera.FirstPerson = !followCamera.FirstPerson;
                wasFirstPersonKey = vDown;

                var moveInput = new MovementInput
                {
                    Forward = (keyboard.IsKeyPressed(Key.W) ? 1 : 0) - (keyboard.IsKeyPressed(Key.S) ? 1 : 0),
                    Strafe = (keyboard.IsKeyPressed(Key.E) ? 1 : 0) - (keyboard.IsKeyPressed(Key.Q) ? 1 : 0),
                    Turn = (keyboard.IsKeyPressed(Key.D) ? 1 : 0) - (keyboard.IsKeyPressed(Key.A) ? 1 : 0),
                    Run = keyboard.IsKeyPressed(Key.ShiftLeft) || keyboard.IsKeyPressed(Key.ShiftRight),
                    JumpHeld = keyboard.IsKeyPressed(Key.Space)
                };

                var sync = playerController.Update(options.PlayerBody, worldCollision, moveInput, (float)deltaTime, elapsedSeconds);
                if (options.PlayerVisual != null)
                {
                    options.PlayerVisual.WorldOrigin = options.PlayerBody.WorldOrigin;
                    options.PlayerVisual.WorldOrientation = options.PlayerBody.Orientation;
                    options.PlayerVisual.Indoor = DatWorldCollision.IsIndoor(options.PlayerBody.CellId);
                    options.PlayerVisual.NoDraw = followCamera.FirstPerson;
                    if (sync.SendMoveToState && options.PlayerVisual.Motion != null)
                        options.PlayerVisual.Motion.ApplyInterpretedState(sync.Stance, sync.ForwardCommand, sync.ForwardSpeed, sync.SidestepCommand, sync.SidestepSpeed, sync.TurnCommand, sync.TurnSpeed);
                }

                followCamera.Update(options.PlayerBody, worldCollision, (float)deltaTime);
                position = followCamera.Position;
                return;
            }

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

        private void OnRender(double deltaTime)
        {
            var size = options.ScreenshotPath != null ? new Silk.NET.Maths.Vector2D<int>(options.Width, options.Height) : window.FramebufferSize;
            gl.Viewport(0, 0, (uint)size.X, (uint)size.Y);
            gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

            if (!options.SkipWorldRender)
            {
                var view = Matrix4x4.CreateLookAt(position, position + Forward, Up);
                var projection = Matrix4x4.CreatePerspectiveFieldOfView(options.FovDegrees * MathF.PI / 180f, size.X / (float)size.Y, 0.5f, 6000f);
                var viewProjection = view * projection;
                // Retail multiplies zfar by 4 for the sky pass so wide cloud decks (~20 km) are not clipped.
                var skyViewProjection = view * Matrix4x4.CreatePerspectiveFieldOfView(options.FovDegrees * MathF.PI / 180f, size.X / (float)size.Y, 0.5f, 24000f);

                if (!indoorOnly)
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
                }

                objectLayer?.Render(viewProjection, position, options.Sky, indoorOnly);
                if (options.ScriptRunners.Count > 0)
                    objectLayer?.RenderParticles(options.ScriptRunners.SelectMany(r => r.Runner.Emitters), viewProjection, position, options.Sky, indoorOnly);
                if (!indoorOnly)
                    objectLayer?.RenderSky(skyViewProjection, position, options.Sky, true);

                // Retail PView::DrawCells: when standing inside a SeenOutside building, clear Z before drawing the viewer's own rooms so terrain never covers basements.
                if (!indoorOnly && (options.CameraCell & 0xFFFF) >= 0x0100)
                    gl.Clear(ClearBufferMask.DepthBufferBit);
                objectLayer?.RenderViewerIndoor(viewProjection, position, options.Sky, indoorOnly);
            }

            if (ActiveScreen != null && uiLayer != null)
            {
                ActiveScreen.Layout(size.X, size.Y);
                ActiveScreen.BuildDrawList(uiDrawList, uiLayer.GetTextureSize, null, uiLayer.ResolveItemIconTexture);
                uiLayer.Render(uiDrawList, size.X, size.Y);
            }

            if (options.ScreenshotPath != null && !screenshotTaken)
            {
                screenshotTaken = true;
                SaveScreenshot(size.X, size.Y);
                window.Close();
            }
        }

        private const int MergesPerFrame = 4;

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

        private void SaveScreenshot(int width, int height)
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

            PngWriter.Save(options.ScreenshotPath, width, height, flipped);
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

        private void UploadTextures(TerrainTextures textures)
        {
            var capacity = (int)Math.Max(1, options.TextureBudgetMb * 1048576L / ((long)textures.MergedSize * textures.MergedSize * 4));
            var coarseCapacity = (int)Math.Max(1, options.TextureBudgetMb * 1048576L / ((long)textures.MergedLodSize * textures.MergedLodSize * 4));
            fullCache = new SurfaceCache(gl, textures.MergedSize, builder.FullSurfaceCount, capacity, i => builder.MergeSurface(false, i), options.Trilinear);
            coarseCache = new SurfaceCache(gl, textures.MergedLodSize, builder.CoarseSurfaceCount, coarseCapacity, i => builder.MergeSurface(true, i), options.Trilinear);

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

        private void UploadBlock(TerrainBlock block)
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

            blocks.Add(new DrawBlock { Vao = vao, Vbo = vbo, Count = block.VertexCount, Coarse = block.LodDiv > 1, Surfaces = surfaces.ToArray(), Min = min, Max = max });
        }

        private void Attribute(uint index, int components, int floatOffset, uint stride)
        {
            gl.VertexAttribPointer(index, components, VertexAttribPointerType.Float, false, stride, (void*)(floatOffset * sizeof(float)));
            gl.EnableVertexAttribArray(index);
        }
    }
}
