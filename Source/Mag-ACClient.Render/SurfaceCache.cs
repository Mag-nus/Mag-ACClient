using System;
using System.Collections.Generic;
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
        private readonly Func<int, byte[]> merge;
        private int[] slotOf;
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
            gl.TexImage3D(TextureTarget.Texture2DArray, 0, (int)InternalFormat.Rgba8, (uint)size, (uint)size, (uint)owner.Length, 0, PixelFormat.Rgba, PixelType.UnsignedByte, null);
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
                gl.BindTexture(TextureTarget.Texture2DArray, Array);
                fixed (byte* p = texels)
                    gl.TexSubImage3D(TextureTarget.Texture2DArray, 0, 0, 0, slot, (uint)size, (uint)size, 1, PixelFormat.Rgba, PixelType.UnsignedByte, p);
                dirty = true;
                Merges++;
            }

            return true;
        }

        /// <summary>
        /// Rebuilds the mip levels and the surface to layer map after uploads; call once before drawing.
        /// </summary>
        public void Flush()
        {
            if (!dirty)
                return;

            dirty = false;
            gl.BindTexture(TextureTarget.Texture2DArray, Array);
            gl.GenerateMipmap(TextureTarget.Texture2DArray);

            var map = new float[slotOf.Length];
            for (var i = 0; i < map.Length; i++)
                map[i] = slotOf[i];

            gl.BindTexture(TextureTarget.Texture1D, SlotMap);
            fixed (float* p = map)
                gl.TexImage1D(TextureTarget.Texture1D, 0, (int)InternalFormat.R32f, (uint)map.Length, 0, PixelFormat.Red, PixelType.Float, p);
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
