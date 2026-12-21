using System;
using System.Collections.Generic;
using System.Globalization;

using ACE.DatLoader;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;

namespace Mag_ACClient.UI
{
    public enum HudStatTone
    {
        Base = 0,
        Buffed = 1,
        Debuffed = 2,
        Vitae = 3
    }

    public readonly record struct HudAttributeEntry(
        uint Id,
        bool IsVital,
        string Name,
        uint IconId,
        int BaseValue,
        int EffectiveValue,
        int CurrentValue,
        int Ranks,
        uint XpSpent,
        uint CostPlus1,
        uint CostPlus10,
        int MaxRanks,
        HudStatTone Tone,
        string Description,
        int VitaeDelta = 0,
        int BuffDelta = 0);

    public readonly record struct HudSkillEntry(
        uint SkillId,
        string Name,
        uint IconId,
        SkillAdvancementClass Advancement,
        int BaseValue,
        int EffectiveValue,
        int Ranks,
        uint XpSpent,
        uint CostPlus1,
        uint CostPlus10,
        int MaxRanks,
        int TrainCreditCost,
        float NextRankProgress,
        HudStatTone Tone,
        string FormulaText,
        string Description,
        int VitaeDelta = 0,
        int BuffDelta = 0);

    public readonly record struct HudTitleEntry(uint TitleId, string Name);

    /// <summary>
    /// Snapshot of the player's Character panel (0x1000018E: Attributes, Skills, Titles) and Character Information page (0x10000183).
    /// </summary>
    public sealed class HudCharacterSheetState
    {
        public const uint AttributeIconDidMapperId = 0x25000006u;
        public const uint VitalIconDidMapperId = 0x25000007u;
        public const uint TitleEnumMapperId = 0x22000041u;
        public const uint TitleStringTableId = 0x2300000Eu;

        private static Dictionary<uint, uint> cachedAttrIcons;
        private static Dictionary<uint, uint> cachedVitalIcons;
        private static Dictionary<uint, string> cachedTitleEnumNames;

        public string Name { get; set; } = string.Empty;
        public string HeritageGenderText { get; set; } = string.Empty;
        public string DisplayTitleName { get; set; } = string.Empty;
        public uint DisplayTitleId { get; set; }
        public string PkStatusText { get; set; } = string.Empty;
        public int Level { get; set; } = 1;
        public ulong TotalExperience { get; set; }
        public ulong UnassignedExperience { get; set; }
        public int AvailableSkillCredits { get; set; }
        public ulong XpToNextLevel { get; set; }
        public bool IsMaxLevel { get; set; }
        public float LevelProgressFraction { get; set; }
        public long Luminance { get; set; }
        public long MaxLuminance { get; set; }
        public string InfoSummaryText { get; set; } = string.Empty;

        public List<HudAttributeEntry> Attributes { get; } = new List<HudAttributeEntry>();
        public List<HudSkillEntry> Skills { get; } = new List<HudSkillEntry>();
        public List<HudTitleEntry> Titles { get; } = new List<HudTitleEntry>();

        public int SelectedAttributeIndex { get; set; } = -1;
        public uint SelectedSkillId { get; set; }
        public uint SelectedTitleId { get; set; }

        public void Clear()
        {
            Name = string.Empty;
            HeritageGenderText = string.Empty;
            DisplayTitleName = string.Empty;
            DisplayTitleId = 0;
            PkStatusText = string.Empty;
            Level = 1;
            TotalExperience = 0;
            UnassignedExperience = 0;
            AvailableSkillCredits = 0;
            XpToNextLevel = 0;
            IsMaxLevel = false;
            LevelProgressFraction = 0f;
            Luminance = 0;
            MaxLuminance = 0;
            InfoSummaryText = string.Empty;
            Attributes.Clear();
            Skills.Clear();
            Titles.Clear();
            SelectedAttributeIndex = -1;
            SelectedSkillId = 0;
            SelectedTitleId = 0;
        }

