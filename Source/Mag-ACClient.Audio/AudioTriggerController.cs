using System;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Audio
{
    /// <summary>
    /// Routes retail audio triggers (animation/script SoundHooks, SoundTable footsteps/combat, UI LayoutDesc press sounds,
    /// portal transitions, and /environ atmosphere sounds) to an <see cref="IAudioBackend"/>.
    /// </summary>
    public sealed class AudioTriggerController
    {
        public const uint MasterDidMapperId = 0x25000000u;
        public const uint UiAssetMasterEnum = 7u;
        public const uint UiSoundTableEnum = 0x10000003u;
        public const uint EorUiSoundTableId = 0x2000004Bu;

        private readonly IAudioBackend backend;
        private bool alternatingFootstep;

        public uint UiSoundTableId { get; }

        public AudioTriggerController(IAudioBackend backend, uint? uiSoundTableOverride = null)
        {
            this.backend = backend ?? throw new ArgumentNullException(nameof(backend));
            UiSoundTableId = uiSoundTableOverride ?? ResolveUiSoundTable();
        }

        /// <summary>
        /// Retail ClientUISystem::GetUISoundTable (0x00563FB0): MasterDidMapper[7] -> UIASSET[0x10000003], fallback 0x2000004B.
        /// </summary>
        public static uint ResolveUiSoundTable()
        {
            if (DatManager.PortalDat != null && DatManager.PortalDat.AllFiles.ContainsKey(MasterDidMapperId))
            {
                var master = DatManager.PortalDat.ReadFromDat<DidMapper>(MasterDidMapperId);
                if (master.ClientEnumToID.TryGetValue(UiAssetMasterEnum, out var uiAssetId) && DatManager.PortalDat.AllFiles.ContainsKey(uiAssetId))
                {
                    var uiAsset = DatManager.PortalDat.ReadFromDat<DidMapper>(uiAssetId);
                    if (uiAsset.ClientEnumToID.TryGetValue(UiSoundTableEnum, out var tableId) && tableId != 0)
                        return tableId;
                }
            }
            return EorUiSoundTableId;
        }

        /// <summary>
        /// Retail MediaMachine::Update_Sound (0x004658B0): soundType 0 plays tableOrWaveId directly as a wave at volume 1.0;
        /// otherwise resolves soundType from the specified SoundTable (defaulting to the UI sound table).
        /// </summary>
        public void PlayUiMediaSound(uint tableOrWaveId, uint soundType)
        {
            if (soundType == 0)
            {
                if (tableOrWaveId != 0)
                    backend.PlayWave(tableOrWaveId, 1f, null, AudioCategory.Interface);
                return;
            }

            var table = tableOrWaveId != 0 ? tableOrWaveId : UiSoundTableId;
            backend.PlaySoundTable(table, (Sound)soundType, null, AudioCategory.Interface);
        }

        public void PlayWaveAt(uint waveId, float volume, Vector3 worldPos, float priority = 0f) =>
            backend.PlayWave(waveId, volume, worldPos, priority: priority);

        public void PlaySoundTableAt(uint soundTableId, Sound soundType, Vector3 worldPos) =>
            backend.PlaySoundTable(soundTableId, soundType, worldPos);

        public void PlaySoundEvent(uint soundTableId, Sound soundType, Vector3? worldPos, float volume)
        {
            if (soundTableId == 0)
                return;

            // Retail SoundManager::PlaySoundA(SoundType, CPhysicsObj*, float) plays on Effect channel using packet volume directly.
            backend.PlaySoundTable(soundTableId, soundType, worldPos, AudioCategory.Effect, volume, overrideVolume: true);
        }

        public void PlayFootstep(uint soundTableId, Vector3 worldPos)
        {
            if (soundTableId == 0)
                return;

            alternatingFootstep = !alternatingFootstep;
            backend.PlaySoundTable(soundTableId, alternatingFootstep ? Sound.Footstep1 : Sound.Footstep2, worldPos);
        }

        public void PlayCombatSwing(uint soundTableId, Sound attackSound, Vector3 worldPos)
        {
            if (soundTableId != 0 && attackSound != Sound.Invalid)
                backend.PlaySoundTable(soundTableId, attackSound, worldPos);
        }

        public void PlayPortalEnter() => backend.PlaySoundTable(UiSoundTableId, Sound.UI_EnterPortal, null, AudioCategory.Interface);

        public void PlayPortalExit() => backend.PlaySoundTable(UiSoundTableId, Sound.UI_ExitPortal, null, AudioCategory.Interface);

        /// <summary>
        /// Retail CPlayerSystem::Handle_Admin__Environs (0x0055DE20): /environ 101..123 maps to UI_Roar..UI_Thunder6 (115, 116, 124 play nothing).
        /// </summary>
        public static Sound? MapEnvironSound(int environId) => environId switch
        {
            >= 101 and <= 114 => (Sound)(0x76 + (environId - 101)),
            >= 117 and <= 123 => (Sound)(0x84 + (environId - 117)),
            _ => null
        };

        public bool PlayEnvironSound(int environId)
        {
            var sound = MapEnvironSound(environId);
            if (!sound.HasValue)
                return false;

            backend.PlaySoundTable(UiSoundTableId, sound.Value, null, AudioCategory.Interface);
            return true;
        }
    }
}
