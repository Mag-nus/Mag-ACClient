using System;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Audio
{
    public readonly record struct ResolvedSound(uint WaveId, float Volume, float Priority = 0f);

    /// <summary>
    /// Resolves a <see cref="Sound"/> event against a portal-dat <see cref="SoundTable"/> (0x20) using retail's index and probability rules.
    /// </summary>
    public static class SoundTableResolver
    {
        public static ResolvedSound? Resolve(SoundTable table, Sound soundType, Func<double> nextUnitRandom = null)
        {
            if (table == null || !table.Data.TryGetValue((uint)soundType, out var soundData) || soundData.Data.Count == 0)
                return null;

            var rng = nextUnitRandom ?? (() => Random.Shared.NextDouble());
            var count = soundData.Data.Count;
            // Retail selects trunc(ran2(0, 1) * (n - 1)); for n == 1 index is 0.
            var index = count <= 1 ? 0 : Math.Clamp((int)(rng() * (count - 1)), 0, count - 1);
            var entry = soundData.Data[index];
            if (entry.SoundId == 0)
                return null;

            if (rng() >= entry.Probability)
                return null;

            return new ResolvedSound(entry.SoundId, entry.Volume, entry.Priority);
        }

        public static ResolvedSound? ResolveFromDat(uint soundTableId, Sound soundType, Func<double> nextUnitRandom = null)
        {
            if (soundTableId == 0 || DatManager.PortalDat == null || !DatManager.PortalDat.AllFiles.ContainsKey(soundTableId))
                return null;

            var table = DatManager.PortalDat.ReadFromDat<SoundTable>(soundTableId);
            return Resolve(table, soundType, nextUnitRandom);
        }
    }
}
