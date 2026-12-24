using System;
using System.Collections.Generic;
using System.Globalization;

using ACE.DatLoader;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using System.Text;
using System.Text.RegularExpressions;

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
        private const uint CharacterStringTableId = 0x23000001u;

        // The row tooltips of the attributes and vitals. retail: SkillSystem::InqAttributeDescription and InqAttribute2ndDescription
        public static readonly IReadOnlyDictionary<string, string> AttributeDescriptions = new Dictionary<string, string>
        {
            ["Strength"] = "Measures your character's muscular power.",
            ["Endurance"] = "Measures how healthy your character is.",
            ["Coordination"] = "Measures your character's reflexes",
            ["Quickness"] = "Measures how fast your character is.",
            ["Focus"] = "Measures your character's mind and senses.",
            ["Self"] = "Measures your character's willpower.",
            ["Health"] = "(Endurance/2)\nIf you run out of health, you will die!",
            ["Stamina"] = "(Endurance)\nAffects your actions and movement.",
            ["Mana"] = "(Self)\nAffects how much magic you can cast."
        };
        private const uint DurationStringTableId = 0x23000006u;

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
            Level = 0;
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
        /// The Character Information page, in the sentences of the dat's string table.
        /// retail: gmCharacterInfoUI::Update, and the End of Retail client's Enlightenment line.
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
            float loadRatio)
        {
            int IntVal(PropertyInt prop, int fallback = 0) => getInt != null ? getInt(prop) ?? fallback : fallback;

            var text = new StringBuilder();
            void Add(string id, params object[] values) => text.Append(CharacterInfoText("ID_CharacterInfo_" + id, values));

            if (getInt?.Invoke(PropertyInt.CreationTimestamp) is int birth)
                Add("Birth", DateTimeOffset.FromUnixTimeSeconds(birth).ToLocalTime().ToString("M/d/yyyy h:mm:ss tt", CultureInfo.InvariantCulture));
            if (getInt?.Invoke(PropertyInt.Age) is int age)
                Add("Played", FormatPlayedDuration(age));

            var deaths = IntVal(PropertyInt.NumDeaths);
            if (deaths == 0)
                Add("Deaths_None");
            else if (deaths == 1)
                Add("Deaths_One");
            else if (deaths == 2)
                Add("Deaths_Two");
            else
                Add("Deaths_Many", deaths);

            var enlightenment = IntVal(PropertyInt.Enlightenment);
            if (enlightenment > 0)
                text.Append("Enlightenment Tiers: ").Append(enlightenment).Append('\n');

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
            text.Append('\n');
            Add("Resists", resistTier, resistTier, regenTier);

            text.Append('\n');
            Add("Innates", innateStrength, innateEndurance, innateCoordination, innateQuickness, innateFocus, innateSelf);

            text.Append('\n');
            Add("Chess", IntVal(PropertyInt.ChessRank, 1400));
            Add("Fishing", IntVal(PropertyInt.FakeFishingSkill));

            text.Append('\n');
            var meleeMastery = IntVal(PropertyInt.MeleeMastery);
            if (meleeMastery > 0)
                Add("Mastery_Melee", meleeMastery switch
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
                });
            var rangedMastery = IntVal(PropertyInt.RangedMastery);
            if (rangedMastery > 0)
                Add("Mastery_Ranged", rangedMastery switch
                {
                    8 => "Bows",
                    9 => "Crossbows",
                    10 => "Thrown Weapons",
                    12 => "Magical Spells",
                    _ => "Unknown"
                });
            var summoningMastery = IntVal(PropertyInt.SummoningMastery);
            if (summoningMastery > 0)
                Add("Mastery_Summoning", summoningMastery switch
                {
                    1 => "Primalist",
                    2 => "Necromancer",
                    3 => "Naturalist",
                    _ => "Unknown"
                });

            void AddCounted(PropertyInt prop, string id, int multiplier = 1)
            {
                var value = IntVal(prop);
                if (value > 0)
                    Add(id, value * multiplier);
            }

            // The first five ranks of these four are the aura's, the rest the Seer's.
            void AddSplit(PropertyInt prop, string name)
            {
                var total = IntVal(prop);
                if (total > 0)
                    Add("Luminance_Base_" + name, Math.Min(5, total));
                if (total > 5)
                    Add("Luminance_Spec_" + name, total - 5);
            }

            Add("Luminance_Header");
            AddSplit(PropertyInt.LumAugDamageRating, "Damage");
            AddSplit(PropertyInt.LumAugDamageReductionRating, "Reduction");
            AddSplit(PropertyInt.LumAugCritDamageRating, "Crit_Damage");
            AddSplit(PropertyInt.LumAugCritReductionRating, "Crit_Reduction");
            AddCounted(PropertyInt.LumAugSurgeChanceRating, "Luminance_Base_Surge_Chance");
            AddCounted(PropertyInt.LumAugItemManaUsage, "Luminance_Base_Mana_Use", 5);
            AddCounted(PropertyInt.LumAugItemManaGain, "Luminance_Base_Mana_Gain", 5);
            AddCounted(PropertyInt.LumAugHealingRating, "Luminance_Base_Healing");
            AddCounted(PropertyInt.LumAugSkilledCraft, "Luminance_Base_Skilled_Craft");
            AddCounted(PropertyInt.LumAugSkilledSpec, "Luminance_Spec_Skilled_Spec", 2);
            AddCounted(PropertyInt.LumAugAllSkills, "Luminance_Base_All_Skills");

            foreach (var (prop, id) in AugmentationSentences)
                AddCounted(prop, "Augmentation_" + id);

            text.Append('\n');
            if (loadRatio >= 1.0f)
            {
                var over = Math.Max(0, encumbranceVal - encumbranceCapacity);
                var loadMod = loadRatio >= 2.0f ? 0.0f : Math.Clamp(2.0f - loadRatio, 0f, 1f);
                Add("Load_Burdened", over, Math.Clamp((10 - (int)(loadMod * 10.0f)) * 10, 0, 100));
            }
            else
                Add("Load_None");

            var carryAugs = IntVal(PropertyInt.AugmentationIncreasedCarryingCapacity);
            if (carryAugs > 0)
                Add("Load_Augmentations", carryAugs, carryAugs * 20);

            return text.ToString().TrimEnd('\n');
        }

        // In the order retail lists them. The dat has no sentence for the nether resistance.
        private static readonly (PropertyInt Property, string Id)[] AugmentationSentences =
        {
            (PropertyInt.AugmentationInnateStrength, "Attribute_Strength"),
            (PropertyInt.AugmentationInnateEndurance, "Attribute_Endurance"),
            (PropertyInt.AugmentationInnateCoordination, "Attribute_Coordination"),
            (PropertyInt.AugmentationInnateQuickness, "Attribute_Quickness"),
            (PropertyInt.AugmentationInnateFocus, "Attribute_Focus"),
            (PropertyInt.AugmentationInnateSelf, "Attribute_Self"),
            (PropertyInt.AugmentationResistanceSlash, "Resist_Slash"),
            (PropertyInt.AugmentationResistancePierce, "Resist_Pierce"),
            (PropertyInt.AugmentationResistanceBlunt, "Resist_Blunt"),
            (PropertyInt.AugmentationResistanceAcid, "Resist_Acid"),
            (PropertyInt.AugmentationResistanceFire, "Resist_Fire"),
            (PropertyInt.AugmentationResistanceFrost, "Resist_Frost"),
            (PropertyInt.AugmentationResistanceLightning, "Resist_Lightning"),
            (PropertyInt.AugmentationSpecializeSalvaging, "Spec_Salvaging"),
            (PropertyInt.AugmentationSpecializeItemTinkering, "Spec_ItemTinkering"),
            (PropertyInt.AugmentationSpecializeArmorTinkering, "Spec_ArmorTinkering"),
            (PropertyInt.AugmentationSpecializeMagicItemTinkering, "Spec_MagicItemTinkering"),
            (PropertyInt.AugmentationSpecializeWeaponTinkering, "Spec_WeaponTinkering"),
            (PropertyInt.AugmentationSpecializeGearcraft, "Spec_Gearcraft"),
            (PropertyInt.AugmentationExtraPackSlot, "ExtraPackSlot"),
            (PropertyInt.AugmentationIncreasedCarryingCapacity, "IncreasedCarryingCapacity"),
            (PropertyInt.AugmentationLessDeathItemLoss, "LessDeathItemLoss"),
            (PropertyInt.AugmentationSpellsRemainPastDeath, "SpellsRemainPastDeath"),
            (PropertyInt.AugmentationCriticalDefense, "CriticalDefense"),
            (PropertyInt.AugmentationBonusXp, "BonusXP"),
            (PropertyInt.AugmentationBonusSalvage, "BonusSalvage"),
            (PropertyInt.AugmentationBonusImbueChance, "BonusImbueChance"),
            (PropertyInt.AugmentationFasterRegen, "FasterRegen"),
            (PropertyInt.AugmentationIncreasedSpellDuration, "IncreasedSpellDuration"),
            (PropertyInt.AugmentationInfusedCreatureMagic, "Infused_CreatureMagic"),
            (PropertyInt.AugmentationInfusedItemMagic, "Infused_ItemMagic"),
            (PropertyInt.AugmentationInfusedLifeMagic, "Infused_LifeMagic"),
            (PropertyInt.AugmentationInfusedWarMagic, "Infused_WarMagic"),
            (PropertyInt.AugmentationInfusedVoidMagic, "Infused_VoidMagic"),
            (PropertyInt.AugmentationSkilledMelee, "SkilledMelee"),
            (PropertyInt.AugmentationSkilledMissile, "SkilledMissile"),
            (PropertyInt.AugmentationSkilledMagic, "SkilledMagic"),
            (PropertyInt.AugmentationDamageBonus, "DamageBonus"),
            (PropertyInt.AugmentationDamageReduction, "DamageResist"),
            (PropertyInt.AugmentationCriticalExpertise, "CriticalExpertise"),
            (PropertyInt.AugmentationCriticalPower, "CriticalPower"),
            (PropertyInt.AugmentationJackOfAllTrades, "JackOfAllTrades")
        };

        // A sentence of the dat with its values filled in, and "{time[1]|times}" made to agree with the last one.
        private static string CharacterInfoText(string id, object[] values)
        {
            var parts = UiElement.ResolveStringTableParts(CharacterStringTableId, ACE.DatLoader.FileTypes.SpellTable.ComputeHash(id));
            if (parts == null)
                return string.Empty;

            var text = new StringBuilder(parts[0]);
            for (var i = 1; i < parts.Count; i++)
            {
                if (i <= values.Length)
                    text.Append(values[i - 1]);
                text.Append(parts[i]);
            }

            var one = values.Length > 0 && values[^1] is 1;
            return Regex.Replace(text.ToString(), @"\{([^{}|]*)\[1\]\|([^{}]*)\}", m => m.Groups[one ? 1 : 2].Value);
        }

        // retail: TimeUtils::QueryDuration, which fills the dat's ID_DurationFormat and gives it a blank for a unit that is zero.
        private static string FormatPlayedDuration(int seconds)
        {
            var lengths = new[] { 31536000, 2592000, 604800, 86400, 3600, 60, 1 };
            var values = new string[lengths.Length];
            for (var i = 0; i < lengths.Length; i++)
            {
                var count = seconds / lengths[i];
                seconds %= lengths[i];
                values[i] = count > 0 ? count.ToString(CultureInfo.InvariantCulture) : string.Empty;
            }

            var text = UiElement.FormatStringTableText(DurationStringTableId, ACE.DatLoader.FileTypes.SpellTable.ComputeHash("ID_DurationFormat"), values, string.Empty);

            // "#4:{ day[1!b]| days[!b]}" is chosen by the fourth value, and a "#4:" with no braces only names it
            var chosen = Regex.Replace(text, @"#(\d):\{([^{}]*)\}", m =>
            {
                var value = values[m.Groups[1].Value[0] - '1'];
                if (value.Length == 0)
                    return string.Empty;
                var options = m.Groups[2].Value.Split('|');
                var option = value == "1" ? options[0] : options[^1];
                var marker = option.IndexOf('[');
                return marker < 0 ? option : option[..marker];
            });
            // retail: StringTableMetaLanguage::TrimExcessSpaces, as each unit brings the space before it even when it is the first
            return Regex.Replace(chosen, @"#\d:", string.Empty).Trim();
        }

        // retail: gmStatManagementUI, the Character panel's texts in the dat's string table.
        public static string StatManagementText(string id)
        {
            return UiElement.ResolveStringTableText(CharacterStringTableId, ACE.DatLoader.FileTypes.SpellTable.ComputeHash("ID_StatManagement_" + id), string.Empty);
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

            return null;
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
