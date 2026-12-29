using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Silk.NET.OpenGL;

using ACE.Common.Logging;

using Mag_ACClient.Assets;

namespace Mag_ACClient.Render
{
    /// <summary>
    /// Pre-merged and CPU-mipped terrain surface payload prepared on a background worker using pooled buffers for zero-LOH GL upload.
    /// </summary>
    public sealed class PreparedSurface
    {
        public bool Coarse { get; init; }
        public int SurfaceIndex { get; init; }
        public int Size { get; init; }
        public int MipLevels { get; init; }
        public byte[][] MipBuffers { get; init; }
        public ArrayPool<byte> Pool { get; init; }

        public void ReturnToPool()
        {
            if (MipBuffers == null)
                return;

            var pool = Pool ?? ArrayPool<byte>.Shared;
            for (var i = 0; i < MipBuffers.Length; i++)
                if (MipBuffers[i] != null)
                {
                    pool.Return(MipBuffers[i]);
                    MipBuffers[i] = null;
                }
        }
    }

    /// <summary>
    /// The merged ground textures of one size on the GPU, created when a surface is first drawn and kept in a fixed number of array layers:
    /// when they are all taken, the surface not drawn for the longest time gives its layer up, as the retail client frees its least recently used textures.
    /// </summary>
    public sealed unsafe class SurfaceCache : IDisposable
    {
        private const TextureParameterName TextureMaxAnisotropy = (TextureParameterName)0x84FE;
        private const GetPName MaxTextureMaxAnisotropy = (GetPName)0x84FF;
        private const float MaxAnisotropy = 16f;

        private static readonly ILogger log = LogManager.GetLogger(typeof(SurfaceCache));

        private readonly GL gl;
        private readonly int size;
        private readonly int mipLevels;
        private readonly Action<int, byte[]> mergeInto;
        private int[] slotOf;
        private float[] slotMapBuffer;
        private int slotMapAllocatedLength;
        private byte[] mipScratchA;
        private byte[] mipScratchB;
        private readonly int[] owner;
        private readonly long[] lastUse;
        private long frame;
        private bool dirty;

        public uint Array { get; }
        public uint SlotMap { get; }

        /// <summary>
        /// Samples <see cref="Array"/> wrapping, where the array itself clamps.
        /// </summary>
        public uint WrapSampler { get; }
        public int Size => size;

        /// <summary>
        /// How many surfaces were merged and uploaded so far, evictions included.
        /// </summary>
        public int Merges { get; private set; }

        public int Capacity => owner.Length;

        public SurfaceCache(GL gl, int size, int surfaceCount, int capacity, Action<int, byte[]> mergeInto, bool trilinear, bool reserveCapacity = false)
        {
            this.gl = gl;
            this.size = size;
            this.mergeInto = mergeInto;
            mipLevels = ComputeMipLevels(size);
            slotOf = new int[Math.Max(surfaceCount, 1)];
            System.Array.Fill(slotOf, -1);
            gl.GetInteger(GetPName.MaxArrayTextureLayers, out var maxArrayLayers);
            var layerLimit = maxArrayLayers > 0 ? Math.Min(maxArrayLayers, 512) : 256;
            var requested = reserveCapacity || surfaceCount <= 0 ? capacity : Math.Min(capacity, surfaceCount);
            var layers = Math.Clamp(requested, 1, layerLimit);
            owner = new int[layers];
            System.Array.Fill(owner, -1);
            lastUse = new long[owner.Length];

            Array = gl.GenTexture();
            gl.BindTexture(TextureTarget.Texture2DArray, Array);
            var w = size;
            var h = size;
            for (var level = 0; level < mipLevels; level++)
            {
                gl.TexImage3D(TextureTarget.Texture2DArray, level, (int)InternalFormat.Rgba8, (uint)w, (uint)h, (uint)owner.Length, 0, PixelFormat.Rgba, PixelType.UnsignedByte, null);
                w = Math.Max(1, w >> 1);
                h = Math.Max(1, h >> 1);
            }
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureBaseLevel, 0);
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMaxLevel, mipLevels - 1);
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

            WrapSampler = gl.GenSampler();
            gl.SamplerParameter(WrapSampler, SamplerParameterI.MagFilter, (int)TextureMagFilter.Linear);
            gl.SamplerParameter(WrapSampler, SamplerParameterI.WrapS, (int)TextureWrapMode.Repeat);
            gl.SamplerParameter(WrapSampler, SamplerParameterI.WrapT, (int)TextureWrapMode.Repeat);
            SetFiltering(trilinear, true);

