using System;
using System.Collections.Generic;
using System.Numerics;

using Silk.NET.OpenGL;

using Mag_ACClient.UI;

namespace Mag_ACClient.Render
{
    /// <summary>
    /// Batched OpenGL 3.3 3D world-space overlay renderer for mod debug/nav/marker visuals (lines, rings, boxes, spheres, arrows, wireframe meshes).
    /// Completely dormant when no primitives are queued.
    /// </summary>
    public sealed unsafe class WorldOverlayLayer : IDisposable
    {
        private const string VertexShader = @"#version 330 core
layout(location = 0) in vec3 aPos;
layout(location = 1) in vec4 aColor;
uniform mat4 uViewProj;
out vec4 vColor;
void main()
{
    vColor = aColor;
    gl_Position = uViewProj * vec4(aPos, 1.0);
}";

        private const string FragmentShader = @"#version 330 core
in vec4 vColor;
out vec4 oColor;
void main()
{
    oColor = vColor;
}";

        private readonly GL gl;
        private readonly uint program;
        private readonly uint vao;
        private readonly uint vbo;
        private readonly int viewProjLocation;

        private readonly List<float> depthLineVerts = new List<float>(256);
        private readonly List<float> topLineVerts = new List<float>(256);
        private readonly List<float> depthTriVerts = new List<float>(256);
        private readonly List<float> topTriVerts = new List<float>(256);

        public bool HasGeometry => depthLineVerts.Count > 0 || topLineVerts.Count > 0 || depthTriVerts.Count > 0 || topTriVerts.Count > 0;

        public WorldOverlayLayer(GL gl)
        {
            this.gl = gl;
            var vs = Compile(ShaderType.VertexShader, VertexShader);
            var fs = Compile(ShaderType.FragmentShader, FragmentShader);
            program = gl.CreateProgram();
            gl.AttachShader(program, vs);
            gl.AttachShader(program, fs);
            gl.LinkProgram(program);
            gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var linked);
            if (linked == 0)
                throw new InvalidOperationException("WorldOverlay shader link failed: " + gl.GetProgramInfoLog(program));
            gl.DeleteShader(vs);
            gl.DeleteShader(fs);

            viewProjLocation = gl.GetUniformLocation(program, "uViewProj");
            vao = gl.GenVertexArray();
            vbo = gl.GenBuffer();
            gl.BindVertexArray(vao);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);

