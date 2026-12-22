using System;
using System.Buffers.Binary;
using System.IO;

using NLayer;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;

namespace Mag_ACClient.Audio
{
    public sealed class DecodedWave
    {
        public const ushort FormatPcm = 1;
        public const ushort FormatMp3 = 0x0055;

        public uint Id { get; init; }
        public ushort FormatTag { get; init; }
        public ushort OriginalFormatTag { get; init; }
        public ushort Channels { get; init; }
        public int SampleRate { get; init; }
        public ushort BitsPerSample { get; init; }
        public byte[] Data { get; init; }
        public bool IsPcm => FormatTag == FormatPcm && (Channels == 1 || Channels == 2) && (BitsPerSample == 8 || BitsPerSample == 16);
    }

    /// <summary>
    /// Decodes a portal-dat <see cref="Wave"/> (0x0A) WAVEFORMATEX header and PCM payload for OpenAL,
    /// using cross-platform managed MP3 decoding (<see cref="MpegFile"/>) for MP3 waves (0x0055).
    /// </summary>
    public static class WaveDecoder
    {
        public static DecodedWave Decode(Wave wave)
        {
            if (wave == null || wave.Header == null || wave.Header.Length < 16 || wave.Data == null)
                return null;

            var hdr = wave.Header.AsSpan();
            var formatTag = BinaryPrimitives.ReadUInt16LittleEndian(hdr.Slice(0, 2));
            var channels = BinaryPrimitives.ReadUInt16LittleEndian(hdr.Slice(2, 2));
            var sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(4, 4));
            var bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(hdr.Slice(14, 2));

            if (formatTag == DecodedWave.FormatMp3
                && wave.Data.Length > 0
                && TryDecodeMp3(wave.Data, out var pcmChannels, out var pcmSampleRate, out var pcmData))
            {
                return new DecodedWave
                {
                    Id = wave.Id,
                    FormatTag = DecodedWave.FormatPcm,
                    OriginalFormatTag = formatTag,
                    Channels = pcmChannels,
                    SampleRate = pcmSampleRate,
                    BitsPerSample = 16,
                    Data = pcmData
                };
            }

            return new DecodedWave
            {
                Id = wave.Id,
                FormatTag = formatTag,
                OriginalFormatTag = formatTag,
                Channels = channels,
                SampleRate = sampleRate,
                BitsPerSample = bitsPerSample,
                Data = wave.Data
            };
        }

        public static DecodedWave LoadFromDat(uint waveId)
        {
            if (waveId == 0 || DatManager.PortalDat == null || !DatManager.PortalDat.AllFiles.ContainsKey(waveId))
                return null;

            return Decode(DatManager.PortalDat.ReadFromDat<Wave>(waveId));
        }

        /// <summary>
        /// Downmixes a stereo PCM wave (8-bit or 16-bit) to mono so OpenAL can apply 3D/stereo panning.
        /// </summary>
        public static DecodedWave DownmixToMono(DecodedWave wave)
        {
            if (wave == null || !wave.IsPcm || wave.Channels != 2 || wave.Data == null)
                return wave;

            if (wave.BitsPerSample == 16)
            {
                var frames = wave.Data.Length / 4;
                var mono = new byte[frames * 2];
                for (var i = 0; i < frames; i++)
                {
                    var left = BinaryPrimitives.ReadInt16LittleEndian(wave.Data.AsSpan(i * 4, 2));
                    var right = BinaryPrimitives.ReadInt16LittleEndian(wave.Data.AsSpan(i * 4 + 2, 2));
                    var avg = (short)((left + right) / 2);
                    BinaryPrimitives.WriteInt16LittleEndian(mono.AsSpan(i * 2, 2), avg);
                }
                return new DecodedWave
                {
                    Id = wave.Id,
                    FormatTag = DecodedWave.FormatPcm,
                    OriginalFormatTag = wave.OriginalFormatTag,
                    Channels = 1,
                    SampleRate = wave.SampleRate,
                    BitsPerSample = 16,
                    Data = mono
                };
            }

            if (wave.BitsPerSample == 8)
            {
                var frames = wave.Data.Length / 2;
                var mono = new byte[frames];
                for (var i = 0; i < frames; i++)
                    mono[i] = (byte)((wave.Data[i * 2] + wave.Data[i * 2 + 1]) / 2);
                return new DecodedWave
                {
                    Id = wave.Id,
                    FormatTag = DecodedWave.FormatPcm,
                    OriginalFormatTag = wave.OriginalFormatTag,
                    Channels = 1,
                    SampleRate = wave.SampleRate,
                    BitsPerSample = 8,
                    Data = mono
                };
            }

            return wave;
        }

        internal static bool TryDecodeMp3(byte[] mp3Data, out ushort outChannels, out int outSampleRate, out byte[] outPcm)
        {
            outChannels = 0;
            outSampleRate = 0;
            outPcm = null;

            try
            {
                using var srcStream = new MemoryStream(mp3Data, writable: false);
                using var mpeg = new MpegFile(srcStream);
                var channels = mpeg.Channels;
                var sampleRate = mpeg.SampleRate;
                if ((channels != 1 && channels != 2) || sampleRate <= 0)
                    return false;

                using var pcmStream = new MemoryStream();
                var floatBuf = new float[4096];
                var byteBuf = new byte[floatBuf.Length * 2];
                int read;
                while ((read = mpeg.ReadSamples(floatBuf, 0, floatBuf.Length)) > 0)
                {
                    for (var i = 0; i < read; i++)
                    {
                        var clamped = Math.Clamp(floatBuf[i], -1f, 1f);
                        var sample = (short)MathF.Round(clamped * 32767f);
                        BinaryPrimitives.WriteInt16LittleEndian(byteBuf.AsSpan(i * 2, 2), sample);
                    }
                    pcmStream.Write(byteBuf, 0, read * 2);
                }

                if (pcmStream.Length == 0)
                    return false;

                outChannels = (ushort)channels;
                outSampleRate = sampleRate;
                outPcm = pcmStream.ToArray();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
