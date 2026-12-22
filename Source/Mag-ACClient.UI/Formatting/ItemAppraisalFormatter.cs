using System;
using System.Collections.Generic;
using System.Globalization;

using ACE.Entity.Enum;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public enum AppraisalTone
    {
        Normal = 0,
        ModHigh = 1,
        ModLow = 2,
        AssessFailed = 3
    }

    public enum AppraisalKind
    {
        Item = 0,
        Creature = 1,
        Spell = 2
    }

    public readonly record struct AppraisalLine(string Text, AppraisalTone Tone = AppraisalTone.Normal);

    public readonly record struct AppraisalStatRow(string Label, string Value, AppraisalTone Tone = AppraisalTone.Normal);

    public readonly record struct SpellComponentRequirement(string Name, uint IconId, bool Missing);

    /// <summary>
    /// Input model for retail item, creature/character, and spell examine formatting.
    /// </summary>
    public sealed class AppraisalData
    {
        public uint ObjectId { get; set; }
        public AppraisalKind Kind { get; set; }
        public string Name { get; set; }
        public int StackSize { get; set; } = 1;
        public bool AppraisalFailed { get; set; }
        public int? Value { get; set; }
        public int? Burden { get; set; }
        public double? Workmanship { get; set; }
        public string MaterialName { get; set; }
        public int? TinkerCount { get; set; }
        public string EquipmentSetName { get; set; }
        public int? ArmorLevel { get; set; }
        public AppraisalTone ArmorLevelTone { get; set; }
        public string CoverageText { get; set; }
        public int? ShieldLevel { get; set; }
        public int? EffectiveShieldLevel { get; set; }
        public bool IsShield { get; set; }
        public string WeaponSkillName { get; set; }
        public string WeaponSubtypeName { get; set; }
        public bool IsMissileLauncher { get; set; }
        public bool IsMissileAmmo { get; set; }
        public int? AmmoType { get; set; }
        public int? MissileRangeYards { get; set; }
        public bool MissileRangeEstimated { get; set; }
        public int? MaxDamage { get; set; }
        public double? DamageVariance { get; set; }
        public DamageType DamageType { get; set; }
        public AppraisalTone DamageTone { get; set; }
        public double? WeaponDamageMod { get; set; }
        public AppraisalTone WeaponDamageModTone { get; set; }
        public int? WeaponTime { get; set; }
        public AppraisalTone SpeedTone { get; set; }
        public double? AttackBonus { get; set; }
        public AppraisalTone AttackBonusTone { get; set; }
        public double? MeleeDefenseBonus { get; set; }
        public AppraisalTone MeleeDefenseBonusTone { get; set; }
        public double? MagicDefenseBonus { get; set; }
        public double? MissileDefenseBonus { get; set; }
        public double? ManaConversionBonus { get; set; }
        public AppraisalTone ManaConversionBonusTone { get; set; }
        public double? ElementalDamageBonus { get; set; }
        public AppraisalTone ElementalDamageBonusTone { get; set; }
        public int? FlatElementalDamageBonus { get; set; }
        public DamageType SpellDamageType { get; set; }
        public List<string> GearRatings { get; } = new List<string>();
        public int? GearVitality { get; set; }
        public List<AppraisalStatRow> ArmorProtections { get; } = new List<AppraisalStatRow>();
        public List<AppraisalStatRow> BodyArmorLevels { get; } = new List<AppraisalStatRow>();
        public ImbuedEffectType ImbuedEffect { get; set; }
        public bool HasCrushingBlow { get; set; }
        public bool HasBitingStrike { get; set; }
        public bool HasArmorCleaving { get; set; }
        public bool IsDyeable { get; set; }
        public bool IsUnique { get; set; }
        public bool HasMultiStrike { get; set; }
        public bool HasCleave { get; set; }
        public string CastOnStrikeSpellName { get; set; }
        public double? CooldownDuration { get; set; }
        public int? MinLevel { get; set; }
        public int? MaxLevel { get; set; }
        public string BoostText { get; set; }
        public string HookText { get; set; }
        public int? ManaStoneStoredMana { get; set; }
        public double? ManaStoneEfficiency { get; set; }
        public double? ManaStoneDestroyChance { get; set; }
        public DamageType ResistanceCleaving { get; set; }
        public string SlayerCreatureName { get; set; }
        public double? SlayerBonus { get; set; }
        public bool IsAttuned { get; set; }
        public bool IsBonded { get; set; }
        public bool IsIvoryable { get; set; }
        public bool IsRetained { get; set; }
        public bool IsUnenchantable { get; set; }
        public bool CannotBeSold { get; set; }
        public int? RareId { get; set; }
        public int? RequiredSkillId { get; set; }
        public string RequiredSkillName { get; set; }
        public int? RequiredSkillLevel { get; set; }
        public List<string> WieldRequirements { get; } = new List<string>();
        public List<string> ActivationRequirements { get; } = new List<string>();
        public int? ItemLevel { get; set; }
        public long? ItemXp { get; set; }
        public long? ItemMaxXp { get; set; }
        public int? ManaCurrent { get; set; }
        public int? ManaMax { get; set; }
        public double? ManaRate { get; set; }
        public int? ItemManaCost { get; set; }
        public int? Spellcraft { get; set; }
        public int? HealKitSkillBonus { get; set; }
        public int? UsesRemaining { get; set; }
        public int? UsesMax { get; set; }
        public int? LockpickDifficulty { get; set; }
        public int? ItemsCapacity { get; set; }
        public int? ContainersCapacity { get; set; }
        public string CraftsmanName { get; set; }
        public string TinkerName { get; set; }
        public string ImbuerName { get; set; }
        public int? SalvagedFromCount { get; set; }
        public bool HasRareTimer { get; set; }
        public double? LifespanRemaining { get; set; }
        public string PortalDestination { get; set; }
        public string ShortDescription { get; set; }
        public string Inscription { get; set; }
        public string ScribeName { get; set; }
        public bool IsInscribable { get; set; }
        public bool CanEditInscription { get; set; }
        public bool IsCreature { get; set; }
        public bool IsPlayer { get; set; }
        public int? Level { get; set; }
        public string Species { get; set; }
        public string Heritage { get; set; }
        public string Profession { get; set; }
        public string PkStatusText { get; set; }
        public string AllegianceName { get; set; }
        public List<AppraisalStatRow> CreatureStats { get; } = new List<AppraisalStatRow>();
        public List<AppraisalLine> CreatureExtraLines { get; } = new List<AppraisalLine>();
        public string SpellSchoolName { get; set; }
        public uint SpellLevel { get; set; }
        public uint SpellManaCost { get; set; }
        public uint SpellManaMod { get; set; }
        public string SpellDurationText { get; set; }
        public string SpellRangeText { get; set; }
        public string SpellWords { get; set; }
        public List<SpellComponentRequirement> SpellComponents { get; } = new List<SpellComponentRequirement>();
        public bool ShowUnenchantableLegend { get; set; }
        public bool IsPlayerKillerLite { get; set; }
        public List<string> Spells { get; } = new List<string>();
        public List<string> Enchantments { get; } = new List<string>();
        public List<(string Name, string Description)> SpellDescriptions { get; } = new List<(string, string)>();
        public List<(string Name, string Description)> EnchantmentDescriptions { get; } = new List<(string, string)>();
        public string Description { get; set; }

        public AppraisalKind EffectiveKind => Kind != AppraisalKind.Item ? Kind : (IsCreature ? AppraisalKind.Creature : AppraisalKind.Item);

        public string DisplayTitle => StackSize >= 2 && !string.IsNullOrEmpty(Name)
            ? $"{StackSize} {Name}"
            : (Name ?? string.Empty);
    }

    /// <summary>
    /// Formats retail End-of-Retail examine/appraisal text and property lines.
    /// </summary>
    public static class ItemAppraisalFormatter
    {
        public const int VoidMagicSkillId = 43;

        public static UiColor ToneColor(AppraisalTone tone) => tone switch
        {
            AppraisalTone.ModHigh => new UiColor(0, 255, 0, 255),
            AppraisalTone.ModLow => new UiColor(255, 0, 0, 255),
            AppraisalTone.AssessFailed => new UiColor(255, 255, 0, 255),
            _ => UiColor.White
        };

        public static string FormatSkillName(int skillId, string datName)
        {
            if (skillId == VoidMagicSkillId && string.IsNullOrEmpty(datName))
                return "Void Magic";

            return datName ?? string.Empty;
        }

        public static List<AppraisalLine> Format(AppraisalData data)
        {
            var lines = new List<AppraisalLine>();
            if (data == null)
                return lines;

            if (data.Value.HasValue)
                lines.Add(new AppraisalLine($"Value: {data.Value.Value.ToString("N0", CultureInfo.InvariantCulture)}"));

            if (data.Burden.HasValue)
                lines.Add(new AppraisalLine($"Burden: {data.Burden.Value.ToString("N0", CultureInfo.InvariantCulture)}"));
            else if (!data.IsCreature && data.EffectiveKind == AppraisalKind.Item)
                lines.Add(new AppraisalLine("Burden: Unknown"));

            if (!string.IsNullOrEmpty(data.MaterialName) || data.Workmanship.HasValue || (data.TinkerCount ?? 0) > 0)
            {
                var parts = new List<string>();
                if (!string.IsNullOrEmpty(data.MaterialName))
                    parts.Add(data.MaterialName);
                if (data.Workmanship.HasValue && data.Workmanship.Value > 0)
                    parts.Add(string.Create(CultureInfo.InvariantCulture, $"Workmanship {data.Workmanship.Value:0.##}"));
                if ((data.TinkerCount ?? 0) > 0)
                    parts.Add($"Tinkered {data.TinkerCount.Value} {(data.TinkerCount.Value == 1 ? "time" : "times")}");
                lines.Add(new AppraisalLine(string.Join(", ", parts)));
            }

            if ((data.SalvagedFromCount ?? 0) > 0)
                lines.Add(new AppraisalLine($"Salvaged from {data.SalvagedFromCount.Value} items."));

            if (!string.IsNullOrEmpty(data.TinkerName))
                lines.Add(new AppraisalLine($"Last tinkered by {data.TinkerName}."));

            if (!string.IsNullOrEmpty(data.ImbuerName))
                lines.Add(new AppraisalLine($"Imbued by {data.ImbuerName}."));

            if (!string.IsNullOrEmpty(data.EquipmentSetName))
                lines.Add(new AppraisalLine($"Set: {data.EquipmentSetName}"));

            if (!string.IsNullOrEmpty(data.WeaponSkillName))
            {
                var subtype = !string.IsNullOrEmpty(data.WeaponSubtypeName) ? $" ({data.WeaponSubtypeName})" : string.Empty;
                lines.Add(new AppraisalLine($"Skill: {data.WeaponSkillName}{subtype}"));
            }

            if (data.IsShield)
            {
                if (data.ArmorLevel.HasValue)
                    lines.Add(new AppraisalLine($"Armor Level: {data.ArmorLevel.Value}", data.ArmorLevelTone));

                if (data.ShieldLevel.HasValue)
                {
                    lines.Add(new AppraisalLine($"Base Shield Level: {data.ShieldLevel.Value}", data.ArmorLevelTone));
                    if (data.EffectiveShieldLevel.HasValue)
                        lines.Add(new AppraisalLine($"Effective Shield Level : {data.EffectiveShieldLevel.Value} (with Shield skill)"));
                }
                else
                    lines.Add(new AppraisalLine("Shield Level: Unknown"));
            }
            else if (data.ArmorLevel.HasValue)
                lines.Add(new AppraisalLine($"Armor Level: {data.ArmorLevel.Value}", data.ArmorLevelTone));

            if (!string.IsNullOrEmpty(data.CoverageText))
                lines.Add(new AppraisalLine($"Covers {data.CoverageText}"));

            if (data.MaxDamage.HasValue && data.MaxDamage.Value > 0)
            {
                var max = (double)data.MaxDamage.Value;
                var min = max * (1.0 - Math.Clamp(data.DamageVariance ?? 0.0, 0.0, 1.0));
                var minStr = min.ToString("G4", CultureInfo.InvariantCulture);
                var maxStr = max.ToString("G4", CultureInfo.InvariantCulture);
                var dmgLabel = data.IsMissileLauncher && (data.AmmoType ?? 0) != 0 ? "Damage Bonus" : "Damage";
                var dmgType = !data.IsMissileLauncher && data.DamageType != DamageType.Undef ? $" ({FormatDamageTypes(data.DamageType)})" : string.Empty;
                lines.Add(new AppraisalLine($"{dmgLabel}: {minStr} - {maxStr}{dmgType}", data.DamageTone));
            }

            if (data.WeaponDamageMod.HasValue && (data.IsMissileLauncher || Math.Abs(data.WeaponDamageMod.Value - 1.0) > 1e-4))
            {
                var modPct = (data.WeaponDamageMod.Value - 1.0) * 100.0;
                var modLabel = data.IsMissileLauncher ? "Damage Modifier" : "Damage Bonus";
                lines.Add(new AppraisalLine(string.Create(CultureInfo.InvariantCulture, $"{modLabel}: {modPct:+0.#;-0.#;0}%"), data.WeaponDamageModTone));
            }

            if (data.WeaponTime.HasValue)
                lines.Add(new AppraisalLine($"Speed: {FormatWeaponSpeed(data.WeaponTime.Value)} ({data.WeaponTime.Value})", data.SpeedTone));

            if (data.IsMissileLauncher && data.MissileRangeYards.HasValue)
            {
                var est = data.MissileRangeEstimated ? " (based on STRENGTH 100)" : string.Empty;
                lines.Add(new AppraisalLine($"Range: {data.MissileRangeYards.Value} yds.{est}"));
            }

            if (data.AmmoType.HasValue && data.AmmoType.Value != 0)
            {
                var ammoLine = data.IsMissileLauncher
                    ? data.AmmoType.Value switch
                    {
                        1 => "Uses arrows as ammunition.",
                        2 => "Uses quarrels as ammunition.",
                        4 => "Uses atlatl darts as ammunition.",
                        _ => null
                    }
                    : data.IsMissileAmmo
                        ? data.AmmoType.Value switch
                        {
                            1 => "Used as ammunition by bows.",
                            2 => "Used as ammunition by crossbows.",
                            4 => "Used as ammunition by atlatls.",
                            _ => null
                        }
                        : null;
                if (ammoLine != null)
                    lines.Add(new AppraisalLine(ammoLine));
            }

            if (data.AttackBonus.HasValue && Math.Abs(data.AttackBonus.Value - 1.0) > 1e-4)
                lines.Add(new AppraisalLine(string.Create(CultureInfo.InvariantCulture, $"Bonus to Attack Skill: {(data.AttackBonus.Value - 1.0) * 100.0:+0.#;-0.#;0}%"), data.AttackBonusTone));

            if (data.MeleeDefenseBonus.HasValue && Math.Abs(data.MeleeDefenseBonus.Value - 1.0) > 1e-4)
                lines.Add(new AppraisalLine(string.Create(CultureInfo.InvariantCulture, $"Bonus to Melee Defense: {(data.MeleeDefenseBonus.Value - 1.0) * 100.0:+0.#;-0.#;0}%"), data.MeleeDefenseBonusTone));

            if (data.MagicDefenseBonus.HasValue && Math.Abs(data.MagicDefenseBonus.Value - 1.0) > 1e-4)
                lines.Add(new AppraisalLine(string.Create(CultureInfo.InvariantCulture, $"Bonus to Magic Defense: {(data.MagicDefenseBonus.Value - 1.0) * 100.0:+0.#;-0.#;0}%")));

            if (data.MissileDefenseBonus.HasValue && Math.Abs(data.MissileDefenseBonus.Value - 1.0) > 1e-4)
                lines.Add(new AppraisalLine(string.Create(CultureInfo.InvariantCulture, $"Bonus to Missile Defense: {(data.MissileDefenseBonus.Value - 1.0) * 100.0:+0.#;-0.#;0}%")));

            if (data.ManaConversionBonus.HasValue && Math.Abs(data.ManaConversionBonus.Value) > 1e-4)
                lines.Add(new AppraisalLine(string.Create(CultureInfo.InvariantCulture, $"Bonus to Mana Conversion: {data.ManaConversionBonus.Value * 100.0:+0.#;-0.#;0}%"), data.ManaConversionBonusTone));

            if (data.ElementalDamageBonus.HasValue && Math.Abs(data.ElementalDamageBonus.Value - 1.0) > 1e-4)
            {
                // Retail EoR 11.6096 ItemExamineUI::Appraisal_ShowCasterData splits PvM vs PvP with ElementalModPKModifier = 0.5.
                var pvmPct = (data.ElementalDamageBonus.Value - 1.0) * 100.0;
                var pvpPct = pvmPct * 0.5;
                var header = data.SpellDamageType != DamageType.Undef
                    ? $"Damage bonus for {FormatDamageTypes(data.SpellDamageType)} spells:"
                    : "Elemental Damage Bonus:";
                lines.Add(new AppraisalLine(header, data.ElementalDamageBonusTone));
                lines.Add(new AppraisalLine(string.Create(CultureInfo.InvariantCulture, $" vs. Monsters: {pvmPct:+0.#;-0.#;0}%."), data.ElementalDamageBonusTone));
                lines.Add(new AppraisalLine(string.Create(CultureInfo.InvariantCulture, $" vs. Players: {pvpPct:+0.#;-0.#;0}%."), data.ElementalDamageBonusTone));
            }
            else if (data.FlatElementalDamageBonus.HasValue && data.FlatElementalDamageBonus.Value != 0)
                lines.Add(new AppraisalLine($"Elemental Damage Bonus: +{data.FlatElementalDamageBonus.Value}", data.ElementalDamageBonusTone));

            if (data.GearRatings.Count > 0)
                lines.Add(new AppraisalLine("Ratings: " + string.Join(", ", data.GearRatings) + "."));
            if (data.GearVitality.HasValue && data.GearVitality.Value != 0)
                lines.Add(new AppraisalLine($"This item adds {data.GearVitality.Value} Vitality."));

            foreach (var prot in data.ArmorProtections)
                lines.Add(new AppraisalLine($"{prot.Label}: {prot.Value}", prot.Tone));

            var props = BuildSpecialProperties(data);
            if (props.Count > 0)
                lines.Add(new AppraisalLine("Properties: " + string.Join(", ", props)));

            if (!string.IsNullOrEmpty(data.BoostText))
                lines.Add(new AppraisalLine(data.BoostText));

            if (data.MinLevel.HasValue && data.MinLevel.Value > 0)
                lines.Add(new AppraisalLine($"Restricted to level {data.MinLevel.Value} and above."));
            if (data.MaxLevel.HasValue && data.MaxLevel.Value > 0)
                lines.Add(new AppraisalLine($"Restricted to level {data.MaxLevel.Value} and below."));

            if (!string.IsNullOrEmpty(data.HookText))
                lines.Add(new AppraisalLine(data.HookText));

            if (data.RequiredSkillId.HasValue && data.RequiredSkillLevel.HasValue)
            {
                var skillName = FormatSkillName(data.RequiredSkillId.Value, data.RequiredSkillName);
                lines.Add(new AppraisalLine($"Requires {skillName} {data.RequiredSkillLevel.Value}"));
            }

            foreach (var req in data.WieldRequirements)
                lines.Add(new AppraisalLine(req));

            if (data.ItemLevel.HasValue)
            {
                var xpStr = data.ItemXp.HasValue && data.ItemMaxXp.HasValue
                    ? string.Create(CultureInfo.InvariantCulture, $" ({data.ItemXp.Value:N0} / {data.ItemMaxXp.Value:N0} XP)")
                    : string.Empty;
                lines.Add(new AppraisalLine($"Item Level: {data.ItemLevel.Value}{xpStr}"));
            }

            foreach (var req in data.ActivationRequirements)
                lines.Add(new AppraisalLine(req));

            if (data.HealKitSkillBonus.HasValue)
                lines.Add(new AppraisalLine($"Bonus to Healing Skill: +{data.HealKitSkillBonus.Value}"));

            if (data.ItemsCapacity.HasValue || data.ContainersCapacity.HasValue)
            {
                var capParts = new List<string>();
                if (data.ItemsCapacity.HasValue && data.ItemsCapacity.Value > 0)
                    capParts.Add($"{data.ItemsCapacity.Value} items");
                if (data.ContainersCapacity.HasValue && data.ContainersCapacity.Value > 0)
                    capParts.Add($"{data.ContainersCapacity.Value} containers");
                if (capParts.Count > 0)
                    lines.Add(new AppraisalLine("Holds up to " + string.Join(" and ", capParts) + "."));
            }

            if (data.LockpickDifficulty.HasValue)
                lines.Add(new AppraisalLine($"Resistance to Lockpicking: {data.LockpickDifficulty.Value}"));

            if (data.UsesRemaining.HasValue)
            {
                var maxPart = data.UsesMax.HasValue ? $" out of {data.UsesMax.Value}" : string.Empty;
                lines.Add(new AppraisalLine($"Number of uses remaining: {data.UsesRemaining.Value}{maxPart}"));
            }

            if (!string.IsNullOrEmpty(data.CraftsmanName))
                lines.Add(new AppraisalLine($"Crafted by {data.CraftsmanName}"));

            if (data.CannotBeSold)
                lines.Add(new AppraisalLine("This item cannot be sold."));

            if (data.HasRareTimer)
                lines.Add(new AppraisalLine("This rare item has a timer restriction of 3 minutes. You will not be able to use another rare item with a timer within 3 minutes of using this one."));

            if (data.RareId.HasValue && data.RareId.Value > 0)
                lines.Add(new AppraisalLine($"Rare #{data.RareId.Value}"));

            if (data.IsPlayerKillerLite)
                lines.Add(new AppraisalLine("Player Killer Lite"));

            if (data.SpellDescriptions.Count > 0)
            {
                lines.Add(new AppraisalLine("Spell Descriptions:"));
                foreach (var (sName, sDesc) in data.SpellDescriptions)
                    lines.Add(new AppraisalLine(string.IsNullOrEmpty(sDesc) ? $"~ {sName}" : $"~ {sName}: {sDesc}"));
            }
            else if (data.Spells.Count > 0)
                lines.Add(new AppraisalLine("Spells: " + string.Join(", ", data.Spells)));

            if (data.EnchantmentDescriptions.Count > 0)
            {
                lines.Add(new AppraisalLine("Enchantments:"));
                foreach (var (eName, eDesc) in data.EnchantmentDescriptions)
                    lines.Add(new AppraisalLine(string.IsNullOrEmpty(eDesc) ? $"~ {eName}" : $"~ {eName}: {eDesc}"));
            }
            else if (data.Enchantments.Count > 0)
                lines.Add(new AppraisalLine("Enchantments: " + string.Join(", ", data.Enchantments)));

            if (data.ManaStoneStoredMana.HasValue)
                lines.Add(new AppraisalLine(string.Create(CultureInfo.InvariantCulture, $"Stored Mana: {data.ManaStoneStoredMana.Value:N0}")));
            if (data.ManaStoneEfficiency.HasValue && data.ManaStoneEfficiency.Value > 0)
                lines.Add(new AppraisalLine(string.Create(CultureInfo.InvariantCulture, $"Efficiency: {data.ManaStoneEfficiency.Value * 100.0:0.#}%")));
            if (data.ManaStoneDestroyChance.HasValue && data.ManaStoneDestroyChance.Value > 0)
                lines.Add(new AppraisalLine(string.Create(CultureInfo.InvariantCulture, $"Chance of Destruction: {data.ManaStoneDestroyChance.Value * 100.0:0.#}%")));

            if (data.Spellcraft.HasValue && data.Spellcraft.Value > 0)
                lines.Add(new AppraisalLine($"Spellcraft: {data.Spellcraft.Value}"));

            if (data.ManaCurrent.HasValue && data.ManaMax.HasValue)
            {
                var absRate = data.ManaRate.HasValue ? Math.Abs(data.ManaRate.Value) : 0.0;
                var rateText = absRate > 1e-6
                    ? string.Create(CultureInfo.InvariantCulture, $" (1 pt / {1.0 / absRate:0.#} sec)")
                    : string.Empty;
                lines.Add(new AppraisalLine(string.Create(CultureInfo.InvariantCulture, $"Mana: {data.ManaCurrent.Value:N0} / {data.ManaMax.Value:N0}{rateText}")));
            }

            if (!data.ManaRate.HasValue && data.ItemManaCost.HasValue)
            {
                var costLine = data.ItemManaCost.Value > 0
                    ? $"Mana Cost: {data.ItemManaCost.Value}. (Can be reduced by the Mana Conversion skill)"
                    : $"Mana Cost: {data.ItemManaCost.Value}.";
                lines.Add(new AppraisalLine(costLine));
            }

            if (data.LifespanRemaining.HasValue && data.LifespanRemaining.Value > 0)
                lines.Add(new AppraisalLine($"Lifespan: {SpellFormulaResolver.FormatEnchantmentDuration(data.LifespanRemaining.Value)}"));

            if (!string.IsNullOrEmpty(data.ShortDescription))
                lines.Add(new AppraisalLine(data.ShortDescription));

            if (!string.IsNullOrEmpty(data.Description))
                lines.Add(new AppraisalLine(data.Description));

            if (!string.IsNullOrEmpty(data.PortalDestination))
                lines.Add(new AppraisalLine($"Destination: {data.PortalDestination}"));

            if (data.IsCreature && data.ShowUnenchantableLegend)
                lines.Add(new AppraisalLine("* = Unenchantable"));

            return lines;
        }

        private static string FormatWeaponSpeed(int time) =>
            time <= 20 ? "Very Fast"
                : time <= 35 ? "Fast"
                : time <= 50 ? "Average"
                : time <= 65 ? "Slow"
                : "Very Slow";

        private static List<string> BuildSpecialProperties(AppraisalData data)
        {
            var props = new List<string>();
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.CriticalStrike))
                props.Add("Critical Strike");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.CripplingBlow))
                props.Add("Crippling Blow");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.ArmorRending))
                props.Add("Armor Rending");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.SlashRending))
                props.Add("Slash Rending");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.PierceRending))
                props.Add("Pierce Rending");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.BludgeonRending))
                props.Add("Bludgeon Rending");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.AcidRending))
                props.Add("Acid Rending");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.ColdRending))
                props.Add("Cold Rending");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.ElectricRending))
                props.Add("Lightning Rending");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.FireRending))
                props.Add("Fire Rending");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.MagicDefense))
                props.Add("+1 Magic Defense");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.MissileDefense))
                props.Add("+1 Missile Defense");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.MeleeDefense))
                props.Add("+1 Melee Defense");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.NetherRending))
                props.Add("Nether Rending");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.IgnoreSomeMagicProjectileDamage))
                props.Add("Magic Absorbing");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.AlwaysCritical))
                props.Add("Phantasmal");

            if (data.HasCrushingBlow)
                props.Add("Crushing Blow");
            if (data.HasBitingStrike)
                props.Add("Biting Strike");
            if (data.HasArmorCleaving)
                props.Add("Armor Cleaving");
            if (data.HasMultiStrike)
                props.Add("Multi-Strike");
            if (data.HasCleave)
                props.Add("Cleave");
            if (!string.IsNullOrEmpty(data.CastOnStrikeSpellName))
                props.Add($"Cast on Strike: {data.CastOnStrikeSpellName}");

            if (data.ResistanceCleaving != DamageType.Undef)
                props.Add("Resistance Cleaving: " + FormatDamageTypes(data.ResistanceCleaving));

            if (!string.IsNullOrEmpty(data.SlayerCreatureName))
                props.Add(data.SlayerBonus.HasValue
                    ? string.Create(CultureInfo.InvariantCulture, $"{data.SlayerCreatureName} Slayer ({data.SlayerBonus.Value:0.##}x)")
                    : $"{data.SlayerCreatureName} Slayer");

            if (data.IsAttuned)
                props.Add("Attuned");
            if (data.IsBonded)
                props.Add("Bonded");
            if (data.IsIvoryable)
                props.Add("Ivoryable");
            if (data.IsRetained)
                props.Add("Retained");
            if (data.IsUnenchantable)
                props.Add("Unenchantable");
            if (data.IsDyeable)
                props.Add("Dyeable");
            if (data.IsUnique)
                props.Add("Unique");
            if (data.CooldownDuration.HasValue && data.CooldownDuration.Value > 0)
                props.Add($"Cooldown When Used: {SpellFormulaResolver.FormatEnchantmentDuration(data.CooldownDuration.Value)}");

            return props;
        }

        private static string FormatDamageTypes(DamageType mask)
        {
            var parts = new List<string>();
            if (mask.HasFlag(DamageType.Slash)) parts.Add("Slashing");
            if (mask.HasFlag(DamageType.Pierce)) parts.Add("Piercing");
            if (mask.HasFlag(DamageType.Bludgeon)) parts.Add("Bludgeoning");
            if (mask.HasFlag(DamageType.Cold)) parts.Add("Cold");
            if (mask.HasFlag(DamageType.Fire)) parts.Add("Fire");
            if (mask.HasFlag(DamageType.Acid)) parts.Add("Acid");
            if (mask.HasFlag(DamageType.Electric)) parts.Add("Electric");
            if (mask.HasFlag(DamageType.Nether)) parts.Add("Nether");
            return string.Join("/", parts);
        }
    }
}
