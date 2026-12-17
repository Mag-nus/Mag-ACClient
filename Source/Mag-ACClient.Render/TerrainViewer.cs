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
out vec3 vNormal;
out vec2 vUv;
flat out float vLayer;
void main()
{
    vNormal = aNormal;
    vUv = aUv;
    vLayer = aLayer;
    gl_Position = uViewProj * vec4(aPosition, 1.0);
}";

        private const string FragmentShader = @"#version 330 core
in vec3 vNormal;
in vec2 vUv;
flat in float vLayer;
uniform sampler2DArray uTextures;
out vec4 oColor;
void main()
{
    vec3 sun = normalize(vec3(-0.4, -0.3, 0.85));
    float light = 0.35 + 0.65 * max(dot(normalize(vNormal), sun), 0.0);
    oColor = vec4(texture(uTextures, vec3(vUv.x, 1.0 - vUv.y, vLayer)).rgb * light, 1.0);
}";

        private readonly TerrainViewerOptions options;

        private IWindow window;
        private GL gl;
        private IInputContext input;
        private uint program;
        private uint textures;
        private int viewProjLocation;
        private readonly List<(uint vao, uint vbo, int count)> blocks = new List<(uint, uint, int)>();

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
                Size = new Vector2D<int>(1280, 720),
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
            window.Run();
        }

        private void OnLoad()
        {
            gl = window.CreateOpenGL();
            gl.Enable(EnableCap.DepthTest);
            gl.ClearColor(0.45f, 0.62f, 0.85f, 1f);

            program = CreateProgram();
            viewProjLocation = gl.GetUniformLocation(program, "uViewProj");

            var builder = new TerrainBuilder();
            var terrain = new List<TerrainBlock>();
            for (var x = options.BlockX - options.Radius; x <= options.BlockX + options.Radius; x++)
            {
                for (var y = options.BlockY - options.Radius; y <= options.BlockY + options.Radius; y++)
                {
                    if (x >= 0 && x < 255 && y >= 0 && y < 255)
                        terrain.Add(builder.Build(x, y));
                }
            }

            var (size, layers) = builder.GetTextureLayers();
            UploadTextures(size, layers);
            foreach (var block in terrain)
                UploadBlock(block);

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

        private void OnMouseMove(IMouse mouse, Vector2 point)
        {
            if (looking)
            {
                yaw -= (point.X - lastMouse.X) * 0.004f;
                pitch = Math.Clamp(pitch - (point.Y - lastMouse.Y) * 0.004f, -1.55f, 1.55f);
            }
            lastMouse = point;
        }

        private Vector3 Forward => new Vector3(MathF.Cos(pitch) * -MathF.Sin(yaw), MathF.Cos(pitch) * MathF.Cos(yaw), MathF.Sin(pitch));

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

            var view = Matrix4x4.CreateLookAt(position, position + Forward, Vector3.UnitZ);
            var projection = Matrix4x4.CreatePerspectiveFieldOfView(1.05f, size.X / (float)size.Y, 0.5f, 6000f);
            var viewProjection = view * projection;

            gl.UseProgram(program);
            gl.UniformMatrix4(viewProjLocation, 1, false, (float*)&viewProjection);
            gl.BindTexture(TextureTarget.Texture2DArray, textures);

            foreach (var (vao, _, count) in blocks)
            {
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

        private void SaveScreenshot(int width, int height)
        {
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

        private void UploadTextures(int size, byte[][] layers)
        {
            textures = gl.GenTexture();
            gl.BindTexture(TextureTarget.Texture2DArray, textures);
            gl.TexImage3D(TextureTarget.Texture2DArray, 0, (int)InternalFormat.Rgba8, (uint)size, (uint)size, (uint)layers.Length, 0, PixelFormat.Rgba, PixelType.UnsignedByte, null);

            for (var i = 0; i < layers.Length; i++)
            {
                fixed (byte* p = layers[i])
                    gl.TexSubImage3D(TextureTarget.Texture2DArray, 0, 0, 0, i, (uint)size, (uint)size, 1, PixelFormat.Rgba, PixelType.UnsignedByte, p);
            }

            gl.GenerateMipmap(TextureTarget.Texture2DArray);
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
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
            gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
            gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, (void*)(3 * sizeof(float)));
            gl.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, stride, (void*)(6 * sizeof(float)));
            gl.VertexAttribPointer(3, 1, VertexAttribPointerType.Float, false, stride, (void*)(8 * sizeof(float)));
            for (uint i = 0; i < 4; i++)
                gl.EnableVertexAttribArray(i);

            blocks.Add((vao, vbo, block.VertexCount));
        }
    }
}
