using System;
using System.Collections.Generic;
using System.Numerics;

using Silk.NET.OpenGL;

using Mag_ACClient.World;

namespace Mag_ACClient.Rendering
{
    /// <summary>
    /// Draws a <see cref="WorldFrame"/> with OpenGL: lit, flat-colored triangles that fade into the sky with distance.
    /// Like <see cref="GlRenderer"/> it keeps to what OpenGL ES 3.0 has.
    /// </summary>
    internal sealed unsafe class WorldRenderer : IDisposable
    {
        private const string VertexSource = @"#version 330 core
layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec4 aColor;
uniform mat4 uViewProjection;
uniform mat4 uModel;
uniform vec3 uTint;
uniform vec3 uSun;
uniform vec3 uEye;
out vec3 vColor;
out float vDistance;
void main()
{
    vec4 place = uModel * vec4(aPosition, 1.0);
    vec3 normal = normalize(mat3(uModel) * aNormal);
    float light = 0.55 + 0.45 * max(dot(normal, uSun), 0.0);
    vColor = aColor.rgb * uTint * light;
    vDistance = distance(place.xyz, uEye);
    gl_Position = uViewProjection * place;
}";

        private const string FragmentSource = @"#version 330 core
in vec3 vColor;
in float vDistance;
uniform vec3 uFog;
uniform vec2 uFogRange;
out vec4 color;
void main()
{
    float fog = clamp((vDistance - uFogRange.x) / (uFogRange.y - uFogRange.x), 0.0, 1.0);
    color = vec4(mix(vColor, uFog, fog), 1.0);
}";

        // A mesh that hasn't been drawn for this many frames is taken off the graphics card.
        private const int FramesKept = 600;

        // Where the light comes from: high in the south-west.
        private static readonly Vector3 Sun = Vector3.Normalize(new Vector3(-0.45f, -0.35f, 0.82f));

        private sealed class Sent
        {
            public uint VertexArray;
            public uint Buffer;
            public uint Count;
            public long LastFrame;
        }

        private readonly GL gl;
        private readonly uint program;
        private readonly int viewProjectionUniform;
        private readonly int modelUniform;
        private readonly int tintUniform;
        private readonly int sunUniform;
        private readonly int eyeUniform;
        private readonly int fogUniform;
        private readonly int fogRangeUniform;
        private readonly Dictionary<WorldMesh, Sent> sent = new Dictionary<WorldMesh, Sent>();
        private readonly List<WorldMesh> stale = new List<WorldMesh>();
        private readonly WorldMesh marker = MarkerMesh.Build();
        private long frames;

        public WorldRenderer(GL gl)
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
                throw new InvalidOperationException("The world's shaders don't link: " + gl.GetProgramInfoLog(program));

            gl.DeleteShader(vertex);
            gl.DeleteShader(fragment);

            viewProjectionUniform = gl.GetUniformLocation(program, "uViewProjection");
            modelUniform = gl.GetUniformLocation(program, "uModel");
            tintUniform = gl.GetUniformLocation(program, "uTint");
            sunUniform = gl.GetUniformLocation(program, "uSun");
            eyeUniform = gl.GetUniformLocation(program, "uEye");
            fogUniform = gl.GetUniformLocation(program, "uFog");
            fogRangeUniform = gl.GetUniformLocation(program, "uFogRange");
        }

