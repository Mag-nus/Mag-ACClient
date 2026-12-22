using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// Minimal pure-managed RIFF AVI demuxer and Cinepak (cvid) video decoder with raw PCM/MP3 audio extraction.
    /// Zero native dependencies; runs identically across platforms.
    /// </summary>
    public sealed class AviCinepakMovie
    {
        private const int MaxStrips = 32;

        private sealed class StripCodebooks
        {
            // Each codebook entry stores 4 RGBA pixels (2x2 block: TL, TR, BL, BR) as 16 bytes.
            public readonly byte[] V4 = new byte[256 * 16];
            public readonly byte[] V1 = new byte[256 * 16];

            public void CopyFrom(StripCodebooks source)
            {
                Buffer.BlockCopy(source.V4, 0, V4, 0, V4.Length);
                Buffer.BlockCopy(source.V1, 0, V1, 0, V1.Length);
            }
        }

        private readonly byte[] fileBytes;
        private readonly (int Offset, int Length)[] videoFrames;
        private readonly StripCodebooks[] strips = new StripCodebooks[MaxStrips];
        private readonly byte[] rgbaBuffer;
        private int lastDecodedFrame = -1;

        public int Width { get; }
        public int Height { get; }
        public double Fps { get; }
        public int FrameCount => videoFrames.Length;
        public double DurationSeconds => Fps > 0.0 ? videoFrames.Length / Fps : 0.0;
        public ushort AudioFormatTag { get; }
        public ushort AudioChannels { get; }
        public int AudioSampleRate { get; }
        public ushort AudioBitsPerSample { get; }
        public byte[] AudioData { get; }
        public bool HasAudio => AudioData != null && AudioData.Length > 0 && AudioSampleRate > 0 && AudioChannels > 0;

        private AviCinepakMovie(
            byte[] fileBytes,
            int width,
            int height,
            double fps,
            (int Offset, int Length)[] videoFrames,
            ushort audioFormatTag,
            ushort audioChannels,
            int audioSampleRate,
            ushort audioBitsPerSample,
            byte[] audioData)
        {
            this.fileBytes = fileBytes;
            Width = width;
            Height = height;
            Fps = fps;
            this.videoFrames = videoFrames;
            AudioFormatTag = audioFormatTag;
            AudioChannels = audioChannels;
            AudioSampleRate = audioSampleRate;
            AudioBitsPerSample = audioBitsPerSample;
            AudioData = audioData;
            rgbaBuffer = new byte[width * height * 4];
            for (var i = 0; i < MaxStrips; i++)
                strips[i] = new StripCodebooks();
        }

        public static AviCinepakMovie TryLoad(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return null;

            try
            {
                return TryLoad(File.ReadAllBytes(path));
            }
            catch
            {
                return null;
            }
        }

        public static AviCinepakMovie TryLoad(byte[] data)
        {
            if (data == null || data.Length < 64)
                return null;

            var span = data.AsSpan();
            if (!MatchFourCc(span, 0, "RIFF") || !MatchFourCc(span, 8, "AVI "))
                return null;

            int width = 0;
            int height = 0;
            double fps = 30.0;
            int videoStreamIndex = -1;
            int audioStreamIndex = -1;
            bool isCinepak = false;
            ushort audioFormatTag = 0;
            ushort audioChannels = 0;
            int audioSampleRate = 0;
            ushort audioBitsPerSample = 0;
            int moviOffset = -1;
            int moviEnd = -1;

            int currentStreamIndex = -1;
            string currentStreamType = null;

            void WalkList(int start, int end)
            {
                var s = data.AsSpan();
                var pos = start;
                while (pos + 8 <= end)
                {
                    var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(pos + 4, 4));
                    var payloadStart = pos + 8;
                    if (size < 0 || payloadStart + size > data.Length)
                        break;

                    if (MatchFourCc(s, pos, "LIST") && size >= 4)
                    {
                        var listType = System.Text.Encoding.ASCII.GetString(s.Slice(payloadStart, 4));
                        if (listType == "movi")
                        {
                            moviOffset = payloadStart + 4;
                            moviEnd = Math.Min(payloadStart + size, end);
                        }
                        else
                        {
                            if (listType == "strl")
                            {
                                currentStreamIndex++;
                                currentStreamType = null;
                            }
                            WalkList(payloadStart + 4, Math.Min(payloadStart + size, end));
                        }
                    }
                    else if (MatchFourCc(s, pos, "avih") && size >= 40)
                    {
                        var usPerFrame = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(payloadStart, 4));
                        if (usPerFrame > 0)
                            fps = 1_000_000.0 / usPerFrame;
                        width = (int)BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(payloadStart + 32, 4));
                        height = (int)BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(payloadStart + 36, 4));
                    }
                    else if (MatchFourCc(s, pos, "strh") && size >= 28)
                    {
                        currentStreamType = System.Text.Encoding.ASCII.GetString(s.Slice(payloadStart, 4));
                        if (currentStreamType == "vids")
                        {
                            videoStreamIndex = currentStreamIndex;
                            var scale = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(payloadStart + 20, 4));
                            var rate = BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(payloadStart + 24, 4));
                            if (scale > 0 && rate > 0)
                                fps = (double)rate / scale;
                        }
                        else if (currentStreamType == "auds")
                            audioStreamIndex = currentStreamIndex;
                    }
                    else if (MatchFourCc(s, pos, "strf"))
                    {
                        if (currentStreamType == "vids" && size >= 40)
                        {
                            var bw = BinaryPrimitives.ReadInt32LittleEndian(s.Slice(payloadStart + 4, 4));
                            var bh = Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(s.Slice(payloadStart + 8, 4)));
                            if (bw > 0 && bh > 0)
                            {
                                width = bw;
                                height = bh;
                            }
                            isCinepak = MatchFourCcIgnoreCase(s, payloadStart + 16, "cvid");
                        }
                        else if (currentStreamType == "auds" && size >= 16)
                        {
                            audioFormatTag = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(payloadStart, 2));
                            audioChannels = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(payloadStart + 2, 2));
                            audioSampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(payloadStart + 4, 4));
                            audioBitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(s.Slice(payloadStart + 14, 2));
                        }
                    }

                    pos = payloadStart + size + (size & 1);
                }
            }

            var riffSize = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(4, 4)) + 8L, data.Length);
            WalkList(12, riffSize);

            if (!isCinepak || videoStreamIndex < 0 || width <= 0 || height <= 0 || width > 4096 || height > 4096 || moviOffset < 0)
                return null;

            var frames = new List<(int Offset, int Length)>(256);
            using var audioStream = new MemoryStream();

            void WalkMovi(int start, int end)
            {
                var s = data.AsSpan();
                var pos = start;
                while (pos + 8 <= end)
                {
                    var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(pos + 4, 4));
                    var payloadStart = pos + 8;
                    if (size < 0 || payloadStart + size > end)
                        break;

                    if (MatchFourCc(s, pos, "LIST") && size >= 4)
                        WalkMovi(payloadStart + 4, payloadStart + size);
                    else if (TryParseStreamChunk(s, pos, out var streamIdx, out var isVideo, out var isAudio))
                    {
                        if (isVideo && streamIdx == videoStreamIndex)
                            frames.Add((payloadStart, size));
                        else if (isAudio && streamIdx == audioStreamIndex && size > 0)
                            audioStream.Write(data, payloadStart, size);
                    }

                    pos = payloadStart + size + (size & 1);
                }
            }

            WalkMovi(moviOffset, moviEnd);
            if (frames.Count == 0)
                return null;

            var audioBytes = audioStream.Length > 0 ? audioStream.ToArray() : Array.Empty<byte>();
            return new AviCinepakMovie(
                data,
                width,
                height,
                fps,
                frames.ToArray(),
                audioFormatTag,
                audioChannels,
                audioSampleRate,
                audioBitsPerSample,
                audioBytes);
        }

        /// <summary>
        /// Decodes up to <paramref name="frameIndex"/> sequentially and returns the internal RGBA frame buffer.
        /// </summary>
        public byte[] DecodeFrame(int frameIndex)
        {
            if (videoFrames.Length == 0)
                return rgbaBuffer;

            frameIndex = Math.Clamp(frameIndex, 0, videoFrames.Length - 1);
            if (frameIndex < lastDecodedFrame)
            {
                Array.Clear(rgbaBuffer);
                lastDecodedFrame = -1;
            }

            while (lastDecodedFrame < frameIndex)
            {
                lastDecodedFrame++;
                var (offset, length) = videoFrames[lastDecodedFrame];
                if (length >= 10)
                    DecodeCinepakFrame(fileBytes.AsSpan(offset, length));
            }

            return rgbaBuffer;
        }

        private void DecodeCinepakFrame(ReadOnlySpan<byte> frame)
        {
            var flags = frame[0];
            var isKeyframe = (flags & 0x01) == 0;
            var numStrips = Math.Min((int)BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(8, 2)), MaxStrips);

            var pos = 10;
            var prevY2 = 0;
            for (var s = 0; s < numStrips; s++)
            {
                if (pos + 12 > frame.Length)
                    break;

                var stripId = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(pos, 2));
                var stripSize = (int)BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(pos + 2, 2));
                int y1 = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(pos + 4, 2));
                int x1 = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(pos + 6, 2));
                int y2 = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(pos + 8, 2));
                int x2 = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(pos + 10, 2));

                if (stripSize < 12)
                    break;

                // Cinepak strips after strip 0 frequently encode relative height (y1 == 0, y2 == stripHeight).
                if (s > 0 && (y1 == 0 || y2 <= prevY2))
                {
                    y1 += prevY2;
                    y2 += prevY2;
                }
                prevY2 = y2;

                // On keyframes, an inter strip (0x1100) inherits codebooks from the preceding strip.
                if (isKeyframe && stripId == 0x1100 && s > 0)
                    strips[s].CopyFrom(strips[s - 1]);

                var stripEnd = Math.Min(pos + stripSize, frame.Length);
                var cpos = pos + 12;
                var cb = strips[s];

                while (cpos + 4 <= stripEnd)
                {
                    var chunkId = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(cpos, 2));
                    var chunkSize = (int)BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(cpos + 2, 2));
                    if (chunkSize < 4)
                        break;

                    var chunkEnd = Math.Min(cpos + chunkSize, stripEnd);
                    var payload = frame.Slice(cpos + 4, chunkEnd - (cpos + 4));

                    switch (chunkId)
                    {
                        case 0x2000:
                            DecodeCodebookFull12Bit(payload, cb.V4);
                            break;
                        case 0x2100:
                            DecodeCodebookPartial12Bit(payload, cb.V4);
                            break;
                        case 0x2200:
                            DecodeCodebookFull12Bit(payload, cb.V1);
                            break;
                        case 0x2300:
                            DecodeCodebookPartial12Bit(payload, cb.V1);
                            break;
                        case 0x2400:
                            DecodeCodebookFull8Bit(payload, cb.V4);
                            break;
                        case 0x2500:
                            DecodeCodebookPartial8Bit(payload, cb.V4);
                            break;
                        case 0x2600:
                            DecodeCodebookFull8Bit(payload, cb.V1);
                            break;
                        case 0x2700:
                            DecodeCodebookPartial8Bit(payload, cb.V1);
                            break;
                        case 0x3000:
                            DecodeVectorsIntra(payload, cb, x1, y1, x2, y2);
                            break;
                        case 0x3100:
                            DecodeVectorsInter(payload, cb, x1, y1, x2, y2);
                            break;
                        case 0x3200:
                            DecodeVectorsV1Only(payload, cb, x1, y1, x2, y2);
                            break;
                    }

                    cpos += chunkSize;
                }

                pos += stripSize;
            }
        }

        private static void StoreColorEntry(byte[] table, int index, byte y0, byte y1, byte y2, byte y3, sbyte u, sbyte v)
        {
            var o = index * 16;
            WriteYuvPixel(table, o, y0, u, v);
            WriteYuvPixel(table, o + 4, y1, u, v);
            WriteYuvPixel(table, o + 8, y2, u, v);
            WriteYuvPixel(table, o + 12, y3, u, v);
        }

        private static void WriteYuvPixel(byte[] dst, int offset, byte y, sbyte u, sbyte v)
        {
            var r = y + (v << 1);
            var g = y - (u >> 1) - v;
            var b = y + (u << 1);
            dst[offset] = (byte)(r < 0 ? 0 : (r > 255 ? 255 : r));
            dst[offset + 1] = (byte)(g < 0 ? 0 : (g > 255 ? 255 : g));
            dst[offset + 2] = (byte)(b < 0 ? 0 : (b > 255 ? 255 : b));
            dst[offset + 3] = 255;
        }

        private static void DecodeCodebookFull12Bit(ReadOnlySpan<byte> data, byte[] table)
        {
            var count = Math.Min(256, data.Length / 6);
            var p = 0;
            for (var i = 0; i < count; i++, p += 6)
                StoreColorEntry(table, i, data[p], data[p + 1], data[p + 2], data[p + 3], (sbyte)data[p + 4], (sbyte)data[p + 5]);
        }

        private static void DecodeCodebookPartial12Bit(ReadOnlySpan<byte> data, byte[] table)
        {
            var p = 0;
            var entry = 0;
            while (entry < 256 && p + 4 <= data.Length)
            {
                var mask = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(p, 4));
                p += 4;
                for (var bit = 31; bit >= 0 && entry < 256; bit--, entry++)
                    if (((mask >> bit) & 1u) != 0)
                    {
                        if (p + 6 > data.Length)
                            return;
                        StoreColorEntry(table, entry, data[p], data[p + 1], data[p + 2], data[p + 3], (sbyte)data[p + 4], (sbyte)data[p + 5]);
                        p += 6;
                    }
            }
        }

        private static void DecodeCodebookFull8Bit(ReadOnlySpan<byte> data, byte[] table)
        {
            var count = Math.Min(256, data.Length / 4);
            var p = 0;
            for (var i = 0; i < count; i++, p += 4)
                StoreColorEntry(table, i, data[p], data[p + 1], data[p + 2], data[p + 3], 0, 0);
        }

        private static void DecodeCodebookPartial8Bit(ReadOnlySpan<byte> data, byte[] table)
        {
            var p = 0;
            var entry = 0;
            while (entry < 256 && p + 4 <= data.Length)
            {
                var mask = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(p, 4));
                p += 4;
                for (var bit = 31; bit >= 0 && entry < 256; bit--, entry++)
                    if (((mask >> bit) & 1u) != 0)
                    {
                        if (p + 4 > data.Length)
                            return;
                        StoreColorEntry(table, entry, data[p], data[p + 1], data[p + 2], data[p + 3], 0, 0);
                        p += 4;
                    }
            }
        }

        private void DecodeVectorsIntra(ReadOnlySpan<byte> data, StripCodebooks cb, int x1, int y1, int x2, int y2)
        {
            var maxX = Math.Min(x2, Width);
            var maxY = Math.Min(y2, Height);
            var p = 0;
            uint mask = 0;
            var bitsLeft = 0;

            for (var y = y1; y < maxY; y += 4)
                for (var x = x1; x < maxX; x += 4)
                {
                    if (bitsLeft == 0)
                    {
                        if (p + 4 > data.Length)
                            return;
                        mask = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(p, 4));
                        p += 4;
                        bitsLeft = 32;
                    }

                    var isV4 = (mask & 0x80000000u) != 0;
                    mask <<= 1;
                    bitsLeft--;

                    if (isV4)
                    {
                        if (p + 4 > data.Length)
                            return;
                        DrawV4Block(x, y, cb.V4, data[p], data[p + 1], data[p + 2], data[p + 3]);
                        p += 4;
                    }
                    else
                    {
                        if (p >= data.Length)
                            return;
                        DrawV1Block(x, y, cb.V1, data[p++]);
                    }
                }
        }

        private void DecodeVectorsInter(ReadOnlySpan<byte> data, StripCodebooks cb, int x1, int y1, int x2, int y2)
        {
            var maxX = Math.Min(x2, Width);
            var maxY = Math.Min(y2, Height);
            var p = 0;
            uint mask = 0;
            var bitsLeft = 0;

            static bool ReadBit(ReadOnlySpan<byte> src, ref int pos, ref uint m, ref int left, out bool bit)
            {
                if (left == 0)
                {
                    if (pos + 4 > src.Length)
                    {
                        bit = false;
                        return false;
                    }
                    m = BinaryPrimitives.ReadUInt32BigEndian(src.Slice(pos, 4));
                    pos += 4;
                    left = 32;
                }
                bit = (m & 0x80000000u) != 0;
                m <<= 1;
                left--;
                return true;
            }

            for (var y = y1; y < maxY; y += 4)
                for (var x = x1; x < maxX; x += 4)
                {
                    if (!ReadBit(data, ref p, ref mask, ref bitsLeft, out var coded))
                        return;
                    if (!coded)
                        continue;

                    if (!ReadBit(data, ref p, ref mask, ref bitsLeft, out var isV4))
                        return;

                    if (isV4)
                    {
                        if (p + 4 > data.Length)
                            return;
                        DrawV4Block(x, y, cb.V4, data[p], data[p + 1], data[p + 2], data[p + 3]);
                        p += 4;
                    }
                    else
                    {
                        if (p >= data.Length)
                            return;
                        DrawV1Block(x, y, cb.V1, data[p++]);
                    }
                }
        }

        private void DecodeVectorsV1Only(ReadOnlySpan<byte> data, StripCodebooks cb, int x1, int y1, int x2, int y2)
        {
            var maxX = Math.Min(x2, Width);
            var maxY = Math.Min(y2, Height);
            var p = 0;

            for (var y = y1; y < maxY; y += 4)
                for (var x = x1; x < maxX; x += 4)
                {
                    if (p >= data.Length)
                        return;
                    DrawV1Block(x, y, cb.V1, data[p++]);
                }
        }

        private void DrawV1Block(int x, int y, byte[] v1, byte idx)
        {
            var s = idx * 16;
            Write2x2Solid(x, y, v1, s);
            Write2x2Solid(x + 2, y, v1, s + 4);
            Write2x2Solid(x, y + 2, v1, s + 8);
            Write2x2Solid(x + 2, y + 2, v1, s + 12);
        }

        private void DrawV4Block(int x, int y, byte[] v4, byte tl, byte tr, byte bl, byte br)
        {
            Write2x2Entry(x, y, v4, tl * 16);
            Write2x2Entry(x + 2, y, v4, tr * 16);
            Write2x2Entry(x, y + 2, v4, bl * 16);
            Write2x2Entry(x + 2, y + 2, v4, br * 16);
        }

        private void Write2x2Solid(int x, int y, byte[] src, int srcOffset)
        {
            var r = src[srcOffset];
            var g = src[srcOffset + 1];
            var b = src[srcOffset + 2];
            for (var dy = 0; dy < 2; dy++)
            {
                var py = y + dy;
                if ((uint)py >= (uint)Height)
                    continue;
                var row = py * Width * 4;
                for (var dx = 0; dx < 2; dx++)
                {
                    var px = x + dx;
                    if ((uint)px >= (uint)Width)
                        continue;
                    var o = row + px * 4;
                    rgbaBuffer[o] = r;
                    rgbaBuffer[o + 1] = g;
                    rgbaBuffer[o + 2] = b;
                    rgbaBuffer[o + 3] = 255;
                }
            }
        }

        private void Write2x2Entry(int x, int y, byte[] src, int srcOffset)
        {
            for (var dy = 0; dy < 2; dy++)
            {
                var py = y + dy;
                if ((uint)py >= (uint)Height)
                    continue;
                var row = py * Width * 4;
                for (var dx = 0; dx < 2; dx++)
                {
                    var px = x + dx;
                    if ((uint)px >= (uint)Width)
                        continue;
                    var so = srcOffset + (dy * 2 + dx) * 4;
                    var o = row + px * 4;
                    rgbaBuffer[o] = src[so];
                    rgbaBuffer[o + 1] = src[so + 1];
                    rgbaBuffer[o + 2] = src[so + 2];
                    rgbaBuffer[o + 3] = 255;
                }
            }
        }

        private static bool MatchFourCc(ReadOnlySpan<byte> data, int offset, string fourCc) =>
            offset + 4 <= data.Length
            && data[offset] == fourCc[0]
            && data[offset + 1] == fourCc[1]
            && data[offset + 2] == fourCc[2]
            && data[offset + 3] == fourCc[3];

        private static bool MatchFourCcIgnoreCase(ReadOnlySpan<byte> data, int offset, string fourCc)
        {
            if (offset + 4 > data.Length)
                return false;
            for (var i = 0; i < 4; i++)
                if (char.ToLowerInvariant((char)data[offset + i]) != char.ToLowerInvariant(fourCc[i]))
                    return false;
            return true;
        }

        private static bool TryParseStreamChunk(ReadOnlySpan<byte> data, int offset, out int streamIndex, out bool isVideo, out bool isAudio)
        {
            streamIndex = -1;
            isVideo = false;
            isAudio = false;
            if (offset + 4 > data.Length)
                return false;

            var d0 = data[offset] - '0';
            var d1 = data[offset + 1] - '0';
            if ((uint)d0 > 9 || (uint)d1 > 9)
                return false;

            streamIndex = d0 * 10 + d1;
            var c2 = char.ToLowerInvariant((char)data[offset + 2]);
            var c3 = char.ToLowerInvariant((char)data[offset + 3]);
            if (c2 == 'd' && (c3 == 'c' || c3 == 'b'))
            {
                isVideo = true;
                return true;
            }
            if (c2 == 'w' && c3 == 'b')
            {
                isAudio = true;
                return true;
            }
            return false;
        }
    }
}
