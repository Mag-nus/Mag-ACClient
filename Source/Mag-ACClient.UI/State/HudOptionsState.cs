using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

using Mag_ACClient.Core;

namespace Mag_ACClient.UI
{
    public readonly record struct HudCharOptionRow(bool IsHeader, string Label, CharacterOption Option = default);

    public enum HudConfigOptionKind
    {
        Header = 0,
        Bool = 1,
        FloatSlider = 2,
        BoolSlider = 3,
        Choice = 4
    }

    public readonly record struct HudConfigOptionRow(
        HudConfigOptionKind Kind,
        string Key,
        string Label,
        float Min = 0f,
        float Max = 1f,
        string[] Choices = null,
        string MinLabel = null,
        string MaxLabel = null);

    public enum HudChatTalkFocus
    {
        Say = 1,
        TellSelected = 2,
        Fellowship = 3,
        Patron = 4,
        Monarch = 5,
        Vassals = 6,
        Allegiance = 7,
        General = 8,
        Trade = 9,
        Lfg = 10,
        Roleplay = 11,
        Society = 12,
        Olthoi = 13
    }

    public readonly record struct HudChatOptionRow(bool IsHeader, bool IsSlider, int WindowIndex, int ChannelBit, string Label, ulong ChannelMask = 0ul);

    public sealed class HudOptionsState
    {
        public static readonly CharacterOptions1 DefaultCharacterOptions1 = (CharacterOptions1)1355064650;
        // Retail EoR 11.6096 PlayerModule::PlayerModule defaults HearPKDeath (0x02000000) ON (0x02948700).
        public static readonly CharacterOptions2 DefaultCharacterOptions2 = (CharacterOptions2)0x02948700;

        // Retail EoR 11.6096 gmCharacterSettingsUI::InitOptions — all 50 toggles grouped in their exact 6 sections.
        public static readonly HudCharOptionRow[] CharacterOptionRows =
        {
            new(true, "User Interface Behavior"),
            new(false, "Keep Combat Targets in View", CharacterOption.KeepCombatTargetsInView),
            new(false, "Salvage Multiple Materials at Once", CharacterOption.SalvageMultipleMaterialsAtOnce),
            new(false, "Use Main Pack as Default for Picking Up Items", CharacterOption.UseMainPackAsDefaultForPickingUpItems),

            new(true, "User Interface Display"),
            new(false, "Vivid Targeting Indicator", CharacterOption.VividTargetingIndicator),
            new(false, "Display 3D Tooltips", CharacterOption.Display3dTooltips),
            new(false, "Show Coordinates by the Radar", CharacterOption.ShowCoordinatesByTheRadar),
            new(false, "Side By Side Vitals", CharacterOption.SideBySideVitals),
            new(false, "Display Spell Durations", CharacterOption.DisplaySpellDurations),
            new(false, "Disable Most Weather Effects", CharacterOption.DisableMostWeatherEffects),
            new(false, "Disable Distance Fog", CharacterOption.DisableDistanceFog),
            new(false, "Always Daylight Outdoors", CharacterOption.AlwaysDaylightOutdoors),
            new(false, "Disable House Restriction Effects", CharacterOption.DisableHouseRestrictionEffects),
            new(false, "Use Crafting Chance of Success Dialog", CharacterOption.UseCraftingChanceOfSuccessDialog),
            new(false, "Confirm Use of Rare Gems", CharacterOption.ConfirmUseOfRareGems),
            new(false, "Display Timestamps", CharacterOption.DisplayTimestamps),
            new(false, "Filter Language", CharacterOption.FilterLanguage),
            new(false, "Show Your Helm or Head Gear", CharacterOption.ShowYourHelmOrHeadGear),
            new(false, "Show Your Cloak", CharacterOption.ShowYourCloak),

            new(true, "Grouping"),
            new(false, "Ignore Allegiance Requests", CharacterOption.IgnoreAllegianceRequests),
            new(false, "Ignore Fellowship Requests", CharacterOption.IgnoreFellowshipRequests),
            new(false, "Show Allegiance Logons", CharacterOption.ShowAllegianceLogons),
            new(false, "Share Fellowship Exp and Luminance", CharacterOption.ShareFellowshipExpAndLuminance),
            new(false, "Share Fellowship Loot", CharacterOption.ShareFellowshipLoot),
            new(false, "Automatically Accept Fellowship Requests", CharacterOption.AutomaticallyAcceptFellowshipRequests),

            new(true, "Other Players"),
            new(false, "Accept Corpse Looting Permissions", CharacterOption.AcceptCorpseLootingPermissions),
            new(false, "Attempt to Deceive Other Players", CharacterOption.AttemptToDeceiveOtherPlayers),
            new(false, "Let Other Players Give You Items", CharacterOption.LetOtherPlayersGiveYouItems),
            new(false, "Ignore All Trade Requests", CharacterOption.IgnoreAllTradeRequests),
            new(false, "Drag Item to Player Opens Trade", CharacterOption.DragItemToPlayerOpensTrade),
            new(false, "Allow Others to See Your Date of Birth", CharacterOption.AllowOthersToSeeYourDateOfBirth),
            new(false, "Allow Others to See Your Age", CharacterOption.AllowOthersToSeeYourAge),
            new(false, "Allow Others to See Your Chess Rank", CharacterOption.AllowOthersToSeeYourChessRank),
            new(false, "Allow Others to See Your Fishing Skill", CharacterOption.AllowOthersToSeeYourFishingSkill),
            new(false, "Allow Others to See Your Number of Deaths", CharacterOption.AllowOthersToSeeYourNumberOfDeaths),
            new(false, "Allow Others to See Your Number of Titles", CharacterOption.AllowOthersToSeeYourNumberOfTitles),

            new(true, "Character Behavior"),
            new(false, "Run as Default Movement", CharacterOption.RunAsDefaultMovement),
            new(false, "Advanced Combat Interface", CharacterOption.AdvancedCombatInterface),
            new(false, "Auto-Target", CharacterOption.AutoTarget),
            new(false, "Auto-Repeat Attacks", CharacterOption.AutoRepeatAttacks),
            new(false, "Use Charge Attack", CharacterOption.UseChargeAttack),
            new(false, "Lead Missile Targets", CharacterOption.LeadMissileTargets),
            new(false, "Use Fast Missiles", CharacterOption.UseFastMissiles),

            new(true, "Chat"),
            new(false, "Stay in Chat Mode After Sending Message", CharacterOption.StayInChatModeAfterSendingMessage),
            new(false, "Listen to Allegiance Chat", CharacterOption.ListenToAllegianceChat),
            new(false, "Listen to General Chat", CharacterOption.ListenToGeneralChat),
            new(false, "Listen to Trade Chat", CharacterOption.ListenToTradeChat),
            new(false, "Listen to LFG Chat", CharacterOption.ListenToLFGChat),
            new(false, "Listen to Roleplay Chat", CharacterOption.ListenToRoleplayChat),
            new(false, "Listen to Society Chat", CharacterOption.ListenToSocietyChat),
            new(false, "Hear PK Deaths", CharacterOption.ListenToPKDeathMessages)
        };

