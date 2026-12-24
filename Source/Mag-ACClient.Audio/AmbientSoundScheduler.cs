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
    /// Scans surrounding landblock terrain vertices within 120 m (distance-weighted 400/d^2 beyond 20 m, 0.03 min volume)
    /// so neighboring biomes crossfade smoothly on MinRate cadence and intermittent sounds play directionally toward
    /// their biome, remaining active indoors whenever <c>EnvCell.SeenOutside</c> is true.
    /// retail: Ambient (PORTAL/sound/Ambient.c)
    /// </summary>
    public sealed class AmbientSoundScheduler
    {
        public const float MaxDistanceSq = 14400f; // 120 m
        public const float MinDistanceSq = 400f;   // 20 m
        public const float CenterDistanceSq = 200f; // MinDistanceSq / 2
        public const float MinVolume = 0.03f;
        // how far a sound can start either side of its cell, and the range around a viewer standing on one
        private const float DistanceSpread = 10f;
        private const float CenterMinDistance = 4f;
        private const float CenterMaxDistance = 10f;
        private const float CellSize = 24f;
        private const float BlockLength = 192f;
        private const double ScanIntervalSeconds = 0.25;

        private sealed class ActiveSound
        {
            public uint StbId;
            public AmbientSoundDesc Desc;
            public float WeightedCount;
            // by sector, 1 to 8
            public readonly float[] MinDist = new float[9];
            public readonly float[] MaxDist = new float[9];
            public int SectorMask;
            public float CurrentVolume;
            public float PlayChance;
            public double RemainingSeconds;
            public bool OnQueue;

            public bool CanBeHeard => Desc.IsContinuous ? CurrentVolume >= MinVolume : PlayChance > 0f;

            public void Clear()
            {
                WeightedCount = 0f;
                SectorMask = 0;
                CurrentVolume = 0f;
                PlayChance = 0f;
            }

            public void AddSector(int sector, float minDist, float maxDist)
            {
                if ((SectorMask & (1 << sector)) != 0)
                {
                    minDist = MathF.Min(minDist, MinDist[sector]);
                    maxDist = MathF.Max(maxDist, MaxDist[sector]);
                }
                SectorMask |= 1 << sector;
                MinDist[sector] = minDist;
                MaxDist[sector] = maxDist;
            }
        }

        private readonly IAudioBackend backend;
        private readonly Func<double> nextUnitRandom;
        private readonly Dictionary<(uint StbId, uint SType), ActiveSound> activeSounds = new Dictionary<(uint, uint), ActiveSound>();
        private readonly List<(uint StbId, uint SType)> pruneScratch = new List<(uint, uint)>();
        private readonly List<int> sectorScratch = new List<int>(8);
        private uint activeStbId;
        private uint lastCellId;
        private bool lastSeenOutside;
        private double scanTimer;

        public uint ActiveStbId => activeStbId;
        public int ActiveSoundCount => activeSounds.Count;

        public AmbientSoundScheduler(IAudioBackend backend, Func<double> nextUnitRandom = null)
        {
            this.backend = backend ?? throw new ArgumentNullException(nameof(backend));
            this.nextUnitRandom = nextUnitRandom ?? (() => Random.Shared.NextDouble());
        }

        /// <summary>
        /// Retail Ambient::CalcWeight (0x550DF0): flat 1.0 within 20 m, 400/d^2 up to 120 m, 0 beyond.
        /// </summary>
        public static float CalcWeight(float distSq)
        {
            if (distSq > MaxDistanceSq)
                return 0f;
            if (distSq <= MinDistanceSq)
                return 1f;
            return MinDistanceSq / distSq;
        }

        /// <summary>
        /// Retail Ambient::CalcDir (0x550E50): 0 = center, 1..8 = compass sectors counterclockwise from east.
        /// A cardinal sector reaches to a 2:1 slope on each side.
        /// </summary>
        public static int CalcDir(float dx, float dy)
        {
            if (dx * dx + dy * dy < CenterDistanceSq)
                return 0;

            var ax = MathF.Abs(dx);
            var ay = MathF.Abs(dy);
            if (ay > ax * 2f)
                return dy < 0f ? 7 : 3;
            if (ax > ay * 2f)
                return dx < 0f ? 5 : 1;
            if (dx < 0f)
                return dy < 0f ? 6 : 4;
            return dy < 0f ? 8 : 2;
        }

        public static AmbientSTBDesc ResolveAmbientDescForCell(uint cellId, bool seenOutside = false)
        {
            var localCellNum = cellId & 0xFFFFu;
            if (cellId == 0 || localCellNum == 0 || (localCellNum > 64u && !seenOutside))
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

            var cx = localCellNum <= 64u ? (int)((localCellNum - 1u) >> 3) : 4;
            var cy = localCellNum <= 64u ? (int)((localCellNum - 1u) & 7u) : 4;
            return ResolveAmbientDescForVertex(region, lb, cx, cy);
        }

        private static AmbientSTBDesc ResolveAmbientDescForVertex(RegionDesc region, CellLandblock lb, int vx, int vy)
        {
            var vertIdx = Math.Clamp(vx, 0, 8) * 9 + Math.Clamp(vy, 0, 8);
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

        public void UpdateForCell(uint cellId, Vector3 listenerPos, double dt) =>
            UpdateForPosition(cellId, listenerPos, dt, seenOutside: false);

        public void UpdateForPosition(uint cellId, Vector3 listenerPos, double dt, bool seenOutside)
        {
            var localCellNum = cellId & 0xFFFFu;
            if (cellId == 0 || localCellNum == 0 || (localCellNum > 64u && !seenOutside))
            {
                // indoors they fall silent but keep their turn, so one still playing isn't started again on the way out
                foreach (var sound in activeSounds.Values)
                    sound.Clear();
                activeStbId = 0;
                lastCellId = cellId;
                lastSeenOutside = seenOutside;
                Tick(listenerPos, dt);
                return;
            }

            scanTimer -= dt;
            if (cellId != lastCellId || seenOutside != lastSeenOutside || scanTimer <= 0.0)
            {
                lastCellId = cellId;
                lastSeenOutside = seenOutside;
                scanTimer = ScanIntervalSeconds;
                ScanSurroundingCells(cellId, listenerPos);
            }

            Tick(listenerPos, dt);
        }

        public void SetActiveDesc(AmbientSTBDesc desc)
        {
            if (desc == null || desc.STBId == 0 || desc.AmbientSounds == null || desc.AmbientSounds.Count == 0)
            {
                Reset();
                return;
            }

            foreach (var sound in activeSounds.Values)
                sound.Clear();

            activeStbId = desc.STBId;
            for (var i = 0; i < desc.AmbientSounds.Count; i++)
                AccumulateSound(desc.STBId, desc.AmbientSounds[i], weight: 1f, dist: 0f, dir: 0);

            FinalizeWeightsAndTriggerNew(totalWeight: 1f, Vector3.Zero);
        }

        private void ScanSurroundingCells(uint cellId, Vector3 listenerPos)
        {
            var region = DatManager.PortalDat?.RegionDesc;
            var cellDat = DatManager.CellDat;
            if (region == null || cellDat == null)
                return;

            foreach (var sound in activeSounds.Values)
                sound.Clear();

            var centerBx = (int)(cellId >> 24);
            var centerBy = (int)((cellId >> 16) & 0xFFu);
            var totalWeight = 0f;
            var centerStb = 0u;
            var bestCenterDistSq = float.MaxValue;

            for (var dbx = -1; dbx <= 1; dbx++)
            {
                var bx = centerBx + dbx;
                if (bx < 0 || bx > 254)
                    continue;
                for (var dby = -1; dby <= 1; dby++)
                {
                    var by = centerBy + dby;
                    if (by < 0 || by > 254)
                        continue;

                    var lbFileId = ((uint)bx << 24) | ((uint)by << 16) | 0xFFFFu;
                    if (!cellDat.AllFiles.ContainsKey(lbFileId))
                        continue;

                    var lb = cellDat.ReadFromDat<CellLandblock>(lbFileId);
                    if (lb?.Terrain == null || lb.Terrain.Count < 81)
                        continue;

                    var blockOriginX = bx * BlockLength;
                    var blockOriginY = by * BlockLength;

                    for (var cx = 0; cx < 8; cx++)
                    {
                        // retail measures to the cell's south-west corner, height included
                        var wx = blockOriginX + cx * CellSize;
                        var dx = wx - listenerPos.X;
                        if (dx * dx > MaxDistanceSq)
                            continue;

                        for (var cy = 0; cy < 8; cy++)
                        {
                            var wy = blockOriginY + cy * CellSize;
                            var dy = wy - listenerPos.Y;
                            var dz = region.LandDefs.LandHeightTable[lb.Height[cx * 9 + cy]] - listenerPos.Z;
                            var distSq = dx * dx + dy * dy + dz * dz;
                            var w = CalcWeight(distSq);
                            if (w <= 0f)
                                continue;

                            var desc = ResolveAmbientDescForVertex(region, lb, cx, cy);
                            if (desc == null || desc.STBId == 0 || desc.AmbientSounds == null)
                                continue;

                            totalWeight += w;
                            if (distSq < bestCenterDistSq)
                            {
                                bestCenterDistSq = distSq;
                                centerStb = desc.STBId;
                            }

                            var dist = MathF.Sqrt(distSq);
                            var dir = CalcDir(dx, dy);
                            for (var i = 0; i < desc.AmbientSounds.Count; i++)
                                AccumulateSound(desc.STBId, desc.AmbientSounds[i], w, dist, dir);
                        }
                    }
                }
            }

            activeStbId = centerStb;
            if (totalWeight > 0f)
                FinalizeWeightsAndTriggerNew(totalWeight, listenerPos);
        }

        private void AccumulateSound(uint stbId, AmbientSoundDesc entry, float weight, float dist, int dir)
        {
            var key = (stbId, entry.SType);
            if (!activeSounds.TryGetValue(key, out var sound))
            {
                sound = new ActiveSound { StbId = stbId, Desc = entry };
                activeSounds[key] = sound;
            }
            sound.WeightedCount += weight;
            if (dir != 0)
                sound.AddSector(dir, dist - DistanceSpread, dist + DistanceSpread);
            else
                for (var sector = 1; sector <= 8; sector++)
                    sound.AddSector(sector, CenterMinDistance, CenterMaxDistance);
        }

        private void FinalizeWeightsAndTriggerNew(float totalWeight, Vector3 listenerPos)
        {
            foreach (var sound in activeSounds.Values)
            {
                if (sound.WeightedCount <= 0f)
                    continue;

                var ratio = Math.Clamp(sound.WeightedCount / totalWeight, 0f, 1f);
                if (sound.Desc.IsContinuous)
                    sound.CurrentVolume = sound.Desc.Volume * ratio;
                else
                {
                    sound.CurrentVolume = sound.Desc.Volume;
                    sound.PlayChance = sound.Desc.BaseChance * ratio;
                }

                // Retail Ambient::UpdatePlayQueue triggers sounds immediately when they first enter the queue.
                if (!sound.OnQueue && sound.CanBeHeard)
                {
                    sound.OnQueue = true;
                    PlayEntry(sound, listenerPos);
                }
            }
        }

        public void Tick(Vector3 listenerPos, double dt)
        {
            if (activeSounds.Count == 0 || dt <= 0.0)
                return;

            pruneScratch.Clear();
            foreach (var (key, sound) in activeSounds)
            {
                if (sound.OnQueue)
                {
                    sound.RemainingSeconds -= dt;
                    if (sound.RemainingSeconds > 0.0)
                        continue;
                }

                if (!sound.CanBeHeard)
                    pruneScratch.Add(key);
                else if (sound.OnQueue)
                    PlayEntry(sound, listenerPos);
            }

            for (var i = 0; i < pruneScratch.Count; i++)
                activeSounds.Remove(pruneScratch[i]);
        }

        private void PlayEntry(ActiveSound sound, Vector3 listenerPos)
        {
            if (sound.Desc.IsContinuous)
            {
                var interval = sound.Desc.MinRate > 0f ? sound.Desc.MinRate : 1.0;
                sound.RemainingSeconds = interval;
                backend.PlaySoundTable(sound.StbId, (Sound)sound.Desc.SType, null, AudioCategory.Ambient, sound.CurrentVolume, overrideVolume: true);
                return;
            }

            sound.RemainingSeconds = SampleInterval(sound.Desc.MinRate, sound.Desc.MaxRate);
            if (nextUnitRandom() < sound.PlayChance)
            {
                var pos = ComputeDirectionalPos(sound, listenerPos);
                backend.PlaySoundTable(sound.StbId, (Sound)sound.Desc.SType, pos, AudioCategory.Ambient, sound.CurrentVolume, overrideVolume: true);
            }
        }

        private Vector3 ComputeDirectionalPos(ActiveSound sound, Vector3 listenerPos)
        {
            sectorScratch.Clear();
            for (var s = 1; s <= 8; s++)
                if ((sound.SectorMask & (1 << s)) != 0)
                    sectorScratch.Add(s);

            var sector = sectorScratch[Math.Min(sectorScratch.Count - 1, (int)(nextUnitRandom() * sectorScratch.Count))];
            var jitter = (float)((nextUnitRandom() * 2.0 - 1.0) * (Math.PI / 16.0));
            var angle = (sector - 1) * (MathF.PI / 4f) + jitter;
            var r = (float)nextUnitRandom();
            var dist = r * r * (sound.MaxDist[sector] - sound.MinDist[sector]) + sound.MinDist[sector];
            return listenerPos + new Vector3(MathF.Cos(angle) * dist, MathF.Sin(angle) * dist, 0f);
        }

        public void Reset()
        {
            activeSounds.Clear();
            activeStbId = 0;
            lastCellId = 0;
            lastSeenOutside = false;
            scanTimer = 0.0;
        }

        private double SampleInterval(float minRate, float maxRate)
        {
            var lo = Math.Max(0.0, (double)minRate);
            var hi = Math.Max(lo, (double)maxRate);
            var sampled = lo + nextUnitRandom() * (hi - lo);
            return sampled > 0.0 ? sampled : 0.1;
        }
    }
}
