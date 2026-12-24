using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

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
        public string KeymapFile { get; set; } = "ac.keymap";
        public HudKeyBindingEntry AwaitingEntry { get; set; }
        public int AwaitingSlot { get; set; } = -1;
        public List<HudKeyBindingEntry> Entries { get; } = BuildDefaultEntries();

        public bool Dirty
        {
            get
            {
                for (var i = 0; i < Entries.Count; i++)
                    for (var s = 0; s < 3; s++)
                        if (!string.Equals(Entries[i].Binds[s], Entries[i].SavedBinds[s], StringComparison.Ordinal))
                            return true;
                return false;
            }
        }

        private static List<HudKeyBindingEntry> BuildDefaultEntries()
        {
            static HudKeyBindingEntry Make(int cat, string key, string label, string b1, string b2 = "", string b3 = "")
            {
                var e = new HudKeyBindingEntry { Category = cat, ActionKey = key, Label = label, DefaultBind1 = b1, DefaultBind2 = b2, DefaultBind3 = b3 };
                e.Binds[0] = e.SavedBinds[0] = b1;
                e.Binds[1] = e.SavedBinds[1] = b2;
                e.Binds[2] = e.SavedBinds[2] = b3;
                return e;
            }

            return new List<HudKeyBindingEntry>
            {
                // 0: Movement (deliberate deviation: S = MoveBackward and X = MovementStop; see docs/INTENDED-DEVIATIONS.md)
                Make(0, "MoveForward", "Move Forward", "W", "Up"),
                Make(0, "MoveBackward", "Move Backward", "S", "Down"),
                Make(0, "MovementStop", "Stop Movement", "X"),
                Make(0, "TurnLeft", "Turn Left", "A", "Left"),
                Make(0, "TurnRight", "Turn Right", "D", "Right"),
                Make(0, "SidestepLeft", "Sidestep Left", "Z"),
                Make(0, "SidestepRight", "Sidestep Right", "C"),
                Make(0, "Jump", "Jump", "Space"),
                Make(0, "ToggleRun", "Walk / Run", "Shift"),
                Make(0, "AutoRun", "Auto-Run", "Q"),
                // 1: Camera (retail DefaultMap 0x14000002: NUMPADMINUS = CameraMoveToward, NUMPADPLUS = CameraMoveAway)
                Make(1, "CameraZoomIn", "Zoom In", "NumSubtract"),
                Make(1, "CameraZoomOut", "Zoom Out", "NumAdd"),
                Make(1, "CameraUp", "Tilt Camera Up", "Num8"),
                Make(1, "CameraDown", "Tilt Camera Down", "Num2"),
                Make(1, "CameraLeft", "Rotate Camera Left", "Num4"),
                Make(1, "CameraRight", "Rotate Camera Right", "Num6"),
                Make(1, "CameraFirstPerson", "First-Person View", "NumDecimal"),
                Make(1, "CameraCenter", "Reset Camera", "Num0"),
                Make(1, "CameraLookDown", "Look Down", "Num5"),
                Make(1, "CameraMapMode", "Overhead View", "NumEnter"),
                Make(1, "CameraAlternate", "Arrows Move Camera (Hold)", "NumDivide", "F2"),
                // 2: Combat
                Make(2, "ToggleCombat", "Toggle Combat Mode", "`"),
                Make(2, "AttackHigh", "High Attack", "PageDown"),
                Make(2, "AttackMedium", "Medium Attack", "End"),
                Make(2, "AttackLow", "Low Attack", "Delete"),
                Make(2, "StepPowerUp", "Increase Power / Next Spell Tab", "PageUp"),
                Make(2, "StepPowerDown", "Decrease Power / Prev Spell Tab", "Insert"),
                Make(2, "NextEnemy", "Select Next Enemy", "Semicolon"),
                Make(2, "PrevEnemy", "Select Previous Enemy", "L"),
                Make(2, "ClosestMonster", "Select Closest Monster", "Apostrophe"),
                Make(2, "ClosestEnemy", "Select Closest Compass Item", "Backspace"),
                Make(2, "PrevCompassItem", "Select Previous Compass Item", "Minus"),
                Make(2, "NextCompassItem", "Select Next Compass Item", "Equal"),
                Make(2, "ClosestItem", "Select Closest Item", "BackSlash"),
                Make(2, "PrevItem", "Select Previous Item", "LeftBracket"),
                Make(2, "NextItem", "Select Next Item", "RightBracket"),
                Make(2, "ClosestPlayer", "Select Closest Player", "Slash"),
                Make(2, "PrevPlayer", "Select Previous Player", "Comma"),
                Make(2, "NextPlayer", "Select Next Player", "Period"),
                Make(2, "PreviousSelection", "Previous Selection", "P"),
                Make(2, "SelectLastAttacker", "Select Last Attacker", "Home"),
                Make(2, "SelectClosestCorpse", "Select Closest Corpse", ""),
                Make(2, "SelectNextCorpse", "Select Next Corpse", ""),
                Make(2, "UseClosestCorpse", "Use Closest Corpse", ""),
                Make(2, "UseNextCorpse", "Use Next Corpse", ""),
                Make(2, "SelectNextFellow", "Select Next Fellow", "M"),
                Make(2, "SelectPrevFellow", "Select Previous Fellow", "N"),
                // 3: UI (retail gmDefaultMap 0x14000000 Map 0x10000009)
                Make(3, "ToggleAllegiance", "Allegiance Panel", "F3"),
                Make(3, "ToggleFellowship", "Fellowship Panel", "F4"),
                Make(3, "ToggleSpellbook", "Spellbook Panel", "F5"),
                Make(3, "ToggleComponents", "Spell Components Panel", "F6"),
                Make(3, "ToggleQuest", "Quest / Journal Panel", "F7"),
                Make(3, "ToggleAttributes", "Attributes Panel", "F8"),
                Make(3, "ToggleSkills", "Skills Panel", "F9"),
                Make(3, "ToggleMap", "World Map Panel", "F10"),
                Make(3, "ToggleOptions", "Options Panel", "F11"),
                Make(3, "ToggleInventory", "Inventory Panel", "F12"),
                Make(3, "ToggleCharacter", "Character Panel", ""),
                Make(3, "ToggleSocial", "Social Panel", ""),
                Make(3, "ToggleFloatChat1", "Floating Chat Window 1", ""),
                Make(3, "ToggleFloatChat2", "Floating Chat Window 2", ""),
                Make(3, "ToggleFloatChat3", "Floating Chat Window 3", ""),
                Make(3, "ToggleFloatChat4", "Floating Chat Window 4", ""),
                Make(3, "Examine", "Examine Selection", "E"),
                Make(3, "Screenshot", "Take Screenshot", "NumMultiply"),
                Make(3, "ToggleChatEntry", "Start / Stop Typing", "Tab"),
                Make(3, "StartCommand", "Start a Command", ""),
                Make(3, "ReplyTell", "Reply to Last Tell", ""),
                Make(3, "ReplyMonarch", "Reply to Monarch", ""),
                Make(3, "ReplyPatron", "Reply to Patron", ""),
                Make(3, "TellSelected", "Tell to Selected", ""),
                // 4: Character
                Make(4, "UseSelection", "Use Selected Item", "R"),
                Make(4, "PickupSelection", "Put in Backpack", "F"),
                Make(4, "SplitStack", "Split Selected Stack", "T"),
                Make(4, "CastSpell", "Cast Selected Spell", ""),
                Make(4, "TargetSelf", "Select Self", ""),
                Make(4, "Shortcut1", "Shortcut 1", "1"),
                Make(4, "Shortcut2", "Shortcut 2", "2"),
                Make(4, "Shortcut3", "Shortcut 3", "3"),
                Make(4, "Shortcut4", "Shortcut 4", "4"),
                Make(4, "Shortcut5", "Shortcut 5", "5"),
                Make(4, "Shortcut6", "Shortcut 6", "6"),
                Make(4, "Shortcut7", "Shortcut 7", "7"),
                Make(4, "Shortcut8", "Shortcut 8", "8"),
                Make(4, "Shortcut9", "Shortcut 9", "9"),
                Make(4, "Shortcut10", "Shortcut 10", "Alt+1"),
                Make(4, "Shortcut11", "Shortcut 11", "Alt+2"),
                Make(4, "Shortcut12", "Shortcut 12", "Alt+3"),
                Make(4, "Shortcut13", "Shortcut 13", "Alt+4"),
                Make(4, "Shortcut14", "Shortcut 14", "Alt+5"),
                Make(4, "Shortcut15", "Shortcut 15", "Alt+6"),
                Make(4, "Shortcut16", "Shortcut 16", "Alt+7"),
                Make(4, "Shortcut17", "Shortcut 17", "Alt+8"),
                Make(4, "Shortcut18", "Shortcut 18", "Alt+9"),
                Make(4, "SelectShortcut1", "Select Shortcut 1", ""),
                Make(4, "SelectShortcut2", "Select Shortcut 2", ""),
                Make(4, "SelectShortcut3", "Select Shortcut 3", ""),
                Make(4, "SelectShortcut4", "Select Shortcut 4", ""),
                Make(4, "SelectShortcut5", "Select Shortcut 5", ""),
                Make(4, "SelectShortcut6", "Select Shortcut 6", ""),
                Make(4, "SelectShortcut7", "Select Shortcut 7", ""),
                Make(4, "SelectShortcut8", "Select Shortcut 8", ""),
                Make(4, "SelectShortcut9", "Select Shortcut 9", ""),
                Make(4, "SelectShortcut10", "Select Shortcut 10", ""),
                Make(4, "SelectShortcut11", "Select Shortcut 11", ""),
                Make(4, "SelectShortcut12", "Select Shortcut 12", ""),
                Make(4, "SelectShortcut13", "Select Shortcut 13", ""),
                Make(4, "SelectShortcut14", "Select Shortcut 14", ""),
                Make(4, "SelectShortcut15", "Select Shortcut 15", ""),
                Make(4, "SelectShortcut16", "Select Shortcut 16", ""),
                Make(4, "SelectShortcut17", "Select Shortcut 17", ""),
                Make(4, "SelectShortcut18", "Select Shortcut 18", ""),
                Make(4, "CreateShortcut", "Create Shortcut", "0"),
                Make(4, "PutInMainPack", "Put in Main Pack", ""),
                Make(4, "GiveSelection", "Give Selection", ""),
                Make(4, "DropSelection", "Drop Selection", ""),
                // 5: Emotes & Postures (retail gmDefaultMap Map 0x00000004 & 0x10000006)
                Make(5, "EmoteWave", "Wave", "J"),
                Make(5, "EmoteBow", "Bow", ""),
                Make(5, "EmoteCheer", "Cheer", "O"),
                Make(5, "EmoteLaugh", "Laugh", "I"),
                Make(5, "EmoteCry", "Cry", "U"),
                Make(5, "EmoteSit", "Sit", "G"),
                Make(5, "EmoteCrouch", "Crouch", "H"),
                Make(5, "EmoteSleep", "Sleep", "B"),
                Make(5, "EmoteReady", "Ready", "Y"),
                Make(5, "EmotePoint", "Point", "K"),
                Make(5, "EmoteSalute", "Salute", "")
            };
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
            var fileName = NormalizeKeymapFilename(KeymapFile) ?? "ac.keymap";
            var dir = !string.IsNullOrWhiteSpace(preferencesDirectory) ? preferencesDirectory : ClientPaths.UserDataDirectory;
            return Path.Combine(dir, fileName);
        }

        public void LoadFromKeymapFile(string path, ClientPreferencesStore fallbackPrefs = null)
        {
            if (fallbackPrefs != null)
                KeymapFile = fallbackPrefs.KeymapFile;

            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                try
                {
                    var map = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
                    foreach (var raw in File.ReadLines(path))
                    {
                        var line = raw.Trim();
                        if (line.Length == 0 || line[0] == ';' || line[0] == '#')
                            continue;
                        var eq = line.IndexOf('=');
                        if (eq <= 0)
                            continue;
                        var actionKey = line.Substring(0, eq).Trim();
                        var slots = line.Substring(eq + 1).Split('|');
                        map[actionKey] = slots;
                    }

                    for (var i = 0; i < Entries.Count; i++)
                    {
                        var e = Entries[i];
                        if (map.TryGetValue(e.ActionKey, out var slots))
                        {
                            e.SavedBinds[0] = e.Binds[0] = slots.Length > 0 ? slots[0].Trim() : string.Empty;
                            e.SavedBinds[1] = e.Binds[1] = slots.Length > 1 ? slots[1].Trim() : string.Empty;
                            e.SavedBinds[2] = e.Binds[2] = slots.Length > 2 ? slots[2].Trim() : string.Empty;
                        }
                        else
                        {
                            e.SavedBinds[0] = e.Binds[0] = e.DefaultBind1;
                            e.SavedBinds[1] = e.Binds[1] = e.DefaultBind2;
                            e.SavedBinds[2] = e.Binds[2] = e.DefaultBind3;
                        }
                    }

                    AwaitingEntry = null;
                    AwaitingSlot = -1;
                    return;
                }
                catch (IOException)
                {
                }
            }

            if (fallbackPrefs != null)
                LoadFromPreferences(fallbackPrefs);
        }

        public void SaveToKeymapFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;

            var sb = new StringBuilder();
            for (var i = 0; i < Entries.Count; i++)
            {
                var e = Entries[i];
                for (var s = 0; s < 3; s++)
                    e.SavedBinds[s] = e.Binds[s];
                sb.Append(e.ActionKey).Append('=').Append(e.Binds[0]).Append('|').Append(e.Binds[1]).Append('|').AppendLine(e.Binds[2]);
            }

            ClientPaths.WriteAllTextAtomic(path, sb.ToString());
            AwaitingEntry = null;
            AwaitingSlot = -1;
        }

        public void LoadFromPreferences(ClientPreferencesStore prefs)
        {
            if (prefs == null)
                return;
            KeymapFile = prefs.KeymapFile;
            for (var i = 0; i < Entries.Count; i++)
            {
                var e = Entries[i];
                e.SavedBinds[0] = e.Binds[0] = prefs.GetKeyBinding(e.ActionKey, 0, e.DefaultBind1);
                e.SavedBinds[1] = e.Binds[1] = prefs.GetKeyBinding(e.ActionKey, 1, e.DefaultBind2);
                e.SavedBinds[2] = e.Binds[2] = prefs.GetKeyBinding(e.ActionKey, 2, e.DefaultBind3);
            }
            AwaitingEntry = null;
            AwaitingSlot = -1;
        }

        public void SaveToPreferences(ClientPreferencesStore prefs)
        {
            if (prefs == null)
                return;
            prefs.KeymapFile = KeymapFile;
            for (var i = 0; i < Entries.Count; i++)
            {
                var e = Entries[i];
                for (var s = 0; s < 3; s++)
                {
                    e.SavedBinds[s] = e.Binds[s];
                    prefs.SetKeyBinding(e.ActionKey, s, e.Binds[s]);
                }
            }
            AwaitingEntry = null;
            AwaitingSlot = -1;
        }

        public void Revert()
        {
            for (var i = 0; i < Entries.Count; i++)
                for (var s = 0; s < 3; s++)
                    Entries[i].Binds[s] = Entries[i].SavedBinds[s];
            AwaitingEntry = null;
            AwaitingSlot = -1;
        }

        public void RestoreDefaults()
        {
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
                    if (ReferenceEquals(e, excludeEntry) && s == excludeSlot)
                        continue;
                    if (string.Equals(e.Binds[s], keyName, StringComparison.OrdinalIgnoreCase))
                        result.Add((e, s));
                }
            }
            return result;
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

        public bool IsActionHeld(string actionKey, Func<string, bool> isKeyNamePressed, bool allowAlt = false)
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
                    var bind = binds[s];
                    if (string.IsNullOrWhiteSpace(bind))
                        continue;

                    if (MatchHeldBind(bind, isKeyNamePressed, allowAlt))
                        return true;
                }
                return false;
            }
            return false;
        }

        public bool TryResolveAction(string keyName, bool shift, bool ctrl, bool alt, out string actionKey)
        {
            actionKey = null;
            if (string.IsNullOrWhiteSpace(keyName))
                return false;

            string bareMatch = null;
            for (var i = 0; i < Entries.Count; i++)
            {
                var entry = Entries[i];
                for (var s = 0; s < 3; s++)
                {
                    var bind = entry.SavedBinds[s];
                    if (string.IsNullOrWhiteSpace(bind) || bind[0] == '/')
                        continue;

                    ParseBind(bind, out var reqShift, out var reqCtrl, out var reqAlt, out var mainKey);
                    if (!string.Equals(mainKey, keyName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (reqShift || reqCtrl || reqAlt)
                    {
                        if (reqShift == shift && reqCtrl == ctrl && reqAlt == alt)
                        {
                            actionKey = entry.ActionKey;
                            return true;
                        }
                    }
                    else if (!ctrl && !alt && bareMatch == null)
                        bareMatch = entry.ActionKey;
                }
            }

            if (bareMatch != null)
            {
                actionKey = bareMatch;
                return true;
            }
            return false;
        }

        private static bool MatchHeldBind(string bind, Func<string, bool> isKeyNamePressed, bool allowAlt)
        {
            ParseBind(bind, out var reqShift, out var reqCtrl, out var reqAlt, out var mainKey);
            if (string.IsNullOrEmpty(mainKey) || !isKeyNamePressed(mainKey))
                return false;
            if (reqShift && !isKeyNamePressed("Shift"))
                return false;
            var mainIsCtrl = mainKey.Equals("Ctrl", StringComparison.OrdinalIgnoreCase);
            if (!mainIsCtrl && reqCtrl != isKeyNamePressed("Ctrl"))
                return false;
            var mainIsAlt = mainKey.Equals("Alt", StringComparison.OrdinalIgnoreCase);
            if (!mainIsAlt && (reqAlt ? !isKeyNamePressed("Alt") : (!allowAlt && isKeyNamePressed("Alt"))))
                return false;
            return true;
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
