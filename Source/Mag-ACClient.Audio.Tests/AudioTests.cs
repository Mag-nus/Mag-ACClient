using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Audio.Tests
{
    [TestClass]
    public class AudioTests
    {
        [TestMethod]
        public void WaveDecoder_ParsesWaveFormatExPcmAndMp3()
        {
            var wave = MakeWave(0x0A000001u, formatTag: 1, channels: 1, sampleRate: 22050, bitsPerSample: 16, payloadLen: 32);
            var decoded = WaveDecoder.Decode(wave);
            Assert.IsNotNull(decoded);
            Assert.IsTrue(decoded.IsPcm);
            Assert.AreEqual(1, decoded.Channels);
            Assert.AreEqual(22050, decoded.SampleRate);
            Assert.AreEqual(16, decoded.BitsPerSample);
            Assert.AreEqual(32, decoded.Data.Length);

            var mp3 = MakeWave(0x0A000393u, formatTag: 0x0055, channels: 2, sampleRate: 44100, bitsPerSample: 0, payloadLen: 16);
            var decodedMp3 = WaveDecoder.Decode(mp3);
            Assert.IsNotNull(decodedMp3);
            Assert.IsFalse(decodedMp3.IsPcm);
            Assert.AreEqual(DecodedWave.FormatMp3, decodedMp3.FormatTag);
        }

        [TestMethod]
        public void SpatialAttenuation_MatchesRetailDistanceAndPan()
        {
            // Flat within 5 m.
            Assert.AreEqual(1.0f, SpatialAttenuation.ComputeGain(3.0f, 1.0f), 1e-4f);
            // At 10 m: 25 * 1 / 100 = 0.25 -> 20*log10(0.25) = -12.04 dB -> ceil = -12 dB -> 10^(-12/20) ~= 0.25119.
            Assert.AreEqual(MathF.Pow(10f, -12f / 20f), SpatialAttenuation.ComputeGain(10.0f, 1.0f), 1e-4f);
            // Beyond ~95 m drops below -50 dB -> culled to 0.
            Assert.AreEqual(0f, SpatialAttenuation.ComputeGain(100.0f, 1.0f), 1e-6f);

            // Pan inside 5 m is 0; at 10 m due East (+X) facing North (+Y, heading=0): +15 dB (right).
            Assert.AreEqual(0, SpatialAttenuation.ComputePanDb(Vector3.Zero, 0f, new Vector3(4f, 0f, 0f)));
            Assert.AreEqual(15, SpatialAttenuation.ComputePanDb(Vector3.Zero, 0f, new Vector3(10f, 0f, 0f)));

            var p0 = SpatialAttenuation.ComputeDirectSoundPanPosition(0);
            Assert.AreEqual(0f, p0.X, 1e-5f);
            Assert.AreEqual(-1f, p0.Z, 1e-5f);
            var p15 = SpatialAttenuation.ComputeDirectSoundPanPosition(15);
            Assert.IsTrue(p15.X > 0.65f && p15.X < 0.75f);
            Assert.AreEqual(1f, p15.Length(), 1e-4f);
        }

        [TestMethod]
        public void WaveDecoder_DownmixesStereoToMonoAndDecodesRealMp3Wave()
        {
            var stereo = new DecodedWave
            {
                Id = 0x0A000002u,
                FormatTag = DecodedWave.FormatPcm,
                OriginalFormatTag = DecodedWave.FormatPcm,
                Channels = 2,
                SampleRate = 22050,
                BitsPerSample = 16,
                Data = new byte[] { 0x00, 0x10, 0x00, 0x30 } // L=4096, R=12288 -> avg=8192 (0x2000)
            };
            var mono = WaveDecoder.DownmixToMono(stereo);
            Assert.AreEqual(1, mono.Channels);
            Assert.AreEqual(2, mono.Data.Length);
            Assert.AreEqual(8192, System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(mono.Data));

            var datsDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "Dats"));
            if (File.Exists(Path.Combine(datsDir, "client_portal.dat")))
            {
                System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
                if (ACE.DatLoader.DatManager.PortalDat == null)
                    ACE.DatLoader.DatManager.Initialize(datsDir, true);
                var mp3Decoded = WaveDecoder.LoadFromDat(0x0A000393u);
                Assert.IsNotNull(mp3Decoded, "EoR MP3 wave 0x0A000393 should load from portal dat.");
                Assert.IsTrue(mp3Decoded.IsPcm, "NLayer should decode MP3 wave 0x0A000393 to PCM.");
                Assert.AreEqual(DecodedWave.FormatMp3, mp3Decoded.OriginalFormatTag);
                Assert.IsTrue(mp3Decoded.Data.Length > 1000, $"Expected decoded PCM samples for 0x0A000393, got {mp3Decoded.Data.Length} bytes.");
            }
        }

        [TestMethod]
        public void SoundTableResolver_RespectsProbabilityGate()
        {
            var table = MakeSoundTable(Sound.Speak1, 0x0A000010u, probability: 0.5f, volume: 0.8f);
            var hit = SoundTableResolver.Resolve(table, Sound.Speak1, () => 0.25);
            Assert.IsTrue(hit.HasValue);
            Assert.AreEqual(0x0A000010u, hit.Value.WaveId);
            Assert.AreEqual(0.8f, hit.Value.Volume, 1e-5f);

            var miss = SoundTableResolver.Resolve(table, Sound.Speak1, () => 0.75);
            Assert.IsFalse(miss.HasValue);
        }

        private sealed class FakeAudioBackend : IAudioBackend
        {
            public float EffectVolume { get; set; } = 1f;
            public bool EffectEnabled { get; set; } = true;
            public float AmbientVolume { get; set; } = 1f;
            public bool AmbientEnabled { get; set; } = true;
            public float InterfaceVolume { get; set; } = 1f;
            public bool InterfaceEnabled { get; set; } = true;
            public bool StereoEnabled { get; set; } = true;
            public bool PlayOnlyWhenActive { get; set; } = true;
            public bool WindowActive { get; set; } = true;

            public List<(uint WaveId, float Volume, Vector3? Pos, AudioCategory Category)> Waves { get; } = new List<(uint, float, Vector3?, AudioCategory)>();
            public List<(uint TableId, Sound SoundType, Vector3? Pos, AudioCategory Category, float VolumeScale, bool OverrideVolume)> TableCalls { get; } = new List<(uint, Sound, Vector3?, AudioCategory, float, bool)>();
            public List<int> StoppedHandles { get; } = new List<int>();

            public void SetListener(Vector3 position, Vector3 forward, Vector3 up) { }
            public void PlayWave(uint waveId, float volume = 1f, Vector3? worldPos = null, AudioCategory category = AudioCategory.Effect) =>
                Waves.Add((waveId, volume, worldPos, category));
            public void PlaySoundTable(uint soundTableId, Sound soundType, Vector3? worldPos = null, AudioCategory category = AudioCategory.Effect, float volumeScale = 1f, bool overrideVolume = false) =>
                TableCalls.Add((soundTableId, soundType, worldPos, category, volumeScale, overrideVolume));
            public void StopVoice(int voiceHandle) => StoppedHandles.Add(voiceHandle);
            public void Dispose() { }
        }

        [TestMethod]
        public void AudioTriggerController_DispatchesUiMediaPortalFootstepAndEnvironWithGaps()
        {
            var fake = new FakeAudioBackend();
            var ctrl = new AudioTriggerController(fake, uiSoundTableOverride: 0x2000004Bu);

            // SoundType 0 -> direct wave on Interface; non-zero SoundType -> SoundTable on Interface.
            ctrl.PlayUiMediaSound(0x0A000123u, 0);
            Assert.AreEqual(1, fake.Waves.Count);
            Assert.AreEqual(0x0A000123u, fake.Waves[0].WaveId);
            Assert.AreEqual(AudioCategory.Interface, fake.Waves[^1].Category);

            ctrl.PlayUiMediaSound(0, (uint)Sound.UI_ButtonPress);
            Assert.AreEqual(0, fake.TableCalls.Count, "a media sound without a table plays nothing");
            ctrl.PlayUiMediaSound(0x2000004Bu, (uint)Sound.UI_ButtonPress);
            Assert.AreEqual((0x2000004Bu, Sound.UI_ButtonPress, (Vector3?)null, AudioCategory.Interface, 1f, false), fake.TableCalls[0]);

            // 0xF750 SoundEvent on local player routes to Effect (not Interface) and overrides volume directly.
            ctrl.PlaySoundEvent(0x20000012u, Sound.Speak1, null, 0.42f);
            Assert.AreEqual((0x20000012u, Sound.Speak1, (Vector3?)null, AudioCategory.Effect, 0.42f, true), fake.TableCalls[1]);
            ctrl.PlaySoundEvent(0u, Sound.Speak1, null, 1f);
            Assert.AreEqual(2, fake.TableCalls.Count, "SoundEvent with SoundTableId 0 must not fall back to UI sound table.");

            // Portal enter/exit on Interface.
            ctrl.PlayPortalEnter();
            ctrl.PlayPortalExit();
            Assert.AreEqual(Sound.UI_EnterPortal, fake.TableCalls[2].SoundType);
            Assert.AreEqual(AudioCategory.Interface, fake.TableCalls[2].Category);
            Assert.AreEqual(Sound.UI_ExitPortal, fake.TableCalls[3].SoundType);

            // A plain SoundHook takes the effects slider as its volume, a tweaked one brings its own.
            fake.EffectVolume = 0.5f;
            ctrl.PlayHookWave(0x0A000001u, null, null);
            ctrl.PlayHookWave(0x0A000001u, 0.8f, null);
            Assert.AreEqual(0.5f, fake.Waves[^2].Volume);
            Assert.AreEqual(0.8f, fake.Waves[^1].Volume);
            Assert.AreEqual(AudioCategory.Effect, fake.Waves[^1].Category);

            // Retail /environ table including exact 115/116/124 gaps on Interface (PlaySoundFromCenter).
            Assert.AreEqual(Sound.UI_Roar, AudioTriggerController.MapEnvironSound(101));
            Assert.AreEqual(Sound.UI_LostSouls, AudioTriggerController.MapEnvironSound(114));
            Assert.IsNull(AudioTriggerController.MapEnvironSound(115));
            Assert.IsNull(AudioTriggerController.MapEnvironSound(116));
            Assert.AreEqual(Sound.UI_Squeal, AudioTriggerController.MapEnvironSound(117));
            Assert.AreEqual(Sound.UI_Thunder6, AudioTriggerController.MapEnvironSound(123));
            Assert.IsNull(AudioTriggerController.MapEnvironSound(124));
            Assert.IsTrue(ctrl.PlayEnvironSound(118));
            Assert.AreEqual(AudioCategory.Interface, fake.TableCalls[4].Category);
            Assert.IsFalse(ctrl.PlayEnvironSound(115));
        }

        [TestMethod]
        public void OpenAlAudioEngine_AllVoicesBusy_DropsTheNewSound()
        {
            var playing = new[] { true, true, true, true };

            Assert.AreEqual(-1, OpenAlAudioEngine.SelectVoiceIndex(4, 0, i => playing[i]));
            playing[1] = false;
            playing[3] = false;
            Assert.AreEqual(3, OpenAlAudioEngine.SelectVoiceIndex(4, 2, i => playing[i]));
        }

        [TestMethod]
        public void OpenAlAudioEngine_ConcurrencyControl_CoalescesCapsAndScalesEqualPower()
        {
            const uint spawnWave = 0x0A000100u;
            const uint otherWave = 0x0A000200u;

            // Within onset window: quieter/equal duplicate suppresses, louder closer trigger promotes in-place.
            var voices = new ActiveVoiceInfo[]
            {
                new ActiveVoiceInfo(true, spawnWave, AudioCategory.Effect, StartTimeSeconds: 10.00, BaseGain: 0.25f),
                new ActiveVoiceInfo(true, otherWave, AudioCategory.Effect, StartTimeSeconds: 10.00, BaseGain: 1.0f),
                default,
                default
            };
            var sup = OpenAlAudioEngine.ResolveConcurrency(4, spawnWave, AudioCategory.Effect, incomingGain: 0.25f, nowSeconds: 10.04, i => voices[i]);
            Assert.AreEqual(ConcurrencyActionKind.CoalesceSuppress, sup.Kind);
            Assert.AreEqual(0, sup.VoiceIndex);

            var promo = OpenAlAudioEngine.ResolveConcurrency(4, spawnWave, AudioCategory.Effect, incomingGain: 1.0f, nowSeconds: 10.05, i => voices[i]);
            Assert.AreEqual(ConcurrencyActionKind.CoalescePromote, promo.Kind);
            Assert.AreEqual(0, promo.VoiceIndex);

            // Different wave or Ambient category bypasses same-wave coalescing.
            var diffWave = OpenAlAudioEngine.ResolveConcurrency(4, 0x0A000300u, AudioCategory.Effect, incomingGain: 0.5f, nowSeconds: 10.01, i => voices[i]);
            Assert.AreEqual(ConcurrencyActionKind.AllocateNew, diffWave.Kind);

            var ambientVoices = new ActiveVoiceInfo[]
            {
                new ActiveVoiceInfo(true, spawnWave, AudioCategory.Ambient, StartTimeSeconds: 10.00, BaseGain: 1.0f)
            };
            var amb = OpenAlAudioEngine.ResolveConcurrency(1, spawnWave, AudioCategory.Ambient, incomingGain: 1.0f, nowSeconds: 10.01, i => ambientVoices[i]);
            Assert.AreEqual(ConcurrencyActionKind.AllocateNew, amb.Kind);

            // Interface category also coalesces within window.
            var uiVoices = new ActiveVoiceInfo[]
            {
                new ActiveVoiceInfo(true, spawnWave, AudioCategory.Interface, StartTimeSeconds: 10.00, BaseGain: 0.8f)
            };
            var uiSup = OpenAlAudioEngine.ResolveConcurrency(1, spawnWave, AudioCategory.Interface, incomingGain: 0.8f, nowSeconds: 10.02, i => uiVoices[i]);
            Assert.AreEqual(ConcurrencyActionKind.CoalesceSuppress, uiSup.Kind);

            // Past onset window and at MaxConcurrentPerWave (3): drop quieter incoming, else steal quietest (oldest on tie).
            var staggered = new ActiveVoiceInfo[]
            {
                new ActiveVoiceInfo(true, spawnWave, AudioCategory.Effect, StartTimeSeconds: 10.00, BaseGain: 0.8f),
                new ActiveVoiceInfo(true, spawnWave, AudioCategory.Effect, StartTimeSeconds: 10.10, BaseGain: 0.5f),
                new ActiveVoiceInfo(true, spawnWave, AudioCategory.Effect, StartTimeSeconds: 10.20, BaseGain: 0.8f)
            };
            var dropQuiet = OpenAlAudioEngine.ResolveConcurrency(3, spawnWave, AudioCategory.Effect, incomingGain: 0.2f, nowSeconds: 10.30, i => staggered[i]);
            Assert.AreEqual(ConcurrencyActionKind.Suppress, dropQuiet.Kind);

            var stealQuietest = OpenAlAudioEngine.ResolveConcurrency(3, spawnWave, AudioCategory.Effect, incomingGain: 0.9f, nowSeconds: 10.30, i => staggered[i]);
            Assert.AreEqual(ConcurrencyActionKind.StealSameWave, stealQuietest.Kind);
            Assert.AreEqual(1, stealQuietest.VoiceIndex);

            staggered[1] = new ActiveVoiceInfo(true, spawnWave, AudioCategory.Effect, StartTimeSeconds: 10.10, BaseGain: 0.8f);
            var stealOldestTie = OpenAlAudioEngine.ResolveConcurrency(3, spawnWave, AudioCategory.Effect, incomingGain: 0.8f, nowSeconds: 10.30, i => staggered[i]);
            Assert.AreEqual(ConcurrencyActionKind.StealSameWave, stealOldestTie.Kind);
            Assert.AreEqual(0, stealOldestTie.VoiceIndex);

            // Equal-power scaling: equal voices -> 1/sqrt(N), distant whisper barely attenuates a close loud voice.
            Assert.AreEqual(1f, OpenAlAudioEngine.ComputeEqualPowerScale(new float[] { 0.8f }), 1e-5f);
            Assert.AreEqual(1f / MathF.Sqrt(2f), OpenAlAudioEngine.ComputeEqualPowerScale(new float[] { 1f, 1f }), 1e-5f);
            Assert.AreEqual(1f / MathF.Sqrt(3f), OpenAlAudioEngine.ComputeEqualPowerScale(new float[] { 0.5f, 0.5f, 0.5f }), 1e-5f);
            var loudPlusQuiet = OpenAlAudioEngine.ComputeEqualPowerScale(new float[] { 1.0f, 0.04f });
            Assert.IsTrue(loudPlusQuiet > 0.998f && loudPlusQuiet <= 1.0f);
        }

        [TestMethod]
        public void AmbientSoundScheduler_MatchesRetailMinRateCadenceImmediateFireWeightingAndIndoors()
        {
            var fake = new FakeAudioBackend();
            var scheduler = new AmbientSoundScheduler(fake, () => 0.25);

            // Retail CalcWeight: 1.0 inside 20 m, 400/d^2 beyond 20 m, 0 beyond 120 m.
            Assert.AreEqual(1f, AmbientSoundScheduler.CalcWeight(100f), 1e-5f);
            Assert.AreEqual(0.25f, AmbientSoundScheduler.CalcWeight(1600f), 1e-5f);
            Assert.AreEqual(0f, AmbientSoundScheduler.CalcWeight(15000f), 1e-5f);
            Assert.AreEqual(0, AmbientSoundScheduler.CalcDir(5f, 5f));
            Assert.AreEqual(1, AmbientSoundScheduler.CalcDir(30f, 0f));

            var desc = new ACE.DatLoader.Entity.AmbientSTBDesc { STBId = 0x20000099u };
            desc.AmbientSounds.Add(new ACE.DatLoader.Entity.AmbientSoundDesc { SType = (uint)Sound.Ambient1, Volume = 0.6f, BaseChance = 0f, MinRate = 1.5f });
            desc.AmbientSounds.Add(new ACE.DatLoader.Entity.AmbientSoundDesc { SType = (uint)Sound.Ambient2, Volume = 0.8f, BaseChance = 0.5f, MinRate = 0.2f, MaxRate = 0.2f });

            // Retail Ambient::UpdatePlayQueue triggers both continuous and intermittent immediately on entry with overrideVolume=true.
            scheduler.SetActiveDesc(desc);
            Assert.AreEqual(2, fake.TableCalls.Count);
            Assert.AreEqual((0x20000099u, Sound.Ambient1, (Vector3?)null, AudioCategory.Ambient, 0.6f, true), fake.TableCalls[0]);
            Assert.AreEqual(Sound.Ambient2, fake.TableCalls[1].SoundType);
            Assert.AreEqual(0.8f, fake.TableCalls[1].VolumeScale, 1e-4f);
            Assert.IsTrue(fake.TableCalls[1].OverrideVolume);
            Assert.IsTrue(fake.TableCalls[1].Pos.HasValue);

            // Sub-0.5s MinRate (0.2s) is honored without 0.5s clamp; continuous re-triggers on its 1.5s MinRate cadence.
            scheduler.Tick(0.25);
            Assert.AreEqual(3, fake.TableCalls.Count);
            Assert.AreEqual(Sound.Ambient2, fake.TableCalls[2].SoundType);

            scheduler.Tick(1.30);
            Assert.IsTrue(fake.TableCalls.Exists(c => c.SoundType == Sound.Ambient1 && c.Pos == null));

            // Entering indoors (not SeenOutside) silences them; each leaves the queue when its turn comes.
            var played = fake.TableCalls.Count;
            scheduler.UpdateForPosition(0xA9B40100u, Vector3.Zero, Vector3.Zero, 0.1, seenOutside: false);
            Assert.AreEqual(0u, scheduler.ActiveStbId);
            scheduler.Tick(2.0);
            Assert.AreEqual(0, scheduler.ActiveSoundCount);
            Assert.AreEqual(played, fake.TableCalls.Count);
        }

        [TestMethod]
        public void AmbientSoundScheduler_KeepsEntriesOfOneTypeApart_PlacesAroundTheViewer_AndHoldsTheQueue()
        {
            var fake = new FakeAudioBackend();
            var scheduler = new AmbientSoundScheduler(fake, () => 0.25);
            var desc = new ACE.DatLoader.Entity.AmbientSTBDesc { STBId = 0x20000099u };
            desc.AmbientSounds.Add(new ACE.DatLoader.Entity.AmbientSoundDesc { SType = (uint)Sound.Ambient1, Volume = 0.6f, MinRate = 10f });
            desc.AmbientSounds.Add(new ACE.DatLoader.Entity.AmbientSoundDesc { SType = (uint)Sound.Ambient1, Volume = 0.2f, MinRate = 12f });
            desc.AmbientSounds.Add(new ACE.DatLoader.Entity.AmbientSoundDesc { SType = (uint)Sound.Ambient1, Volume = 0.1f, BaseChance = 1f, MinRate = 20f, MaxRate = 20f });

            var viewer = new Vector3(500f, 600f, 0f);
            scheduler.UpdateForPosition(0xA9B40100u, Vector3.Zero, viewer, 0.1, seenOutside: false);
            scheduler.SetActiveDesc(desc);
            CollectionAssert.AreEqual(new[] { 0.6f, 0.2f, 0.1f }, fake.TableCalls.ConvertAll(c => c.VolumeScale));
            var distance = Vector3.Distance(viewer, fake.TableCalls[2].Pos.Value);
            Assert.IsTrue(distance >= 4f && distance <= 10f, $"{distance} m from the viewer");

            // in portal space and while ambient sounds are off, what comes due waits and then plays once
            scheduler.Hold(11.0);
            fake.AmbientEnabled = false;
            scheduler.Tick(2.0);
            Assert.AreEqual(3, fake.TableCalls.Count);
            fake.AmbientEnabled = true;
            scheduler.Tick(0.1);
            Assert.AreEqual(5, fake.TableCalls.Count);
        }

        private static Wave MakeWave(uint id, ushort formatTag, ushort channels, uint sampleRate, ushort bitsPerSample, int payloadLen)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write(id);
                w.Write(18);
                w.Write(payloadLen);
                w.Write(formatTag);
                w.Write(channels);
                w.Write(sampleRate);
                w.Write((uint)(sampleRate * channels * Math.Max(1, bitsPerSample / 8)));
                w.Write((ushort)(channels * Math.Max(1, bitsPerSample / 8)));
                w.Write(bitsPerSample);
                w.Write((ushort)0);
                w.Write(new byte[payloadLen]);
            }
            ms.Position = 0;
            using var r = new BinaryReader(ms);
            var wave = new Wave();
            wave.Unpack(r);
            return wave;
        }

        private static SoundTable MakeSoundTable(Sound soundType, uint waveId, float probability, float volume)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write(0x20000001u); // Id
                w.Write(0u);          // Unknown
                w.Write(0u);          // SoundHash count
                w.Write((ushort)1);   // PackedHashTable count
                w.Write((ushort)1);   // buckets
                w.Write((uint)soundType);
                w.Write(1u);          // SoundData.Data count
                w.Write(waveId);
                w.Write(0f);          // Priority
                w.Write(probability);
                w.Write(volume);
                w.Write(0u);          // SoundData.Unknown
            }
            ms.Position = 0;
            using var r = new BinaryReader(ms);
            var table = new SoundTable();
            table.Unpack(r);
            return table;
        }
    }
}