            const uint Stride = 7 * sizeof(float);
            gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, Stride, (void*)0);
            gl.EnableVertexAttribArray(0);
            gl.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, Stride, (void*)(3 * sizeof(float)));
            gl.EnableVertexAttribArray(1);
        }

        public void Clear()
        {
            depthLineVerts.Clear();
            topLineVerts.Clear();
            depthTriVerts.Clear();
            topTriVerts.Clear();
        }

        public void AddLine(Vector3 a, Vector3 b, UiColor color, bool depthTest = true)
        {
            if (color.A == 0)
                return;

            var list = depthTest ? depthLineVerts : topLineVerts;
            var c = color.ToVector4();
            PushVert(list, a, c);
            PushVert(list, b, c);
        }

        public void AddRing(Vector3 center, float radius, UiColor color, int segments = 24, bool depthTest = true)
        {
            if (radius <= 0f || color.A == 0)
                return;

            var segs = Math.Clamp(segments, 8, 64);
            var step = MathF.Tau / segs;
            for (var i = 0; i < segs; i++)
            {
                var a0 = i * step;
                var a1 = (i + 1) * step;
                var p0 = new Vector3(center.X + MathF.Cos(a0) * radius, center.Y + MathF.Sin(a0) * radius, center.Z);
                var p1 = new Vector3(center.X + MathF.Cos(a1) * radius, center.Y + MathF.Sin(a1) * radius, center.Z);
                AddLine(p0, p1, color, depthTest);
            }
        }

        public void AddBox(Vector3 center, Vector3 halfExtents, UiColor color, bool depthTest = true)
        {
            var min = center - halfExtents;
            var max = center + halfExtents;
            var c000 = new Vector3(min.X, min.Y, min.Z);
            var c100 = new Vector3(max.X, min.Y, min.Z);
            var c110 = new Vector3(max.X, max.Y, min.Z);
            var c010 = new Vector3(min.X, max.Y, min.Z);
            var c001 = new Vector3(min.X, min.Y, max.Z);
            var c101 = new Vector3(max.X, min.Y, max.Z);
            var c111 = new Vector3(max.X, max.Y, max.Z);
            var c011 = new Vector3(min.X, max.Y, max.Z);

            AddLine(c000, c100, color, depthTest);
            AddLine(c100, c110, color, depthTest);
            AddLine(c110, c010, color, depthTest);
            AddLine(c010, c000, color, depthTest);
            AddLine(c001, c101, color, depthTest);
            AddLine(c101, c111, color, depthTest);
            AddLine(c111, c011, color, depthTest);
            AddLine(c011, c001, color, depthTest);
            AddLine(c000, c001, color, depthTest);
            AddLine(c100, c101, color, depthTest);
            AddLine(c110, c111, color, depthTest);
            AddLine(c010, c011, color, depthTest);
        }

        public void AddSphere(Vector3 center, float radius, UiColor color, int segments = 16, bool depthTest = true)
        {
            if (radius <= 0f || color.A == 0)
                return;

            AddRing(center, radius, color, segments, depthTest);
            var segs = Math.Clamp(segments, 8, 48);
            var step = MathF.Tau / segs;
            for (var i = 0; i < segs; i++)
            {
                var a0 = i * step;
                var a1 = (i + 1) * step;
                AddLine(
                    new Vector3(center.X + MathF.Cos(a0) * radius, center.Y, center.Z + MathF.Sin(a0) * radius),
                    new Vector3(center.X + MathF.Cos(a1) * radius, center.Y, center.Z + MathF.Sin(a1) * radius),
                    color, depthTest);
                AddLine(
                    new Vector3(center.X, center.Y + MathF.Cos(a0) * radius, center.Z + MathF.Sin(a0) * radius),
                    new Vector3(center.X, center.Y + MathF.Cos(a1) * radius, center.Z + MathF.Sin(a1) * radius),
                    color, depthTest);
            }
        }

        public void AddArrow(Vector3 from, Vector3 to, UiColor color, float headSize = 0.35f, bool depthTest = true)
        {
            AddLine(from, to, color, depthTest);
            var dir = to - from;
            var len = dir.Length();
            if (len < 1e-4f)
                return;

            dir /= len;
            var up = MathF.Abs(dir.Z) < 0.95f ? Vector3.UnitZ : Vector3.UnitX;
            var side = Vector3.Normalize(Vector3.Cross(dir, up));
            var basePt = to - dir * headSize;
            AddLine(to, basePt + side * (headSize * 0.5f), color, depthTest);
            AddLine(to, basePt - side * (headSize * 0.5f), color, depthTest);
        }

        public void AddCylinder(Vector3 baseCenter, float radius, float height, UiColor color, int segments = 16, bool depthTest = true)
        {
            if (radius <= 0f || height <= 0f || color.A == 0)
                return;

            var topCenter = new Vector3(baseCenter.X, baseCenter.Y, baseCenter.Z + height);
            var segs = Math.Clamp(segments, 6, 48);
            AddRing(baseCenter, radius, color, segs, depthTest);
            AddRing(topCenter, radius, color, segs, depthTest);

            var step = MathF.Tau / segs;
            var strutEvery = Math.Max(1, segs / 8);
            for (var i = 0; i < segs; i += strutEvery)
            {
                var ang = i * step;
                var dx = MathF.Cos(ang) * radius;
                var dy = MathF.Sin(ang) * radius;
                AddLine(
                    new Vector3(baseCenter.X + dx, baseCenter.Y + dy, baseCenter.Z),
                    new Vector3(topCenter.X + dx, topCenter.Y + dy, topCenter.Z),
                    color, depthTest);
            }
        }

        public void AddTriangle(Vector3 a, Vector3 b, Vector3 c, UiColor color, bool depthTest = true)
        {
            if (color.A == 0)
                return;

            var list = depthTest ? depthTriVerts : topTriVerts;
            var cv = color.ToVector4();
            PushVert(list, a, cv);
            PushVert(list, b, cv);
            PushVert(list, c, cv);
        }

        public void Render(in Matrix4x4 viewProjection)
        {
            if (!HasGeometry)
                return;

            gl.UseProgram(program);
            fixed (Matrix4x4* pMat = &viewProjection)
                gl.UniformMatrix4(viewProjLocation, 1, false, (float*)pMat);

            gl.Enable(EnableCap.Blend);
            gl.BlendFuncSeparate(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha, BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
            gl.Disable(EnableCap.CullFace);
            gl.BindVertexArray(vao);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);

            if (depthTriVerts.Count > 0 || depthLineVerts.Count > 0)
            {
                gl.Enable(EnableCap.DepthTest);
                gl.DepthMask(false);
                DrawList(depthTriVerts, PrimitiveType.Triangles);
                DrawList(depthLineVerts, PrimitiveType.Lines);
            }

            if (topTriVerts.Count > 0 || topLineVerts.Count > 0)
            {
                gl.Disable(EnableCap.DepthTest);
                DrawList(topTriVerts, PrimitiveType.Triangles);
                DrawList(topLineVerts, PrimitiveType.Lines);
            }

            gl.DepthMask(true);
            gl.Enable(EnableCap.DepthTest);
            gl.Disable(EnableCap.Blend);
        }

        public static bool TryProjectWorldToScreen(Vector3 relativeWorldPos, in Matrix4x4 viewProjection, int viewportWidth, int viewportHeight, out Vector2 screenPos, out float ndcDepth)
        {
            screenPos = default;
            ndcDepth = 0f;
            if (viewportWidth <= 0 || viewportHeight <= 0)
                return false;

            var clip = Vector4.Transform(new Vector4(relativeWorldPos, 1f), viewProjection);
            if (clip.W <= 1e-4f)
                return false;

            var invW = 1f / clip.W;
            var ndcX = clip.X * invW;
            var ndcY = clip.Y * invW;
            ndcDepth = clip.Z * invW;
            if (ndcDepth < -1f || ndcDepth > 1f)
                return false;

            screenPos = new Vector2(
                (ndcX * 0.5f + 0.5f) * viewportWidth,
                (0.5f - ndcY * 0.5f) * viewportHeight);
            return true;
        }

        private void DrawList(List<float> verts, PrimitiveType mode)
        {
            if (verts.Count == 0)
                return;

            var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(verts);
            fixed (float* p = span)
                gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(span.Length * sizeof(float)), p, BufferUsageARB.StreamDraw);
            gl.DrawArrays(mode, 0, (uint)(verts.Count / 7));
        }

        private static void PushVert(List<float> list, Vector3 pos, Vector4 color)
        {
            list.Add(pos.X);
            list.Add(pos.Y);
            list.Add(pos.Z);
            list.Add(color.X);
            list.Add(color.Y);
            list.Add(color.Z);
            list.Add(color.W);
        }

        private uint Compile(ShaderType type, string source)
        {
            var id = gl.CreateShader(type);
            gl.ShaderSource(id, source);
            gl.CompileShader(id);
            gl.GetShader(id, ShaderParameterName.CompileStatus, out var ok);
            if (ok == 0)
                throw new InvalidOperationException($"WorldOverlay {type} compile failed: " + gl.GetShaderInfoLog(id));
            return id;
        }

        public void Dispose()
        {
            gl.DeleteVertexArray(vao);
            gl.DeleteBuffer(vbo);
            gl.DeleteProgram(program);
        }
    }
}
