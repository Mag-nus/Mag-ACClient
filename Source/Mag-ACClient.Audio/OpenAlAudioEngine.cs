using System;
using System.Collections.Generic;
using System.Numerics;

using Silk.NET.OpenAL;

using ACE.Entity.Enum;

namespace Mag_ACClient.Audio
{
    public enum AudioCategory
    {
        Effect = 0,
        Ambient = 1,
        Interface = 2
    }

    public interface IAudioBackend : IDisposable
    {
        float EffectVolume { get; set; }
        bool EffectEnabled { get => true; set { } }
        float AmbientVolume { get => 1f; set { } }
        bool AmbientEnabled { get => true; set { } }
        float InterfaceVolume { get => 1f; set { } }
        bool InterfaceEnabled { get => true; set { } }
        bool StereoEnabled { get => true; set { } }
        bool PlayOnlyWhenActive { get => true; set { } }
        bool WindowActive { get => true; set { } }

        void SetListener(Vector3 position, Vector3 forward, Vector3 up);
        void PlayWave(uint waveId, float volume = 1f, Vector3? worldPos = null, AudioCategory category = AudioCategory.Effect, float priority = 0f);
        int PlayWaveWithHandle(uint waveId, float volume = 1f, Vector3? worldPos = null, AudioCategory category = AudioCategory.Effect, float priority = 0f)
        {
            PlayWave(waveId, volume, worldPos, category, priority);
            return -1;
        }
        void PlaySoundTable(uint soundTableId, Sound soundType, Vector3? worldPos = null, AudioCategory category = AudioCategory.Effect, float volumeScale = 1f, bool overrideVolume = false);
        int PlayLoopingWave(uint waveId, float volume, AudioCategory category = AudioCategory.Ambient) => -1;
        int PlayRawAudio(byte[] data, ushort formatTag, ushort channels, int sampleRate, ushort bitsPerSample, float volume = 1f, AudioCategory category = AudioCategory.Interface) => -1;
        void StopVoice(int voiceHandle) { }
        void StopAll() { }
    }

    /// <summary>
    /// Silk.NET OpenAL audio engine with 16 voices (matching retail), independent Effect/Ambient/Interface channels,
    /// priority voice stealing, Stereo/Mono spatial mode, focus muting, looping ambient voices, and lazy PCM caching.
    /// Gracefully no-ops if no audio device is available.
    /// </summary>
    public sealed unsafe class OpenAlAudioEngine : IAudioBackend
    {
        public const int MaxVoices = 16;

        private struct VoiceSlot
        {
            public uint Source;
            public AudioCategory Category;
            public float Priority;
            public float BaseVolume;
            public Vector3? WorldPos;
            public bool Looping;
            public uint OwnedBuffer;
        }

        private readonly AL al;
        private readonly ALContext alc;
        private readonly Device* device;
        private readonly Context* context;
        private readonly VoiceSlot[] voices;
        private readonly Dictionary<uint, uint> buffers = new Dictionary<uint, uint>();
        private readonly Dictionary<uint, uint> monoBuffers = new Dictionary<uint, uint>();
        private int nextVoice;
        private Vector3 listenerPos;
        private float listenerHeadingRad;
        private bool initialized;

        private float effectVolume = 1.0f;
        private bool effectEnabled = true;
        private float ambientVolume = 1.0f;
        private bool ambientEnabled = true;
        private float interfaceVolume = 1.0f;
        private bool interfaceEnabled = true;
        private bool stereoEnabled = true;
        private bool playOnlyWhenActive = true;
        private bool windowActive = true;

        public bool IsAvailable => initialized;

        public float EffectVolume
        {
            get => effectVolume;
            set
            {
                effectVolume = Math.Clamp(value, 0f, 1f);
                RefreshActiveVoices();
            }
        }

        public bool EffectEnabled
        {
            get => effectEnabled;
            set
            {
                effectEnabled = value;
                RefreshActiveVoices();
            }
        }