        public static readonly string[] SoundFeatureChoices = { "Stereo", "Mono" };
        public static readonly string[] ResolutionChoices =
        {
            "800x600", "1024x768", "1280x720", "1280x800", "1280x1024",
            "1366x768", "1440x900", "1600x900", "1680x1050", "1920x1080",
            "2560x1440", "3840x2160"
        };
        public static readonly string[] TextureDetailChoices = { "Very Low", "Low", "Medium", "High", "Very High" };
        public static readonly string[] TextureFilterChoices = { "Bilinear", "Trilinear", "Sharp", "Anisotropic" };
        public static readonly string[] DrawDistanceChoices = { "Very Low", "Low", "Medium", "High", "Very High", "Extreme" };
        public static readonly string[] ChatFontFaceChoices = { "Arial", "Courier New", "Palatino Linotype", "Tahoma", "Times New Roman" };
        public static readonly string[] ChatFontSizeChoices = { "Tiny", "Small", "Medium", "Large", "Extra Large" };

        // Retail EoR 11.6096 gmConfigUI::InitOptions — 6 sections in exact retail order.
        public static readonly HudConfigOptionRow[] ConfigOptionRows =
        {
            new(HudConfigOptionKind.Header, "", "Sound Options"),
            new(HudConfigOptionKind.Choice, "SoundFeatures", "Sound Features", Choices: SoundFeatureChoices),
            new(HudConfigOptionKind.BoolSlider, "EffectSound", "Sound Effects", 0f, 1f),
            new(HudConfigOptionKind.BoolSlider, "AmbientSound", "Ambient Sounds", 0f, 1f),
            new(HudConfigOptionKind.BoolSlider, "InterfaceSound", "Interface Sounds", 0f, 1f),
            new(HudConfigOptionKind.Bool, "PlaySoundOnlyWhenActive", "Play Sound Only When Active"),

            new(HudConfigOptionKind.Header, "", "Camera Options"),
            new(HudConfigOptionKind.FloatSlider, "CameraStiffness", "Camera Stiffness", 0.2857f, 1f, MinLabel: "Soft", MaxLabel: "Hard"),
            new(HudConfigOptionKind.FloatSlider, "CameraAdjustmentSpeed", "Camera Adjustment Speed", 5f, 80f, MinLabel: "Slow", MaxLabel: "Fast"),
            new(HudConfigOptionKind.FloatSlider, "FieldOfView", "Field of View", 10f, 160f, MinLabel: "Narrow", MaxLabel: "Wide"),
            new(HudConfigOptionKind.Bool, "AlignCameraToSlope", "Align Camera to Slope"),

            new(HudConfigOptionKind.Header, "", "Graphics Options"),
            new(HudConfigOptionKind.Choice, "Resolution", "Resolution", Choices: ResolutionChoices),
            new(HudConfigOptionKind.Bool, "FullScreen", "Full Screen"),
            new(HudConfigOptionKind.Bool, "SyncToRefresh", "Sync to Refresh"),
            new(HudConfigOptionKind.FloatSlider, "ScreenBrightness", "Screen Brightness", -1f, 1f, MinLabel: "Dark", MaxLabel: "Bright"),
            new(HudConfigOptionKind.Bool, "AutomaticDegrades", "Automatic Degrades"),
            new(HudConfigOptionKind.FloatSlider, "GraphicsPerformance", "Graphics Performance", -1f, 1f, MinLabel: "Speed", MaxLabel: "Detail"),
            new(HudConfigOptionKind.FloatSlider, "DegradeDistance", "Degrade Distance", 0f, 100f, MinLabel: "Close", MaxLabel: "Far"),

            new(HudConfigOptionKind.Header, "", "Texture Options"),
            new(HudConfigOptionKind.Choice, "LandscapeTextureDetail", "Landscape Texture Detail", Choices: TextureDetailChoices),
            new(HudConfigOptionKind.Choice, "EnvironmentTextureDetail", "Environment Texture Detail", Choices: TextureDetailChoices),
            new(HudConfigOptionKind.Choice, "TextureFiltering", "Texture Filtering", Choices: TextureFilterChoices),
            new(HudConfigOptionKind.Choice, "LandscapeDrawDistance", "Landscape Draw Distance", Choices: DrawDistanceChoices),
            new(HudConfigOptionKind.Bool, "BuildingDetailTextures", "Building Detail Textures"),
            new(HudConfigOptionKind.Bool, "MultiPassAlpha", "Multi-Pass Alpha"),

            new(HudConfigOptionKind.Header, "", "Input Options"),
            new(HudConfigOptionKind.FloatSlider, "MouseLookSensitivity", "Mouse Look Sensitivity", 0.01f, 1f),
            new(HudConfigOptionKind.Bool, "InvertMouseY", "Invert Mouse Look Y Axis"),
            new(HudConfigOptionKind.Bool, "TurnWithTheMouse", "Use Mouse Turning"),

            new(HudConfigOptionKind.Header, "", "UI Options"),
            new(HudConfigOptionKind.Choice, "ChatFontFace", "Chat Font Face", Choices: ChatFontFaceChoices),
            new(HudConfigOptionKind.Choice, "ChatFontSize", "Chat Font Size", Choices: ChatFontSizeChoices)
        };

