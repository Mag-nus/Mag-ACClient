using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace Mag_ACClient.Rendering
{
    /// <summary>
    /// Writes pixels as a PNG file, for a picture of a screen.
    /// </summary>
    internal static class PngWriter
    {
        private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        /// <param name="rgba">Four bytes a pixel, row by row from the top.</param>
        public static void Write(Stream stream, int width, int height, ReadOnlySpan<byte> rgba)
        {
            stream.Write(Signature);

            Span<byte> header = stackalloc byte[13];
            BinaryPrimitives.WriteInt32BigEndian(header, width);
            BinaryPrimitives.WriteInt32BigEndian(header.Slice(4), height);
            header[8] = 8; // bits a channel
            header[9] = 6; // red, green, blue and alpha
            WriteChunk(stream, "IHDR", header);

            using (var packed = new MemoryStream())
            {
                using (var zlib = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true))
                {
                    for (var y = 0; y < height; y++)
                    {
                        // Each row starts with how it is filtered: not at all.
                        zlib.WriteByte(0);
                        zlib.Write(rgba.Slice(y * width * 4, width * 4));
                    }
                }

                WriteChunk(stream, "IDAT", packed.GetBuffer().AsSpan(0, (int)packed.Length));
            }

            WriteChunk(stream, "IEND", ReadOnlySpan<byte>.Empty);
        }

        private static void WriteChunk(Stream stream, string type, ReadOnlySpan<byte> data)
        {
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
            stream.Write(number);

            Span<byte> name = stackalloc byte[4];
            for (var i = 0; i < 4; i++)
                name[i] = (byte)type[i];
            stream.Write(name);
            stream.Write(data);

            BinaryPrimitives.WriteUInt32BigEndian(number, ~Crc(Crc(0xFFFFFFFF, name), data));
            stream.Write(number);
        }

        // The check a PNG chunk ends with: CRC-32, a bit at a time, which is fast enough for a picture now and then.
        private static uint Crc(uint crc, ReadOnlySpan<byte> data)
        {
            foreach (var b in data)
            {
                crc ^= b;

                for (var bit = 0; bit < 8; bit++)
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }

            return crc;
        }
    }
}