        public float AmbientVolume
        {
            get => ambientVolume;
            set
            {
                ambientVolume = Math.Clamp(value, 0f, 1f);
                RefreshActiveVoices();
            }
        }

        public bool AmbientEnabled
        {
            get => ambientEnabled;
            set
            {
                ambientEnabled = value;
                RefreshActiveVoices();
            }
        }

        public float InterfaceVolume
        {
            get => interfaceVolume;
            set
            {
                interfaceVolume = Math.Clamp(value, 0f, 1f);
                RefreshActiveVoices();
            }
        }

        public bool InterfaceEnabled
        {
            get => interfaceEnabled;
            set
            {
                interfaceEnabled = value;
                RefreshActiveVoices();
            }
        }

        public bool StereoEnabled
        {
            get => stereoEnabled;
            set
            {
                stereoEnabled = value;
                RefreshActiveVoices();
            }
        }

        public bool PlayOnlyWhenActive
        {
            get => playOnlyWhenActive;
            set
            {
                playOnlyWhenActive = value;
                RefreshActiveVoices();
            }
        }

        public bool WindowActive
        {
            get => windowActive;
            set
            {
                windowActive = value;
                RefreshActiveVoices();
            }
        }

        public OpenAlAudioEngine()
        {
            try
            {
                alc = ALContext.GetApi(true);
                al = AL.GetApi(true);
                device = alc.OpenDevice(null);
                if (device == null)
                    return;

                context = alc.CreateContext(device, null);
                if (context == null || !alc.MakeContextCurrent(context))
                {
                    if (context != null)
                    {
                        alc.DestroyContext(context);
                        context = null;
                    }
                    alc.CloseDevice(device);
                    device = null;
                    return;
                }

                voices = new VoiceSlot[MaxVoices];
                for (var i = 0; i < MaxVoices; i++)
                    voices[i] = new VoiceSlot { Source = al.GenSource() };

                // Disable OpenAL distance attenuation so retail SpatialAttenuation.ComputeGain is not double-applied.
                al.DistanceModel(DistanceModel.None);
                initialized = true;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[audio] OpenAL initialization failed: {ex.GetType().Name}: {ex.Message}");
                if (alc != null)
                {
                    if (context != null)
                    {
                        alc.MakeContextCurrent(null);
                        alc.DestroyContext(context);
                        context = null;
                    }
                    if (device != null)
                    {
                        alc.CloseDevice(device);
                        device = null;
                    }
                }
                initialized = false;
            }
        }

        public float GetEffectiveCategoryVolume(AudioCategory category)
        {
            if (playOnlyWhenActive && !windowActive)
                return 0f;

            return category switch
            {
                AudioCategory.Ambient => ambientEnabled ? ambientVolume : 0f,
                AudioCategory.Interface => interfaceEnabled ? interfaceVolume : 0f,
                _ => effectEnabled ? effectVolume : 0f
            };
        }

        public static int SelectVoiceIndex(int voiceCount, int startCursor, float incomingPriority, Func<int, (bool Playing, bool Looping, float Priority)> inspect)
        {
            for (var i = 0; i < voiceCount; i++)
            {
                var idx = (startCursor + i) % voiceCount;
                if (!inspect(idx).Playing)
                    return idx;
            }

            // All voices busy: steal the lowest-priority non-looping voice whose priority does not exceed incomingPriority.
            var victim = -1;
            var lowestPriority = float.MaxValue;
            for (var i = 0; i < voiceCount; i++)
            {
                var idx = (startCursor + i) % voiceCount;
                var info = inspect(idx);
                if (info.Looping || info.Priority > incomingPriority)
                    continue;
                if (victim < 0 || info.Priority < lowestPriority)
                {
                    victim = idx;
                    lowestPriority = info.Priority;
                }
            }
            return victim;
        }