        public static readonly HudChatOptionRow[] ChatOptionRows = BuildChatOptionRows();

        public static readonly ulong[] DefaultChatFilterMasks =
        {
            0x1FBFFFFFFul, // Main (all except Error/bit 26)
            0x0000101Cul,  // Floaty 1: Area Speech + Tells
            0x00040C00ul,  // Floaty 2: Allegiance
            0x00080000ul,  // Floaty 3: Fellowship
            0x78000000ul   // Floaty 4: General + Trade + LFG + Roleplay
        };

        private static HudChatOptionRow[] BuildChatOptionRows()
        {
            var rows = new List<HudChatOptionRow>
            {
                new(true, false, -1, -1, "General Chat Options"),
                new(false, true, 0, 0, "Inactive Opacity"),
                new(false, true, 0, 1, "Active Opacity")
            };
            string[] windowNames = { "Main Chat Window", "Chat Window 1", "Chat Window 2", "Chat Window 3", "Chat Window 4" };
            (string Name, ulong Mask)[] sharedChannels =
            {
                ("Combat", 0x00600040ul),
                ("Magic", 0x00020080ul),
                ("Area Speech", 0x00001004ul),
                ("Tells", 0x00000018ul),
                ("Allegiance", 0x00040C00ul),
                ("Fellowship", 0x00080000ul),
                ("General", 0x08000000ul),
                ("Trade", 0x10000000ul),
                ("LFG", 0x20000000ul),
                ("Roleplay", 0x40000000ul),
                ("Society", 0x100000000ul),
                ("Error", 0x04000000ul)
            };
            for (var w = 0; w < windowNames.Length; w++)
            {
                rows.Add(new(true, false, w, -1, windowNames[w]));
                if (w > 0)
                    rows.Add(new(false, false, w, 0, "Gameplay", 0x83912021ul));
                for (var c = 0; c < sharedChannels.Length; c++)
                    rows.Add(new(false, false, w, c + 1, sharedChannels[c].Name, sharedChannels[c].Mask));
            }
            return rows.ToArray();
        }

        // Character Settings tab (saved vs pending).
        // On every options tab the pending values are the ones in effect.
        // The saved ones are what the page had when it was opened or last applied.
        // retail: UIOption takes a change at once, OptionPage keeps what to restore.
        public CharacterOptions1 SavedOptions1 { get; set; } = DefaultCharacterOptions1;
        public CharacterOptions2 SavedOptions2 { get; set; } = DefaultCharacterOptions2;
        public CharacterOptions1 PendingOptions1 { get; set; } = DefaultCharacterOptions1;
        public CharacterOptions2 PendingOptions2 { get; set; } = DefaultCharacterOptions2;
        public bool CharacterDirty
        {
            get
            {
                foreach (var row in CharacterOptionRows)
                {
                    if (!row.IsHeader && GetPendingCharacterOption(row.Option) != GetSavedCharacterOption(row.Option))
                        return true;
                }

                return false;
            }
        }

