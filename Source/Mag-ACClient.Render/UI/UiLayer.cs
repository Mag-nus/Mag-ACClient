using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.OpenGL;

using Mag_ACClient.Assets;
using Mag_ACClient.UI;

namespace Mag_ACClient.Render
{
    /// <summary>
    /// 2D OpenGL 3.3 quad renderer for <see cref="UiDrawList"/>: orthographic pixel coordinates, scissor clipping, and lazy DAT texture upload.
    /// </summary>
    public sealed unsafe class UiLayer : IDisposable
    {
        private const string VertexShader = @"#version 330 core
layout(location = 0) in vec2 aPos;
layout(location = 1) in vec2 aUv;
layout(location = 2) in vec4 aColor;
uniform vec2 uViewport;
uniform float uFlipY;
out vec2 vUv;
out vec4 vColor;
void main()
{
    vec2 ndc = vec2(aPos.x / uViewport.x * 2.0 - 1.0, (1.0 - aPos.y / uViewport.y * 2.0) * uFlipY);
    vUv = aUv;
    vColor = aColor;
    gl_Position = vec4(ndc, 0.0, 1.0);
}";

        private const string FragmentShader = @"#version 330 core
in vec2 vUv;
in vec4 vColor;
uniform sampler2D uTexture;
uniform float uBrightnessScale;
out vec4 oColor;
void main()
{
    vec4 c = texture(uTexture, vUv) * vColor;
    oColor = vec4(clamp(c.rgb * uBrightnessScale, 0.0, 1.0), c.a);
}";

        private readonly GL gl;
        private readonly uint program;
        private readonly uint vao;
        private readonly uint vbo;
        private readonly uint whiteTexture;
        private readonly int viewportLocation;
        private readonly int flipYLocation;
        private readonly int textureLocation;
        private readonly int brightnessScaleLocation;

        public float BrightnessScale { get; set; } = 1f;
        private readonly Dictionary<uint, (uint Handle, int Width, int Height)> textures = new Dictionary<uint, (uint, int, int)>();
        private readonly Dictionary<uint, (uint Fbo, int Width, int Height)> renderTargets = new Dictionary<uint, (uint, int, int)>();
        private readonly Dictionary<(uint TextureId, uint Argb), uint> replaceBlackTextures = new Dictionary<(uint, uint), uint>();
        private readonly Dictionary<ItemIconSpec, uint> compositeIcons = new Dictionary<ItemIconSpec, uint>();
        private uint nextDynamicTextureId = 0x80000001u;
        private float[] batchVerts = new float[6 * 8 * 256];

        public int TextureCount => textures.Count;
        public int CompositeIconCount => compositeIcons.Count;
        public int ReplaceBlackTextureCount => replaceBlackTextures.Count;
        public int LastFrameBatches { get; private set; }
        public int LastFrameQuads { get; private set; }
        private readonly List<(uint Texture, UiRect Scissor, byte BlitMode, int FirstVertex, int VertexCount, int ViewportIndex)> batches = new List<(uint, UiRect, byte, int, int, int)>(64);

        public UiLayer(GL gl)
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
                throw new InvalidOperationException("UI shader link failed: " + gl.GetProgramInfoLog(program));
            gl.DeleteShader(vs);
            gl.DeleteShader(fs);

            viewportLocation = gl.GetUniformLocation(program, "uViewport");
            flipYLocation = gl.GetUniformLocation(program, "uFlipY");
            textureLocation = gl.GetUniformLocation(program, "uTexture");
            brightnessScaleLocation = gl.GetUniformLocation(program, "uBrightnessScale");

            vao = gl.GenVertexArray();
            vbo = gl.GenBuffer();
            gl.BindVertexArray(vao);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
            gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(batchVerts.Length * sizeof(float)), null, BufferUsageARB.StreamDraw);

