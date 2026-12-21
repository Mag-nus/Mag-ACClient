using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;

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
    /// using Windows ACM (msacm32.dll) for non-PCM formats such as MP3 (0x0055) as in retail SoundBuf::Create.
    /// </summary>
    public static class WaveDecoder
    {
        private const uint AcmStreamOpenNonRealtime = 0x00000004u;
        private const uint AcmStreamSizeSource = 0x00000000u;
        private const uint AcmStreamConvertBlockAlign = 0x00000004u;

        public static DecodedWave Decode(Wave wave)
        {
            if (wave == null || wave.Header == null || wave.Header.Length < 16 || wave.Data == null)
                return null;

            var hdr = wave.Header.AsSpan();
            var formatTag = BinaryPrimitives.ReadUInt16LittleEndian(hdr.Slice(0, 2));
            var channels = BinaryPrimitives.ReadUInt16LittleEndian(hdr.Slice(2, 2));
            var sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(4, 4));
            var bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(hdr.Slice(14, 2));

            if (formatTag != DecodedWave.FormatPcm
                && wave.Data.Length > 0
                && OperatingSystem.IsWindows()
                && TryDecodeWithAcm(wave.Header, wave.Data, channels, sampleRate, out var pcmChannels, out var pcmSampleRate, out var pcmBits, out var pcmData))
            {
                return new DecodedWave
                {
                    Id = wave.Id,
                    FormatTag = DecodedWave.FormatPcm,
                    OriginalFormatTag = formatTag,
                    Channels = pcmChannels,
                    SampleRate = pcmSampleRate,
                    BitsPerSample = pcmBits,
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

        private static bool TryDecodeWithAcm(
            byte[] srcHeader,
            byte[] srcData,
            ushort srcChannels,
            int srcSampleRate,
            out ushort outChannels,
            out int outSampleRate,
            out ushort outBitsPerSample,
            out byte[] outPcm)
        {
            outChannels = 0;
            outSampleRate = 0;
            outBitsPerSample = 0;
            outPcm = null;

            // Try preserving native sample rate/channels first, then retail SoundBuf::Create fallback (11025 Hz mono 16-bit).
            var nativeChannels = srcChannels == 2 ? (ushort)2 : (ushort)1;
            var nativeRate = srcSampleRate >= 8000 && srcSampleRate <= 48000 ? srcSampleRate : 22050;
            if (TryDecodeWithAcmTarget(srcHeader, srcData, nativeChannels, nativeRate, out outPcm))
            {
                outChannels = nativeChannels;
                outSampleRate = nativeRate;
                outBitsPerSample = 16;
                return true;
            }
            if ((nativeChannels != 1 || nativeRate != 11025) && TryDecodeWithAcmTarget(srcHeader, srcData, 1, 11025, out outPcm))
            {
                outChannels = 1;
                outSampleRate = 11025;
                outBitsPerSample = 16;
                return true;
            }
            return false;
        }

        private static unsafe bool TryDecodeWithAcmTarget(byte[] srcHeader, byte[] srcData, ushort dstChannels, int dstSampleRate, out byte[] pcm)
        {
            pcm = null;
            var dstWfx = new WaveFormatEx
            {
                FormatTag = DecodedWave.FormatPcm,
                Channels = dstChannels,
                SamplesPerSec = (uint)dstSampleRate,
                BitsPerSample = 16,
                BlockAlign = (ushort)(dstChannels * 2),
                AvgBytesPerSec = (uint)(dstSampleRate * dstChannels * 2),
                CbSize = 0
            };

            IntPtr hStream = IntPtr.Zero;
            fixed (byte* pSrcFmt = srcHeader)
            {
                var openErr = AcmStreamOpen(out hStream, IntPtr.Zero, (IntPtr)pSrcFmt, ref dstWfx, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, AcmStreamOpenNonRealtime);
                if (openErr != 0 || hStream == IntPtr.Zero)
                    return false;
            }

            try
            {
                if (AcmStreamSize(hStream, (uint)srcData.Length, out var dstBytes, AcmStreamSizeSource) != 0 || dstBytes == 0)
                    return false;

                var dstBuffer = new byte[dstBytes];
                fixed (byte* pSrc = srcData)
                fixed (byte* pDst = dstBuffer)
                {
                    if (IntPtr.Size == 8)
                    {
                        var hdr = new AcmStreamHeader64
                        {
                            CbStruct = (uint)Marshal.SizeOf<AcmStreamHeader64>(),
                            PbSrc = (IntPtr)pSrc,
                            CbSrcLength = (uint)srcData.Length,
                            PbDst = (IntPtr)pDst,
                            CbDstLength = dstBytes
                        };
                        if (AcmStreamPrepareHeader64(hStream, ref hdr, 0) != 0)
                            return false;
                        try
                        {
                            var convErr = AcmStreamConvert64(hStream, ref hdr, AcmStreamConvertBlockAlign);
                            if (convErr != 0 || hdr.CbDstLengthUsed == 0)
                                return false;

                            pcm = hdr.CbDstLengthUsed == dstBytes
                                ? dstBuffer
                                : dstBuffer.AsSpan(0, (int)hdr.CbDstLengthUsed).ToArray();
                            return true;
                        }
                        finally
                        {
                            hdr.CbSrcLength = (uint)srcData.Length;
                            hdr.CbDstLength = dstBytes;
                            AcmStreamUnprepareHeader64(hStream, ref hdr, 0);
                        }
                    }
                    else
                    {
                        var hdr = new AcmStreamHeader32
                        {
                            CbStruct = (uint)Marshal.SizeOf<AcmStreamHeader32>(),
                            PbSrc = (IntPtr)pSrc,
                            CbSrcLength = (uint)srcData.Length,
                            PbDst = (IntPtr)pDst,
                            CbDstLength = dstBytes
                        };
                        if (AcmStreamPrepareHeader32(hStream, ref hdr, 0) != 0)
                            return false;
                        try
                        {
                            var convErr = AcmStreamConvert32(hStream, ref hdr, AcmStreamConvertBlockAlign);
                            if (convErr != 0 || hdr.CbDstLengthUsed == 0)
                                return false;

                            pcm = hdr.CbDstLengthUsed == dstBytes
                                ? dstBuffer
                                : dstBuffer.AsSpan(0, (int)hdr.CbDstLengthUsed).ToArray();
                            return true;
                        }
                        finally
                        {
                            hdr.CbSrcLength = (uint)srcData.Length;
                            hdr.CbDstLength = dstBytes;
                            AcmStreamUnprepareHeader32(hStream, ref hdr, 0);
                        }
                    }
                }
            }
            catch
            {
                return false;
            }
            finally
            {
                AcmStreamClose(hStream, 0);
            }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct WaveFormatEx
        {
            public ushort FormatTag;
            public ushort Channels;
            public uint SamplesPerSec;
            public uint AvgBytesPerSec;
            public ushort BlockAlign;
            public ushort BitsPerSample;
            public ushort CbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct AcmStreamHeader64
        {
            public uint CbStruct;
            public uint FdwStatus;
            public UIntPtr DwUser;
            public IntPtr PbSrc;
            public uint CbSrcLength;
            public uint CbSrcLengthUsed;
            public UIntPtr DwSrcUser;
            public IntPtr PbDst;
            public uint CbDstLength;
            public uint CbDstLengthUsed;
            public UIntPtr DwDstUser;
            public fixed uint DwReservedDriver[15];
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private unsafe struct AcmStreamHeader32
        {
            public uint CbStruct;
            public uint FdwStatus;
            public UIntPtr DwUser;
            public IntPtr PbSrc;
            public uint CbSrcLength;
            public uint CbSrcLengthUsed;
            public UIntPtr DwSrcUser;
            public IntPtr PbDst;
            public uint CbDstLength;
            public uint CbDstLengthUsed;
            public UIntPtr DwDstUser;
            public fixed uint DwReservedDriver[10];
        }

        [DllImport("msacm32.dll", EntryPoint = "acmStreamOpen")]
        private static extern uint AcmStreamOpen(out IntPtr phas, IntPtr had, IntPtr pwfxSrc, ref WaveFormatEx pwfxDst, IntPtr pwfltr, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);

        [DllImport("msacm32.dll", EntryPoint = "acmStreamSize")]
        private static extern uint AcmStreamSize(IntPtr has, uint cbInput, out uint pdwOutputBytes, uint fdwSize);

        [DllImport("msacm32.dll", EntryPoint = "acmStreamPrepareHeader")]
        private static extern uint AcmStreamPrepareHeader64(IntPtr has, ref AcmStreamHeader64 pash, uint fdwPrepare);

        [DllImport("msacm32.dll", EntryPoint = "acmStreamConvert")]
        private static extern uint AcmStreamConvert64(IntPtr has, ref AcmStreamHeader64 pash, uint fdwConvert);

        [DllImport("msacm32.dll", EntryPoint = "acmStreamUnprepareHeader")]
        private static extern uint AcmStreamUnprepareHeader64(IntPtr has, ref AcmStreamHeader64 pash, uint fdwUnprepare);

        [DllImport("msacm32.dll", EntryPoint = "acmStreamPrepareHeader")]
        private static extern uint AcmStreamPrepareHeader32(IntPtr has, ref AcmStreamHeader32 pash, uint fdwPrepare);

        [DllImport("msacm32.dll", EntryPoint = "acmStreamConvert")]
        private static extern uint AcmStreamConvert32(IntPtr has, ref AcmStreamHeader32 pash, uint fdwConvert);

        [DllImport("msacm32.dll", EntryPoint = "acmStreamUnprepareHeader")]
        private static extern uint AcmStreamUnprepareHeader32(IntPtr has, ref AcmStreamHeader32 pash, uint fdwUnprepare);

        [DllImport("msacm32.dll", EntryPoint = "acmStreamClose")]
        private static extern uint AcmStreamClose(IntPtr has, uint fdwClose);
    }
}