        // Chat tab (saved vs pending).
        public float SavedChatInactiveOpacity { get; set; } = 0.5f;
        public float SavedChatActiveOpacity { get; set; } = 1f;
        public float PendingChatInactiveOpacity { get; set; } = 0.5f;
        public float PendingChatActiveOpacity { get; set; } = 1f;
        public ulong[] SavedChatFilters { get; } = { 0x1FBFFFFFFul, 0x0000101Cul, 0x00040C00ul, 0x00080000ul, 0x78000000ul };
        public ulong[] PendingChatFilters { get; } = { 0x1FBFFFFFFul, 0x0000101Cul, 0x00040C00ul, 0x00080000ul, 0x78000000ul };
        public bool ChatDirty { get; set; }

        // Config tab (backed by ClientPreferencesStore snapshot).
        public ClientPreferencesStore SavedPreferences { get; private set; } = new ClientPreferencesStore();
        public ClientPreferencesStore PendingPreferences { get; private set; } = new ClientPreferencesStore();
        public bool ConfigDirty { get; set; }

        public bool GetPendingCharacterOption(CharacterOption option) => CharacterState.HasOption(PendingOptions1, PendingOptions2, option);

        public bool GetSavedCharacterOption(CharacterOption option) => CharacterState.HasOption(SavedOptions1, SavedOptions2, option);

        public static bool GetDefaultCharacterOption(CharacterOption option) => CharacterState.HasOption(DefaultCharacterOptions1, DefaultCharacterOptions2, option);

        public void SetPendingCharacterOption(CharacterOption option, bool value)
        {
            var a1 = option.GetCharacterOptions1Attribute();
            if (a1 != null)
                PendingOptions1 = value ? PendingOptions1 | a1.Option : PendingOptions1 & ~a1.Option;
            var a2 = option.GetCharacterOptions2Attribute();
            if (a2 != null)
                PendingOptions2 = value ? PendingOptions2 | a2.Option : PendingOptions2 & ~a2.Option;
        }

        /// <summary>Takes the options the character has now.</summary>
        public void SyncCharacterOptions(CharacterOptions1 options1, CharacterOptions2 options2)
        {
            PendingOptions1 = options1;
            PendingOptions2 = options2;
        }

        public void LoadPreferences(ClientPreferencesStore store)
        {
            SavedPreferences = store ?? new ClientPreferencesStore();
            PendingPreferences = ClientPreferencesStore.Parse(SavedPreferences.Serialize().Split('\n'));
            ConfigDirty = false;

            SavedChatInactiveOpacity = SavedPreferences.ChatInactiveOpacity;
            SavedChatActiveOpacity = Math.Max(SavedChatInactiveOpacity, SavedPreferences.ChatActiveOpacity);
            PendingChatInactiveOpacity = SavedChatInactiveOpacity;
            PendingChatActiveOpacity = SavedChatActiveOpacity;
            for (var i = 0; i < 5; i++)
            {
                var loaded = SavedPreferences.GetChatWindowFilter(i, DefaultChatFilterMasks[i]);
                SavedChatFilters[i] = (loaded & ~0x1FFul) != 0 ? loaded : ExpandChatOptionMaskToLogTextType(loaded);
                PendingChatFilters[i] = SavedChatFilters[i];
            }
            ChatDirty = false;
        }

        public void SetPendingChatInactiveOpacity(float val)
        {
            PendingChatInactiveOpacity = Math.Clamp(val, 0f, 1f);
            if (PendingChatActiveOpacity < PendingChatInactiveOpacity)
                PendingChatActiveOpacity = PendingChatInactiveOpacity;
            ChatDirty = true;
        }

        public void SetPendingChatActiveOpacity(float val)
        {
            PendingChatActiveOpacity = Math.Clamp(val, 0f, 1f);
            if (PendingChatInactiveOpacity > PendingChatActiveOpacity)
                PendingChatInactiveOpacity = PendingChatActiveOpacity;
            ChatDirty = true;
        }

