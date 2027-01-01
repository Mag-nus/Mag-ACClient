using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using Microsoft.Extensions.Logging;
using StbImageSharp;

using ACE.Common.Logging;
using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// Decodes a dat <see cref="Texture"/> to raw RGBA pixels, top row first, without System.Drawing.
    /// </summary>
    public static class TextureDecoder
    {
        // the data category of interface images, which retail converts to 32 bits whatever their format
        private const uint InterfaceCategory = 6;

        private static readonly ILogger log = LogManager.GetLogger(typeof(TextureDecoder));
        private static readonly ConcurrentDictionary<uint, bool> unreadable = new();

        /// <summary>
        /// Reads a texture by its id.
        /// The server and mods name textures the local dats need not have, so one that is missing or malformed is logged once and gives false
        /// instead of ending the client.
        /// </summary>
        public static bool TryReadTexture(uint textureId, out Texture texture)
        {
            try
            {
                texture = TerrainBuilder.ReadTexture(textureId);
                return texture != null;
            }
            catch (Exception ex)
            {
                ReportUnreadable(textureId, ex);
                texture = null;
                return false;
            }
        }

        /// <summary>
        /// <see cref="TryReadTexture"/> and decode in one step; false also for a texture that does not decode or has no size.
        /// </summary>
        public static bool TryReadRgba(uint textureId, out byte[] rgba, out int width, out int height, out SurfacePixelFormat format, uint? paletteId = null, IReadOnlyList<uint> paletteOverride = null, bool clipMap = false)
        {
            rgba = null;
            width = height = 0;
            format = default;
            if (!TryReadTexture(textureId, out var texture))
                return false;

            try
            {
                rgba = ToRgba(texture, out width, out height, paletteId, paletteOverride, clipMap);
                format = texture.Format;
                if (width > 0 && height > 0)
                    return true;
                ReportUnreadable(textureId, null);
            }
            catch (Exception ex)
            {
                ReportUnreadable(textureId, ex);
            }

            rgba = null;
            width = height = 0;
            return false;
        }

        private static void ReportUnreadable(uint textureId, Exception ex)
        {
            if (unreadable.TryAdd(textureId, true))
                log.LogWarning(ex, "Texture {Id:X8} could not be read from the dats", textureId);
        }

        public static byte[] ToRgba(Texture texture, uint? paletteId = null, bool clipMap = false) =>
            ToRgba(texture, out _, out _, paletteId, null, clipMap);

        public static bool TryDecodeImageRgba(byte[] imageBytes, out int width, out int height, out byte[] rgba)
        {
            width = 0;
            height = 0;
            rgba = null;
            if (imageBytes == null || imageBytes.Length == 0)
                return false;

            try
            {
                var decoded = ImageResult.FromMemory(imageBytes, ColorComponents.RedGreenBlueAlpha);
                if (decoded == null || decoded.Width <= 0 || decoded.Height <= 0 || decoded.Data == null)
                    return false;
                width = decoded.Width;
                height = decoded.Height;
                rgba = decoded.Data;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static byte[] ToRgba(Texture texture, uint? paletteId, IReadOnlyList<uint> paletteOverride, bool clipMap = false) =>
            ToRgba(texture, out _, out _, paletteId, paletteOverride, clipMap);

        /// <summary>
        /// Decodes a dat <see cref="Texture"/> to raw RGBA pixels and returns its decoded pixel dimensions
        /// (required for <see cref="SurfacePixelFormat.PFID_CUSTOM_RAW_JPEG"/>, where the DAT header stores 0x0).
        /// </summary>
        public static byte[] ToRgba(Texture texture, out int width, out int height, uint? paletteId = null, IReadOnlyList<uint> paletteOverride = null, bool clipMap = false)
        {
            var src = texture.SourceData;
            if (texture.Format == SurfacePixelFormat.PFID_CUSTOM_RAW_JPEG)
            {
                var decoded = ImageResult.FromMemory(src, ColorComponents.RedGreenBlueAlpha);
                width = decoded.Width;
                height = decoded.Height;
                return decoded.Data;
            }

            width = texture.Width;
            height = texture.Height;
            var rgba = new byte[width * height * 4];

            switch (texture.Format)
            {
                case SurfacePixelFormat.PFID_DXT1:
                case SurfacePixelFormat.PFID_DXT2:
                case SurfacePixelFormat.PFID_DXT3:
                case SurfacePixelFormat.PFID_DXT4:
                case SurfacePixelFormat.PFID_DXT5:
                    if (texture.DataCategory == InterfaceCategory)
                        ConvertBlocks(texture.Format, src, width, height, rgba);
                    else
                        DecodeBlocks(texture.Format == SurfacePixelFormat.PFID_DXT2 ? SurfacePixelFormat.PFID_DXT3 : texture.Format == SurfacePixelFormat.PFID_DXT4 ? SurfacePixelFormat.PFID_DXT5 : texture.Format, src, width, height, rgba);
                    break;
                case SurfacePixelFormat.PFID_R8G8B8:
                    for (int i = 0, p = 0; i < width * height; i++, p += 3)
                        SetPixel(rgba, i, src[p + 2], src[p + 1], src[p], 255);
                    break;
                case SurfacePixelFormat.PFID_CUSTOM_LSCAPE_R8G8B8:
                    for (int i = 0, p = 0; i < width * height; i++, p += 3)
                        SetPixel(rgba, i, src[p], src[p + 1], src[p + 2], 255);
                    break;
                case SurfacePixelFormat.PFID_A8R8G8B8:
                    for (int i = 0, p = 0; i < width * height; i++, p += 4)
                        SetPixel(rgba, i, src[p + 2], src[p + 1], src[p], src[p + 3]);
                    break;
                case SurfacePixelFormat.PFID_X8R8G8B8:
                    for (int i = 0, p = 0; i < width * height; i++, p += 4)
                        SetPixel(rgba, i, src[p + 2], src[p + 1], src[p], 255);
                    break;
                case SurfacePixelFormat.PFID_A8:
                    // retail: D3DX gives an alpha without colors black
                    var alphaColor = (byte)(texture.DataCategory == InterfaceCategory ? 0 : 255);
                    for (var i = 0; i < width * height; i++)
                        SetPixel(rgba, i, alphaColor, alphaColor, alphaColor, src[i]);
                    break;
                case SurfacePixelFormat.PFID_L8:
                    for (var i = 0; i < width * height; i++)
                        SetPixel(rgba, i, src[i], src[i], src[i], 255);
                    break;
                case SurfacePixelFormat.PFID_CUSTOM_LSCAPE_ALPHA:
                    for (var i = 0; i < width * height; i++)
                        SetPixel(rgba, i, src[i], src[i], src[i], src[i]);
                    break;
                case SurfacePixelFormat.PFID_R5G6B5:
                    for (int i = 0, p = 0; i < width * height; i++, p += 2)
                    {
                        var v = src[p] | src[p + 1] << 8;
                        SetPixel(rgba, i, ToByte(v >> 11, 31), ToByte(v >> 5 & 0x3F, 63), ToByte(v & 0x1F, 31), 255);
                    }
                    break;
                case SurfacePixelFormat.PFID_A1R5G5B5:
                case SurfacePixelFormat.PFID_X1R5G5B5:
                    var hasAlpha = texture.Format == SurfacePixelFormat.PFID_A1R5G5B5;
                    for (int i = 0, p = 0; i < width * height; i++, p += 2)
                    {
                        var v = src[p] | src[p + 1] << 8;
                        var r = ToByte(v >> 10 & 0x1F, 31);
                        var g = ToByte(v >> 5 & 0x1F, 31);
                        var b = ToByte(v & 0x1F, 31);
                        var a = (byte)(hasAlpha && (v & 0x8000) == 0 ? 0 : 255);
                        SetPixel(rgba, i, r, g, b, a);
                    }
                    break;
                case SurfacePixelFormat.PFID_A4R4G4B4:
                case SurfacePixelFormat.PFID_X4R4G4B4:
                    for (int i = 0, p = 0; i < width * height; i++, p += 2)
                    {
                        var v = src[p] | src[p + 1] << 8;
                        var a = texture.Format == SurfacePixelFormat.PFID_A4R4G4B4 ? (byte)((v >> 12 & 0xF) * 17) : (byte)255;
                        SetPixel(rgba, i, (byte)((v >> 8 & 0xF) * 17), (byte)((v >> 4 & 0xF) * 17), (byte)((v & 0xF) * 17), a);
                    }
                    break;
                // the channel masks of the formats from here on are those of retail's PixelFormatDesc::SetFormat
                case SurfacePixelFormat.PFID_A8B8G8R8:
                case SurfacePixelFormat.PFID_CUSTOM_A8B8G8R8:
                    for (int i = 0, p = 0; i < width * height; i++, p += 4)
                        SetPixel(rgba, i, src[p], src[p + 1], src[p + 2], src[p + 3]);
                    break;
                case SurfacePixelFormat.PFID_X8B8G8R8:
                    for (int i = 0, p = 0; i < width * height; i++, p += 4)
                        SetPixel(rgba, i, src[p], src[p + 1], src[p + 2], 255);
                    break;
                case SurfacePixelFormat.PFID_CUSTOM_R8G8B8A8:
                    for (int i = 0, p = 0; i < width * height; i++, p += 4)
                        SetPixel(rgba, i, src[p + 3], src[p + 2], src[p + 1], src[p]);
                    break;
                case SurfacePixelFormat.PFID_CUSTOM_B8G8R8:
                    for (int i = 0, p = 0; i < width * height; i++, p += 3)
                        SetPixel(rgba, i, src[p], src[p + 1], src[p + 2], 255);
                    break;
                case SurfacePixelFormat.PFID_A2B10G10R10:
                case SurfacePixelFormat.PFID_A2R10G10B10:
                    var redLow = texture.Format == SurfacePixelFormat.PFID_A2B10G10R10;
                    for (int i = 0, p = 0; i < width * height; i++, p += 4)
                    {
                        var v = BitConverter.ToUInt32(src, p);
                        var low = ToByte((int)(v & 0x3FF), 1023);
                        var high = ToByte((int)(v >> 20 & 0x3FF), 1023);
                        SetPixel(rgba, i, redLow ? low : high, ToByte((int)(v >> 10 & 0x3FF), 1023), redLow ? high : low, (byte)((v >> 30) * 85));
                    }
                    break;
                case SurfacePixelFormat.PFID_INDEX16:
                case SurfacePixelFormat.PFID_P8:
                    // Retail CSurface::InitEnd (0x537140): Surface.OrigPaletteId takes precedence; texture.DefaultPaletteId is fallback when 0.
                    var resolvedPalId = paletteId.HasValue && paletteId.Value != 0
                        ? paletteId.Value
                        : (texture.DefaultPaletteId ?? 0u);
                    IReadOnlyList<uint> colors = paletteOverride;
                    if (colors == null && resolvedPalId != 0 && DatManager.PortalDat != null && DatManager.PortalDat.AllFiles.ContainsKey(resolvedPalId))
                        colors = DatManager.PortalDat.ReadFromDat<Palette>(resolvedPalId).Colors;
                    if (colors == null || colors.Count == 0)
                        break;
                    // Retail Palette::InitLoad (0x53EDC0) expands 256-entry palettes to 2048 for both PFID_P8 and PFID_INDEX16; ImgTex::CopyIntoData (0x53F9C0) indexes directly.
                    if (colors.Count == 256)
                        colors = AppearanceSpec.ExpandPalette(colors);
                    var wide = texture.Format == SurfacePixelFormat.PFID_INDEX16;
                    var count = colors.Count;
                    for (var i = 0; i < width * height; i++)
                    {
                        var index = wide ? src[i * 2] | src[i * 2 + 1] << 8 : src[i];
                        // Retail ImgTex::CopyIntoData (0x53F9C0): Base1ClipMap zeroes full ARGB (0x00000000) for color-key indices 0..7.
                        if (clipMap && index < 8)
                        {
                            SetPixel(rgba, i, 0, 0, 0, 0);
                            continue;
                        }

                        var color = colors[index % count];
                        SetPixel(rgba, i, (byte)(color >> 16), (byte)(color >> 8), (byte)color, (byte)(color >> 24));
                    }
                    break;
                default:
                    throw new NotSupportedException($"Texture {texture.Id:X8} has the unsupported pixel format {texture.Format}.");
            }

            return rgba;
        }

        private static void SetPixel(byte[] rgba, int index, byte r, byte g, byte b, byte a)
        {
            var p = index * 4;
            rgba[p] = r;
            rgba[p + 1] = g;
            rgba[p + 2] = b;
            rgba[p + 3] = a;
        }

        // to the nearest, as D3DX does
        private static byte ToByte(int value, int highest) => (byte)((value * 255 + highest / 2) / highest);

        private static (byte, byte, byte) Unpack565(ushort value)
        {
            var r = value >> 11;
            var g = value >> 5 & 0x3F;
            var b = value & 0x1F;
            return ((byte)(r << 3 | r >> 2), (byte)(g << 2 | g >> 4), (byte)(b << 3 | b >> 2));
        }

        /// <summary>
        /// Decodes the blocks of an interface image, which retail converts on the CPU. Unlike a graphics card, D3DX takes three colors and black
        /// in the DXT2 to DXT5 formats too when the first color is not the greater, and divides the colors of DXT2 and DXT4 by the alpha.
        /// retail: RenderSurface::SelectSurfaceFormat, D3DXTex::D3DXDecodeDXT1 to D3DXDecodeDXT5
        /// </summary>
        private static void ConvertBlocks(SurfacePixelFormat format, byte[] src, int width, int height, byte[] rgba)
        {
            static Vector4 Unpack(ushort value) => new Vector4((value >> 11) / 31f, (value >> 5 & 0x3F) / 63f, (value & 0x1F) / 31f, 1f);
            static byte Round(float value) => (byte)(Math.Clamp(value, 0f, 1f) * 255f + 0.5f);

            var blockSize = format == SurfacePixelFormat.PFID_DXT1 ? 8 : 16;
            var blocksX = (width + 3) / 4;
            var blocksY = (height + 3) / 4;
            var colors = new Vector4[4];
            var alphas = new float[8];

            for (var blockIndex = 0; blockIndex < blocksX * blocksY; blockIndex++)
            {
                var block = blockIndex * blockSize;
                var color = block + blockSize - 8;

                var c0 = BitConverter.ToUInt16(src, color);
                var c1 = BitConverter.ToUInt16(src, color + 2);
                colors[0] = Unpack(c0);
                colors[1] = Unpack(c1);
                var step = colors[1] - colors[0];
                colors[2] = colors[0] + step * (c0 > c1 ? 1f / 3f : 0.5f);
                colors[3] = c0 > c1 ? colors[0] + step * (2f / 3f) : Vector4.Zero;

                if (format is SurfacePixelFormat.PFID_DXT4 or SurfacePixelFormat.PFID_DXT5)
                {
                    alphas[0] = src[block] / 255f;
                    alphas[1] = src[block + 1] / 255f;
                    var steps = src[block] > src[block + 1] ? 7 : 5;
                    for (var i = 1; i < steps; i++)
                        alphas[i + 1] = ((steps - i) * alphas[0] + i * alphas[1]) / steps;
                    if (steps == 5)
                        (alphas[6], alphas[7]) = (0f, 1f);
                }

                var alphaBits = format == SurfacePixelFormat.PFID_DXT1 ? 0 : BitConverter.ToUInt64(src, block);
                var indices = BitConverter.ToUInt32(src, color + 4);
                for (var i = 0; i < 16; i++)
                {
                    var x = blockIndex % blocksX * 4 + i % 4;
                    var y = blockIndex / blocksX * 4 + i / 4;
                    if (x >= width || y >= height)
                        continue;

                    var c = colors[(indices >> (2 * i)) & 3];
                    if (format is SurfacePixelFormat.PFID_DXT2 or SurfacePixelFormat.PFID_DXT3)
                        c.W = (alphaBits >> (4 * i) & 0xF) / 15f;
                    else if (format is SurfacePixelFormat.PFID_DXT4 or SurfacePixelFormat.PFID_DXT5)
                        c.W = alphas[alphaBits >> (16 + 3 * i) & 7];

                    if (format is SurfacePixelFormat.PFID_DXT2 or SurfacePixelFormat.PFID_DXT4)
                        c = c.W == 0f ? Vector4.Zero : new Vector4(c.X / c.W, c.Y / c.W, c.Z / c.W, c.W);

                    SetPixel(rgba, y * width + x, Round(c.X), Round(c.Y), Round(c.Z), Round(c.W));
                }
            }
        }

        private static void DecodeBlocks(SurfacePixelFormat format, byte[] src, int width, int height, byte[] rgba)
        {
            var blockSize = format == SurfacePixelFormat.PFID_DXT1 ? 8 : 16;
            var blocksX = (width + 3) / 4;
            var blocksY = (height + 3) / 4;
            var colors = new (byte r, byte g, byte b, byte a)[4];
            var alphas = new byte[16];

            for (var blockIndex = 0; blockIndex < blocksX * blocksY; blockIndex++)
            {
                var bx = blockIndex % blocksX;
                var by = blockIndex / blocksX;
                var block = blockIndex * blockSize;
                var color = format == SurfacePixelFormat.PFID_DXT1 ? block : block + 8;

                var c0 = (ushort)(src[color] | src[color + 1] << 8);
                var c1 = (ushort)(src[color + 2] | src[color + 3] << 8);
                var (r0, g0, b0) = Unpack565(c0);
                var (r1, g1, b1) = Unpack565(c1);
                colors[0] = (r0, g0, b0, 255);
                colors[1] = (r1, g1, b1, 255);

                // Only DXT1 has the three-color mode with transparency; DXT3 and DXT5 always interpolate four colors.
                if (c0 > c1 || format != SurfacePixelFormat.PFID_DXT1)
                {
                    colors[2] = ((byte)((2 * r0 + r1) / 3), (byte)((2 * g0 + g1) / 3), (byte)((2 * b0 + b1) / 3), 255);
                    colors[3] = ((byte)((r0 + 2 * r1) / 3), (byte)((g0 + 2 * g1) / 3), (byte)((b0 + 2 * b1) / 3), 255);
                }
                else
                {
                    colors[2] = ((byte)((r0 + r1) / 2), (byte)((g0 + g1) / 2), (byte)((b0 + b1) / 2), 255);
                    colors[3] = (0, 0, 0, 0);
                }

                if (format == SurfacePixelFormat.PFID_DXT3)
                    for (var i = 0; i < 16; i++)
                        alphas[i] = (byte)((src[block + i / 2] >> (i % 2 * 4) & 0xF) * 17);
                else if (format == SurfacePixelFormat.PFID_DXT5)
                {
                    var a0 = src[block];
                    var a1 = src[block + 1];
                    long bits = 0;
                    for (var i = 0; i < 6; i++)
                        bits |= (long)src[block + 2 + i] << (8 * i);

                    for (var i = 0; i < 16; i++)
                    {
                        var code = (int)(bits >> (3 * i) & 7);
                        alphas[i] = code switch
                        {
                            0 => a0,
                            1 => a1,
                            _ when a0 > a1 => (byte)(((8 - code) * a0 + (code - 1) * a1) / 7),
                            6 => 0,
                            7 => 255,
                            _ => (byte)(((6 - code) * a0 + (code - 1) * a1) / 5)
                        };
                    }
                }

                var indices = (uint)(src[color + 4] | src[color + 5] << 8 | src[color + 6] << 16 | src[color + 7] << 24);
                for (var i = 0; i < 16; i++)
                {
                    var x = bx * 4 + i % 4;
                    var y = by * 4 + i / 4;
                    if (x >= width || y >= height)
                        continue;

                    var c = colors[(indices >> (2 * i)) & 3];
                    SetPixel(rgba, y * width + x, c.r, c.g, c.b, format == SurfacePixelFormat.PFID_DXT1 ? c.a : alphas[i]);
                }
            }
        }
    }
}