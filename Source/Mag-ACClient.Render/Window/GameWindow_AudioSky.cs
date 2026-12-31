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
            // retail: LScape::SetDay zeroes both ticks
            if (options.SkyGroup == null || lightingTimeOfDay != lastSkyLightingTime)
                nextFogTick = nextLightTick = 0.0;
            options.SkyGroup = dayGroup;
            options.SkyTime = timeOfDay;
            lastSkyLightingTime = lightingTimeOfDay;
            if (ACE.DatLoader.DatManager.PortalDat?.RegionDesc == null)
                return;

            TickSkyLighting();
            if (worldInitialized && objectLayer != null && !indoorOnly && options.SkyObjects)
                RebuildSkyObjects(dayGroup, timeOfDay);
        }

        // retail: LScape::UseTime updates the fog every TickSize and the light every LightTickSize seconds, sky objects every frame
        private void TickSkyLighting()
        {
            var region = ACE.DatLoader.DatManager.PortalDat?.RegionDesc;
            if (region == null || !options.SkyGroup.HasValue || elapsedSeconds < nextFogTick)
                return;

            nextFogTick = elapsedSeconds + region.SkyInfo.TickSize;
            var sky = SkyState.Get(region, options.SkyGroup.Value, options.SkyTime, options.Sky, lastSkyLightingTime);
            if (elapsedSeconds >= nextLightTick)
            {
                nextLightTick = elapsedSeconds + region.SkyInfo.LightTickSize;
                // permanent daylight replaces the ambient light, the override's included
                if (lastSkyLightingTime == null)
                    sky.ApplyAmbientOverride(in skyOverride);
                skyOverride.Advance();
            }
            else
                sky.CopyLighting(options.Sky);

            sky.ApplyFogOverride(in skyOverride);
            if (!userFogDisabled && sky.HasWorldFog)
                skyOverride.Advance();

            options.Sky = sky;
            if (!indoorOnly && (!sky.FogEnabled || sky.FogEnd > 0f))
                retainedIndoorFog = sky;
        }

        internal void SetSkyOverride(SkyOverrideState ov)
        {
            var wasEnabled = skyOverride.Enabled;
            skyOverride = ov;
            if (wasEnabled != skyOverride.Enabled && worldInitialized && objectLayer != null && !indoorOnly && options.SkyObjects && options.SkyGroup.HasValue)
                RebuildSkyObjects(options.SkyGroup.Value, options.SkyTime);
        }

        internal void SetDistanceFogDisabled(bool disabled)
        {
            var changed = userFogDisabled != disabled;
            userFogDisabled = disabled;
            if (objectLayer != null)
                objectLayer.UserFogDisabled = disabled;
            if (changed && skyOverride.Enabled && worldInitialized && objectLayer != null && !indoorOnly && options.SkyObjects && options.SkyGroup.HasValue)
                RebuildSkyObjects(options.SkyGroup.Value, options.SkyTime);
        }

        internal void SetWeatherEnabled(bool enabled)
        {
            if (options.Weather == enabled)
                return;

            options.Weather = enabled;
            // retail: GameSky::CreateDeletePhysicsObjects remakes the weather's objects
            for (var i = 0; i < skyLooks.Count; i++)
                if ((skyLooks[i].Properties & 4) != 0)
                    skyLooks[i] = default;
            if (worldInitialized && objectLayer != null && !indoorOnly && options.SkyObjects && options.SkyGroup.HasValue)
                RebuildSkyObjects(options.SkyGroup.Value, options.SkyTime);
        }

        private readonly List<SkyObjectLook> skyLooks = new List<SkyObjectLook>();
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
            foreach (var piece in SkyBuilder.Get(ACE.DatLoader.DatManager.PortalDat.RegionDesc, dayGroup, timeOfDay, skyLooks))
            {
                // retail: GameSky::Draw leaves out everything drawn after the landscape while weather is off
                if (!options.Weather && (piece.IsWeather || piece.After))
                    continue;
                // retail: GameSky::Draw omits sky pieces with property bit 2 while an /environ fog is being drawn
                if (skyOverride.Enabled && !userFogDisabled && (piece.Properties & 2) != 0)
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
                WireWeatherAudio(created, piece);

                if (SkyActive && !inPortalSpace)
                {
                    var anchor = ResolveWeatherAnchorOrigin(piece);
                    created.Update(0.016, anchor, piece.Rotation, indoor: false, cellId: 0u, ResolveWeatherPartPose(anchor, piece));
                }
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

        private void WireWeatherAudio(PhysicsScriptRunner runner, SkyPiece piece)
        {
            if (audioTriggers == null)
                return;

            runner.SoundTriggered = (waveId, vol) => audioTriggers.PlayHookWave(waveId, vol, WeatherSoundOrigin(piece));
            var tableId = piece.ModelId >> 24 == 0x02 ? ACE.DatLoader.DatManager.PortalDat.ReadFromDat<ACE.DatLoader.FileTypes.SetupModel>(piece.ModelId).DefaultSoundTable : 0u;
            if (tableId != 0)
                runner.SoundTableTriggered = st => audioTriggers.PlaySoundTableAt(tableId, st, WeatherSoundOrigin(piece));
        }

        // retail: GameSky::UpdatePosition keeps the weather at the viewer; the rest of the sky is centred there too (RETAIL-BUGS 20)
        private Vector3 WeatherSoundOrigin(SkyPiece piece) =>
            piece.IsWeather || piece.After ? ResolveWeatherAnchorOrigin(piece) : followCamera != null ? followCamera.Position : position;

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

        internal void UpdateAmbientAudio(uint cellId, Vector3 playerPos, double dt) =>
            ambientScheduler?.UpdateForPosition(cellId, playerPos, position, dt, SeesOutside(cellId));

        internal void HoldAmbientAudio(double dt) =>
            ambientScheduler?.Hold(dt);

        internal void StopAmbientAudio() =>
            ambientScheduler?.Reset();

    }
}
