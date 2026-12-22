using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.Entity.Enum;
using Mag_ACClient.Assets;
using Mag_ACClient.Audio;

namespace Mag_ACClient.Render
{
    public sealed unsafe partial class GameWindow
    {
        internal void UpdateSky(int dayGroup, float timeOfDay, float? lightingTimeOfDay = null)
        {
            options.SkyGroup = dayGroup;
            options.SkyTime = timeOfDay;
            lastSkyLightingTime = lightingTimeOfDay;
            if (ACE.DatLoader.DatManager.PortalDat?.RegionDesc == null)
                return;

            options.Sky = SkyState.Get(ACE.DatLoader.DatManager.PortalDat.RegionDesc, dayGroup, timeOfDay, options.Sky, lightingTimeOfDay);
            if (skyOverride.Enabled)
                options.Sky.ApplyOverride(in skyOverride);
            if (!indoorOnly && (!options.Sky.FogEnabled || options.Sky.FogEnd > 0f))
                retainedIndoorFog = options.Sky;
            if (worldInitialized && objectLayer != null && !indoorOnly && options.SkyObjects)
                RebuildSkyObjects(dayGroup, timeOfDay);
            UpdateClearColor();
        }

        internal void SetSkyOverride(SkyOverrideState ov)
        {
            var wasEnabled = skyOverride.Enabled;
            skyOverride = ov;
            if (options.SkyGroup.HasValue)
                UpdateSky(options.SkyGroup.Value, options.SkyTime, lastSkyLightingTime);
            else if (skyOverride.Enabled && options.Sky != null)
            {
                options.Sky.ApplyOverride(in skyOverride);
                UpdateClearColor();
            }
            if (wasEnabled != skyOverride.Enabled && worldInitialized && objectLayer != null && !indoorOnly && options.SkyObjects && options.SkyGroup.HasValue)
                RebuildSkyObjects(options.SkyGroup.Value, options.SkyTime);
        }

        internal void SetDistanceFogDisabled(bool disabled)
        {
            userFogDisabled = disabled;
            if (objectLayer != null)
                objectLayer.UserFogDisabled = disabled;
        }

        private void AdvanceSkyOverride(float deltaSeconds)
        {
            if (!skyOverride.Enabled)
                return;

            var tickSize = (float)(ACE.DatLoader.DatManager.PortalDat?.RegionDesc?.SkyInfo?.TickSize ?? 0.1);
            if (skyOverride.Advance(deltaSeconds, tickSize > 0.001f ? tickSize : 0.1f) && options.SkyGroup.HasValue)
                UpdateSky(options.SkyGroup.Value, options.SkyTime, lastSkyLightingTime);
        }

        internal void SetWeatherEnabled(bool enabled)
        {
            if (options.Weather == enabled)
                return;

            options.Weather = enabled;
            if (worldInitialized && objectLayer != null && !indoorOnly && options.SkyObjects && options.SkyGroup.HasValue)
                RebuildSkyObjects(options.SkyGroup.Value, options.SkyTime);
        }

        private readonly List<SkyPiece> activeSkyPiecesScratch = new List<SkyPiece>();
        private readonly List<(PhysicsScriptRunner Runner, SkyPiece Piece)> nextWeatherScriptsScratch = new List<(PhysicsScriptRunner, SkyPiece)>();

        private void RebuildSkyObjects(int dayGroup, float timeOfDay)
        {
            if (ACE.DatLoader.DatManager.PortalDat?.RegionDesc == null)
            {
                weatherScripts.Clear();
                objectLayer.ClearSky();
                return;
            }

            var activePieces = activeSkyPiecesScratch;
            activePieces.Clear();
            var pieceIndex = -1;
            foreach (var piece in SkyBuilder.Get(ACE.DatLoader.DatManager.PortalDat.RegionDesc, dayGroup, timeOfDay))
            {
                if (piece.IsWeather && !options.Weather)
                    continue;
                // Retail GameSky::Draw omits sky pieces with property bit 2 while /environ fog override is active.
                if (skyOverride.Enabled && (piece.Properties & 2) != 0)
                    continue;

                pieceIndex++;
                if (options.SkyOnly != null && !options.SkyOnly.Contains(pieceIndex))
                    continue;

                activePieces.Add(piece);
            }

            SyncWeatherScripts(activePieces);

            if (objectLayer.TryUpdateSkyPieces(activePieces))
                return;

            objectLayer.ClearSky();
            foreach (var piece in activePieces)
            {
                if (options.Verbose)
                    Console.WriteLine($"sky piece {piece.ModelId:X8} rot {piece.Rotation} transparent {piece.Transparent} luminosity {piece.Luminosity} maxbright {piece.MaxBright} after {piece.After} tex {piece.TexVelocity}");
                objectLayer.BeginSkyPiece(piece.ModelId);
                foreach (var draw in objectBuilder.BuildModel(piece.ModelId))
                {
                    if (options.Verbose)
                        Console.WriteLine("    " + draw.Surface.Description + " verts " + draw.VertexCount);
                    objectLayer.AddSky(draw, piece);
                }
                objectLayer.EndSkyPiece();
            }
        }

