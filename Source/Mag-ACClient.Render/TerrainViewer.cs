using System;
using System.Collections.Generic;
using System.Numerics;

using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;

using Mag_ACClient.Assets;

namespace Mag_ACClient.Render
{
    public sealed class TerrainViewerOptions
    {
        public int BlockX;
        public int BlockY;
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
uniform sampler2D uDetail;
uniform float uDetailTiling;
uniform bool uDetailEnabled;
uniform vec3 uFogColor;
out vec4 oColor;

void main()
{
    vec3 color = texture(uMerged, vec3(vUv, vLayer)).rgb;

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
        private uint mergedTextures;
        private uint mergedLodTextures;
        private uint detailTexture;
        private int viewProjLocation;
        private int eyeLocation;
        private int forwardLocation;
        private readonly List<(uint vao, uint vbo, int count, bool coarse)> blocks = new List<(uint, uint, int, bool)>();

        private Vector3 position;
        private float yaw;
        private float pitch;
        private Vector2 lastMouse;
        private bool looking;
        private bool screenshotTaken;

        public TerrainViewer(TerrainViewerOptions options)
        {
            this.options = options;
        }

        public void Run()
        {
            var windowOptions = WindowOptions.Default with
            {
                Size = new Vector2D<int>(options.Width, options.Height),
                Title = "Mag-ACClient",
                API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.ForwardCompatible, new APIVersion(3, 3)),
                PreferredDepthBufferBits = 24,
                IsVisible = options.ScreenshotPath == null,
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
            gl.ClearColor(0.45f, 0.62f, 0.85f, 1f);

            program = CreateProgram();
            viewProjLocation = gl.GetUniformLocation(program, "uViewProj");
            eyeLocation = gl.GetUniformLocation(program, "uEye");
            forwardLocation = gl.GetUniformLocation(program, "uForward");

            var clock = System.Diagnostics.Stopwatch.StartNew();
            var builder = new TerrainBuilder { TextureDetail = options.TextureDetail };
            var terrain = new List<TerrainBlock>();
            for (var x = options.BlockX - options.Radius; x <= options.BlockX + options.Radius; x++)
                for (var y = options.BlockY - options.Radius; y <= options.BlockY + options.Radius; y++)
                    if (x >= 0 && x < 255 && y >= 0 && y < 255)
                        {
                        var (lodDiv, stitch) = options.Lod ? TerrainBuilder.GetLod(x - options.BlockX, y - options.BlockY) : (1, BlockSides.None);
                        terrain.Add(builder.Build(x, y, lodDiv, stitch));
                    }

            var loaded = clock.ElapsedMilliseconds;
            var textures = builder.GetTextures();
            var merged = clock.ElapsedMilliseconds;
            UploadTextures(textures);
            foreach (var block in terrain)
                UploadBlock(block);
            if (options.Verbose)
                Console.WriteLine($"{terrain.Count} landblocks in {loaded} ms (including the source textures read), {textures.Merged.Length} full and {textures.MergedLod.Length} coarse surfaces of {textures.MergedSize} and {textures.MergedLodSize} px merged in {merged - loaded} ms, uploaded in {clock.ElapsedMilliseconds - merged} ms, {(textures.Merged.Length * (long)textures.MergedSize * textures.MergedSize + textures.MergedLod.Length * (long)textures.MergedLodSize * textures.MergedLodSize) * 4 / 1048576} MB");

            position = options.CameraPosition ?? new Vector3((options.BlockX + 0.5f) * TerrainBuilder.BlockLength, (options.BlockY - 0.2f) * TerrainBuilder.BlockLength, 150f);
            yaw = options.Yaw;
            pitch = options.Pitch;

            if (options.ScreenshotPath == null)
            {
                input = window.CreateInput();
                foreach (var mouse in input.Mice)
                {
                    mouse.MouseDown += (_, button) => looking |= button == MouseButton.Right;
                    mouse.MouseUp += (_, button) => looking &= button != MouseButton.Right;
                    mouse.MouseMove += OnMouseMove;
                }
            }
        }

        private void OnClosing()
        {
            foreach (var (vao, vbo, _, _) in blocks)
            {
                gl.DeleteVertexArray(vao);
                gl.DeleteBuffer(vbo);
            }
            gl.DeleteTexture(mergedTextures);
            gl.DeleteTexture(mergedLodTextures);
            gl.DeleteTexture(detailTexture);
            gl.DeleteProgram(program);
        }

        private void OnMouseMove(IMouse mouse, Vector2 point)
        {
            if (looking)
            {
                yaw -= (point.X - lastMouse.X) * 0.004f;
                pitch = Math.Clamp(pitch - (point.Y - lastMouse.Y) * 0.004f, -1.55f, 1.55f);
            }
            lastMouse = point;
        }

        private Vector3 Forward => options.Orientation is Quaternion orientation ? Vector3.Transform(Vector3.UnitY, orientation) : new Vector3(MathF.Cos(pitch) * -MathF.Sin(yaw), MathF.Cos(pitch) * MathF.Cos(yaw), MathF.Sin(pitch));

        private Vector3 Up => options.Orientation is Quaternion orientation ? Vector3.Transform(Vector3.UnitZ, orientation) : Vector3.UnitZ;

        private void OnUpdate(double deltaTime)
        {
            if (input == null)
                return;

            var keyboard = input.Keyboards[0];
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
            if (keyboard.IsKeyPressed(Key.Escape))
                window.Close();
        }

        private void OnRender(double deltaTime)
        {
            var size = window.FramebufferSize;
            gl.Viewport(0, 0, (uint)size.X, (uint)size.Y);
            gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

            var view = Matrix4x4.CreateLookAt(position, position + Forward, Up);
            var projection = Matrix4x4.CreatePerspectiveFieldOfView(options.FovDegrees * MathF.PI / 180f, size.X / (float)size.Y, 0.5f, 6000f);
            var viewProjection = view * projection;

            gl.UseProgram(program);
            gl.UniformMatrix4(viewProjLocation, 1, false, (float*)&viewProjection);
            gl.Uniform3(eyeLocation, position.X, position.Y, position.Z);
            var forward = Forward;
            gl.Uniform3(forwardLocation, forward.X, forward.Y, forward.Z);
            SetSkyUniforms();
            gl.ActiveTexture(TextureUnit.Texture1);
            gl.BindTexture(TextureTarget.Texture2D, detailTexture);
            gl.ActiveTexture(TextureUnit.Texture0);

            foreach (var (vao, _, count, coarse) in blocks)
            {
                gl.BindTexture(TextureTarget.Texture2DArray, coarse ? mergedLodTextures : mergedTextures);
                gl.BindVertexArray(vao);
                gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)count);
            }

