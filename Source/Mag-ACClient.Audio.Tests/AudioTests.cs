using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

using Mag_ACClient.Audio;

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
            public List<(uint WaveId, float Volume, Vector3? Pos)> Waves { get; } = new List<(uint, float, Vector3?)>();
            public List<(uint TableId, Sound SoundType, Vector3? Pos)> TableCalls { get; } = new List<(uint, Sound, Vector3?)>();

            public void SetListener(Vector3 position, Vector3 forward, Vector3 up) { }
            public void PlayWave(uint waveId, float volume = 1f, Vector3? worldPos = null) => Waves.Add((waveId, volume, worldPos));
            public void PlaySoundTable(uint soundTableId, Sound soundType, Vector3? worldPos = null) => TableCalls.Add((soundTableId, soundType, worldPos));
            public void Dispose() { }
        }

        [TestMethod]
        public void AudioTriggerController_DispatchesUiMediaPortalFootstepAndEnvironWithGaps()
        {
            var fake = new FakeAudioBackend();
            var ctrl = new AudioTriggerController(fake, uiSoundTableOverride: 0x2000004Bu);

            // SoundType 0 -> direct wave; non-zero SoundType -> SoundTable.
            ctrl.PlayUiMediaSound(0x0A000123u, 0);
            Assert.AreEqual(1, fake.Waves.Count);
            Assert.AreEqual(0x0A000123u, fake.Waves[0].WaveId);

            ctrl.PlayUiMediaSound(0, (uint)Sound.UI_ButtonPress);
            Assert.AreEqual((0x2000004Bu, Sound.UI_ButtonPress, (Vector3?)null), fake.TableCalls[0]);

            // Portal enter/exit.
            ctrl.PlayPortalEnter();
            ctrl.PlayPortalExit();
            Assert.AreEqual(Sound.UI_EnterPortal, fake.TableCalls[1].SoundType);
            Assert.AreEqual(Sound.UI_ExitPortal, fake.TableCalls[2].SoundType);

            // Alternating footsteps.
            ctrl.PlayFootstep(0x20000001u, new Vector3(1, 2, 3));
            ctrl.PlayFootstep(0x20000001u, new Vector3(1, 2, 3));
            Assert.AreEqual(Sound.Footstep1, fake.TableCalls[3].SoundType);
            Assert.AreEqual(Sound.Footstep2, fake.TableCalls[4].SoundType);

            // Retail /environ table including exact 115/116/124 gaps.
            Assert.AreEqual(Sound.UI_Roar, AudioTriggerController.MapEnvironSound(101));
            Assert.AreEqual(Sound.UI_LostSouls, AudioTriggerController.MapEnvironSound(114));
            Assert.IsNull(AudioTriggerController.MapEnvironSound(115));
            Assert.IsNull(AudioTriggerController.MapEnvironSound(116));
            Assert.AreEqual(Sound.UI_Squeal, AudioTriggerController.MapEnvironSound(117));
            Assert.AreEqual(Sound.UI_Thunder6, AudioTriggerController.MapEnvironSound(123));
            Assert.IsNull(AudioTriggerController.MapEnvironSound(124));
            Assert.IsTrue(ctrl.PlayEnvironSound(118));
            Assert.IsFalse(ctrl.PlayEnvironSound(115));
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
