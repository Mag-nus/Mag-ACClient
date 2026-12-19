using System;
using System.Collections.Generic;
using System.Numerics;

using Silk.NET.OpenAL;

using ACE.Entity.Enum;

namespace Mag_ACClient.Audio
{
    public interface IAudioBackend : IDisposable
    {
        float EffectVolume { get; set; }
        void SetListener(Vector3 position, Vector3 forward, Vector3 up);
        void PlayWave(uint waveId, float volume = 1f, Vector3? worldPos = null);
        void PlaySoundTable(uint soundTableId, Sound soundType, Vector3? worldPos = null);
        void StopAll() { }
    }

    /// <summary>
    /// Silk.NET OpenAL audio engine with 16 round-robin voices (matching retail) and lazy PCM buffer caching.
    /// Gracefully no-ops if no audio device is available.
    /// </summary>
    public sealed unsafe class OpenAlAudioEngine : IAudioBackend
    {
        public const int MaxVoices = 16;

        private readonly AL al;
        private readonly ALContext alc;
        private readonly Device* device;
        private readonly Context* context;
        private readonly uint[] voices;
        private readonly Dictionary<uint, uint> buffers = new Dictionary<uint, uint>();
        private int nextVoice;
        private Vector3 listenerPos;
        private bool initialized;

        public float EffectVolume { get; set; } = 1.0f;
        public bool IsAvailable => initialized;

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
                    return;

                voices = new uint[MaxVoices];
                for (var i = 0; i < MaxVoices; i++)
                    voices[i] = al.GenSource();

                // Disable OpenAL distance attenuation so retail SpatialAttenuation.ComputeGain is not double-applied.
                al.DistanceModel(DistanceModel.None);
                initialized = true;
            }
            catch
            {
                initialized = false;
            }
        }

        public void SetListener(Vector3 position, Vector3 forward, Vector3 up)
        {
            listenerPos = position;
            if (!initialized)
                return;

            al.SetListenerProperty(ListenerVector3.Position, position.X, position.Y, position.Z);
            var orientation = stackalloc float[6] { forward.X, forward.Y, forward.Z, up.X, up.Y, up.Z };
            al.SetListenerProperty(ListenerFloatArray.Orientation, orientation);
        }

        public void PlayWave(uint waveId, float volume = 1f, Vector3? worldPos = null)
        {
            if (!initialized || waveId == 0)
                return;

            var dist = worldPos.HasValue ? Vector3.Distance(listenerPos, worldPos.Value) : 0f;
            var gain = SpatialAttenuation.ComputeGain(dist, volume, EffectVolume);
            if (gain <= 0f)
                return;

            var buffer = EnsureBuffer(waveId);
            if (buffer == 0)
                return;

            uint src = 0;
            for (var i = 0; i < MaxVoices; i++)
            {
                var idx = (nextVoice + i) % MaxVoices;
                al.GetSourceProperty(voices[idx], GetSourceInteger.SourceState, out var state);
                if (state != (int)SourceState.Playing)
                {
                    src = voices[idx];
                    nextVoice = (idx + 1) % MaxVoices;
                    break;
                }
            }
            if (src == 0)
                return;

            al.SetSourceProperty(src, SourceInteger.Buffer, (int)buffer);
            al.SetSourceProperty(src, SourceFloat.Gain, gain);
            al.SetSourceProperty(src, SourceBoolean.SourceRelative, !worldPos.HasValue);
            if (worldPos.HasValue)
                al.SetSourceProperty(src, SourceVector3.Position, worldPos.Value.X, worldPos.Value.Y, worldPos.Value.Z);
            else
                al.SetSourceProperty(src, SourceVector3.Position, 0f, 0f, 0f);
            al.SourcePlay(src);
        }

        public void PlaySoundTable(uint soundTableId, Sound soundType, Vector3? worldPos = null)
        {
            if (!initialized)
                return;

            var resolved = SoundTableResolver.ResolveFromDat(soundTableId, soundType);
            if (resolved.HasValue)
                PlayWave(resolved.Value.WaveId, resolved.Value.Volume, worldPos);
        }

        private uint EnsureBuffer(uint waveId)
        {
            if (buffers.TryGetValue(waveId, out var existing))
                return existing;

            var decoded = WaveDecoder.LoadFromDat(waveId);
            if (decoded == null || !decoded.IsPcm || decoded.SampleRate <= 0 || decoded.Data.Length == 0)
            {
                buffers[waveId] = 0;
                return 0;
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
                return 0;
            }

            var buf = al.GenBuffer();
            fixed (byte* p = decoded.Data)
                al.BufferData(buf, format, p, decoded.Data.Length, decoded.SampleRate);
            buffers[waveId] = buf;
            return buf;
        }

        public void StopAll()
        {
            if (!initialized || voices == null)
                return;

            foreach (var v in voices)
                al.SourceStop(v);
        }

        public void Dispose()
        {
            if (!initialized)
                return;

            foreach (var v in voices)
            {
                al.SourceStop(v);
                al.DeleteSource(v);
            }
            foreach (var b in buffers.Values)
                if (b != 0)
                    al.DeleteBuffer(b);

            alc.MakeContextCurrent(null);
            if (context != null)
                alc.DestroyContext(context);
            if (device != null)
                alc.CloseDevice(device);
            initialized = false;
        }
    }
}
