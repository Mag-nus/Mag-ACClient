using System;
using System.Buffers.Binary;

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
        public ushort Channels { get; init; }
        public int SampleRate { get; init; }
        public ushort BitsPerSample { get; init; }
        public byte[] Data { get; init; }
        public bool IsPcm => FormatTag == FormatPcm && (Channels == 1 || Channels == 2) && (BitsPerSample == 8 || BitsPerSample == 16);
    }

    /// <summary>
    /// Decodes a portal-dat <see cref="Wave"/> (0x0A) WAVEFORMATEX header and PCM payload for OpenAL.
    /// </summary>
    public static class WaveDecoder
    {
        public static DecodedWave Decode(Wave wave)
        {
            if (wave == null || wave.Header == null || wave.Header.Length < 16 || wave.Data == null)
                return null;

            var hdr = wave.Header.AsSpan();
            return new DecodedWave
            {
                Id = wave.Id,
                FormatTag = BinaryPrimitives.ReadUInt16LittleEndian(hdr.Slice(0, 2)),
                Channels = BinaryPrimitives.ReadUInt16LittleEndian(hdr.Slice(2, 2)),
                SampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(4, 4)),
                BitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(hdr.Slice(14, 2)),
                Data = wave.Data
            };
        }

        public static DecodedWave LoadFromDat(uint waveId)
        {
            if (waveId == 0 || DatManager.PortalDat == null || !DatManager.PortalDat.AllFiles.ContainsKey(waveId))
                return null;

            return Decode(DatManager.PortalDat.ReadFromDat<Wave>(waveId));
        }
    }
}