        private void SyncWeatherScripts(List<SkyPiece> activePieces)
        {
            var next = nextWeatherScriptsScratch;
            next.Clear();
            // Retail GameSky::MakeObject creates non-weather before-sky scripts (e.g. 0x02000714 sky aurora) regardless of the weather toggle, and weather scripts only when Weather is enabled.
            for (var i = 0; i < activePieces.Count; i++)
            {
                var piece = activePieces[i];
                if (piece.DefaultScriptId == 0 || (piece.IsWeather && !options.Weather))
                    continue;

                var existingIdx = weatherScripts.FindIndex(w => w.Piece.ModelId == piece.ModelId && w.Piece.DefaultScriptId == piece.DefaultScriptId);
                if (existingIdx >= 0)
                {
                    var runner = weatherScripts[existingIdx].Runner;
                    weatherScripts.RemoveAt(existingIdx);
                    next.Add((runner, piece));
                    continue;
                }

                var created = new PhysicsScriptRunner();
                if (!created.QueueScript(piece.DefaultScriptId))
                    continue;

                var anchor = ResolveWeatherAnchorOrigin(piece);
                created.Update(0.016, anchor, piece.Rotation, indoor: false, cellId: 0u, ResolveWeatherPartPose(anchor, piece));
                next.Add((created, piece));
            }

            weatherScripts.Clear();
            weatherScripts.AddRange(next);
        }

        private Vector3 ResolveWeatherAnchorOrigin(SkyPiece piece)
        {
            // Before-sky non-weather scripts (e.g. 0x02000714 sky auroras) simulate in viewer-centered sky-local coordinates so IsParentLocal=0 emitters stay centered on the camera.
            if (!piece.IsWeather && !piece.After)
                return Vector3.Zero;

            var eye = followCamera != null ? followCamera.Position : position;
            if (!piece.IsWeather)
                return new Vector3(eye.X, eye.Y, 0f);

            return new Vector3(eye.X, eye.Y, piece.DropWeather ? -120f : eye.Z);
        }

        internal void PlaySoundWave(uint waveId, float volume, Vector3? pos)
        {
            if (audioBackend == null)
                return;

            audioBackend.PlayWave(waveId, volume, pos);
        }

        internal int PlayUiWaveHandle(uint waveId, float volume) =>
            audioBackend?.PlayWaveWithHandle(waveId, volume, null, AudioCategory.Interface) ?? -1;

        internal int PlayRawAudio(byte[] pcmData, ushort formatTag, ushort channels, int sampleRate, ushort bitsPerSample, float volume) =>
            audioBackend?.PlayRawAudio(pcmData, formatTag, channels, sampleRate, bitsPerSample, Math.Clamp(volume, 0f, 1f), AudioCategory.Interface) ?? -1;

        internal void StopAudioVoice(int voiceHandle)
        {
            if (voiceHandle >= 0)
                audioBackend?.StopVoice(voiceHandle);
        }

        internal void PlaySoundEvent(uint soundTableId, Sound soundType, Vector3? pos, float volume) =>
            audioTriggers?.PlaySoundEvent(soundTableId, soundType, pos, volume);

        internal void PlaySoundTable(uint soundTableId, Sound soundType, Vector3? pos)
        {
            if (audioTriggers == null)
                return;

            if (pos is Vector3 p)
                audioTriggers.PlaySoundTableAt(soundTableId, soundType, p);
            else
                audioTriggers.PlayUiMediaSound(soundTableId, (uint)soundType);
        }

        internal void PlayPortalEnter() => audioTriggers?.PlayPortalEnter();

        internal void PlayPortalExit() => audioTriggers?.PlayPortalExit();

        internal void PlayEnvironSound(int environId) => audioTriggers?.PlayEnvironSound(environId);

        internal void PlayFootstep(uint soundTableId, Vector3 pos) =>
            audioTriggers?.PlayFootstep(soundTableId, pos);

        internal void PlayCombatSwing(uint soundTableId, Sound attackSound, Vector3 pos) =>
            audioTriggers?.PlayCombatSwing(soundTableId, attackSound, pos);

        internal void UpdateAmbientAudio(uint cellId, Vector3 listenerPos, double dt) =>
            ambientScheduler?.UpdateForPosition(cellId, listenerPos, dt, seenOutside: viewerIndoorScene?.RootSeenOutside ?? false);

        internal void StopAmbientAudio() =>
            ambientScheduler?.Reset();

        internal void SpawnScript(uint scriptId, Func<Vector3> getOrigin, Func<Quaternion> getOrientation, bool indoor, Func<uint> getCellId = null, uint soundTableId = 0)
        {
            var runner = new PhysicsScriptRunner();
            if (!runner.QueueScript(scriptId))
                return;

            AttachScriptRunner(runner, getOrigin, getOrientation, indoor, getCellId, soundTableId);
        }

        internal void SpawnScriptFromTable(uint scriptTableId, PlayScript scriptType, float modIntensity, Func<Vector3> getOrigin, Func<Quaternion> getOrientation, bool indoor, Func<uint> getCellId = null, uint soundTableId = 0)
        {
            var runner = new PhysicsScriptRunner();
            if (!runner.QueueFromTable(scriptTableId, scriptType, modIntensity))
                return;

            AttachScriptRunner(runner, getOrigin, getOrientation, indoor, getCellId, soundTableId);
        }

        private void AttachScriptRunner(PhysicsScriptRunner runner, Func<Vector3> getOrigin, Func<Quaternion> getOrientation, bool indoor, Func<uint> getCellId, uint soundTableId)
        {
            if (audioTriggers != null)
            {
                runner.SoundTriggered = (waveId, vol, prio) => audioTriggers.PlayWaveAt(waveId, vol, getOrigin(), prio);
                if (soundTableId != 0)
                    runner.SoundTableTriggered = st => audioTriggers.PlaySoundTableAt(soundTableId, st, getOrigin());
            }
            options.ScriptRunners.Add((runner, getOrigin, getOrientation, indoor, getCellId));
        }
    }
}