        /// <summary>
        /// Retail gmStatManagementUI XP cost for raising a stat by <paramref name="delta"/> points (clamped to table max).
        /// </summary>
        public static uint ComputeXpCost(IReadOnlyList<uint> xpTable, int currentRanks, uint xpSpent, int delta, out int actualDelta)
        {
            actualDelta = 0;
            if (xpTable == null || xpTable.Count == 0 || delta <= 0)
                return 0;

            var maxRanks = xpTable.Count - 1;
            if (currentRanks < 0 || currentRanks >= maxRanks)
                return 0;

            var targetRank = Math.Min(maxRanks, currentRanks + delta);
            actualDelta = targetRank - currentRanks;
            if (actualDelta <= 0)
                return 0;

            var targetTotal = xpTable[targetRank];
            return targetTotal > xpSpent ? targetTotal - xpSpent : 0u;
        }

        /// <summary>
        /// Formats the complete retail Character Information summary (gmCharacterInfoUI::Update 0x004BA790 + EoR 11.6096 Enlightenment):
        /// birth/age/deaths, endurance/regen tiers, innate attributes, chess/fishing, all 3 masteries, all 15 luminance and 34 XP augmentations, and load.
        /// </summary>
        public static string BuildCharacterInfoSummary(
            Func<PropertyInt, int?> getInt,
            int rawStrength,
            int rawEndurance,
            int innateStrength,
            int innateEndurance,
            int innateCoordination,
            int innateQuickness,
            int innateFocus,
            int innateSelf,
            int encumbranceVal,
            int encumbranceCapacity,
            float loadRatio,
            string allegianceRankTitle = null,
            string characterName = null)
        {
            int IntVal(PropertyInt prop, int fallback = 0) => getInt != null ? getInt(prop) ?? fallback : fallback;

            var lines = new List<string>(64);
            if (!string.IsNullOrWhiteSpace(allegianceRankTitle) && !string.IsNullOrWhiteSpace(characterName))
                lines.Add($"{allegianceRankTitle} {characterName}");

            var birth = IntVal(PropertyInt.CreationTimestamp);
            if (birth > 0)
                lines.Add($"You were born on {DateTimeOffset.FromUnixTimeSeconds(birth).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}.");

            var age = IntVal(PropertyInt.Age);
            if (age > 0)
            {
                var span = TimeSpan.FromSeconds(age);
                lines.Add($"You have played for {(int)span.TotalDays} days, {span.Hours} hours, {span.Minutes} minutes.");
            }

            var deaths = IntVal(PropertyInt.NumDeaths);
            lines.Add(deaths switch
            {
                <= 0 => "You have never died.",
                1 => "You have died once.",
                2 => "You have died twice.",
                _ => string.Create(CultureInfo.InvariantCulture, $"You have died {deaths:N0} times.")
            });

            var enlightenment = IntVal(PropertyInt.Enlightenment);
            if (enlightenment > 0)
                lines.Add($"Enlightenment: {enlightenment}");

            lines.Add(string.Empty);
            var resistScore = rawStrength + rawEndurance;
            var resistTier = resistScore > 440 ? "Indomitable"
                : resistScore > 380 ? "Resilient"
                : resistScore > 320 ? "Hardy"
                : resistScore > 260 ? "Mediocre"
                : resistScore > 200 ? "Poor"
                : "None";
            var regenScore = rawStrength + 2 * rawEndurance;
            var regenTier = regenScore > 690 ? "Indomitable"
                : regenScore > 580 ? "Resilient"
                : regenScore > 470 ? "Hardy"
                : regenScore > 346 ? "Mediocre"
                : regenScore > 200 ? "Poor"
                : "None";
            lines.Add($"Health/Stamina Resistance: {resistTier}");
            lines.Add($"Regeneration Bonus: {regenTier}");

            lines.Add(string.Empty);
            lines.Add($"Innate Attributes: Str {innateStrength}, End {innateEndurance}, Coord {innateCoordination}, Quick {innateQuickness}, Focus {innateFocus}, Self {innateSelf}");

            lines.Add(string.Empty);
            var chessRank = IntVal(PropertyInt.ChessRank, 1400);
            var fishingSkill = IntVal(PropertyInt.FakeFishingSkill);
            lines.Add($"Chess Rank: {chessRank}");
            lines.Add($"Fishing Skill: {fishingSkill}");

            var augLines = new List<string>(32);
            var meleeMastery = IntVal(PropertyInt.MeleeMastery);
            if (meleeMastery > 0)
            {
                var label = meleeMastery switch
                {
                    1 => "Unarmed Weapons",
                    2 => "Swords",
                    3 => "Axes",
                    4 => "Maces",
                    5 => "Spears",
                    6 => "Daggers",
                    7 => "Staves",
                    11 => "Two Handed Weapons",
                    _ => "Unknown"
                };
                augLines.Add($"Melee Mastery: {label}");
            }
            var rangedMastery = IntVal(PropertyInt.RangedMastery);
            if (rangedMastery > 0)
            {
                var label = rangedMastery switch
                {
                    8 => "Bows",
                    9 => "Crossbows",
                    10 => "Thrown Weapons",
                    12 => "Magical Spells",
                    _ => "Unknown"
                };
                augLines.Add($"Ranged Mastery: {label}");
            }
            var summoningMastery = IntVal(PropertyInt.SummoningMastery);
            if (summoningMastery > 0)
            {
                var label = summoningMastery switch
                {
                    1 => "Primalist",
                    2 => "Necromancer",
                    3 => "Naturalist",
                    _ => "Unknown"
                };
                augLines.Add($"Summoning Mastery: {label}");
            }

            // Retail gmCharacterInfoUI::UpdateAugmentations splits 0x14D..0x150 into Base (<=5) and Specialized (>5).
            void AddSplitLum(PropertyInt prop, string baseLabel, string specLabel)
            {
                var total = IntVal(prop);
                if (total <= 0)
                    return;
                var basePart = Math.Min(5, total);
                var specPart = Math.Max(0, total - 5);
                augLines.Add($"{baseLabel}: +{basePart}");
                if (specPart > 0)
                    augLines.Add($"{specLabel}: +{specPart}");
            }

            AddSplitLum(PropertyInt.LumAugDamageRating, "Aura of the Craft (Damage)", "Aura of Specialization (Damage)");
            AddSplitLum(PropertyInt.LumAugDamageReductionRating, "Aura of the Craft (Reduction)", "Aura of Specialization (Reduction)");
            AddSplitLum(PropertyInt.LumAugCritDamageRating, "Aura of the Craft (Crit Damage)", "Aura of Specialization (Crit Damage)");
            AddSplitLum(PropertyInt.LumAugCritReductionRating, "Aura of the Craft (Crit Reduction)", "Aura of Specialization (Crit Reduction)");

            void AddLumScaled(PropertyInt prop, string label, int mult = 1, string suffix = "")
            {
                var val = IntVal(prop);
                if (val > 0)
                    augLines.Add($"{label}: +{val * mult}{suffix}");
            }

            AddLumScaled(PropertyInt.LumAugSurgeChanceRating, "Aura of Glory (Surge Chance)");
            AddLumScaled(PropertyInt.LumAugItemManaUsage, "Aura of Temperance (Mana Use)", 5, "%");
            AddLumScaled(PropertyInt.LumAugItemManaGain, "Aura of Aetheric Vision (Mana Gain)", 5, "%");
            AddLumScaled(PropertyInt.LumAugHealingRating, "Aura of Purity (Healing)");
            AddLumScaled(PropertyInt.LumAugSkilledCraft, "Aura of the Craft (Crafting Skills)");
            AddLumScaled(PropertyInt.LumAugSkilledSpec, "Aura of Specialization (Specialized Skills)", 2);
            AddLumScaled(PropertyInt.LumAugAllSkills, "Aura of the World (All Skills)");

            void AddAug(PropertyInt prop, string label, bool showCount = true)
            {
                var val = IntVal(prop);
                if (val > 0)
                    augLines.Add(showCount ? $"{label}: {val}" : label);
            }

            AddAug(PropertyInt.AugmentationInnateStrength, "Reinforcement of the Lugians (Strength)");
            AddAug(PropertyInt.AugmentationInnateEndurance, "Bleeargh's Fortitude (Endurance)");
            AddAug(PropertyInt.AugmentationInnateCoordination, "Oswald's Enhancement (Coordination)");
            AddAug(PropertyInt.AugmentationInnateQuickness, "Siraluun's Blessing (Quickness)");
            AddAug(PropertyInt.AugmentationInnateFocus, "Enduring Calm (Focus)");
            AddAug(PropertyInt.AugmentationInnateSelf, "Steadfast Will (Self)");

            AddAug(PropertyInt.AugmentationResistanceSlash, "Iron Skin of the Invincible (Slash Resist)");
            AddAug(PropertyInt.AugmentationResistancePierce, "Master of the Steel Circle (Pierce Resist)");
            AddAug(PropertyInt.AugmentationResistanceBlunt, "Master of the Five Fold Path (Blunt Resist)");
            AddAug(PropertyInt.AugmentationResistanceAcid, "Caustic Enhancement (Acid Resist)");
            AddAug(PropertyInt.AugmentationResistanceNether, "Nether Resistance");
            AddAug(PropertyInt.AugmentationResistanceFire, "Fiery Blessing (Fire Resist)");
            AddAug(PropertyInt.AugmentationResistanceFrost, "Icy Blessing (Frost Resist)");
            AddAug(PropertyInt.AugmentationResistanceLightning, "Storm's Blessing (Lightning Resist)");

            AddAug(PropertyInt.AugmentationSpecializeSalvaging, "Master of the Art (Specialized Salvaging)", showCount: false);
            AddAug(PropertyInt.AugmentationSpecializeItemTinkering, "Master of Item Tinkering", showCount: false);
            AddAug(PropertyInt.AugmentationSpecializeArmorTinkering, "Master of Armor Tinkering", showCount: false);
            AddAug(PropertyInt.AugmentationSpecializeMagicItemTinkering, "Master of Magic Item Tinkering", showCount: false);
            AddAug(PropertyInt.AugmentationSpecializeWeaponTinkering, "Master of Weapon Tinkering", showCount: false);
            AddAug(PropertyInt.AugmentationSpecializeGearcraft, "Master of Gearcraft", showCount: false);

            AddAug(PropertyInt.AugmentationExtraPackSlot, "Shadow of the Seventh Mule (Extra Pack)", showCount: false);
            AddAug(PropertyInt.AugmentationIncreasedCarryingCapacity, "Might of the Seventh Mule (Carry Capacity)");
            AddAug(PropertyInt.AugmentationLessDeathItemLoss, "Clutch of the Miser (Less Death Loss)");
            AddAug(PropertyInt.AugmentationSpellsRemainPastDeath, "Enduring Enchantment (Spells Past Death)", showCount: false);
            AddAug(PropertyInt.AugmentationCriticalDefense, "Critical Protection (Critical Defense)", showCount: false);
            AddAug(PropertyInt.AugmentationBonusXp, "Quick Learner (Bonus XP)", showCount: false);
            AddAug(PropertyInt.AugmentationBonusSalvage, "Ciandra's Fortune (Bonus Salvage)");
            AddAug(PropertyInt.AugmentationBonusImbueChance, "Charmed Smith (Bonus Imbue Chance)", showCount: false);
            AddAug(PropertyInt.AugmentationFasterRegen, "Innate Renewal (Faster Regen)");
            AddAug(PropertyInt.AugmentationIncreasedSpellDuration, "Archmage's Endurance (Spell Duration)");

            AddAug(PropertyInt.AugmentationInfusedCreatureMagic, "Infused Creature Magic");
            AddAug(PropertyInt.AugmentationInfusedItemMagic, "Infused Item Magic");
            AddAug(PropertyInt.AugmentationInfusedLifeMagic, "Infused Life Magic");
            AddAug(PropertyInt.AugmentationInfusedWarMagic, "Infused War Magic");
            AddAug(PropertyInt.AugmentationInfusedVoidMagic, "Infused Void Magic");

            AddAug(PropertyInt.AugmentationSkilledMelee, "Enhancement of the Blade Turner (Melee)");
            AddAug(PropertyInt.AugmentationSkilledMissile, "Enhancement of the Arrow Turner (Missile)");
            AddAug(PropertyInt.AugmentationSkilledMagic, "Enhancement of the Mace Turner (Magic)");
            AddAug(PropertyInt.AugmentationDamageBonus, "Frenzy of the Slayer (Damage Bonus)");
            AddAug(PropertyInt.AugmentationDamageReduction, "Iron Skin of the Invincible (Damage Resist)");
            AddAug(PropertyInt.AugmentationCriticalExpertise, "Eye of the Remorseless (Critical Expertise)", showCount: false);
            AddAug(PropertyInt.AugmentationCriticalPower, "Hand of the Remorseless (Critical Power)", showCount: false);
            AddAug(PropertyInt.AugmentationJackOfAllTrades, "Jack of All Trades", showCount: false);

            if (augLines.Count > 0)
            {
                lines.Add(string.Empty);
                lines.Add("Augmentations & Luminance:");
                for (var i = 0; i < augLines.Count; i++)
                    lines.Add("  " + augLines[i]);
            }

            lines.Add(string.Empty);
            if (loadRatio >= 1.0f)
            {
                var over = Math.Max(0, encumbranceVal - encumbranceCapacity);
                var loadMod = loadRatio >= 2.0f ? 0.0f : Math.Clamp(2.0f - loadRatio, 0f, 1f);
                var penaltyPct = Math.Clamp((10 - (int)(loadMod * 10.0f)) * 10, 0, 100);
                lines.Add($"You are burdened by {over} units (speed reduced by {penaltyPct}%).");
            }
            else
                lines.Add("You are unburdened.");

            var carryAugs = IntVal(PropertyInt.AugmentationIncreasedCarryingCapacity);
            if (carryAugs > 0)
                lines.Add($"Carrying Capacity Augmentations: {carryAugs} (+{carryAugs * 20}% load capacity)");

            return string.Join('\n', lines);
        }