        /// <summary>
        /// Retail gmChatOptionsUI 64-bit LogTextType bitmask mapping for each of the 9 chat option toggle bits.
        /// Bits 0..8 expand into their full 64-bit ChatMessageType masks; if high bits (>= 9) are already set, the raw 64-bit mask is preserved.
        /// </summary>
        public static ulong ExpandChatOptionMaskToLogTextType(ulong filterMask)
        {
            if ((filterMask & ~0x1FFul) != 0)
                return filterMask;

            ulong result = 0ul;
            if ((filterMask & (1ul << 0)) != 0) // General / Speech
                result |= (1ul << 2) | (1ul << 14) | (1ul << 15) | (1ul << 16) | (1ul << 27) | (1ul << 30);
            if ((filterMask & (1ul << 1)) != 0) // Combat
                result |= (1ul << 6) | (1ul << 21) | (1ul << 22);
            if ((filterMask & (1ul << 2)) != 0) // Tells
                result |= (1ul << 3) | (1ul << 4) | (1ul << 10) | (1ul << 11) | (1ul << 31);
            if ((filterMask & (1ul << 3)) != 0) // Allegiance
                result |= (1ul << 18) | (1ul << 33);
            if ((filterMask & (1ul << 4)) != 0) // Fellowship
                result |= (1ul << 19);
            if ((filterMask & (1ul << 5)) != 0) // Magic
                result |= (1ul << 7);
            if ((filterMask & (1ul << 6)) != 0) // Trade
                result |= (1ul << 28);
            if ((filterMask & (1ul << 7)) != 0) // LFG
                result |= (1ul << 29);
            if ((filterMask & (1ul << 8)) != 0) // System / Broadcast / Society / Misc
                result |= (1ul << 0) | (1ul << 1) | (1ul << 5) | (1ul << 8) | (1ul << 9) | (1ul << 12) | (1ul << 13) | (1ul << 17) | (1ul << 20) | (1ul << 23) | (1ul << 24) | (1ul << 25) | (1ul << 32);
            return result;
        }

        public void ApplyChatToPreferences()
        {
            SavedChatInactiveOpacity = PendingChatInactiveOpacity;
            SavedChatActiveOpacity = PendingChatActiveOpacity;
            SavedPreferences.ChatInactiveOpacity = SavedChatInactiveOpacity;
            SavedPreferences.ChatActiveOpacity = SavedChatActiveOpacity;
            PendingPreferences.ChatInactiveOpacity = SavedChatInactiveOpacity;
            PendingPreferences.ChatActiveOpacity = SavedChatActiveOpacity;
            for (var i = 0; i < 5; i++)
            {
                SavedChatFilters[i] = PendingChatFilters[i];
                SavedPreferences.SetChatWindowFilter(i, SavedChatFilters[i]);
                PendingPreferences.SetChatWindowFilter(i, SavedChatFilters[i]);
            }
            ChatDirty = false;
        }

        public void ResetChatOptions()
        {
            PendingChatInactiveOpacity = SavedChatInactiveOpacity;
            PendingChatActiveOpacity = SavedChatActiveOpacity;
            for (var i = 0; i < 5; i++)
                PendingChatFilters[i] = SavedChatFilters[i];
            ChatDirty = false;
        }

        public void RestoreChatDefaults()
        {
            PendingChatInactiveOpacity = 0.5f;
            PendingChatActiveOpacity = 1f;
            for (var i = 0; i < 5; i++)
                PendingChatFilters[i] = DefaultChatFilterMasks[i];
            ChatDirty = true;
        }

        public void ApplyConfigToPreferences()
        {
            SavedPreferences.StereoSound = PendingPreferences.StereoSound;
            SavedPreferences.EffectSoundEnabled = PendingPreferences.EffectSoundEnabled;
            SavedPreferences.EffectSoundVolume = PendingPreferences.EffectSoundVolume;
            SavedPreferences.AmbientSoundEnabled = PendingPreferences.AmbientSoundEnabled;
            SavedPreferences.AmbientSoundVolume = PendingPreferences.AmbientSoundVolume;
            SavedPreferences.InterfaceSoundEnabled = PendingPreferences.InterfaceSoundEnabled;
            SavedPreferences.InterfaceSoundVolume = PendingPreferences.InterfaceSoundVolume;
            SavedPreferences.PlaySoundOnlyWhenActive = PendingPreferences.PlaySoundOnlyWhenActive;
            SavedPreferences.CameraStiffness = PendingPreferences.CameraStiffness;
            SavedPreferences.CameraAdjustmentSpeed = PendingPreferences.CameraAdjustmentSpeed;
            SavedPreferences.AlignCameraToSlope = PendingPreferences.AlignCameraToSlope;
            SavedPreferences.FieldOfView = PendingPreferences.FieldOfView;
            if (PendingPreferences.HasExplicitResolution)
                SavedPreferences.Resolution = PendingPreferences.Resolution;
            SavedPreferences.FullScreen = PendingPreferences.FullScreen;
            SavedPreferences.SyncToRefresh = PendingPreferences.SyncToRefresh;
            SavedPreferences.ScreenBrightness = PendingPreferences.ScreenBrightness;
            SavedPreferences.AutomaticDegrades = PendingPreferences.AutomaticDegrades;
            SavedPreferences.GraphicsPerformance = PendingPreferences.GraphicsPerformance;
            SavedPreferences.DegradeDistance = PendingPreferences.DegradeDistance;
            SavedPreferences.LandscapeDrawDistance = PendingPreferences.LandscapeDrawDistance;
            SavedPreferences.TextureFiltering = PendingPreferences.TextureFiltering;
            SavedPreferences.LandscapeTextureDetail = PendingPreferences.LandscapeTextureDetail;
            SavedPreferences.EnvironmentTextureDetail = PendingPreferences.EnvironmentTextureDetail;
            SavedPreferences.BuildingDetailTextures = PendingPreferences.BuildingDetailTextures;
            SavedPreferences.MultiPassAlpha = PendingPreferences.MultiPassAlpha;
            SavedPreferences.TurnWithTheMouse = PendingPreferences.TurnWithTheMouse;
            SavedPreferences.InvertMouseY = PendingPreferences.InvertMouseY;
            SavedPreferences.MouseLookSensitivity = PendingPreferences.MouseLookSensitivity;
            SavedPreferences.ShowTooltips = PendingPreferences.ShowTooltips;
            SavedPreferences.TooltipDelay = PendingPreferences.TooltipDelay;
            SavedPreferences.ChatFontFace = PendingPreferences.ChatFontFace;
            SavedPreferences.ChatFontSize = PendingPreferences.ChatFontSize;
            ConfigDirty = false;
        }