        public void SetListener(Vector3 position, Vector3 forward, Vector3 up)
        {
            var moved = Vector3.DistanceSquared(listenerPos, position) > 0.01f;
            var newHeading = MathF.Atan2(forward.X, forward.Y);
            var turned = MathF.Abs(MathF.IEEERemainder(newHeading - listenerHeadingRad, MathF.Tau)) > 0.02f;
            listenerPos = position;
            listenerHeadingRad = newHeading;
            if (!initialized)
                return;

            al.SetListenerProperty(ListenerVector3.Position, position.X, position.Y, position.Z);
            var orientation = stackalloc float[6] { forward.X, forward.Y, forward.Z, up.X, up.Y, up.Z };
            al.SetListenerProperty(ListenerFloatArray.Orientation, orientation);
            if (moved || turned)
                RefreshActiveVoices();
        }

        public void PlayWave(uint waveId, float volume = 1f, Vector3? worldPos = null, AudioCategory category = AudioCategory.Effect, float priority = 0f) =>
            PlayWaveWithHandle(waveId, volume, worldPos, category, priority);

        public int PlayWaveWithHandle(uint waveId, float volume = 1f, Vector3? worldPos = null, AudioCategory category = AudioCategory.Effect, float priority = 0f)
        {
            if (!initialized || waveId == 0)
                return -1;

            var catVol = GetEffectiveCategoryVolume(category);
            var dist = worldPos.HasValue ? Vector3.Distance(listenerPos, worldPos.Value) : 0f;
            var gain = SpatialAttenuation.ComputeGain(dist, volume, catVol);
            if (gain <= 0f)
                return -1;

            var buffer = EnsureBuffer(waveId, requireMono: worldPos.HasValue);
            if (buffer == 0)
                return -1;

            var idx = AllocateVoice(priority);
            if (idx < 0)
                return -1;

            StartVoice(idx, buffer, volume, gain, worldPos, category, priority, looping: false);
            return idx;
        }

        public int PlayLoopingWave(uint waveId, float volume, AudioCategory category = AudioCategory.Ambient)
        {
            if (!initialized || waveId == 0)
                return -1;

            var buffer = EnsureBuffer(waveId, requireMono: false);
            if (buffer == 0)
                return -1;

            var idx = AllocateVoice(float.MaxValue);
            if (idx < 0)
                return -1;

            var gain = SpatialAttenuation.ComputeGain(0f, volume, GetEffectiveCategoryVolume(category));
            StartVoice(idx, buffer, volume, gain, null, category, float.MaxValue, looping: true);
            return idx;
        }

        public int PlayRawAudio(byte[] data, ushort formatTag, ushort channels, int sampleRate, ushort bitsPerSample, float volume = 1f, AudioCategory category = AudioCategory.Interface)
        {
            if (!initialized || data == null || data.Length == 0)
                return -1;

            if (formatTag == DecodedWave.FormatMp3)
            {
                if (!WaveDecoder.TryDecodeMp3(data, out channels, out sampleRate, out data))
                    return -1;
                formatTag = DecodedWave.FormatPcm;
                bitsPerSample = 16;
            }

            if (formatTag != DecodedWave.FormatPcm || sampleRate <= 0)
                return -1;

            var format = (channels, bitsPerSample) switch
            {
                (1, 8) => BufferFormat.Mono8,
                (1, 16) => BufferFormat.Mono16,
                (2, 8) => BufferFormat.Stereo8,
                (2, 16) => BufferFormat.Stereo16,
                _ => (BufferFormat)0
            };
            if (format == 0)
                return -1;

            var catVol = GetEffectiveCategoryVolume(category);
            var gain = SpatialAttenuation.ComputeGain(0f, volume, catVol);
            if (gain <= 0f)
                return -1;

            var idx = AllocateVoice(float.MaxValue);
            if (idx < 0)
                return -1;

            var buf = al.GenBuffer();
            fixed (byte* p = data)
                al.BufferData(buf, format, p, data.Length, sampleRate);

            StartVoice(idx, buf, volume, gain, null, category, float.MaxValue, looping: false, ownedBuffer: buf);
            return idx;
        }

