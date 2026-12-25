using System;
using System.Collections.Generic;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What the server told about an item that was examined, with its numbers as the retail client's examination window shows them.
    /// A number that the item doesn't have is null.
    /// retail: ItemExamineUI
    /// </summary>
    public sealed class AppraisedItem
    {
        // Marks a spell that has been cast on the item, among those that are its own. retail: ItemExamineUI::Appraisal_ShowMagicInfo
        private const uint IsEnchantment = 0x80000000;

        // An item can have four requirements of whoever wields it, each in three properties.
        private static readonly (PropertyInt Kind, PropertyInt Difficulty)[] requirements =
        {
            (PropertyInt.WieldRequirements, PropertyInt.WieldDifficulty),
            (PropertyInt.WieldRequirements2, PropertyInt.WieldDifficulty2),
            (PropertyInt.WieldRequirements3, PropertyInt.WieldDifficulty3),
            (PropertyInt.WieldRequirements4, PropertyInt.WieldDifficulty4),
        };

        private readonly GameEventIdentifyObjectResponse appraisal;

        public AppraisedItem(in GameEventIdentifyObjectResponse appraisal)
        {
            this.appraisal = appraisal;

            var spells = new List<uint>();
            var enchantments = new List<uint>();

            foreach (var spell in appraisal.Spells ?? [])
            {
                if ((spell & IsEnchantment) == 0)
                    spells.Add(spell);
                else
                    enchantments.Add(spell & ~IsEnchantment);
            }

            Spells = spells;
            Enchantments = enchantments;
        }

        /// <summary>
        /// Whether the character's skill was enough to learn all that there is.
        /// </summary>
        public bool Success => appraisal.Success;

        /// <summary>
        /// The item's own spells.
        /// </summary>
        public IReadOnlyList<uint> Spells { get; }

        /// <summary>
        /// The spells that have been cast on it.
        /// </summary>
        public IReadOnlyList<uint> Enchantments { get; }

        // retail: ItemExamineUI::Appraisal_ShowWeaponAndArmorData, for these down to the attack bonus.
        public double? MaxDamage => appraisal.Weapon?.Damage;

        public double? MinDamage => appraisal.Weapon is WeaponProfile weapon ? Math.Round((1 - weapon.DamageVariance) * weapon.Damage, 2) : null;

        public double? Speed => appraisal.Weapon?.Time;

        /// <summary>
        /// The skill a weapon is used with, or none.
        /// </summary>
        public Skill Skill => appraisal.Weapon?.Skill ?? Skill.None;

        /// <summary>
        /// How much a bow or another launcher adds to its ammunition's damage, in percent.
        /// </summary>
        public double? DamageModifier => Percent(appraisal.Weapon?.DamageModifier, 0);

        public double? ElementalBonus => GetInt(PropertyInt.ElementalDamageBonus);

        public double? AttackBonus => Percent(appraisal.Weapon?.Offense, 0);

        // retail: ItemExamineUI::Appraisal_ShowDefenseModData
        public double? MeleeDefense => Percent(GetFloat(PropertyFloat.WeaponDefense), 1);

        public double? MissileDefense => Percent(GetFloat(PropertyFloat.WeaponMissileDefense), 1);

        public double? MagicDefense => Percent(GetFloat(PropertyFloat.WeaponMagicDefense), 1);

        // retail: ItemExamineUI::Appraisal_ShowCasterData
        public double? ManaConversion => Percent(1 + GetFloat(PropertyFloat.ManaConversionMod), 0);

        /// <summary>
        /// How much a wand adds to the damage of spells of its own kind, against monsters, in percent. The window has none for a wand without a kind.
        /// </summary>
        public double? SpellDamage => GetInt(PropertyInt.DamageType) == null ? null : Percent(GetFloat(PropertyFloat.ElementalDamageMod), 1);

        public double? ArmorLevel => GetInt(PropertyInt.ArmorLevel);

        public ArmorProfile? Protection => appraisal.Armor;

        public WeaponProfile? Weapon => appraisal.Weapon;

        /// <summary>
        /// The kinds of damage a weapon does, or a wand's spells.
        /// </summary>
        public DamageType DamageType => appraisal.Weapon is WeaponProfile weapon && weapon.DamageType != DamageType.Undef
            ? weapon.DamageType
            : (DamageType)(GetInt(PropertyInt.DamageType) ?? 0);

        public EquipmentSet Set => (EquipmentSet)(GetInt(PropertyInt.EquipmentSetId) ?? 0);

        /// <summary>
        /// The level a character has to have to wield it, or 0.
        /// </summary>
        public int WieldLevel => GetRequirement(kind => kind == WieldRequirement.Level);

        /// <summary>
        /// The skill a character has to have to wield it, or 0. Which skill that is the properties say.
        /// </summary>
        public int WieldSkill => GetRequirement(kind => kind == WieldRequirement.Skill || kind == WieldRequirement.RawSkill);

        public int? GetInt(PropertyInt property)
        {
            foreach (var one in appraisal.Ints ?? [])
            {
                if (one.Property == property)
                    return one.Value;
            }

            return null;
        }

        public long? GetInt64(PropertyInt64 property)
        {
            foreach (var one in appraisal.Int64s ?? [])
            {
                if (one.Property == property)
                    return one.Value;
            }

            return null;
        }

        public bool? GetBool(PropertyBool property)
        {
            foreach (var one in appraisal.Bools ?? [])
            {
                if (one.Property == property)
                    return one.Value;
            }

            return null;
        }

        public double? GetFloat(PropertyFloat property)
        {
            foreach (var one in appraisal.Floats ?? [])
            {
                if (one.Property == property)
                    return one.Value;
            }

            return null;
        }

        public string GetString(PropertyString property)
        {
            foreach (var one in appraisal.Strings ?? [])
            {
                if (one.Property == property)
                    return one.Value;
            }

            return null;
        }

        /// <summary>
        /// The kinds of damage in a weapon's flags, by the names the retail client shows.
        /// </summary>
        public static List<string> GetNames(DamageType types)
        {
            var names = new List<string>();

            for (var bit = 1; bit <= (int)DamageType.Nether; bit <<= 1)
            {
                if (((int)types & bit) != 0 && ((DamageType)bit).GetName() is string name)
                    names.Add(name);
            }

            return names;
        }

        private int GetRequirement(Predicate<WieldRequirement> isWanted)
        {
            var most = 0;

            foreach (var (kind, difficulty) in requirements)
            {
                if (GetInt(kind) is int value && isWanted((WieldRequirement)value))
                    most = Math.Max(most, GetInt(difficulty) ?? 0);
            }

            return most;
        }

        /// <summary>
        /// What a factor adds, in percent: 1.15 is 15. retail: ModifierToString, SmallModifierToString
        /// </summary>
        private static double? Percent(double? factor, int decimals)
        {
            return factor is double value ? Math.Round((value - 1) * 100, decimals, MidpointRounding.AwayFromZero) : null;
        }
    }
}