            const uint stride = 8 * sizeof(float);
            gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, stride, (void*)0);
            gl.EnableVertexAttribArray(0);
            gl.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, stride, (void*)(2 * sizeof(float)));
            gl.EnableVertexAttribArray(1);
            gl.VertexAttribPointer(2, 4, VertexAttribPointerType.Float, false, stride, (void*)(4 * sizeof(float)));
            gl.EnableVertexAttribArray(2);

            whiteTexture = UploadRgba(1, 1, new byte[] { 255, 255, 255, 255 });
        }

        public (int Width, int Height) GetTextureSize(uint textureId)
        {
            var entry = EnsureTexture(textureId);
            return (entry.Width, entry.Height);
        }

        /// <summary>
        /// Composites a 32x32 retail item icon via <see cref="ItemIconComposite"/> and caches its GPU texture under a dynamic texture id.
        /// </summary>
        public uint ResolveItemIconTexture(ItemIconSpec spec)
        {
            if (spec.IconId == 0 && !spec.IsPlayer && spec.SpellId == 0)
                return 0;

            if (compositeIcons.TryGetValue(spec, out var existing))
                return existing;

            IconRgba img;
            if (spec.SpellId != 0)
            {
                var spellImg = ItemIconComposite.RenderSpellFromDat(spec.SpellId, spec.IconId);
                if (!spellImg.HasValue)
                    return spec.IconId;
                img = spellImg.Value;
            }
            else
            {
                var rendered = ItemIconComposite.RenderFromDat(spec);
                img = spec.ForDrag ? rendered.DragIcon : rendered.Icon;
            }

            var handle = UploadRgba(img.Width, img.Height, img.Data);
            var id = nextDynamicTextureId++;
            textures[id] = (handle, img.Width, img.Height);
            compositeIcons[spec] = id;
            return id;
        }

        /// <summary>
        /// Uploads or updates an RGBA streaming texture (e.g., intro movie frames) under a dynamic texture id.
        /// </summary>
        public uint UploadDynamicTexture(uint existingId, int width, int height, byte[] rgba)
        {
            if (width <= 0 || height <= 0 || rgba == null || rgba.Length < width * height * 4)
                return existingId;

            if (existingId != 0 && textures.TryGetValue(existingId, out var existing) && existing.Handle != 0 && existing.Width == width && existing.Height == height)
            {
                gl.BindTexture(TextureTarget.Texture2D, existing.Handle);
                fixed (byte* p = rgba)
                    gl.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, p);
                return existingId;
            }

            if (existingId != 0)
                ReleaseDynamicTexture(existingId);

            var handle = gl.GenTexture();
            gl.BindTexture(TextureTarget.Texture2D, handle);
            fixed (byte* p = rgba)
                gl.TexImage2D(TextureTarget.Texture2D, 0, (int)InternalFormat.Rgba8, (uint)width, (uint)height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, p);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

            var id = nextDynamicTextureId++;
            textures[id] = (handle, width, height);
            return id;
        }

        public uint CreateRenderTarget(int width, int height)
        {
            if (width <= 0 || height <= 0)
                return 0;

            var tex = gl.GenTexture();
            gl.BindTexture(TextureTarget.Texture2D, tex);
            gl.TexImage2D(TextureTarget.Texture2D, 0, (int)InternalFormat.Rgba8, (uint)width, (uint)height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, null);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

            var fbo = gl.GenFramebuffer();
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
            gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, tex, 0);
            var status = gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            if (status != GLEnum.FramebufferComplete)
            {
                gl.DeleteFramebuffer(fbo);
                gl.DeleteTexture(tex);
                return 0;
            }

            var id = nextDynamicTextureId++;
            textures[id] = (tex, width, height);
            renderTargets[id] = (fbo, width, height);
            return id;
        }

        public void RenderToTarget(uint targetTextureId, UiDrawList drawList, UiColor? clearColor = null, int restoreViewportW = 0, int restoreViewportH = 0, uint restoreFramebuffer = 0)
        {
            if (targetTextureId == 0 || !renderTargets.TryGetValue(targetTextureId, out var rt))
                return;

            gl.BindFramebuffer(FramebufferTarget.Framebuffer, rt.Fbo);
            gl.Viewport(0, 0, (uint)rt.Width, (uint)rt.Height);
            if (clearColor.HasValue)
            {
                var cc = clearColor.Value.ToVector4();
                gl.Disable(EnableCap.ScissorTest);
                gl.ClearColor(cc.X, cc.Y, cc.Z, cc.W);
                gl.Clear(ClearBufferMask.ColorBufferBit);
            }

            if (drawList != null && drawList.Quads.Count > 0)
                RenderInternal(drawList, rt.Width, rt.Height, onViewport: null, flipY: -1f);

            gl.BindFramebuffer(FramebufferTarget.Framebuffer, restoreFramebuffer);
            if (restoreViewportW > 0 && restoreViewportH > 0)
                gl.Viewport(0, 0, (uint)restoreViewportW, (uint)restoreViewportH);
        }

        public void ReleaseDynamicTexture(uint textureId)
        {
            if (textureId == 0)
                return;

            if (renderTargets.Remove(textureId, out var rt) && rt.Fbo != 0)
                gl.DeleteFramebuffer(rt.Fbo);

            if (!textures.Remove(textureId, out var entry))
                return;

            if (entry.Handle != 0)
                gl.DeleteTexture(entry.Handle);
        }

        public void Render(UiDrawList drawList, int viewportWidth, int viewportHeight, Action<UiViewportSlot> onViewport = null) =>
            RenderInternal(drawList, viewportWidth, viewportHeight, onViewport, flipY: 1f);

        private void RenderInternal(UiDrawList drawList, int viewportWidth, int viewportHeight, Action<UiViewportSlot> onViewport, float flipY)
        {
            if (drawList == null || (drawList.Quads.Count == 0 && drawList.Viewports.Count == 0) || viewportWidth <= 0 || viewportHeight <= 0)
                return;

            BeginUiPass(viewportWidth, viewportHeight, flipY);

            var viewportRect = new UiRect(0, 0, viewportWidth, viewportHeight);
            var viewports = drawList.Viewports;
            var vpCursor = 0;
            batches.Clear();
            var vertCount = 0;
            uint curTex = 0;
            var curScissor = default(UiRect);
            byte curBlitMode = 2;
            var batchStart = 0;
            var batchVertCount = 0;

            for (var qi = 0; qi < drawList.Quads.Count; qi++)
            {
                while (vpCursor < viewports.Count && viewports[vpCursor].QuadIndex <= qi)
                {
                    if (batchVertCount > 0)
                    {
                        batches.Add((curTex, curScissor, curBlitMode, batchStart, batchVertCount, -1));
                        batchStart = vertCount;
                        batchVertCount = 0;
                    }
                    batches.Add((0, default, 2, 0, 0, vpCursor));
                    vpCursor++;
                }

                var q = drawList.Quads[qi];
                uint texHandle;
                if (q.TextureId == 0)
                    texHandle = whiteTexture;
                else if (q.ReplaceBlackColor.A > 0)
                    texHandle = EnsureReplaceBlackTexture(q.TextureId, q.ReplaceBlackColor);
                else
                    texHandle = EnsureTexture(q.TextureId).Handle;
                if (texHandle == 0)
                    continue;

                var clamped = q.Clip.Intersect(viewportRect);
                if (clamped.IsEmpty)
                    continue;

                if (batchVertCount > 0 && (texHandle != curTex || clamped != curScissor || q.BlitMode != curBlitMode))
                {
                    batches.Add((curTex, curScissor, curBlitMode, batchStart, batchVertCount, -1));
                    batchStart = vertCount;
                    batchVertCount = 0;
                }

                curTex = texHandle;
                curScissor = clamped;
                curBlitMode = q.BlitMode;

                var neededFloats = (vertCount + 6) * 8;
                if (neededFloats > batchVerts.Length)
                    Array.Resize(ref batchVerts, Math.Max(batchVerts.Length * 2, neededFloats));

                var c = q.BlitMode == 0 ? new Vector4(q.Color.R / 255f, q.Color.G / 255f, q.Color.B / 255f, 1f) : q.Color.ToVector4();
                float u0 = q.Uv.X, v0 = q.Uv.Y, u1 = q.Uv.Z, v1 = q.Uv.W;

                if (q.HasCustomCorners)
                {
                    WriteVert(vertCount, q.P0.X, q.P0.Y, u0, v0, c);
                    WriteVert(vertCount + 1, q.P1.X, q.P1.Y, u0, v1, c);
                    WriteVert(vertCount + 2, q.P2.X, q.P2.Y, u1, v1, c);
                    WriteVert(vertCount + 3, q.P0.X, q.P0.Y, u0, v0, c);
                    WriteVert(vertCount + 4, q.P2.X, q.P2.Y, u1, v1, c);
                    WriteVert(vertCount + 5, q.P3.X, q.P3.Y, u1, v0, c);
                }
                else
                {
                    float x0 = q.Dest.X, y0 = q.Dest.Y, x1 = q.Dest.Right, y1 = q.Dest.Bottom;
                    WriteVert(vertCount, x0, y0, u0, v0, c);
                    WriteVert(vertCount + 1, x0, y1, u0, v1, c);
                    WriteVert(vertCount + 2, x1, y1, u1, v1, c);
                    WriteVert(vertCount + 3, x0, y0, u0, v0, c);
                    WriteVert(vertCount + 4, x1, y1, u1, v1, c);
                    WriteVert(vertCount + 5, x1, y0, u1, v0, c);
                }
                vertCount += 6;
                batchVertCount += 6;
            }

            if (batchVertCount > 0)
                batches.Add((curTex, curScissor, curBlitMode, batchStart, batchVertCount, -1));

            while (vpCursor < viewports.Count)
            {
                batches.Add((0, default, 2, 0, 0, vpCursor));
                vpCursor++;
            }

            if (vertCount > 0)
            {
                var uploadBytes = (nuint)(vertCount * 8 * sizeof(float));
                // Orphan the buffer before uploading so the GL driver never stalls waiting on previous-frame draws.
                gl.BufferData(BufferTargetARB.ArrayBuffer, uploadBytes, null, BufferUsageARB.StreamDraw);
                fixed (float* p = batchVerts)
                    gl.BufferSubData(BufferTargetARB.ArrayBuffer, 0, uploadBytes, p);
            }

            uint boundTex = 0;
            var boundScissor = default(UiRect);
            var hasScissor = false;
            byte boundBlitMode = 2;
            for (var i = 0; i < batches.Count; i++)
            {
                var (tex, scissor, blitMode, first, count, vpIndex) = batches[i];
                if (vpIndex >= 0)
                {
                    if (onViewport != null)
                    {
                        onViewport(viewports[vpIndex]);
                        gl.Viewport(0, 0, (uint)viewportWidth, (uint)viewportHeight);
                        BeginUiPass(viewportWidth, viewportHeight, flipY);
                        boundTex = 0;
                        hasScissor = false;
                        boundBlitMode = 2;
                    }
                    continue;
                }

                if (blitMode != boundBlitMode)
                {
                    ApplyBlitMode(blitMode);
                    boundBlitMode = blitMode;
                }
                if (!hasScissor || scissor != boundScissor)
                {
                    var scissorY = flipY < 0f ? scissor.Y : viewportHeight - scissor.Bottom;
                    gl.Scissor(scissor.X, scissorY, (uint)scissor.Width, (uint)scissor.Height);
                    boundScissor = scissor;
                    hasScissor = true;
                }
                if (tex != boundTex)
                {
                    gl.BindTexture(TextureTarget.Texture2D, tex);
                    boundTex = tex;
                }
                gl.DrawArrays(PrimitiveType.Triangles, first, (uint)count);
            }

            LastFrameQuads = drawList.Quads.Count;
            LastFrameBatches = batches.Count;
            gl.Disable(EnableCap.ScissorTest);
            gl.Disable(EnableCap.Blend);
            gl.Enable(EnableCap.DepthTest);
        }

        private void ApplyBlitMode(byte blitMode)
        {
            gl.Enable(EnableCap.Blend);
            if (blitMode == 0)
                // Retail Blit_Normal (SrcCopy onto A8R8G8B8 UISurface, which is then GPU alpha-blended onto 3D): ignore UIRegion.Alpha (forced 1.0 in vertex color) while preserving texture alpha transparency (e.g. radar corners).
                gl.BlendFuncSeparate(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha, BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
            else if (blitMode == 1)
                gl.BlendFuncSeparate(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha, BlendingFactor.Zero, BlendingFactor.One);
            else if (blitMode == 3)
                // Retail SurfaceWindow::NotColorBits hardware equivalent: dst.rgb = 1 - dst.rgb (alpha preserved).
                gl.BlendFuncSeparate(BlendingFactor.OneMinusDstColor, BlendingFactor.Zero, BlendingFactor.Zero, BlendingFactor.One);
            else
                gl.BlendFuncSeparate(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha, BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
        }

        private void BeginUiPass(int viewportWidth, int viewportHeight, float flipY = 1f)
        {
            gl.Disable(EnableCap.DepthTest);
            gl.Disable(EnableCap.CullFace);
            gl.Enable(EnableCap.Blend);
            gl.BlendFuncSeparate(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha, BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
            gl.Enable(EnableCap.ScissorTest);

            gl.UseProgram(program);
            gl.Uniform2(viewportLocation, (float)viewportWidth, (float)viewportHeight);
            gl.Uniform1(flipYLocation, flipY);
            gl.Uniform1(textureLocation, 0);
            gl.Uniform1(brightnessScaleLocation, flipY < 0f ? 1f : BrightnessScale);
            gl.ActiveTexture(TextureUnit.Texture0);
            gl.BindVertexArray(vao);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
        }

        private void WriteVert(int index, float x, float y, float u, float v, Vector4 c)
        {
            var o = index * 8;
            batchVerts[o] = x;
            batchVerts[o + 1] = y;
            batchVerts[o + 2] = u;
            batchVerts[o + 3] = v;
            batchVerts[o + 4] = c.X;
            batchVerts[o + 5] = c.Y;
            batchVerts[o + 6] = c.Z;
            batchVerts[o + 7] = c.W;
        }

        // Retail SurfaceWindow::ReplaceColor((0,0,0,1), swatchColor): replaces exact opaque black 0xFF000000 pixels (used by CharGen color wheel swatches).
        private uint EnsureReplaceBlackTexture(uint textureId, UiColor replacement)
        {
            var argb = ((uint)replacement.A << 24) | ((uint)replacement.R << 16) | ((uint)replacement.G << 8) | replacement.B;
            var key = (textureId, argb);
            if (replaceBlackTextures.TryGetValue(key, out var cached))
                return cached;

            var tex = TerrainBuilder.ReadTexture(textureId);
            if (tex == null || tex.SourceData == null)
            {
                replaceBlackTextures[key] = 0;
                return 0;
            }

            var rgba = TextureDecoder.ToRgba(tex, out var width, out var height);
            if (width <= 0 || height <= 0)
            {
                replaceBlackTextures[key] = 0;
                return 0;
            }

            for (var i = 0; i + 3 < rgba.Length; i += 4)
                if (rgba[i] == 0 && rgba[i + 1] == 0 && rgba[i + 2] == 0 && rgba[i + 3] == 255)
                {
                    rgba[i] = replacement.R;
                    rgba[i + 1] = replacement.G;
                    rgba[i + 2] = replacement.B;
                    rgba[i + 3] = replacement.A;
                }

            var handle = UploadRgba(width, height, rgba);
            replaceBlackTextures[key] = handle;
            return handle;
        }

        private (uint Handle, int Width, int Height) EnsureTexture(uint textureId)
        {
            if (textures.TryGetValue(textureId, out var cached))
                return cached;
            if ((textureId & 0x80000000u) != 0)
                return (0, 0, 0);

            var tex = TerrainBuilder.ReadTexture(textureId);
            var isJpeg = tex != null && tex.Format == ACE.Entity.Enum.SurfacePixelFormat.PFID_CUSTOM_RAW_JPEG;
            if (tex == null || tex.SourceData == null || (!isJpeg && (tex.Width <= 0 || tex.Height <= 0)))
            {
                textures[textureId] = (0, 0, 0);
                return (0, 0, 0);
            }

            var rgba = TextureDecoder.ToRgba(tex, out var width, out var height);
            if (width <= 0 || height <= 0)
            {
                textures[textureId] = (0, 0, 0);
                return (0, 0, 0);
            }

            var handle = UploadRgba(width, height, rgba);
            var entry = (handle, width, height);
            textures[textureId] = entry;
            return entry;
        }

        private uint UploadRgba(int width, int height, byte[] rgba)
        {
            var id = gl.GenTexture();
            gl.BindTexture(TextureTarget.Texture2D, id);
            fixed (byte* p = rgba)
                gl.TexImage2D(TextureTarget.Texture2D, 0, (int)InternalFormat.Rgba8, (uint)width, (uint)height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, p);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            return id;
        }

        private uint Compile(ShaderType type, string source)
        {
            var id = gl.CreateShader(type);
            gl.ShaderSource(id, source);
            gl.CompileShader(id);
            gl.GetShader(id, ShaderParameterName.CompileStatus, out var ok);
            if (ok == 0)
                throw new InvalidOperationException($"UI {type} compile failed: " + gl.GetShaderInfoLog(id));
            return id;
        }

        public void Dispose()
        {
            gl.DeleteVertexArray(vao);
            gl.DeleteBuffer(vbo);
            gl.DeleteTexture(whiteTexture);
            foreach (var rt in renderTargets.Values)
                if (rt.Fbo != 0)
                    gl.DeleteFramebuffer(rt.Fbo);
            renderTargets.Clear();
            foreach (var entry in textures.Values)
                if (entry.Handle != 0)
                    gl.DeleteTexture(entry.Handle);
            foreach (var handle in replaceBlackTextures.Values)
                if (handle != 0)
                    gl.DeleteTexture(handle);
            gl.DeleteProgram(program);
        }
    }
}
