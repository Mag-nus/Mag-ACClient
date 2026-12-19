using System;
using Silk.NET.OpenGL;

namespace Mag_ACClient.Render
{
    /// <summary>
    /// The merged ground textures of one size on the GPU, created when a surface is first drawn and kept in a fixed number of array layers:
    /// when they are all taken, the surface not drawn for the longest time gives its layer up, as the retail client frees its least recently used textures.
    /// </summary>
    public sealed unsafe class SurfaceCache : IDisposable
    {
        private readonly GL gl;
        private readonly int size;
        private readonly int mipLevels;
        private readonly Func<int, byte[]> merge;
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
        /// How many surfaces were merged and uploaded so far, evictions included.
        /// </summary>
        public int Merges { get; private set; }

        public int Capacity => owner.Length;

        public SurfaceCache(GL gl, int size, int surfaceCount, int capacity, Func<int, byte[]> merge, bool trilinear, bool reserveCapacity = false)
        {
            this.gl = gl;
            this.size = size;
            this.merge = merge;
            mipLevels = ComputeMipLevels(size);
            slotOf = new int[Math.Max(surfaceCount, 1)];
            System.Array.Fill(slotOf, -1);
            gl.GetInteger(GetPName.MaxArrayTextureLayers, out var maxArrayLayers);
            var layerLimit = maxArrayLayers > 0 ? Math.Min(maxArrayLayers, 1024) : 256;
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
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMinFilter, (int)(trilinear ? TextureMinFilter.LinearMipmapLinear : TextureMinFilter.LinearMipmapNearest));
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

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
        /// Makes the surfaces resident, merging at most <paramref name="budget"/> new ones; false if one could not be, in which case the block that needs it waits for a later frame.
        /// </summary>
        public bool Ensure(int[] surfaces, ref int budget)
        {
            foreach (var surface in surfaces)
                EnsureSlotTable(surface);

            foreach (var surface in surfaces)
                if (slotOf[surface] >= 0)
                    lastUse[slotOf[surface]] = frame;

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

                var texels = merge(surface);
                UploadLayerWithMips(slot, texels);
                dirty = true;
                Merges++;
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

        internal static int ComputeMipLevels(int dim)
        {
            var levels = 1;
            while (dim > 1)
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

        public void Dispose()
        {
            gl.DeleteTexture(Array);
            gl.DeleteTexture(SlotMap);
        }
    }
}
