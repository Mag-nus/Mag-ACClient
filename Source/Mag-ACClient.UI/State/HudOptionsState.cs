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
    /// <param name="Token">The retail name of the label in the string table. The help is under the same name with _Help.</param>
    public readonly record struct HudCharOptionRow(bool IsHeader, string Label, CharacterOption Option = default, string Token = null);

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
        string MaxLabel = null,
        string Token = null,
        string SliderToken = null,
        string ChoiceTokenPrefix = null);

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

    public readonly record struct HudChatOptionRow(bool IsHeader, bool IsSlider, int WindowIndex, int ChannelBit, string Label, ulong ChannelMask = 0ul, string Token = null);

    public sealed class HudOptionsState
    {
        public static readonly CharacterOptions1 DefaultCharacterOptions1 = (CharacterOptions1)1355064650;
        // Retail EoR 11.6096 PlayerModule::PlayerModule defaults HearPKDeath (0x02000000) ON (0x02948700).
        public static readonly CharacterOptions2 DefaultCharacterOptions2 = (CharacterOptions2)0x02948700;

        // Retail EoR 11.6096 gmCharacterSettingsUI::InitOptions — all 50 toggles grouped in their exact 6 sections.
        public static readonly HudCharOptionRow[] CharacterOptionRows =
        {
            new(true, "User Interface Behavior", Token: "ID_CharacterOption_UIBehavior_Section"),
            new(false, "Keep Combat Targets in View", CharacterOption.KeepCombatTargetsInView, "ID_PlayerOption_ViewCombatTarget"),
            new(false, "Salvage Multiple Materials at Once", CharacterOption.SalvageMultipleMaterialsAtOnce, "ID_PlayerOption_SalvageMultiple"),
            new(false, "Use Main Pack as Default for Picking Up Items", CharacterOption.UseMainPackAsDefaultForPickingUpItems, "ID_PlayerOption_MainPackPreferred"),

            new(true, "User Interface Display", Token: "ID_CharacterOption_UIDisplay_Section"),
            new(false, "Vivid Targeting Indicator", CharacterOption.VividTargetingIndicator, "ID_PlayerOption_VividTargetingIndicator"),
            new(false, "Display 3D Tooltips", CharacterOption.Display3dTooltips, "ID_PlayerOption_ShowTooltips"),
            new(false, "Show Coordinates by the Radar", CharacterOption.ShowCoordinatesByTheRadar, "ID_PlayerOption_CoordinatesOnRadar"),
            new(false, "Side By Side Vitals", CharacterOption.SideBySideVitals, "ID_PlayerOption_SideBySideVitals"),
            new(false, "Display Spell Durations", CharacterOption.DisplaySpellDurations, "ID_PlayerOption_SpellDuration"),
            new(false, "Disable Most Weather Effects", CharacterOption.DisableMostWeatherEffects, "ID_PlayerOption_DisableMostWeatherEffects"),
            new(false, "Disable Distance Fog", CharacterOption.DisableDistanceFog, "ID_PlayerOption_DisableDistanceFog"),
            new(false, "Always Daylight Outdoors", CharacterOption.AlwaysDaylightOutdoors, "ID_PlayerOption_PersistentAtDay"),
            new(false, "Disable House Restriction Effects", CharacterOption.DisableHouseRestrictionEffects, "ID_PlayerOption_DisableHouseRestrictionEffects"),
            new(false, "Use Crafting Chance of Success Dialog", CharacterOption.UseCraftingChanceOfSuccessDialog, "ID_PlayerOption_UseCraftSuccessDialog"),
            new(false, "Confirm Use of Rare Gems", CharacterOption.ConfirmUseOfRareGems, "ID_PlayerOption_ConfirmVolatileRareUse"),
            new(false, "Display Timestamps", CharacterOption.DisplayTimestamps, "ID_PlayerOption_DisplayTimeStamps"),
            new(false, "Filter Language", CharacterOption.FilterLanguage, "ID_PlayerOption_FilterLanguage"),
            new(false, "Show Your Helm or Head Gear", CharacterOption.ShowYourHelmOrHeadGear, "ID_PlayerOption_ShowHelm"),
            new(false, "Show Your Cloak", CharacterOption.ShowYourCloak, "ID_PlayerOption_ShowCloak"),

            new(true, "Grouping", Token: "ID_CharacterOption_Grouping_Section"),
            new(false, "Ignore Allegiance Requests", CharacterOption.IgnoreAllegianceRequests, "ID_PlayerOption_IgnoreAllegianceRequests"),
            new(false, "Ignore Fellowship Requests", CharacterOption.IgnoreFellowshipRequests, "ID_PlayerOption_IgnoreFellowshipRequests"),
            new(false, "Show Allegiance Logons", CharacterOption.ShowAllegianceLogons, "ID_PlayerOption_DisplayAllegianceLogonNotifications"),
            new(false, "Share Fellowship Exp and Luminance", CharacterOption.ShareFellowshipExpAndLuminance, "ID_PlayerOption_FellowshipShareXP"),
            new(false, "Share Fellowship Loot", CharacterOption.ShareFellowshipLoot, "ID_PlayerOption_FellowshipShareLoot"),
            new(false, "Automatically Accept Fellowship Requests", CharacterOption.AutomaticallyAcceptFellowshipRequests, "ID_PlayerOption_FellowshipAutoAcceptRequests"),

            new(true, "Other Players", Token: "ID_CharacterOption_OtherPlayers_Section"),
            new(false, "Accept Corpse Looting Permissions", CharacterOption.AcceptCorpseLootingPermissions, "ID_PlayerOption_AcceptLootPermits"),
            new(false, "Attempt to Deceive Other Players", CharacterOption.AttemptToDeceiveOtherPlayers, "ID_PlayerOption_UseDeception"),
            new(false, "Let Other Players Give You Items", CharacterOption.LetOtherPlayersGiveYouItems, "ID_PlayerOption_AllowGive"),
            new(false, "Ignore All Trade Requests", CharacterOption.IgnoreAllTradeRequests, "ID_PlayerOption_IgnoreTradeRequests"),
            new(false, "Drag Item to Player Opens Trade", CharacterOption.DragItemToPlayerOpensTrade, "ID_PlayerOption_DragItemOnPlayerOpensSecureTrade"),
            new(false, "Allow Others to See Your Date of Birth", CharacterOption.AllowOthersToSeeYourDateOfBirth, "ID_PlayerOption_DisplayDateOfBirth"),
            new(false, "Allow Others to See Your Age", CharacterOption.AllowOthersToSeeYourAge, "ID_PlayerOption_DisplayAge"),
            new(false, "Allow Others to See Your Chess Rank", CharacterOption.AllowOthersToSeeYourChessRank, "ID_PlayerOption_DisplayChessRank"),
            new(false, "Allow Others to See Your Fishing Skill", CharacterOption.AllowOthersToSeeYourFishingSkill, "ID_PlayerOption_DisplayFishingSkill"),
            new(false, "Allow Others to See Your Number of Deaths", CharacterOption.AllowOthersToSeeYourNumberOfDeaths, "ID_PlayerOption_DisplayNumberDeaths"),
            new(false, "Allow Others to See Your Number of Titles", CharacterOption.AllowOthersToSeeYourNumberOfTitles, "ID_PlayerOption_DisplayNumberCharacterTitles"),

            new(true, "Character Behavior", Token: "ID_CharacterOption_CharacterBehavior_Section"),
            new(false, "Run as Default Movement", CharacterOption.RunAsDefaultMovement, "ID_PlayerOption_ToggleRun"),
            new(false, "Advanced Combat Interface", CharacterOption.AdvancedCombatInterface, "ID_PlayerOption_AdvancedCombatUI"),
            new(false, "Auto-Target", CharacterOption.AutoTarget, "ID_PlayerOption_AutoTarget"),
            new(false, "Auto-Repeat Attacks", CharacterOption.AutoRepeatAttacks, "ID_PlayerOption_AutoRepeatAttack"),
            new(false, "Use Charge Attack", CharacterOption.UseChargeAttack, "ID_PlayerOption_UseChargeAttack"),
            new(false, "Lead Missile Targets", CharacterOption.LeadMissileTargets, "ID_PlayerOption_LeadMissileTargets"),
            new(false, "Use Fast Missiles", CharacterOption.UseFastMissiles, "ID_PlayerOption_UseFastMissiles"),

            new(true, "Chat", Token: "ID_CharacterOption_Chat_Section"),
            new(false, "Stay in Chat Mode After Sending Message", CharacterOption.StayInChatModeAfterSendingMessage, "ID_PlayerOption_StayInChatMode"),
            new(false, "Listen to Allegiance Chat", CharacterOption.ListenToAllegianceChat, "ID_PlayerOption_HearAllegianceChat"),
            new(false, "Listen to General Chat", CharacterOption.ListenToGeneralChat, "ID_PlayerOption_HearGeneralChat"),
            new(false, "Listen to Trade Chat", CharacterOption.ListenToTradeChat, "ID_PlayerOption_HearTradeChat"),
            new(false, "Listen to LFG Chat", CharacterOption.ListenToLFGChat, "ID_PlayerOption_HearLFGChat"),
            new(false, "Listen to Roleplay Chat", CharacterOption.ListenToRoleplayChat, "ID_PlayerOption_HearRoleplayChat"),
            new(false, "Listen to Society Chat", CharacterOption.ListenToSocietyChat, "ID_PlayerOption_HearSocietyChat"),
            new(false, "Hear PK Deaths", CharacterOption.ListenToPKDeathMessages, "ID_PlayerOption_HearPKDeaths")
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
            new(HudConfigOptionKind.Header, "", "Sound Options", Token: "ID_Sound_SoundSection"),
            new(HudConfigOptionKind.Choice, "SoundFeatures", "Sound Features", Choices: SoundFeatureChoices, Token: "ID_Sound_SoundFeatures", ChoiceTokenPrefix: "ID_Sound_"),
            new(HudConfigOptionKind.BoolSlider, "EffectSound", "Sound Effects", 0f, 1f, Token: "ID_Sound_DisableSound", SliderToken: "ID_Sound_EffectVolume"),
            new(HudConfigOptionKind.BoolSlider, "AmbientSound", "Ambient Sounds", 0f, 1f, Token: "ID_Sound_DisableAmbientSound", SliderToken: "ID_Sound_AmbientVolume"),
            new(HudConfigOptionKind.BoolSlider, "InterfaceSound", "Interface Sounds", 0f, 1f, Token: "ID_Sound_DisableInterfaceSound", SliderToken: "ID_Sound_InterfaceVolume"),
            new(HudConfigOptionKind.Bool, "PlaySoundOnlyWhenActive", "Play Sound Only When Active", Token: "ID_Sound_NoFocusNoSound"),

            new(HudConfigOptionKind.Header, "", "Camera Options", Token: "ID_Camera_CameraSection"),
            new(HudConfigOptionKind.FloatSlider, "CameraStiffness", "Camera Stiffness", 0.2857f, 1f, MinLabel: "Soft", MaxLabel: "Hard", Token: "ID_Camera_Stiffness"),
            new(HudConfigOptionKind.FloatSlider, "CameraAdjustmentSpeed", "Camera Adjustment Speed", 5f, 80f, MinLabel: "Slow", MaxLabel: "Fast", Token: "ID_Camera_AdjustmentSpeed"),
            new(HudConfigOptionKind.FloatSlider, "FieldOfView", "Field of View", 10f, 160f, MinLabel: "Narrow", MaxLabel: "Wide", Token: "ID_Graphics_FieldOfView"),
            new(HudConfigOptionKind.Bool, "AlignCameraToSlope", "Align Camera to Slope", Token: "ID_Camera_AlignToSlope"),

            new(HudConfigOptionKind.Header, "", "Graphics Options", Token: "ID_Graphics_GraphicsSection"),
            new(HudConfigOptionKind.Choice, "Resolution", "Resolution", Choices: ResolutionChoices, Token: "ID_Rendering_DisplayResolution"),
            new(HudConfigOptionKind.Bool, "FullScreen", "Full Screen", Token: "ID_Rendering_FullScreen"),
            new(HudConfigOptionKind.Bool, "SyncToRefresh", "Sync to Refresh", Token: "ID_Rendering_SyncToDisplayRefresh"),
            new(HudConfigOptionKind.FloatSlider, "ScreenBrightness", "Screen Brightness", -1f, 1f, MinLabel: "Dark", MaxLabel: "Bright", Token: "ID_Graphics_ScreenBrightness"),
            new(HudConfigOptionKind.Bool, "AutomaticDegrades", "Automatic Degrades", Token: "ID_Graphics_AdaptiveDegrade"),
            new(HudConfigOptionKind.FloatSlider, "GraphicsPerformance", "Graphics Performance", -1f, 1f, MinLabel: "Speed", MaxLabel: "Detail", Token: "ID_Graphics_AdaptiveDegradeBias"),
            new(HudConfigOptionKind.FloatSlider, "DegradeDistance", "Degrade Distance", 0f, 100f, MinLabel: "Close", MaxLabel: "Far", Token: "ID_Graphics_DegradeDistance"),

            new(HudConfigOptionKind.Header, "", "Texture Options", Token: "ID_Graphics_TextureSection"),
            new(HudConfigOptionKind.Choice, "LandscapeTextureDetail", "Landscape Texture Detail", Choices: TextureDetailChoices, Token: "ID_Graphics_LandscapeTextureDetail", ChoiceTokenPrefix: "ID_Graphics_Value_"),
            new(HudConfigOptionKind.Choice, "EnvironmentTextureDetail", "Environment Texture Detail", Choices: TextureDetailChoices, Token: "ID_Graphics_EnvironmentTextureDetail", ChoiceTokenPrefix: "ID_Graphics_Value_"),
            new(HudConfigOptionKind.Choice, "TextureFiltering", "Texture Filtering", Choices: TextureFilterChoices, Token: "ID_Graphics_TextureFiltering", ChoiceTokenPrefix: "ID_Graphics_TextureFiltering_"),
            new(HudConfigOptionKind.Choice, "LandscapeDrawDistance", "Landscape Draw Distance", Choices: DrawDistanceChoices, Token: "ID_Graphics_LandscapeDrawDistance", ChoiceTokenPrefix: "ID_Graphics_Value_"),
            new(HudConfigOptionKind.Bool, "BuildingDetailTextures", "Building Detail Textures", Token: "ID_Graphics_BuildingDetailTextures"),
            new(HudConfigOptionKind.Bool, "MultiPassAlpha", "Multi-Pass Alpha", Token: "ID_Graphics_MultiPassAlpha"),

            new(HudConfigOptionKind.Header, "", "Input Options", Token: "ID_Input_InputSection"),
            new(HudConfigOptionKind.FloatSlider, "MouseLookSensitivity", "Mouse Look Sensitivity", 0.01f, 1f, Token: "ID_Input_MouseLookSensitivity"),
            new(HudConfigOptionKind.Bool, "InvertMouseY", "Invert Mouse Look Y Axis", Token: "ID_Input_InvertMouseLookYAxis"),
            new(HudConfigOptionKind.Bool, "TurnWithTheMouse", "Use Mouse Turning", Token: "ID_Input_UseMouseTurning"),

            new(HudConfigOptionKind.Header, "", "UI Options", Token: "ID_UI_UISection"),
            new(HudConfigOptionKind.Choice, "ChatFontFace", "Chat Font Face", Choices: ChatFontFaceChoices, Token: "ID_UI_ChatFontFace", ChoiceTokenPrefix: "ID_UI_Value_"),
            new(HudConfigOptionKind.Choice, "ChatFontSize", "Chat Font Size", Choices: ChatFontSizeChoices, Token: "ID_UI_ChatFontSize", ChoiceTokenPrefix: "ID_UI_Value_")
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
                new(true, false, -1, -1, "General Chat Options", Token: "ID_ChatOption_GeneralOptions_Section"),
                new(false, true, 0, 0, "Inactive Opacity"),
                new(false, true, 0, 1, "Active Opacity")
            };
            string[] windowNames = { "Main Chat Window", "Chat Window 1", "Chat Window 2", "Chat Window 3", "Chat Window 4" };
            string[] windowTokens = { "MainChatWindow", "FloatyChatWindow1", "FloatyChatWindow2", "FloatyChatWindow3", "FloatyChatWindow4" };
            (string Name, ulong Mask, string Token)[] sharedChannels =
            {
                ("Combat", 0x00600040ul, "ID_ChatOption_TextFilter_Combat"),
                ("Magic", 0x00020080ul, "ID_ChatOption_TextFilter_Magic"),
                ("Area Speech", 0x00001004ul, "ID_ChatOption_TextFilter_AreaSpeech"),
                ("Tells", 0x00000018ul, "ID_ChatOption_TextFilter_Tells"),
                ("Allegiance", 0x00040C00ul, "ID_ChatOption_TextFilter_Allegience"),
                ("Fellowship", 0x00080000ul, "ID_ChatOption_TextFilter_Fellowship"),
                ("General", 0x08000000ul, "ID_ChatOption_TextFilter_General"),
                ("Trade", 0x10000000ul, "ID_ChatOption_TextFilter_Trade"),
                ("LFG", 0x20000000ul, "ID_ChatOption_TextFilter_LFG"),
                ("Roleplay", 0x40000000ul, "ID_ChatOption_TextFilter_Roleplay"),
                ("Society", 0x100000000ul, "ID_ChatOption_TextFilter_Society"),
                ("Error", 0x04000000ul, "ID_ChatOption_TextFilter_Error")
            };
            for (var w = 0; w < windowNames.Length; w++)
            {
                rows.Add(new(true, false, w, -1, windowNames[w], Token: $"ID_ChatOption_{windowTokens[w]}_Section"));
                if (w > 0)
                    rows.Add(new(false, false, w, 0, "Gameplay", 0x83912021ul, "ID_ChatOption_TextFilter_Gameplay"));
                for (var c = 0; c < sharedChannels.Length; c++)
                    rows.Add(new(false, false, w, c + 1, sharedChannels[c].Name, sharedChannels[c].Mask, sharedChannels[c].Token));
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
                // each of the page's bindings takes the place of one it showed, so an unchanged keymap keeps its order
                var places = new List<int>();
                if (shown.TryGetValue((e.MapId, e.ActionId), out var keys))
                    for (var i = 0; i < bindings.Count; i++)
                        if (bindings[i].Unknown == e.ActionId && keys.Exists(k => k.Bind == HudKeyActions.BindName(source, bindings[i])))
                            places.Add(i);

                var used = 0;
                var after = places.Count > 0 ? places[^1] + 1 : bindings.Count;
                foreach (var bind in e.Binds)
                {
                    if (string.IsNullOrEmpty(bind) || !HudKeyActions.TryGetControl(result, bind, out var control))
                        continue;

                    var binding = HudKeyActions.NewBinding(control, e.ActionId);
                    if (used < places.Count)
                        bindings[places[used++]] = binding;
                    else
                        bindings.Insert(after++, binding);
                }
                for (var i = places.Count - 1; i >= used; i--)
                    bindings.RemoveAt(places[i]);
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
                        // either Ctrl and either Alt is the modifier; of the Shifts only the left one
                        && TryResolveAction(mainKey, isKeyNamePressed("Shift"), isKeyNamePressed("Ctrl") || isKeyNamePressed("RightCtrl"),
                            isKeyNamePressed("Alt") || isKeyNamePressed("RightAlt"), out var resolved)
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
