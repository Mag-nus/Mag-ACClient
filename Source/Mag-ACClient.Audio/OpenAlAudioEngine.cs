using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Threading.Tasks;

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

    public enum ConcurrencyActionKind
    {
        AllocateNew,
        CoalescePromote,
        CoalesceSuppress,
        StealSameWave,
        Suppress
    }

    public readonly record struct ConcurrencyDecision(ConcurrencyActionKind Kind, int VoiceIndex = -1);

    public readonly record struct ActiveVoiceInfo(bool Playing, uint WaveId, AudioCategory Category, double StartTimeSeconds, float BaseGain);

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
        void PlayWave(uint waveId, float volume = 1f, Vector3? worldPos = null, AudioCategory category = AudioCategory.Effect);
        int PlayWaveWithHandle(uint waveId, float volume = 1f, Vector3? worldPos = null, AudioCategory category = AudioCategory.Effect)
        {
            PlayWave(waveId, volume, worldPos, category);
            return -1;
        }
        void PlaySoundTable(uint soundTableId, Sound soundType, Vector3? worldPos = null, AudioCategory category = AudioCategory.Effect, float volumeScale = 1f, bool overrideVolume = false);
        int PlayRawAudio(byte[] data, ushort formatTag, ushort channels, int sampleRate, ushort bitsPerSample, float volume = 1f, AudioCategory category = AudioCategory.Interface) => -1;
        void StopVoice(int voiceHandle) { }
        void StopAll() { }
    }

    /// <summary>
    /// Silk.NET OpenAL audio engine with 16 voices (matching retail), independent Effect/Ambient/Interface channels,
    /// priority voice stealing, Stereo/Mono spatial mode, focus muting and lazy PCM caching.
    /// Gracefully no-ops if no audio device is available.
    /// </summary>
    public sealed unsafe class OpenAlAudioEngine : IAudioBackend
    {
        public const int MaxVoices = 16;

        // Intentional deviation from retail: coalesce same-wave bursts, cap per-wave overlap with equal-power scaling,
        // and enable OpenAL Soft's output limiter so synchronized spawns/AoE triggers cannot stack +20 dB or clip.
        public const double OnsetCoalesceWindowSeconds = 0.070;
        public const int MaxConcurrentPerWave = 3;
        private const int AlcOutputLimiterSoft = 0x199A;
        private const int AlcConnected = 0x313;
        private const int AlcAllDevicesSpecifier = 0x1013;

        private struct VoiceSlot
        {
            public uint Source;
            public uint WaveId;
            public AudioCategory Category;
            public float BaseVolume;
            public float ConcurrencyScale;
            public Vector3? WorldPos;
            // retail fixes a sound's pan and volume when it starts, so a later change of volume measures it from here again
            public Vector3 ListenerPos;
            public float ListenerHeadingRad;
            public double StartTimeSeconds;
            public uint OwnedBuffer;
            public int Generation;
        }

        private readonly AL al;
        private readonly ALContext alc;
        private readonly Device* device;
        private readonly Context* context;
        private readonly VoiceSlot[] voices;
        private readonly Dictionary<uint, uint> buffers = new Dictionary<uint, uint>();
        private readonly Dictionary<uint, uint> monoBuffers = new Dictionary<uint, uint>();
        private int nextVoice;
        // null where the library cannot move a context to another device
        private readonly delegate* unmanaged[Cdecl]<Device*, byte*, int*, byte> reopenDevice;
        private long nextDeviceCheck;
        // the default output when the device was last opened, and the question asked about it now
        private string openedDefaultDevice;
        private Task<string> defaultDeviceQuery;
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

                if (alc.IsExtensionPresent(device, "ALC_SOFT_output_limiter"))
                {
                    var attrs = stackalloc int[3] { AlcOutputLimiterSoft, 1, 0 };
                    context = alc.CreateContext(device, attrs);
                }
                if (context == null)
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
                    voices[i] = new VoiceSlot { Source = al.GenSource(), ConcurrencyScale = 1f };

                // Disable OpenAL distance attenuation so retail SpatialAttenuation.ComputeGain is not double-applied.
                al.DistanceModel(DistanceModel.None);
                if (alc.IsExtensionPresent(device, "ALC_EXT_disconnect") && alc.IsExtensionPresent(device, "ALC_SOFT_reopen_device"))
                    reopenDevice = (delegate* unmanaged[Cdecl]<Device*, byte*, int*, byte>)alc.GetProcAddress(device, "alcReopenDeviceSOFT");
                if (reopenDevice != null)
                    openedDefaultDevice = QueryDefaultDevice();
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

        public static bool UsesConcurrencyControl(AudioCategory category) =>
            category == AudioCategory.Effect || category == AudioCategory.Interface;

        public static ConcurrencyDecision ResolveConcurrency(
            int voiceCount,
            uint waveId,
            AudioCategory category,
            float incomingGain,
            double nowSeconds,
            Func<int, ActiveVoiceInfo> inspect,
            double coalesceWindowSeconds = OnsetCoalesceWindowSeconds,
            int maxConcurrentPerWave = MaxConcurrentPerWave)
        {
            if (waveId == 0 || !UsesConcurrencyControl(category))
                return new ConcurrencyDecision(ConcurrencyActionKind.AllocateNew);

            var coalesceIdx = -1;
            var coalesceStart = double.NegativeInfinity;
            var coalesceGain = 0f;

            var sameWaveCount = 0;
            var victimIdx = -1;
            var victimGain = float.MaxValue;
            var victimStart = double.MaxValue;

            for (var i = 0; i < voiceCount; i++)
            {
                var info = inspect(i);
                if (!info.Playing || info.WaveId != waveId || info.Category != category)
                    continue;

                var age = nowSeconds - info.StartTimeSeconds;
                if (age <= coalesceWindowSeconds && info.StartTimeSeconds >= coalesceStart)
                {
                    coalesceIdx = i;
                    coalesceStart = info.StartTimeSeconds;
                    coalesceGain = info.BaseGain;
                }

                sameWaveCount++;
                if (victimIdx < 0 || info.BaseGain < victimGain || (info.BaseGain == victimGain && info.StartTimeSeconds < victimStart))
                {
                    victimIdx = i;
                    victimGain = info.BaseGain;
                    victimStart = info.StartTimeSeconds;
                }
            }

            if (coalesceIdx >= 0)
                return incomingGain > coalesceGain
                    ? new ConcurrencyDecision(ConcurrencyActionKind.CoalescePromote, coalesceIdx)
                    : new ConcurrencyDecision(ConcurrencyActionKind.CoalesceSuppress, coalesceIdx);

            if (sameWaveCount >= maxConcurrentPerWave)
                return incomingGain < victimGain
                    ? new ConcurrencyDecision(ConcurrencyActionKind.Suppress)
                    : new ConcurrencyDecision(ConcurrencyActionKind.StealSameWave, victimIdx);

            return new ConcurrencyDecision(ConcurrencyActionKind.AllocateNew);
        }

        /// <summary>
        /// Equal-power gain scale max(g) / sqrt(sum(g^2)) so overlapping instances preserve the loudest voice's RMS
        /// without allowing distant quiet instances to attenuate a close loud one.
        /// </summary>
        public static float ComputeEqualPowerScale(ReadOnlySpan<float> gains)
        {
            var maxGain = 0f;
            var sumSq = 0f;
            for (var i = 0; i < gains.Length; i++)
            {
                var g = gains[i];
                if (g <= 0f)
                    continue;
                if (g > maxGain)
                    maxGain = g;
                sumSq += g * g;
            }
            if (sumSq <= 0f || maxGain <= 0f)
                return 1f;
            return MathF.Min(1f, maxGain / MathF.Sqrt(sumSq));
        }

        /// <summary>
        /// The first free voice, or -1 and the new sound is dropped.
        /// Retail SoundManager::PlaySoundInternal never gets to steal one: no sound it holds has a priority above another's.
        /// </summary>
        public static int SelectVoiceIndex(int voiceCount, int startCursor, Func<int, bool> isPlaying)
        {
            for (var i = 0; i < voiceCount; i++)
            {
                var idx = (startCursor + i) % voiceCount;
                if (!isPlaying(idx))
                    return idx;
            }
            return -1;
        }

        public void SetListener(Vector3 position, Vector3 forward, Vector3 up)
        {
            // retail fixes a sound's pan and volume when it starts, so playing voices are left as they are
            listenerPos = position;
            listenerHeadingRad = MathF.Atan2(forward.X, forward.Y);
            if (!initialized)
                return;

            ReopenLostDevice();
            al.SetListenerProperty(ListenerVector3.Position, position.X, position.Y, position.Z);
            var orientation = stackalloc float[6] { forward.X, forward.Y, forward.Z, up.X, up.Y, up.Z };
            al.SetListenerProperty(ListenerFloatArray.Orientation, orientation);
        }

        /// <summary>
        /// An unplugged or switched-off device leaves the context silent for good, so it is moved to the default device.
        /// It follows the default from there too: a device that comes back is the default again, and nothing else moves back to it.
        /// </summary>
        private void ReopenLostDevice()
        {
            var now = Environment.TickCount64;
            if (reopenDevice == null || now < nextDeviceCheck || defaultDeviceQuery is { IsCompleted: false })
                return;
            nextDeviceCheck = now + 1000;

            // the answer is a second old: asking makes the library list the devices again, too slow for the frame
            var defaultDevice = defaultDeviceQuery is { IsCompletedSuccessfully: true } ? defaultDeviceQuery.Result : null;
            defaultDeviceQuery = Task.Run(QueryDefaultDevice);

            var connected = 1;
            alc.GetContextProperty(device, (GetContextInteger)AlcConnected, 1, &connected);
            var moved = !string.IsNullOrEmpty(defaultDevice) && defaultDevice != openedDefaultDevice;
            if ((connected == 0 || moved) && reopenDevice(device, null, null) != 0)
            {
                openedDefaultDevice = defaultDevice ?? openedDefaultDevice;
                Console.WriteLine($"[audio] reopened on the default device: {openedDefaultDevice}");
            }
        }

        // the list's first entry, which is all the string read returns, is the system's default output
        private string QueryDefaultDevice() => alc.GetContextProperty(null, (GetContextString)AlcAllDevicesSpecifier);

        private float ComputeGain(AudioCategory category, float volume, Vector3? worldPos, Vector3 listener)
        {
            var categoryVolume = GetEffectiveCategoryVolume(category);
            // retail SoundManager::PlayAmbientSound takes the ambient slider into the volume before the distance clamp as well as after it
            if (category == AudioCategory.Ambient)
                volume *= categoryVolume;
            var distance = worldPos.HasValue ? Vector3.Distance(listener, worldPos.Value) : 0f;
            return SpatialAttenuation.ComputeGain(distance, volume, categoryVolume);
        }

        public void PlayWave(uint waveId, float volume = 1f, Vector3? worldPos = null, AudioCategory category = AudioCategory.Effect) =>
            PlayWaveWithHandle(waveId, volume, worldPos, category);

        public int PlayWaveWithHandle(uint waveId, float volume = 1f, Vector3? worldPos = null, AudioCategory category = AudioCategory.Effect)
        {
            if (!initialized || waveId == 0)
                return -1;

            var gain = ComputeGain(category, volume, worldPos, listenerPos);
            if (gain <= 0f)
                return -1;

            var nowSeconds = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            var decision = ResolveConcurrency(MaxVoices, waveId, category, gain, nowSeconds, InspectActiveVoice);
            if (decision.Kind == ConcurrencyActionKind.Suppress)
                return -1;
            if (decision.Kind == ConcurrencyActionKind.CoalesceSuppress)
                return VoiceHandle(decision.VoiceIndex);
            if (decision.Kind == ConcurrencyActionKind.CoalescePromote)
            {
                var existing = decision.VoiceIndex;
                voices[existing].BaseVolume = volume;
                Place(existing, worldPos);
                var scale = ApplySameWaveEqualPowerScale(existing, waveId, category, gain);
                voices[existing].ConcurrencyScale = scale;
                al.SetSourceProperty(voices[existing].Source, SourceFloat.Gain, gain * scale);
                ApplySpatialPosition(existing);
                return VoiceHandle(existing);
            }

            var buffer = EnsureBuffer(waveId, requireMono: worldPos.HasValue);
            if (buffer == 0)
                return -1;

            var idx = decision.Kind == ConcurrencyActionKind.StealSameWave
                ? decision.VoiceIndex
                : AllocateVoice();
            if (idx < 0)
                return -1;

            StartVoice(idx, waveId, buffer, volume, gain, worldPos, category, nowSeconds);
            return VoiceHandle(idx);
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

            // a muted one still plays, so a movie started while the window is in the background is heard on return
            var gain = ComputeGain(category, volume, null, listenerPos);
            var idx = AllocateVoice();
            if (idx < 0)
                return -1;

            var buf = al.GenBuffer();
            fixed (byte* p = data)
                al.BufferData(buf, format, p, data.Length, sampleRate);

            var nowSeconds = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            StartVoice(idx, 0u, buf, volume, gain, null, category, nowSeconds, ownedBuffer: buf);
            return VoiceHandle(idx);
        }

        private int VoiceHandle(int idx)
        {
            return voices[idx].Generation * MaxVoices + idx;
        }

        /// <summary>
        /// Stops the sound the handle was given for; nothing once its voice has been taken for another.
        /// </summary>
        public void StopVoice(int voiceHandle)
        {
            if (!initialized || voices == null || voiceHandle < 0)
                return;

            var idx = voiceHandle % MaxVoices;
            if (voices[idx].Generation != voiceHandle / MaxVoices)
                return;

            al.SourceStop(voices[idx].Source);
            ReleaseOwnedBuffer(idx);
            voices[idx].WaveId = 0;
            voices[idx].BaseVolume = 0f;
            voices[idx].ConcurrencyScale = 1f;
        }

        public void PlaySoundTable(uint soundTableId, Sound soundType, Vector3? worldPos = null, AudioCategory category = AudioCategory.Effect, float volumeScale = 1f, bool overrideVolume = false)
        {
            if (!initialized || soundTableId == 0)
                return;

            var resolved = SoundTableResolver.ResolveFromDat(soundTableId, soundType);
            if (resolved.HasValue)
            {
                // a volume over 1 carries further: the clamp comes after the distance term
                var scale = MathF.Max(0f, volumeScale);
                var vol = overrideVolume ? scale : resolved.Value.Volume * scale;
                PlayWave(resolved.Value.WaveId, vol, worldPos, category);
            }
        }

        private int AllocateVoice()
        {
            var idx = SelectVoiceIndex(MaxVoices, nextVoice, i =>
            {
                al.GetSourceProperty(voices[i].Source, GetSourceInteger.SourceState, out var state);
                return state == (int)SourceState.Playing;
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

        private ActiveVoiceInfo InspectActiveVoice(int idx)
        {
            al.GetSourceProperty(voices[idx].Source, GetSourceInteger.SourceState, out var state);
            var playing = state == (int)SourceState.Playing;
            var baseGain = playing ? ComputeVoiceBaseGain(idx) : 0f;
            return new ActiveVoiceInfo(playing, voices[idx].WaveId, voices[idx].Category, voices[idx].StartTimeSeconds, baseGain);
        }

        private float ComputeVoiceBaseGain(int idx)
        {
            return ComputeGain(voices[idx].Category, voices[idx].BaseVolume, voices[idx].WorldPos, voices[idx].ListenerPos);
        }

        private float ApplySameWaveEqualPowerScale(int targetIdx, uint waveId, AudioCategory category, float targetGain)
        {
            if (waveId == 0 || !UsesConcurrencyControl(category))
                return 1f;

            Span<int> siblingIndices = stackalloc int[MaxVoices];
            Span<float> siblingGains = stackalloc float[MaxVoices];
            Span<float> allGains = stackalloc float[MaxVoices];
            var siblingCount = 0;
            var gainCount = 0;

            allGains[gainCount++] = targetGain;
            for (var i = 0; i < MaxVoices; i++)
            {
                if (i == targetIdx || voices[i].WaveId != waveId || voices[i].Category != category)
                    continue;

                al.GetSourceProperty(voices[i].Source, GetSourceInteger.SourceState, out var state);
                if (state != (int)SourceState.Playing)
                    continue;

                var g = ComputeVoiceBaseGain(i);
                if (g <= 0f)
                    continue;

                siblingIndices[siblingCount] = i;
                siblingGains[siblingCount] = g;
                siblingCount++;
                allGains[gainCount++] = g;
            }

            var scale = ComputeEqualPowerScale(allGains.Slice(0, gainCount));
            for (var s = 0; s < siblingCount; s++)
            {
                var idx = siblingIndices[s];
                var nextScale = MathF.Min(voices[idx].ConcurrencyScale, scale);
                if (nextScale != voices[idx].ConcurrencyScale)
                {
                    voices[idx].ConcurrencyScale = nextScale;
                    al.SetSourceProperty(voices[idx].Source, SourceFloat.Gain, siblingGains[s] * nextScale);
                }
            }
            return scale;
        }

        private void StartVoice(int idx, uint waveId, uint buffer, float baseVolume, float gain, Vector3? worldPos, AudioCategory category, double startTimeSeconds, uint ownedBuffer = 0)
        {
            var src = voices[idx].Source;
            al.SourceStop(src);
            ReleaseOwnedBuffer(idx);
            // wraps before the handle would turn negative
            voices[idx].Generation = (voices[idx].Generation + 1) % (int.MaxValue / MaxVoices);
            voices[idx].WaveId = waveId;
            voices[idx].Category = category;
            voices[idx].BaseVolume = baseVolume;
            Place(idx, worldPos);
            voices[idx].StartTimeSeconds = startTimeSeconds;
            voices[idx].OwnedBuffer = ownedBuffer;

            var scale = ApplySameWaveEqualPowerScale(idx, waveId, category, gain);
            voices[idx].ConcurrencyScale = scale;

            al.SetSourceProperty(src, SourceInteger.Buffer, (int)buffer);
            al.SetSourceProperty(src, SourceFloat.Gain, gain * scale);
            ApplySpatialPosition(idx);
            al.SourcePlay(src);
        }

        private void Place(int idx, Vector3? worldPos)
        {
            voices[idx].WorldPos = worldPos;
            voices[idx].ListenerPos = listenerPos;
            voices[idx].ListenerHeadingRad = listenerHeadingRad;
        }

        private void ApplySpatialPosition(int idx)
        {
            var src = voices[idx].Source;
            var worldPos = voices[idx].WorldPos;
            al.SetSourceProperty(src, SourceBoolean.SourceRelative, true);
            if (worldPos.HasValue && stereoEnabled)
            {
                var panDb = SpatialAttenuation.ComputePanDb(voices[idx].ListenerPos, voices[idx].ListenerHeadingRad, worldPos.Value);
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

                var gain = ComputeVoiceBaseGain(i);
                al.SetSourceProperty(src, SourceFloat.Gain, gain * voices[i].ConcurrencyScale);
                ApplySpatialPosition(i);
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
                ReleaseOwnedBuffer(i);
                voices[i].WaveId = 0;
                voices[i].ConcurrencyScale = 1f;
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