        public void StopVoice(int voiceHandle)
        {
            if (!initialized || voices == null || voiceHandle < 0 || voiceHandle >= MaxVoices)
                return;

            al.SourceStop(voices[voiceHandle].Source);
            al.SetSourceProperty(voices[voiceHandle].Source, SourceBoolean.Looping, false);
            ReleaseOwnedBuffer(voiceHandle);
            voices[voiceHandle].Looping = false;
            voices[voiceHandle].BaseVolume = 0f;
        }

        public void PlaySoundTable(uint soundTableId, Sound soundType, Vector3? worldPos = null, AudioCategory category = AudioCategory.Effect, float volumeScale = 1f, bool overrideVolume = false)
        {
            if (!initialized || soundTableId == 0)
                return;

            var resolved = SoundTableResolver.ResolveFromDat(soundTableId, soundType);
            if (resolved.HasValue)
            {
                var clamped = Math.Clamp(volumeScale, 0f, 1f);
                var vol = overrideVolume ? clamped : resolved.Value.Volume * clamped;
                PlayWave(resolved.Value.WaveId, vol, worldPos, category, resolved.Value.Priority);
            }
        }

        private int AllocateVoice(float priority)
        {
            var idx = SelectVoiceIndex(MaxVoices, nextVoice, priority, i =>
            {
                al.GetSourceProperty(voices[i].Source, GetSourceInteger.SourceState, out var state);
                return (state == (int)SourceState.Playing, voices[i].Looping, voices[i].Priority);
            });
            if (idx >= 0)
                nextVoice = (idx + 1) % MaxVoices;
            return idx;
        }

        private void ReleaseOwnedBuffer(int idx)
        {
            var owned = voices[idx].OwnedBuffer;
            if (owned == 0)
                return;

            al.SetSourceProperty(voices[idx].Source, SourceInteger.Buffer, 0);
            al.DeleteBuffer(owned);
            voices[idx].OwnedBuffer = 0;
        }

        private void StartVoice(int idx, uint buffer, float baseVolume, float gain, Vector3? worldPos, AudioCategory category, float priority, bool looping, uint ownedBuffer = 0)
        {
            var src = voices[idx].Source;
            al.SourceStop(src);
            ReleaseOwnedBuffer(idx);
            voices[idx].Category = category;
            voices[idx].Priority = priority;
            voices[idx].BaseVolume = baseVolume;
            voices[idx].WorldPos = worldPos;
            voices[idx].Looping = looping;
            voices[idx].OwnedBuffer = ownedBuffer;

            al.SetSourceProperty(src, SourceInteger.Buffer, (int)buffer);
            al.SetSourceProperty(src, SourceBoolean.Looping, looping);
            al.SetSourceProperty(src, SourceFloat.Gain, gain);
            ApplySpatialPosition(src, worldPos);
            al.SourcePlay(src);
        }

        private void ApplySpatialPosition(uint src, Vector3? worldPos)
        {
            al.SetSourceProperty(src, SourceBoolean.SourceRelative, true);
            if (worldPos.HasValue && stereoEnabled)
            {
                var panDb = SpatialAttenuation.ComputePanDb(listenerPos, listenerHeadingRad, worldPos.Value);
                var panPos = SpatialAttenuation.ComputeDirectSoundPanPosition(panDb);
                al.SetSourceProperty(src, SourceVector3.Position, panPos.X, panPos.Y, panPos.Z);
            }
            else
                al.SetSourceProperty(src, SourceVector3.Position, 0f, 0f, -1f);
        }