            SlotMap = gl.GenTexture();
            gl.BindTexture(TextureTarget.Texture1D, SlotMap);
            gl.TexParameter(TextureTarget.Texture1D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
            gl.TexParameter(TextureTarget.Texture1D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
            dirty = true;
            Flush();
        }

        public void BeginFrame() => frame++;

        public bool IsResident(int[] surfaces)
        {
            foreach (var surface in surfaces)
                if (surface < 0 || surface >= slotOf.Length || slotOf[surface] < 0)
                    return false;
            return true;
        }

        /// <summary>
        /// Marks already-resident surfaces as used this frame and collects any missing surface indices into <paramref name="missingOut"/> without performing synchronous CPU merges.
        /// </summary>
        public bool TouchOrCollectMissing(int[] surfaces, List<int> missingOut)
        {
            var allResident = true;
            for (var i = 0; i < surfaces.Length; i++)
            {
                var surface = surfaces[i];
                EnsureSlotTable(surface);
                var slot = slotOf[surface];
                if (slot >= 0)
                    lastUse[slot] = frame;
                else
                {
                    allResident = false;
                    missingOut?.Add(surface);
                }
            }
            return allResident;
        }

        /// <summary>
        /// Prepares level 0 and all mip levels on a background thread using a bounded <see cref="ArrayPool{T}"/> (zero LOH churn).
        /// </summary>
        public static PreparedSurface PrepareMips(TerrainBuilder builder, bool coarse, int surfaceIndex, int size, ArrayPool<byte> pool = null)
        {
            var activePool = pool ?? ArrayPool<byte>.Shared;
            var levels = ComputeMipLevels(size);
            var buffers = new byte[levels][];
            try
            {
                var level0 = activePool.Rent(size * size * 4);
                buffers[0] = level0;
                try
                {
                    builder.MergeSurfaceInto(coarse, surfaceIndex, level0);
                }
                catch (Exception ex)
                {
                    // A block waits for all its surfaces and asks again for a missing one, so one that fails to decode is drawn flat grey.
                    log.LogError(ex, "Terrain surface {Index} failed to decode", surfaceIndex);
                    MemoryMarshal.Cast<byte, uint>(level0.AsSpan(0, size * size * 4)).Fill(0xFF808080u);
                }

                var src = level0;
                var srcW = size;
                var srcH = size;
                for (var level = 1; level < levels; level++)
                {
                    var dstW = Math.Max(1, srcW >> 1);
                    var dstH = Math.Max(1, srcH >> 1);
                    var dst = activePool.Rent(dstW * dstH * 4);
                    buffers[level] = dst;
                    DownsampleBox2x2(src, srcW, srcH, dst, dstW, dstH);
                    src = dst;
                    srcW = dstW;
                    srcH = dstH;
                }

                return new PreparedSurface
                {
                    Coarse = coarse,
                    SurfaceIndex = surfaceIndex,
                    Size = size,
                    MipLevels = levels,
                    MipBuffers = buffers,
                    Pool = activePool
                };
            }
            catch
            {
                for (var i = 0; i < buffers.Length; i++)
                    if (buffers[i] != null)
                        activePool.Return(buffers[i]);
                throw;
            }
        }

        /// <summary>
        /// Uploads a background-prepared surface and its precomputed mip chain directly into a free/LRU layer and returns its pooled buffers.
        /// </summary>
        public bool UploadPrepared(PreparedSurface prepared)
        {
            if (prepared == null)
                return false;

            try
            {
                if (prepared.Size != size)
                    return false;

                var surface = prepared.SurfaceIndex;
                EnsureSlotTable(surface);
                if (slotOf[surface] >= 0)
                {
                    lastUse[slotOf[surface]] = frame;
                    return true;
                }

                var slot = FindSlot();
                if (slot < 0)
                    return false;

                if (owner[slot] >= 0)
                    slotOf[owner[slot]] = -1;
                owner[slot] = surface;
                slotOf[surface] = slot;
                lastUse[slot] = frame;

                gl.BindTexture(TextureTarget.Texture2DArray, Array);
                var w = size;
                var h = size;
                var levels = Math.Min(mipLevels, prepared.MipLevels);
                for (var level = 0; level < levels; level++)
                {
                    fixed (byte* p = prepared.MipBuffers[level])
                        gl.TexSubImage3D(TextureTarget.Texture2DArray, level, 0, 0, slot, (uint)w, (uint)h, 1, PixelFormat.Rgba, PixelType.UnsignedByte, p);
                    w = Math.Max(1, w >> 1);
                    h = Math.Max(1, h >> 1);
                }

                dirty = true;
                Merges++;
                return true;
            }
            finally
            {
                prepared.ReturnToPool();
            }
        }

        /// <summary>
        /// Makes the surfaces resident, merging at most <paramref name="budget"/> new ones; false if one could not be, in which case the block that needs it waits for a later frame.
        /// </summary>
        public bool Ensure(int[] surfaces, ref int budget)
        {
            foreach (var surface in surfaces)
                EnsureSlotTable(surface);

            foreach (var surface in surfaces)
                if (slotOf[surface] >= 0)
                    lastUse[slotOf[surface]] = frame;

            byte[] pooled = null;
            try
            {
                foreach (var surface in surfaces)
                {
                    if (slotOf[surface] >= 0)
                        continue;

                    var slot = FindSlot();
                    if (slot < 0 || budget <= 0)
                        return false;

                    budget--;
                    if (owner[slot] >= 0)
                        slotOf[owner[slot]] = -1;
                    owner[slot] = surface;
                    slotOf[surface] = slot;
                    lastUse[slot] = frame;

                    pooled ??= ArrayPool<byte>.Shared.Rent(size * size * 4);
                    mergeInto(surface, pooled);
                    UploadLayerWithMips(slot, pooled);
                    dirty = true;
                    Merges++;
                }
            }
            finally
            {
                if (pooled != null)
                    ArrayPool<byte>.Shared.Return(pooled);
            }

            return true;
        }

        /// <summary>
        /// Uploads the surface-to-layer map after layer changes; call once before drawing.
        /// </summary>
        public void Flush()
        {
            if (!dirty)
                return;

            dirty = false;
            if (slotMapBuffer == null || slotMapBuffer.Length != slotOf.Length)
                slotMapBuffer = new float[slotOf.Length];
            for (var i = 0; i < slotOf.Length; i++)
                slotMapBuffer[i] = slotOf[i];

            gl.BindTexture(TextureTarget.Texture1D, SlotMap);
            fixed (float* p = slotMapBuffer)
            {
                if (slotMapAllocatedLength != slotMapBuffer.Length)
                {
                    gl.TexImage1D(TextureTarget.Texture1D, 0, (int)InternalFormat.R32f, (uint)slotMapBuffer.Length, 0, PixelFormat.Red, PixelType.Float, p);
                    slotMapAllocatedLength = slotMapBuffer.Length;
                }
                else
                    gl.TexSubImage1D(TextureTarget.Texture1D, 0, 0, (uint)slotMapBuffer.Length, PixelFormat.Red, PixelType.Float, p);
            }
        }

        // Per-layer CPU mipmap generation avoids glGenerateMipmap(Texture2DArray) rebuilding all ~256+ layers on every streaming merge.
        private void UploadLayerWithMips(int slot, byte[] level0)
        {
            gl.BindTexture(TextureTarget.Texture2DArray, Array);
            fixed (byte* p = level0)
                gl.TexSubImage3D(TextureTarget.Texture2DArray, 0, 0, 0, slot, (uint)size, (uint)size, 1, PixelFormat.Rgba, PixelType.UnsignedByte, p);

            if (mipLevels <= 1)
                return;

            var halfSize = Math.Max(1, size >> 1);
            var scratchBytes = halfSize * halfSize * 4;
            if (mipScratchA == null || mipScratchA.Length < scratchBytes)
            {
                mipScratchA = new byte[scratchBytes];
                mipScratchB = new byte[Math.Max(4, scratchBytes >> 2)];
            }

            var src = level0;
            var srcW = size;
            var srcH = size;
            for (var level = 1; level < mipLevels; level++)
            {
                var dstW = Math.Max(1, srcW >> 1);
                var dstH = Math.Max(1, srcH >> 1);
                var dst = (level & 1) == 1 ? mipScratchA : mipScratchB;
                DownsampleBox2x2(src, srcW, srcH, dst, dstW, dstH);

                fixed (byte* p = dst)
                    gl.TexSubImage3D(TextureTarget.Texture2DArray, level, 0, 0, slot, (uint)dstW, (uint)dstH, 1, PixelFormat.Rgba, PixelType.UnsignedByte, p);

                src = dst;
                srcW = dstW;
                srcH = dstH;
            }
        }

        internal static void DownsampleBox2x2(byte[] src, int srcW, int srcH, byte[] dst, int dstW, int dstH)
        {
            var srcStride = srcW * 4;
            if (srcW == dstW * 2 && srcH == dstH * 2)
            {
                for (var y = 0; y < dstH; y++)
                {
                    var row0 = (y * 2) * srcStride;
                    var row1 = row0 + srcStride;
                    var d = y * dstW * 4;
                    var endD = d + dstW * 4;
                    for (int s0 = row0, s1 = row1; d < endD; d += 4, s0 += 8, s1 += 8)
                    {
                        dst[d] = (byte)((src[s0] + src[s0 + 4] + src[s1] + src[s1 + 4] + 2) >> 2);
                        dst[d + 1] = (byte)((src[s0 + 1] + src[s0 + 5] + src[s1 + 1] + src[s1 + 5] + 2) >> 2);
                        dst[d + 2] = (byte)((src[s0 + 2] + src[s0 + 6] + src[s1 + 2] + src[s1 + 6] + 2) >> 2);
                        dst[d + 3] = (byte)((src[s0 + 3] + src[s0 + 7] + src[s1 + 3] + src[s1 + 7] + 2) >> 2);
                    }
                }
                return;
            }

            for (var y = 0; y < dstH; y++)
            {
                var sy0 = Math.Min(y * 2, srcH - 1);
                var sy1 = Math.Min(sy0 + 1, srcH - 1);
                var row0 = sy0 * srcStride;
                var row1 = sy1 * srcStride;
                var dstRow = y * dstW * 4;
                for (var x = 0; x < dstW; x++)
                {
                    var sx0 = Math.Min(x * 2, srcW - 1) * 4;
                    var sx1 = Math.Min(x * 2 + 1, srcW - 1) * 4;
                    var d = dstRow + x * 4;
                    var i00 = row0 + sx0;
                    var i10 = row0 + sx1;
                    var i01 = row1 + sx0;
                    var i11 = row1 + sx1;
                    dst[d] = (byte)((src[i00] + src[i10] + src[i01] + src[i11] + 2) >> 2);
                    dst[d + 1] = (byte)((src[i00 + 1] + src[i10 + 1] + src[i01 + 1] + src[i11 + 1] + 2) >> 2);
                    dst[d + 2] = (byte)((src[i00 + 2] + src[i10 + 2] + src[i01 + 2] + src[i11 + 2] + 2) >> 2);
                    dst[d + 3] = (byte)((src[i00 + 3] + src[i10 + 3] + src[i01 + 3] + src[i11 + 3] + 2) >> 2);
                }
            }
        }

        // retail: ImgTex::CreateD3DTexture makes no texture, terrain or object, with more levels
        internal const int MaxMipLevels = 4;

        internal static int ComputeMipLevels(int dim)
        {
            var levels = 1;
            while (dim > 1 && levels < MaxMipLevels)
            {
                dim >>= 1;
                levels++;
            }
            return levels;
        }

        private void EnsureSlotTable(int surface)
        {
            if (surface < slotOf.Length)
                return;

            var oldLength = slotOf.Length;
            var newLength = Math.Max(surface + 1, oldLength * 2);
            System.Array.Resize(ref slotOf, newLength);
            System.Array.Fill(slotOf, -1, oldLength, newLength - oldLength);
            dirty = true;
        }

        /// <summary>
        /// False when every layer holds a surface used this frame, so a newly merged one would have nowhere to go.
        /// </summary>
        public bool HasFreeLayer => FindSlot() >= 0;

        private int FindSlot()
        {
            var best = -1;
            for (var i = 0; i < owner.Length; i++)
            {
                if (owner[i] < 0)
                    return i;

                // A layer used this frame belongs to a block that is about to be drawn.
                if (lastUse[i] < frame && (best < 0 || lastUse[i] < lastUse[best]))
                    best = i;
            }

            return best;
        }

        public void SetFiltering(bool trilinear, bool anisotropic)
        {
            var minFilter = (int)(trilinear ? TextureMinFilter.LinearMipmapLinear : TextureMinFilter.LinearMipmapNearest);
            gl.BindTexture(TextureTarget.Texture2DArray, Array);
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMinFilter, minFilter);
            ApplyAnisotropicFiltering(gl, TextureTarget.Texture2DArray, anisotropic);
            gl.SamplerParameter(WrapSampler, SamplerParameterI.MinFilter, minFilter);
            gl.GetTexParameter(TextureTarget.Texture2DArray, (GetTextureParameter)TextureMaxAnisotropy, out float anisotropy);
            gl.SamplerParameter(WrapSampler, (SamplerParameterF)TextureMaxAnisotropy, MathF.Max(anisotropy, 1f));
        }

        internal static void ApplyAnisotropicFiltering(GL gl, TextureTarget target, bool enabled = true)
        {
            while (gl.GetError() != GLEnum.NoError)
            {
            }
            if (!enabled)
            {
                gl.TexParameter(target, TextureMaxAnisotropy, 1f);
                while (gl.GetError() != GLEnum.NoError)
                {
                }
                return;
            }
            gl.GetFloat(MaxTextureMaxAnisotropy, out var maxSupported);
            if (gl.GetError() == GLEnum.NoError && maxSupported > 1f)
                gl.TexParameter(target, TextureMaxAnisotropy, MathF.Min(maxSupported, MaxAnisotropy));
        }

        public void Dispose()
        {
            gl.DeleteTexture(Array);
            gl.DeleteTexture(SlotMap);
            gl.DeleteSampler(WrapSampler);
        }
    }
}
