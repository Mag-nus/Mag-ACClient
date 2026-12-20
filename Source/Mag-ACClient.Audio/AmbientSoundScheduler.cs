using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Audio
{
    /// <summary>
    /// Retail outdoor ambient sound scheduler driven by <see cref="RegionDesc.SoundInfo"/> (<see cref="AmbientSTBDesc"/>).
    /// Continuous entries (<c>BaseChance == 0</c>) loop on <see cref="AudioCategory.Ambient"/> while outdoors; intermittent
    /// entries fire directionally around the listener on their authored <c>[MinRate, MaxRate]</c> intervals.
    /// Indoors stops all outdoor ambient loops (matching retail, which has no dungeon ambient loop).
    /// </summary>
    public sealed class AmbientSoundScheduler
    {
        private readonly IAudioBackend backend;
        private readonly Func<double> nextUnitRandom;
        private readonly List<int> activeLoopHandles = new List<int>();
        private readonly List<(AmbientSoundDesc Desc, double RemainingSeconds)> intermittent = new List<(AmbientSoundDesc, double)>();
        private uint activeStbId;
        private uint lastCellId;

        public uint ActiveStbId => activeStbId;
        public int ActiveLoopCount => activeLoopHandles.Count;

        public AmbientSoundScheduler(IAudioBackend backend, Func<double> nextUnitRandom = null)
        {
            this.backend = backend ?? throw new ArgumentNullException(nameof(backend));
            this.nextUnitRandom = nextUnitRandom ?? (() => Random.Shared.NextDouble());
        }

        public static AmbientSTBDesc ResolveAmbientDescForCell(uint cellId)
        {
            var localCellNum = cellId & 0xFFFFu;
            if (cellId == 0 || localCellNum == 0 || localCellNum > 64u)
                return null;

            var region = DatManager.PortalDat?.RegionDesc;
            var cellDat = DatManager.CellDat;
            if (region == null || cellDat == null)
                return null;

            var landblockFileId = (cellId & 0xFFFF0000u) | 0xFFFFu;
            if (!cellDat.AllFiles.ContainsKey(landblockFileId))
                return null;

            var lb = cellDat.ReadFromDat<CellLandblock>(landblockFileId);
            if (lb?.Terrain == null || lb.Terrain.Count < 81)
                return null;

            var localCell = (cellId & 0xFFFFu) - 1u;
            var cx = (int)(localCell >> 3);
            var cy = (int)(localCell & 7u);
            var vertIdx = Math.Clamp(cx, 0, 8) * 9 + Math.Clamp(cy, 0, 8);
            var word = lb.Terrain[vertIdx];
            var terrainType = (int)((word >> 2) & 0x1Fu);
            var sceneType = (int)(word >> 11);

            if (terrainType < 0 || terrainType >= region.TerrainInfo.TerrainTypes.Count)
                return null;
            var sceneTypes = region.TerrainInfo.TerrainTypes[terrainType].SceneTypes;
            if (sceneType < 0 || sceneType >= sceneTypes.Count)
                return null;
            var sceneIdx = (int)sceneTypes[sceneType];
            if (sceneIdx < 0 || sceneIdx >= region.SceneInfo.SceneTypes.Count)
                return null;
            var stbIdx = (int)region.SceneInfo.SceneTypes[sceneIdx].StbIndex;
            if (stbIdx < 0 || stbIdx >= region.SoundInfo.STBDesc.Count)
                return null;
            return region.SoundInfo.STBDesc[stbIdx];
        }

        public void UpdateForCell(uint cellId, Vector3 listenerPos, double dt)
        {
            if (cellId != lastCellId)
            {
                lastCellId = cellId;
                SetActiveDesc(ResolveAmbientDescForCell(cellId));
            }
            Tick(listenerPos, dt);
        }

        public void SetActiveDesc(AmbientSTBDesc desc, Func<uint, Sound, ResolvedSound?> resolver = null)
        {
            var nextStb = desc?.STBId ?? 0u;
            if (nextStb == activeStbId && (desc == null || activeLoopHandles.Count > 0 || intermittent.Count > 0))
                return;

            StopAllLoops();
            intermittent.Clear();
            activeStbId = nextStb;
            if (desc == null || desc.STBId == 0 || desc.AmbientSounds == null)
                return;

            for (var i = 0; i < desc.AmbientSounds.Count; i++)
            {
                var entry = desc.AmbientSounds[i];
                if (entry.IsContinuous)
                {
                    var resolved = resolver != null
                        ? resolver(desc.STBId, (Sound)entry.SType)
                        : SoundTableResolver.ResolveFromDat(desc.STBId, (Sound)entry.SType, nextUnitRandom);
                    if (resolved.HasValue)
                    {
                        var vol = Math.Clamp(entry.Volume * resolved.Value.Volume, 0f, 1f);
                        var handle = backend.PlayLoopingWave(resolved.Value.WaveId, vol, AudioCategory.Ambient);
                        if (handle >= 0)
                            activeLoopHandles.Add(handle);
                    }
                }
                else
                {
                    var delay = SampleInterval(entry.MinRate, entry.MaxRate);
                    intermittent.Add((entry, delay));
                }
            }
        }

        public void Tick(Vector3 listenerPos, double dt)
        {
            if (activeStbId == 0 || intermittent.Count == 0 || dt <= 0.0)
                return;

            for (var i = 0; i < intermittent.Count; i++)
            {
                var (entry, remaining) = intermittent[i];
                remaining -= dt;
                if (remaining <= 0.0)
                {
                    remaining = SampleInterval(entry.MinRate, entry.MaxRate);
                    if (nextUnitRandom() < entry.BaseChance)
                    {
                        var angle = (float)(nextUnitRandom() * Math.PI * 2.0);
                        var dist = 10f + (float)(nextUnitRandom() * 15f);
                        var pos = listenerPos + new Vector3(MathF.Cos(angle) * dist, MathF.Sin(angle) * dist, 0f);
                        backend.PlaySoundTable(activeStbId, (Sound)entry.SType, pos, AudioCategory.Ambient, entry.Volume);
                    }
                }
                intermittent[i] = (entry, remaining);
            }
        }

        public void Reset()
        {
            StopAllLoops();
            intermittent.Clear();
            activeStbId = 0;
            lastCellId = 0;
        }

        private void StopAllLoops()
        {
            for (var i = 0; i < activeLoopHandles.Count; i++)
                backend.StopVoice(activeLoopHandles[i]);
            activeLoopHandles.Clear();
        }

        private double SampleInterval(float minRate, float maxRate)
        {
            var lo = Math.Max(0.5, minRate);
            var hi = Math.Max(lo, maxRate);
            return lo + nextUnitRandom() * (hi - lo);
        }
    }
}
