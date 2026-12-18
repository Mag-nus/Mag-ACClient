namespace Mag_ACClient.Assets
{
    /// <summary>
    /// Named feature flags for non-retail behaviors and client patches (retail End-of-Retail is always the default).
    /// Each CustomDM flag corresponds to a patch entry in ClassicACE's ACE.ClientPatcher catalogue.
    /// </summary>
    public sealed class ClientFeatureFlags
    {
        public string ClientVersionString { get; set; } = "1802";

        // Visual & texture detail (detail-textures, borderless).
        public bool LandscapeDetailTextures { get; set; }
        public bool Use2005TextureDetailMenu { get; set; }
        public bool BorderlessWorldWindow { get; set; }

        // Game numbers (numbers).
        public int EncumbranceStrengthBonus { get; set; }
        public float RunRateDivisor { get; set; } = 1.0f;
        public float JumpHeightDivisor { get; set; } = 1.0f;

        // Spell formula (spell-formula-v4).
        public bool EnableSpellFormulaV4 { get; set; }

        // HUD & interface rules (hunger-ticks, treasure-map-tab, interface, server-info).
        public bool ShowHungerTicks { get; set; }
        public bool EnableTreasureMapTab { get; set; }
        public bool AllowShieldWithAnyWeapon { get; set; }
        public bool AllowTrinketSwitching { get; set; }
        public bool DisableRecklessnessIndicator { get; set; }
        public bool RemoveHouseRepurchaseWarning { get; set; }
        public bool QueryItemManaOnOverworldSelect { get; set; }
        public bool SuppressClientSpellExpiredMessage { get; set; }
        public bool HideClientSkillFormula { get; set; }

        // Appraisal & text wording (text, any-magic-skill-name, shield-cleaving, resistance-cleaving-all).
        public bool HideBaseShieldLevel { get; set; }
        public bool ShieldLevelCoversFront { get; set; }
        public bool UnknownBurdenQuestionMarks { get; set; }
        public bool StripDefenseImbuePlusOne { get; set; }
        public bool NetherToResistanceRending { get; set; }
        public bool WholeIntegerWeaponDamage { get; set; }
        public bool HideUnenchantableLegend { get; set; }
        public bool PklToHardcoreKillerText { get; set; }
        public bool VoidMagicToAny { get; set; }
        public bool AnyMagicSkillName { get; set; }
        public bool ShowShieldCleavingProperty { get; set; }
        public bool ShortAllResistanceCleaving { get; set; }

        // Character generation (chargen).
        public bool HideChargenSkillBonusText { get; set; }
        public bool LimitRandomHeritageToOriginalThree { get; set; }
        public string StarterTownSanamarLabel { get; set; }

        // Animation break & movement (animation-break, movement).
        public bool EnableAnimationBreakFlag { get; set; }
        public bool StoreMoveToFlagsBeforeDistance { get; set; }
        public bool StickyClearsInterpolationQueue { get; set; }
        public bool CollisionClearsSlidingState { get; set; }
        public bool ChaseArrivalDropsLinkAnimations { get; set; }
        public bool PartCrossfadeOnChaseArrival { get; set; }
        public bool LiveRunRateReissue { get; set; }
        public bool EnableSpeedUpdateFlag { get; set; }
        public bool KeepHeadingDuringAdjustOffset { get; set; }
        public bool ImmediateTargetMovementNotify { get; set; }
        public bool ImmediateHoldRunMoveToState { get; set; }

        public static ClientFeatureFlags CreateRetail() => new ClientFeatureFlags();

        /// <summary>
        /// Preset enabling the CustomDM client patch set (pre-ToD visual options, numbers, appraisal wording, HUD extensions, and movement patches).
        /// </summary>
        public static ClientFeatureFlags CreateCustomDm() => new ClientFeatureFlags
        {
            ClientVersionString = "c119",
            LandscapeDetailTextures = true,
            Use2005TextureDetailMenu = true,
            BorderlessWorldWindow = true,
            EncumbranceStrengthBonus = 40,
            RunRateDivisor = 1.5f,
            JumpHeightDivisor = 1.5f,
            EnableSpellFormulaV4 = true,
            ShowHungerTicks = true,
            EnableTreasureMapTab = true,
            AllowShieldWithAnyWeapon = true,
            AllowTrinketSwitching = true,
            DisableRecklessnessIndicator = true,
            RemoveHouseRepurchaseWarning = true,
            QueryItemManaOnOverworldSelect = true,
            SuppressClientSpellExpiredMessage = true,
            HideClientSkillFormula = true,
            HideBaseShieldLevel = true,
            ShieldLevelCoversFront = true,
            UnknownBurdenQuestionMarks = true,
            StripDefenseImbuePlusOne = true,
            NetherToResistanceRending = true,
            WholeIntegerWeaponDamage = true,
            HideUnenchantableLegend = true,
            PklToHardcoreKillerText = true,
            VoidMagicToAny = true,
            AnyMagicSkillName = true,
            ShowShieldCleavingProperty = true,
            ShortAllResistanceCleaving = true,
            HideChargenSkillBonusText = true,
            LimitRandomHeritageToOriginalThree = true,
            StarterTownSanamarLabel = "Other",
            EnableAnimationBreakFlag = true,
            StoreMoveToFlagsBeforeDistance = true,
            StickyClearsInterpolationQueue = true,
            CollisionClearsSlidingState = true,
            ChaseArrivalDropsLinkAnimations = true,
            PartCrossfadeOnChaseArrival = true,
            LiveRunRateReissue = true,
            EnableSpeedUpdateFlag = true,
            KeepHeadingDuringAdjustOffset = true,
            ImmediateTargetMovementNotify = true,
            ImmediateHoldRunMoveToState = true
        };
    }
}