            if (options.ScreenshotPath != null && !screenshotTaken)
            {
                screenshotTaken = true;
                SaveScreenshot(size.X, size.Y);
                window.Close();
            }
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
                Array.Copy(pixels, (height - 1 - y) * width * 4, flipped, y * width * 4, width * 4);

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
            mergedTextures = UploadArray(textures.MergedSize, textures.Merged, TextureWrapMode.ClampToEdge);
            mergedLodTextures = UploadArray(textures.MergedLodSize, textures.MergedLod, TextureWrapMode.ClampToEdge);

            gl.UseProgram(program);
            gl.Uniform1(gl.GetUniformLocation(program, "uMerged"), 0);
            gl.Uniform1(gl.GetUniformLocation(program, "uDetail"), 1);

            var detailEnabled = options.LandscapeDetail && textures.Detail != null;
            gl.Uniform1(gl.GetUniformLocation(program, "uDetailEnabled"), detailEnabled ? 1 : 0);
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

        private uint UploadArray(int size, byte[][] layers, TextureWrapMode wrap)
        {
            var id = gl.GenTexture();
            gl.BindTexture(TextureTarget.Texture2DArray, id);
            gl.TexImage3D(TextureTarget.Texture2DArray, 0, (int)InternalFormat.Rgba8, (uint)size, (uint)size, (uint)Math.Max(layers.Length, 1), 0, PixelFormat.Rgba, PixelType.UnsignedByte, null);

            for (var i = 0; i < layers.Length; i++)
                fixed (byte* p = layers[i])
                    gl.TexSubImage3D(TextureTarget.Texture2DArray, 0, 0, 0, i, (uint)size, (uint)size, 1, PixelFormat.Rgba, PixelType.UnsignedByte, p);

            gl.GenerateMipmap(TextureTarget.Texture2DArray);
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMinFilter, (int)(options.Trilinear ? TextureMinFilter.LinearMipmapLinear : TextureMinFilter.LinearMipmapNearest));
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureWrapS, (int)wrap);
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureWrapT, (int)wrap);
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

            blocks.Add((vao, vbo, block.VertexCount, block.LodDiv > 1));
        }

        private void Attribute(uint index, int components, int floatOffset, uint stride)
        {
            gl.VertexAttribPointer(index, components, VertexAttribPointerType.Float, false, stride, (void*)(floatOffset * sizeof(float)));
            gl.EnableVertexAttribArray(index);
        }
    }
}