        private void RefreshActiveVoices()
        {
            if (!initialized || voices == null)
                return;

            for (var i = 0; i < MaxVoices; i++)
            {
                var src = voices[i].Source;
                al.GetSourceProperty(src, GetSourceInteger.SourceState, out var state);
                if (state != (int)SourceState.Playing)
                    continue;

                var catVol = GetEffectiveCategoryVolume(voices[i].Category);
                var dist = voices[i].WorldPos.HasValue ? Vector3.Distance(listenerPos, voices[i].WorldPos.Value) : 0f;
                var gain = SpatialAttenuation.ComputeGain(dist, voices[i].BaseVolume, catVol);
                al.SetSourceProperty(src, SourceFloat.Gain, gain);
                ApplySpatialPosition(src, voices[i].WorldPos);
            }
        }

        private uint EnsureBuffer(uint waveId, bool requireMono = false)
        {
            if (requireMono && monoBuffers.TryGetValue(waveId, out var existingMono))
                return existingMono;
            if (!requireMono && buffers.TryGetValue(waveId, out var existing))
                return existing;

            var decoded = WaveDecoder.LoadFromDat(waveId);
            if (decoded == null || !decoded.IsPcm || decoded.SampleRate <= 0 || decoded.Data.Length == 0)
            {
                // Avoid permanently negative-caching before PortalDat is loaded.
                if (ACE.DatLoader.DatManager.PortalDat != null)
                {
                    buffers[waveId] = 0;
                    monoBuffers[waveId] = 0;
                }
                return 0;
            }

            if (requireMono && decoded.Channels == 2)
            {
                var mono = WaveDecoder.DownmixToMono(decoded);
                var monoFmt = mono.BitsPerSample == 16 ? BufferFormat.Mono16 : BufferFormat.Mono8;
                var monoBuf = al.GenBuffer();
                fixed (byte* pm = mono.Data)
                    al.BufferData(monoBuf, monoFmt, pm, mono.Data.Length, mono.SampleRate);
                monoBuffers[waveId] = monoBuf;
                return monoBuf;
            }

            if (buffers.TryGetValue(waveId, out var cached))
            {
                if (requireMono)
                    monoBuffers[waveId] = cached;
                return cached;
            }

            var format = (decoded.Channels, decoded.BitsPerSample) switch
            {
                (1, 8) => BufferFormat.Mono8,
                (1, 16) => BufferFormat.Mono16,
                (2, 8) => BufferFormat.Stereo8,
                (2, 16) => BufferFormat.Stereo16,
                _ => (BufferFormat)0
            };
            if (format == 0)
            {
                buffers[waveId] = 0;
                monoBuffers[waveId] = 0;
                return 0;
            }

            var buf = al.GenBuffer();
            fixed (byte* p = decoded.Data)
                al.BufferData(buf, format, p, decoded.Data.Length, decoded.SampleRate);
            buffers[waveId] = buf;
            if (decoded.Channels == 1)
                monoBuffers[waveId] = buf;
            return buf;
        }

        public void StopAll()
        {
            if (!initialized || voices == null)
                return;

            for (var i = 0; i < MaxVoices; i++)
            {
                al.SourceStop(voices[i].Source);
                al.SetSourceProperty(voices[i].Source, SourceBoolean.Looping, false);
                ReleaseOwnedBuffer(i);
                voices[i].Looping = false;
            }
        }

        public void Dispose()
        {
            if (!initialized)
                return;

            for (var i = 0; i < MaxVoices; i++)
            {
                al.SourceStop(voices[i].Source);
                ReleaseOwnedBuffer(i);
                al.DeleteSource(voices[i].Source);
            }
            foreach (var b in buffers.Values)
                if (b != 0)
                    al.DeleteBuffer(b);
            foreach (var kv in monoBuffers)
                if (kv.Value != 0 && (!buffers.TryGetValue(kv.Key, out var orig) || orig != kv.Value))
                    al.DeleteBuffer(kv.Value);
            buffers.Clear();
            monoBuffers.Clear();

            alc.MakeContextCurrent(null);
            if (context != null)
                alc.DestroyContext(context);
            if (device != null)
                alc.CloseDevice(device);
            initialized = false;
        }
    }
}