        /// <summary>
        /// Resolves a character title ID through retail EnumMapper 0x22000041 -> AC string hash -> StringTable 0x2300000E.
        /// </summary>
        public static string ResolveTitleName(uint titleId)
        {
            if (titleId == 0)
                return string.Empty;

            if (cachedTitleEnumNames == null && DatManager.PortalDat != null && DatManager.PortalDat.AllFiles.ContainsKey(TitleEnumMapperId))
                cachedTitleEnumNames = DatManager.PortalDat.ReadFromDat<ACE.DatLoader.FileTypes.EnumMapper>(TitleEnumMapperId)?.IdToStringMap;

            if (cachedTitleEnumNames != null && cachedTitleEnumNames.TryGetValue(titleId, out var token) && !string.IsNullOrEmpty(token))
            {
                var hash = ACE.DatLoader.FileTypes.SpellTable.ComputeHash(token);
                var resolved = UiElement.ResolveStringTableText(TitleStringTableId, hash, null);
                if (!string.IsNullOrWhiteSpace(resolved))
                    return resolved.Trim();
            }

            if (Enum.IsDefined(typeof(CharacterTitle), titleId))
                return ((CharacterTitle)titleId).ToString();

            return $"Title #{titleId}";
        }

        public static uint ResolveStatIcon(bool isVital, uint id)
        {
            var portal = DatManager.PortalDat;
            if (portal == null)
                return 0;

            if (isVital)
            {
                if (cachedVitalIcons == null && portal.AllFiles.ContainsKey(VitalIconDidMapperId))
                    cachedVitalIcons = portal.ReadFromDat<ACE.DatLoader.FileTypes.DidMapper>(VitalIconDidMapperId)?.ClientEnumToID;
                if (cachedVitalIcons == null)
                    return 0u;
                // Retail gmAttributeUI.c:965-990: DidMapper 0x25000007 keys vitals by even current-stat IDs (2=Health, 4=Stamina, 6=Mana).
                var evenKey = (id & 1u) != 0 ? id + 1u : id;
                return cachedVitalIcons.TryGetValue(evenKey, out var vIcon) || cachedVitalIcons.TryGetValue(id, out vIcon) ? vIcon : 0u;
            }

            if (cachedAttrIcons == null && portal.AllFiles.ContainsKey(AttributeIconDidMapperId))
                cachedAttrIcons = portal.ReadFromDat<ACE.DatLoader.FileTypes.DidMapper>(AttributeIconDidMapperId)?.ClientEnumToID;
            return cachedAttrIcons != null && cachedAttrIcons.TryGetValue(id, out var aIcon) ? aIcon : 0u;
        }
    }
}
