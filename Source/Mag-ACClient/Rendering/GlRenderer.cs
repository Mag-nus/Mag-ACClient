using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

using Silk.NET.OpenGL;

namespace Mag_ACClient.Rendering
{
    /// <summary>
    /// Draws a <see cref="DrawList"/> with OpenGL.
    /// It uses only what OpenGL ES 3.0 has too, so that the same code can serve a phone or a browser later.
    /// </summary>
    internal sealed unsafe class GlRenderer : IDisposable
    {
        private const string VertexSource = @"#version 330 core
layout(location = 0) in vec2 aPosition;
layout(location = 1) in vec2 aTexture;
layout(location = 2) in vec4 aColor;
uniform vec2 uSize;
out vec2 vTexture;
out vec4 vColor;
void main()
{
    vTexture = aTexture;
    vColor = aColor;
    gl_Position = vec4(aPosition.x / uSize.x * 2.0 - 1.0, 1.0 - aPosition.y / uSize.y * 2.0, 0.0, 1.0);
}";

        private const string FragmentSource = @"#version 330 core
in vec2 vTexture;
in vec4 vColor;
uniform sampler2D uImage;
out vec4 color;
void main()
{
    color = vColor * texture(uImage, vTexture);
}";

        [StructLayout(LayoutKind.Sequential)]
        private struct Vertex
        {
            public float X;
            public float Y;
            public float U;
            public float V;
            public uint Color;
        }

        private readonly GL gl;
        private readonly uint program;
        private readonly uint vertexArray;
        private readonly uint vertexBuffer;
        private readonly int sizeUniform;
        private readonly Dictionary<PixelImage, uint> textures = new Dictionary<PixelImage, uint>();
        private readonly List<Vertex> vertices = new List<Vertex>();

        public GlRenderer(GL gl)
        {
            this.gl = gl;

            var vertex = Compile(ShaderType.VertexShader, VertexSource);
            var fragment = Compile(ShaderType.FragmentShader, FragmentSource);

            program = gl.CreateProgram();
            gl.AttachShader(program, vertex);
            gl.AttachShader(program, fragment);
            gl.LinkProgram(program);
            gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var linked);
            if (linked == 0)
                throw new InvalidOperationException("The shaders don't link: " + gl.GetProgramInfoLog(program));

            gl.DeleteShader(vertex);
            gl.DeleteShader(fragment);
            sizeUniform = gl.GetUniformLocation(program, "uSize");

            vertexArray = gl.GenVertexArray();
            vertexBuffer = gl.GenBuffer();
            gl.BindVertexArray(vertexArray);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, vertexBuffer);