        /// <summary>
        /// Draws the frame into whatever is bound to be drawn into, over what is there, and leaves the depth test off.
        /// </summary>
        /// <param name="width">The target's width in pixels.</param>
        public void Render(WorldFrame frame, int width, int height)
        {
            if (width <= 0 || height <= 0)
                return;

            frames++;

            gl.Viewport(0, 0, (uint)width, (uint)height);
            gl.Disable(EnableCap.ScissorTest);
            gl.Disable(EnableCap.Blend);
            gl.Disable(EnableCap.CullFace);
            gl.Enable(EnableCap.DepthTest);
            gl.DepthFunc(DepthFunction.Less);
            gl.DepthMask(true);
            gl.Clear(ClearBufferMask.DepthBufferBit);

            gl.UseProgram(program);

            // System.Numerics keeps a matrix by rows and multiplies a row by it; OpenGL reads the same numbers by columns and multiplies a column,
            // which comes to the same thing.
            var viewProjection = frame.Camera.ViewProjection((float)width / height);
            gl.UniformMatrix4(viewProjectionUniform, 1, false, (float*)&viewProjection);
            gl.Uniform3(sunUniform, Sun.X, Sun.Y, Sun.Z);
            gl.Uniform3(eyeUniform, frame.Camera.Eye.X, frame.Camera.Eye.Y, frame.Camera.Eye.Z);
            gl.Uniform3(fogUniform, frame.Sky.R / 255f, frame.Sky.G / 255f, frame.Sky.B / 255f);
            gl.Uniform2(fogRangeUniform, frame.FogStart, frame.FogEnd);

            foreach (var tile in frame.Tiles)
                Draw(tile.Mesh, Matrix4x4.CreateTranslation(tile.Offset), Color.White);

            foreach (var one in frame.Markers)
            {
                var model = Matrix4x4.CreateScale(one.Radius, one.Radius, one.Height) * Matrix4x4.CreateRotationZ(one.Turn) * Matrix4x4.CreateTranslation(one.Position);
                Draw(marker, model, one.Color);
            }

            gl.BindVertexArray(0);
            gl.Disable(EnableCap.DepthTest);

            ForgetStale();
        }

        public void Dispose()
        {
            foreach (var one in sent.Values)
            {
                gl.DeleteBuffer(one.Buffer);
                gl.DeleteVertexArray(one.VertexArray);
            }

            sent.Clear();
            gl.DeleteProgram(program);
        }

        private void Draw(WorldMesh mesh, Matrix4x4 model, Color tint)
        {
            if (mesh.Vertices.Length == 0)
                return;

            var one = Send(mesh);
            one.LastFrame = frames;

            gl.UniformMatrix4(modelUniform, 1, false, (float*)&model);
            gl.Uniform3(tintUniform, tint.R / 255f, tint.G / 255f, tint.B / 255f);
            gl.BindVertexArray(one.VertexArray);
            gl.DrawArrays(PrimitiveType.Triangles, 0, one.Count);
        }

        private Sent Send(WorldMesh mesh)
        {
            if (sent.TryGetValue(mesh, out var known))
                return known;

            var one = new Sent { VertexArray = gl.GenVertexArray(), Buffer = gl.GenBuffer(), Count = (uint)mesh.Vertices.Length };

            gl.BindVertexArray(one.VertexArray);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, one.Buffer);

            fixed (WorldVertex* data = mesh.Vertices)
                gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(mesh.Vertices.Length * sizeof(WorldVertex)), data, BufferUsageARB.StaticDraw);

            var stride = (uint)sizeof(WorldVertex);

            gl.EnableVertexAttribArray(0);
            gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
            gl.EnableVertexAttribArray(1);
            gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, (void*)12);
            gl.EnableVertexAttribArray(2);
            gl.VertexAttribPointer(2, 4, VertexAttribPointerType.UnsignedByte, true, stride, (void*)24);

            sent[mesh] = one;

            return one;
        }

        private void ForgetStale()
        {
            // Now and then is often enough.
            if (frames % 120 != 0)
                return;

            stale.Clear();

            foreach (var pair in sent)
            {
                if (frames - pair.Value.LastFrame > FramesKept)
                    stale.Add(pair.Key);
            }

            foreach (var mesh in stale)
            {
                gl.DeleteBuffer(sent[mesh].Buffer);
                gl.DeleteVertexArray(sent[mesh].VertexArray);
                sent.Remove(mesh);
            }
        }

        private uint Compile(ShaderType type, string source)
        {
            var shader = gl.CreateShader(type);
            gl.ShaderSource(shader, source);
            gl.CompileShader(shader);
            gl.GetShader(shader, ShaderParameterName.CompileStatus, out var compiled);

            if (compiled == 0)
                throw new InvalidOperationException($"The world's {type} doesn't compile: " + gl.GetShaderInfoLog(shader));

            return shader;
        }
    }
}