        public void ResetConfigOptions()
        {
            PendingPreferences = ClientPreferencesStore.Parse(SavedPreferences.Serialize().Split('\n'));
            ConfigDirty = false;
        }

        public void SnapshotCharacterOptions()
        {
            SavedOptions1 = PendingOptions1;
            SavedOptions2 = PendingOptions2;
        }
    }

    public sealed class HudKeyBindingEntry
    {
        public int Category { get; init; }
        public uint MapId { get; init; }
        public uint ActionId { get; init; }
        /// <summary>The input maps whose bindings a key of this action may not share.</summary>
        public List<uint> ConflictingMaps { get; init; } = new();
        /// <summary>The input map's name, which heads its rows.</summary>
        public string Header { get; init; } = string.Empty;
        public string ActionKey { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
        public string DefaultBind1 { get; init; } = string.Empty;
        public string DefaultBind2 { get; init; } = string.Empty;
        public string DefaultBind3 { get; init; } = string.Empty;
        public string[] Binds { get; } = new string[3];
        public string[] SavedBinds { get; } = new string[3];
    }

    public sealed class HudKeyboardState
    {
        public bool IsOpen { get; set; }
        public int ActiveCategory { get; set; }
        // retail names it after the executable
        public const string DefaultKeymapFile = "Mag-ACClient.keymap";

        // The keymap the bindings were taken from, and the default one while Reset to Defaults isn't saved yet.
        private KeyMap keymap = HudKeyActions.BuildDefaultKeymap();
        private KeyMap restored;

        public string KeymapFile { get; set; } = DefaultKeymapFile;
        public HudKeyBindingEntry AwaitingEntry { get; set; }
        public int AwaitingSlot { get; set; } = -1;
        public List<HudKeyBindingEntry> Entries { get; } = HudKeyActions.BuildDefaultEntries();

        // The maps of a combat mode and of the alternate camera mode take keys only while that mode is on.
        public CombatMode CombatMode { get; set; } = CombatMode.NonCombat;
        public bool AlternateCamera { get; set; }

        public bool Dirty
        {
            get
            {
                // Reset to Defaults also drops what the page doesn't show
                if (restored != null)
                    return true;

                for (var i = 0; i < Entries.Count; i++)
                    for (var s = 0; s < 3; s++)
                        if (!string.Equals(Entries[i].Binds[s], Entries[i].SavedBinds[s], StringComparison.Ordinal))
                            return true;
                return false;
            }
        }

        public static string NormalizeKeymapFilename(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;
            var name = Path.GetFileName(raw.Trim());
            if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return null;
            if (!name.EndsWith(".keymap", StringComparison.OrdinalIgnoreCase))
                name += ".keymap";
            return name;
        }

        public string ResolveKeymapPath(string preferencesDirectory)
        {
            var fileName = NormalizeKeymapFilename(KeymapFile) ?? DefaultKeymapFile;
            var dir = !string.IsNullOrWhiteSpace(preferencesDirectory) ? preferencesDirectory : ClientPaths.UserDataDirectory;
            return Path.Combine(dir, fileName);
        }

        /// <summary>
        /// Takes the bindings of a keymap.
        /// An action without one in it has no key.
        /// </summary>
        public void Apply(KeyMap source)
        {
            keymap = source;
            restored = null;
            var binds = HudKeyActions.ReadBinds(source);
            foreach (var e in Entries)
            {
                binds.TryGetValue((e.MapId, e.ActionId), out var keys);
                for (var s = 0; s < 3; s++)
                    e.SavedBinds[s] = e.Binds[s] = s < keys?.Count ? keys[s].Bind : string.Empty;
            }
            AwaitingEntry = null;
            AwaitingSlot = -1;
        }

        /// <summary>
        /// False, with the bindings left as they are, when there is no such file or it is no keymap.
        /// </summary>
        public bool LoadFromKeymapFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return false;

