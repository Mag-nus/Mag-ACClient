using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using ACE.Entity.Enum;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public enum AppraisalTone
    {
        Normal = 0,
        ModHigh = 1,
        ModLow = 2
    }

    public readonly record struct AppraisalLine(string Text, AppraisalTone Tone = AppraisalTone.Normal);

    /// <summary>
    /// Input model for retail item/creature examine formatting.
    /// </summary>
    public sealed class AppraisalData
    {
        public string Name { get; set; }
        public int? Value { get; set; }
        public int? Burden { get; set; }
        public int? ArmorLevel { get; set; }
        public int? ShieldLevel { get; set; }
        public bool IsShield { get; set; }
        public int? MaxDamage { get; set; }
        public double? DamageVariance { get; set; }
        public DamageType DamageType { get; set; }
        public int? WeaponTime { get; set; }
        public ImbuedEffectType ImbuedEffect { get; set; }
        public bool HasCrushingBlow { get; set; }
        public bool HasBitingStrike { get; set; }
        public bool HasArmorCleaving { get; set; }
        public bool HasIgnoreShield { get; set; }
        public DamageType ResistanceCleaving { get; set; }
        public int? RequiredSkillId { get; set; }
        public string RequiredSkillName { get; set; }
        public int? RequiredSkillLevel { get; set; }
        public bool IsCreature { get; set; }
        public bool ShowUnenchantableLegend { get; set; }
        public bool IsPlayerKillerLite { get; set; }
        public List<string> Spells { get; } = new List<string>();
        public string Description { get; set; }
    }

    /// <summary>
    /// Formats retail End-of-Retail examine/appraisal text and applies CustomDM client text/property patches when enabled via <see cref="ClientFeatureFlags"/>.
    /// </summary>
    public static class ItemAppraisalFormatter
    {
        public const int AnyMagicSkillId = 43;
        public const int VoidMagicSkillId = 43;
        public const DamageType AllPhysicalAndElementalDamage =
            DamageType.Slash | DamageType.Pierce | DamageType.Bludgeon | DamageType.Cold | DamageType.Fire | DamageType.Acid | DamageType.Electric;

        public static UiColor ToneColor(AppraisalTone tone) => tone switch
        {
            AppraisalTone.ModHigh => new UiColor(0, 255, 0, 255),
            AppraisalTone.ModLow => new UiColor(255, 0, 0, 255),
            _ => UiColor.White
        };

        public static string FormatSkillName(int skillId, string datName, ClientFeatureFlags flags = null)
        {
            flags ??= ClientFeatureFlags.CreateRetail();
            if (skillId == AnyMagicSkillId && string.IsNullOrEmpty(datName))
                return flags.AnyMagicSkillName ? "any Magic" : "Void Magic";

            if (flags.VoidMagicToAny && string.Equals(datName, "Void Magic", StringComparison.Ordinal))
                return "Any";

            return datName ?? string.Empty;
        }

        public static string FormatHousePurchaseConfirmation(ClientFeatureFlags flags = null)
        {
            flags ??= ClientFeatureFlags.CreateRetail();
            return flags.RemoveHouseRepurchaseWarning
                ? "Are you sure you want to buy this house?"
                : "Are you sure you want to buy this house? You will not be able to purchase another house for 30 days.";
        }

        public static string FormatPklPortalMessage(bool interaction, ClientFeatureFlags flags = null)
        {
            flags ??= ClientFeatureFlags.CreateRetail();
            if (flags.PklToHardcoreKillerText)
                return interaction
                    ? "Hardcore Killers may not interact with that portal!"
                    : "Hardcore Killers may not use this portal.";

            return interaction
                ? "Lite Player Killers may not interact with that portal!"
                : "Lite Player Killers may not use this portal.";
        }

        public static string FormatPklCommandMessage(ClientFeatureFlags flags = null)
        {
            flags ??= ClientFeatureFlags.CreateRetail();
            return flags.PklToHardcoreKillerText
                ? "Only Hardcore Killer characters may use this command!"
                : "Only Player Killer Lite characters may use this command!";
        }

        public static string FormatSkillFormula(string defaultFormula, ClientFeatureFlags flags = null)
        {
            flags ??= ClientFeatureFlags.CreateRetail();
            return flags.HideClientSkillFormula ? string.Empty : (defaultFormula ?? string.Empty);
        }

        public static List<AppraisalLine> Format(AppraisalData data, ClientFeatureFlags flags = null)
        {
            flags ??= ClientFeatureFlags.CreateRetail();
            var lines = new List<AppraisalLine>();
            if (data == null)
                return lines;

            if (data.Value.HasValue)
                lines.Add(new AppraisalLine($"Value: {data.Value.Value.ToString("N0", CultureInfo.InvariantCulture)}"));

            if (data.Burden.HasValue)
                lines.Add(new AppraisalLine($"Burden: {data.Burden.Value.ToString("N0", CultureInfo.InvariantCulture)}"));
            else if (!data.IsCreature)
                lines.Add(new AppraisalLine(flags.UnknownBurdenQuestionMarks ? "Burden: ???" : "Burden: Unknown"));

            if (data.IsShield)
            {
                if (data.ArmorLevel.HasValue)
                    lines.Add(new AppraisalLine($"Armor Level: {data.ArmorLevel.Value}"));

                if (flags.ShieldLevelCoversFront)
                    lines.Add(new AppraisalLine("Covers Front"));
                else if (!flags.HideBaseShieldLevel)
                    lines.Add(new AppraisalLine(data.ShieldLevel.HasValue ? $"Shield Level: {data.ShieldLevel.Value}" : "Shield Level: Unknown"));
            }
            else if (data.ArmorLevel.HasValue)
                lines.Add(new AppraisalLine($"Armor Level: {data.ArmorLevel.Value}"));

            if (data.MaxDamage.HasValue && data.MaxDamage.Value > 0)
            {
                var max = (double)data.MaxDamage.Value;
                var min = max * (1.0 - Math.Clamp(data.DamageVariance ?? 0.0, 0.0, 1.0));
                var minStr = flags.WholeIntegerWeaponDamage
                    ? Math.Round(min, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture)
                    : min.ToString("G4", CultureInfo.InvariantCulture);
                var maxStr = flags.WholeIntegerWeaponDamage
                    ? Math.Round(max, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture)
                    : max.ToString("G4", CultureInfo.InvariantCulture);
                var dmgType = data.DamageType != DamageType.Undef ? $" ({FormatDamageTypes(data.DamageType)})" : string.Empty;
                lines.Add(new AppraisalLine($"Damage: {minStr} - {maxStr}{dmgType}"));
            }

            if (data.WeaponTime.HasValue)
                lines.Add(new AppraisalLine($"Speed: {data.WeaponTime.Value}"));

            var props = BuildSpecialProperties(data, flags);
            if (props.Count > 0)
                lines.Add(new AppraisalLine("Properties: " + string.Join(", ", props)));

            if (data.RequiredSkillId.HasValue && data.RequiredSkillLevel.HasValue)
            {
                var skillName = FormatSkillName(data.RequiredSkillId.Value, data.RequiredSkillName, flags);
                lines.Add(new AppraisalLine($"Requires {skillName} {data.RequiredSkillLevel.Value}"));
            }

            if (data.IsPlayerKillerLite)
                lines.Add(new AppraisalLine(flags.PklToHardcoreKillerText ? "Player Killer" : "Player Killer Lite"));

            if (data.Spells.Count > 0)
                lines.Add(new AppraisalLine("Spells: " + string.Join(", ", data.Spells)));

            if (!string.IsNullOrEmpty(data.Description))
                lines.Add(new AppraisalLine(data.Description));

            if (data.IsCreature && data.ShowUnenchantableLegend && !flags.HideUnenchantableLegend)
                lines.Add(new AppraisalLine("* = Unenchantable"));

            return lines;
        }

        private static List<string> BuildSpecialProperties(AppraisalData data, ClientFeatureFlags flags)
        {
            var props = new List<string>();
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.MagicDefense))
                props.Add(flags.StripDefenseImbuePlusOne ? "Magic Defense" : "+1 Magic Defense");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.MissileDefense))
                props.Add(flags.StripDefenseImbuePlusOne ? "Missile Defense" : "+1 Missile Defense");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.MeleeDefense))
                props.Add(flags.StripDefenseImbuePlusOne ? "Melee Defense" : "+1 Melee Defense");
            if (data.ImbuedEffect.HasFlag(ImbuedEffectType.NetherRending))
                props.Add(flags.NetherToResistanceRending ? "Resistance Rending" : "Nether Rending");

            if (data.HasCrushingBlow)
                props.Add("Crushing Blow");
            if (data.HasBitingStrike)
                props.Add("Biting Strike");
            if (data.HasArmorCleaving)
                props.Add("Armor Cleaving");
            if (data.HasIgnoreShield && flags.ShowShieldCleavingProperty)
                props.Add("Shield Cleaving");

            if (data.ResistanceCleaving != DamageType.Undef)
            {
                if (flags.ShortAllResistanceCleaving && (data.ResistanceCleaving & AllPhysicalAndElementalDamage) == AllPhysicalAndElementalDamage)
                    props.Add("Resistance Cleaving");
                else
                    props.Add("Resistance Cleaving: " + FormatDamageTypes(data.ResistanceCleaving));
            }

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