            var stride = (uint)sizeof(Vertex);
            gl.EnableVertexAttribArray(0);
            gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, stride, (void*)0);
            gl.EnableVertexAttribArray(1);
            gl.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, stride, (void*)8);
            gl.EnableVertexAttribArray(2);
            gl.VertexAttribPointer(2, 4, VertexAttribPointerType.UnsignedByte, true, stride, (void*)16);
        }

        /// <summary>
        /// Fills whatever is bound to be drawn into with one color, which starts a frame.
        /// </summary>
        /// <param name="width">The target's width in pixels.</param>
        public void Clear(int width, int height, Color background)
        {
            gl.Viewport(0, 0, (uint)width, (uint)height);
            gl.Disable(EnableCap.ScissorTest);
            gl.ClearColor(background.R / 255f, background.G / 255f, background.B / 255f, 1);
            gl.Clear(ClearBufferMask.ColorBufferBit);
        }

        /// <summary>
        /// Draws the list into whatever is bound to be drawn into, over what is there.
        /// </summary>
        /// <param name="width">The target's width in pixels.</param>
        /// <param name="scale">How many pixels one of the list's units is.</param>
        public void Render(DrawList list, int width, int height, float scale)
        {
            gl.Viewport(0, 0, (uint)width, (uint)height);

            gl.Enable(EnableCap.Blend);
            gl.BlendFuncSeparate(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha, BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
            gl.Disable(EnableCap.DepthTest);
            gl.Disable(EnableCap.CullFace);
            gl.Enable(EnableCap.ScissorTest);

            gl.UseProgram(program);
            gl.Uniform2(sizeUniform, width / scale, height / scale);
            gl.BindVertexArray(vertexArray);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, vertexBuffer);
            gl.ActiveTexture(TextureUnit.Texture0);

            // Neighbours that share a picture and a clip are drawn together.
            var quads = list.Quads;
            var start = 0;

            while (start < quads.Count)
            {
                var first = quads[start];
                var end = start + 1;

                while (end < quads.Count && ReferenceEquals(quads[end].Image, first.Image) && quads[end].Clip == first.Clip)
                    end++;

                vertices.Clear();
                for (var i = start; i < end; i++)
                    Add(quads[i]);

                // OpenGL counts a scissor's rows from the bottom.
                var clip = first.Clip;
                var left = (int)MathF.Round(clip.X * scale);
                var top = (int)MathF.Round(clip.Y * scale);
                var right = (int)MathF.Round(clip.Right * scale);
                var bottom = (int)MathF.Round(clip.Bottom * scale);

                if (right > left && bottom > top)
                {
                    gl.Scissor(left, height - bottom, (uint)(right - left), (uint)(bottom - top));
                    gl.BindTexture(TextureTarget.Texture2D, TextureOf(first.Image));
                    gl.BufferData<Vertex>(BufferTargetARB.ArrayBuffer, CollectionsMarshal.AsSpan(vertices), BufferUsageARB.StreamDraw);
                    gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)vertices.Count);
                }

                start = end;
            }

            gl.Disable(EnableCap.ScissorTest);
        }

        /// <summary>
        /// Lets go of the images sent to the graphics card so far, for when the fonts are made again: one still in use is sent again when next drawn.
        /// </summary>
        public void ForgetImages()
        {
            foreach (var texture in textures.Values)
                gl.DeleteTexture(texture);

            textures.Clear();
        }

        public void Dispose()
        {
            ForgetImages();

            gl.DeleteBuffer(vertexBuffer);
            gl.DeleteVertexArray(vertexArray);
            gl.DeleteProgram(program);
        }

        private void Add(in DrawQuad quad)
        {
            // Red is the lowest byte, which is the order the four bytes are read back in.
            var color = (uint)(quad.Color.R | quad.Color.G << 8 | quad.Color.B << 16 | quad.Color.A << 24);
            var rect = quad.Rect;

            var topLeft = new Vertex { X = rect.X, Y = rect.Y, U = quad.U0, V = quad.V0, Color = color };
            var topRight = new Vertex { X = rect.Right, Y = rect.Y, U = quad.U1, V = quad.V0, Color = color };
            var bottomLeft = new Vertex { X = rect.X, Y = rect.Bottom, U = quad.U0, V = quad.V1, Color = color };
            var bottomRight = new Vertex { X = rect.Right, Y = rect.Bottom, U = quad.U1, V = quad.V1, Color = color };

            vertices.Add(topLeft);
            vertices.Add(topRight);
            vertices.Add(bottomLeft);
            vertices.Add(topRight);
            vertices.Add(bottomRight);
            vertices.Add(bottomLeft);
        }

        private uint TextureOf(PixelImage image)
        {
            if (textures.TryGetValue(image, out var texture))
                return texture;

            texture = gl.GenTexture();
            gl.BindTexture(TextureTarget.Texture2D, texture);
            gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
            gl.TexImage2D<byte>(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, (uint)image.Width, (uint)image.Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, image.Pixels);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

            textures[image] = texture;
            return texture;
        }

        private uint Compile(ShaderType type, string source)
        {
            var shader = gl.CreateShader(type);
            gl.ShaderSource(shader, source);
            gl.CompileShader(shader);
            gl.GetShader(shader, ShaderParameterName.CompileStatus, out var compiled);

            if (compiled == 0)
                throw new InvalidOperationException($"The {type} doesn't compile: " + gl.GetShaderInfoLog(shader));

            return shader;
        }
    }
}