            try
            {
                if (!KeymapText.TryRead(File.ReadAllText(path), out var read))
                    return false;

                Apply(read);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        // The keymap to save: the one that was loaded, with the page's bindings in place of those it showed of each action.
        // What the page can't show, such as a joystick's or a fourth key, stays.
        private KeyMap BuildKeymap()
        {
            var source = restored ?? keymap;
            var shown = HudKeyActions.ReadBinds(source);
            var result = new KeyMap
            {
                Name = source.Name,
                MapGuid = source.MapGuid,
                Devices = source.Devices,
                MetaKeys = source.MetaKeys,
                InputMaps = source.InputMaps.ToDictionary(map => map.Key, map => new List<KeyMapBinding>(map.Value))
            };
            foreach (var e in Entries)
            {
                if (!result.InputMaps.TryGetValue(e.MapId, out var bindings))
                    result.InputMaps[e.MapId] = bindings = new List<KeyMapBinding>();
                // the page's bindings go where those it showed were, ahead of the ones it didn't
                var at = -1;
                if (shown.TryGetValue((e.MapId, e.ActionId), out var keys))
                {
                    bool Shown(KeyMapBinding b) => b.Unknown == e.ActionId && keys.Exists(k => k.Bind == HudKeyActions.BindName(source, b));
                    at = bindings.FindIndex(Shown);
                    bindings.RemoveAll(Shown);
                }
                if (at < 0)
                    at = bindings.Count;
                foreach (var bind in e.Binds)
                    if (!string.IsNullOrEmpty(bind) && HudKeyActions.TryGetControl(result, bind, out var control))
                        bindings.Insert(at++, HudKeyActions.NewBinding(control, e.ActionId));
            }
            return result;
        }

        /// <summary>
        /// Keeps the bindings, and writes them to the file when there is one to write to.
        /// </summary>
        public void SaveToKeymapFile(string path)
        {
            // taken back from the keymap, so the cells show what a later save will replace
            Apply(BuildKeymap());
            if (string.IsNullOrWhiteSpace(path))
                return;

            // a file that is no keymap may be one a player edited by hand, so it is kept
            if (File.Exists(path) && !KeymapText.TryRead(File.ReadAllText(path), out _))
                File.Copy(path, path + ".bak", overwrite: true);
            ClientPaths.WriteAllTextAtomic(path, KeymapText.Write(keymap));
        }

        public void Revert()
        {
            restored = null;
            for (var i = 0; i < Entries.Count; i++)
                for (var s = 0; s < 3; s++)
                    Entries[i].Binds[s] = Entries[i].SavedBinds[s];
            AwaitingEntry = null;
            AwaitingSlot = -1;
        }

        public void RestoreDefaults()
        {
            // retail: gmKeyboardUI::RestoreDefaultValues drops the whole keymap, also what the page doesn't show
            restored = HudKeyActions.BuildDefaultKeymap();
            for (var i = 0; i < Entries.Count; i++)
            {
                var e = Entries[i];
                e.Binds[0] = e.DefaultBind1;
                e.Binds[1] = e.DefaultBind2;
                e.Binds[2] = e.DefaultBind3;
            }
            AwaitingEntry = null;
            AwaitingSlot = -1;
        }

        public void ClearEntry(HudKeyBindingEntry entry)
        {
            if (entry == null)
                return;
            for (var s = 0; s < 3; s++)
                entry.Binds[s] = string.Empty;
            if (ReferenceEquals(AwaitingEntry, entry))
            {
                AwaitingEntry = null;
                AwaitingSlot = -1;
            }
        }

        public List<(HudKeyBindingEntry Entry, int Slot)> FindConflicts(string keyName, HudKeyBindingEntry excludeEntry, int excludeSlot)
        {
            var result = new List<(HudKeyBindingEntry, int)>();
            if (string.IsNullOrWhiteSpace(keyName))
                return result;
            for (var i = 0; i < Entries.Count; i++)
            {
                var e = Entries[i];
                for (var s = 0; s < 3; s++)
                {
                    if ((ReferenceEquals(e, excludeEntry) && s == excludeSlot)
                        || (excludeEntry != null && !excludeEntry.ConflictingMaps.Contains(e.MapId)))
                        continue;
                    if (string.Equals(e.Binds[s], keyName, StringComparison.OrdinalIgnoreCase))
                        result.Add((e, s));
                }
            }
            return result;
        }

        /// <summary>
        /// Whether the keymap has a way to write the name.
        /// </summary>
        public bool CanBind(string bind) => HudKeyActions.TryGetControl(restored ?? keymap, bind, out _);

        /// <summary>
        /// Whether the name is bound to an action the keyboard page doesn't have, in a map this entry may not share a key with.
        /// </summary>
        public bool IsBoundToFixedAction(string bind, HudKeyBindingEntry entry)
        {
            var current = restored ?? keymap;
            foreach (var mapId in entry.ConflictingMaps)
                if (current.InputMaps.TryGetValue(mapId, out var bindings)
                    // action 1 is DoNothing
                    && bindings.Exists(b => b.Unknown > 1 && string.Equals(HudKeyActions.BindName(current, b), bind, StringComparison.OrdinalIgnoreCase)
                        && !Entries.Exists(e => e.MapId == mapId && e.ActionId == b.Unknown)))
                    return true;
            return false;
        }

        public bool SetSavedBind(string actionKey, int slot, string keyName)
        {
            if (string.IsNullOrEmpty(actionKey) || slot < 0 || slot >= 3)
                return false;
            for (var i = 0; i < Entries.Count; i++)
            {
                if (!string.Equals(Entries[i].ActionKey, actionKey, StringComparison.Ordinal))
                    continue;
                Entries[i].Binds[slot] = keyName ?? string.Empty;
                Entries[i].SavedBinds[slot] = keyName ?? string.Empty;
                return true;
            }
            return false;
        }

        public List<HudKeyBindingEntry> GetCategoryEntries(int category)
        {
            var result = new List<HudKeyBindingEntry>();
            for (var i = 0; i < Entries.Count; i++)
                if (Entries[i].Category == category)
                    result.Add(Entries[i]);
            return result;
        }

        public bool IsActionHeld(string actionKey, Func<string, bool> isKeyNamePressed)
        {
            if (string.IsNullOrEmpty(actionKey) || isKeyNamePressed == null)
                return false;

            for (var i = 0; i < Entries.Count; i++)
            {
                if (!string.Equals(Entries[i].ActionKey, actionKey, StringComparison.Ordinal))
                    continue;

                var binds = Entries[i].SavedBinds;
                for (var s = 0; s < 3; s++)
                {
                    if (string.IsNullOrWhiteSpace(binds[s]))
                        continue;

                    ParseBind(binds[s], out _, out _, out _, out var mainKey);
                    if (mainKey.Length > 0 && isKeyNamePressed(mainKey)
                        && TryResolveAction(mainKey, isKeyNamePressed("Shift"), isKeyNamePressed("Ctrl"), isKeyNamePressed("Alt"), out var resolved)
                        && resolved == actionKey)
                        return true;
                }
                return false;
            }
            return false;
        }

        // 1 while the map's mode is on, -1 while it is off, 0 for a map that always takes keys.
        private int MapRank(uint mapId) => mapId switch
        {
            HudKeyActions.MeleeMap => CombatMode == CombatMode.Melee ? 1 : -1,
            HudKeyActions.MissileMap => CombatMode == CombatMode.Missile ? 1 : -1,
            HudKeyActions.MagicMap => CombatMode == CombatMode.Magic ? 1 : -1,
            HudKeyActions.AlternateCameraMap => AlternateCamera ? 1 : -1,
            _ => 0
        };

        // retail: QualifiedControl::IsBetterMatch, a binding applies when its modifiers are among those held, and the one asking for most wins.
        // Between equals, the map of the mode that is on wins.
        public bool TryResolveAction(string keyName, bool shift, bool ctrl, bool alt, out string actionKey)
        {
            actionKey = null;
            if (string.IsNullOrWhiteSpace(keyName))
                return false;

            var best = -1;
            for (var i = 0; i < Entries.Count; i++)
            {
                var entry = Entries[i];
                var mapRank = MapRank(entry.MapId);
                if (mapRank < 0)
                    continue;
                for (var s = 0; s < 3; s++)
                {
                    var bind = entry.SavedBinds[s];
                    if (string.IsNullOrWhiteSpace(bind) || bind[0] == '/')
                        continue;

                    ParseBind(bind, out var reqShift, out var reqCtrl, out var reqAlt, out var mainKey);
                    if (!string.Equals(mainKey, keyName, StringComparison.OrdinalIgnoreCase)
                        || (reqShift && !shift) || (reqCtrl && !ctrl) || (reqAlt && !alt))
                        continue;

                    var rank = ((reqShift ? 1 : 0) + (reqCtrl ? 1 : 0) + (reqAlt ? 1 : 0)) * 2 + mapRank;
                    if (rank > best)
                    {
                        best = rank;
                        actionKey = entry.ActionKey;
                    }
                }
            }
            return actionKey != null;
        }

        private static void ParseBind(string bind, out bool shift, out bool ctrl, out bool alt, out string mainKey)
        {
            shift = false;
            ctrl = false;
            alt = false;
            mainKey = bind.Trim();
            if (!mainKey.Contains('+', StringComparison.Ordinal))
                return;

            var parts = mainKey.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (var i = 0; i < parts.Length - 1; i++)
            {
                if (parts[i].Equals("Shift", StringComparison.OrdinalIgnoreCase))
                    shift = true;
                else if (parts[i].Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || parts[i].Equals("Control", StringComparison.OrdinalIgnoreCase))
                    ctrl = true;
                else if (parts[i].Equals("Alt", StringComparison.OrdinalIgnoreCase))
                    alt = true;
            }
            mainKey = parts.Length > 0 ? parts[^1] : string.Empty;
        }
    }
}
