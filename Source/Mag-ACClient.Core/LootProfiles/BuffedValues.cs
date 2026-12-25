using System;
using System.Collections.Generic;

using ACE.Entity.Enum.Properties;

namespace Mag_ACClient.Core.LootProfiles
{
    /// <summary>
    /// What a loot profile works out of an item's numbers: with its cantrips on them, and with the tinkering that it can still take.
    /// The item has to have been examined. The arithmetic is VTClassic's, whose profiles were written against it.
    /// </summary>
    internal static class BuffedValues
    {
        // How much damage the best of the spells a player casts on a weapon adds.
        private const int BestSpell = 24;

        private const int MostTinkers = 10;
        private const double IronOrGranite = 0.8;

        // What each cantrip adds, by the spell. Only these count: the spells a player casts anyway don't tell one item from another.
        private static readonly Dictionary<uint, (int Key, int Bonus)> intCantrips = new Dictionary<uint, (int Key, int Bonus)>
        {
            { 2598, (ProfiledItem.MaxDamageKey, 2) },
            { 2586, (ProfiledItem.MaxDamageKey, 4) },
            { 4661, (ProfiledItem.MaxDamageKey, 7) },
            { 6089, (ProfiledItem.MaxDamageKey, 10) },
            { 2604, ((int)PropertyInt.ArmorLevel, 20) },
            { 2592, ((int)PropertyInt.ArmorLevel, 40) },
            { 4667, ((int)PropertyInt.ArmorLevel, 60) },
            { 6095, ((int)PropertyInt.ArmorLevel, 80) },
        };

        // What the ones for mana conversion give is multiplied.
        private static readonly Dictionary<uint, (int Key, double Bonus)> doubleCantrips = new Dictionary<uint, (int Key, double Bonus)>
        {
            { 3251, ((int)PropertyFloat.ElementalDamageMod, 0.01) },
            { 3250, ((int)PropertyFloat.ElementalDamageMod, 0.03) },
            { 4670, ((int)PropertyFloat.ElementalDamageMod, 0.05) },
            { 6098, ((int)PropertyFloat.ElementalDamageMod, 0.07) },
            { 2603, (ProfiledItem.AttackBonusKey, 0.03) },
            { 2591, (ProfiledItem.AttackBonusKey, 0.05) },
            { 4666, (ProfiledItem.AttackBonusKey, 0.07) },
            { 6094, (ProfiledItem.AttackBonusKey, 0.09) },
            { 2600, ((int)PropertyFloat.WeaponDefense, 0.03) },
            { 3985, ((int)PropertyFloat.WeaponDefense, 0.04) },
            { 2588, ((int)PropertyFloat.WeaponDefense, 0.05) },
            { 4663, ((int)PropertyFloat.WeaponDefense, 0.07) },
            { 6091, ((int)PropertyFloat.WeaponDefense, 0.09) },
            { 3201, ((int)PropertyFloat.ManaConversionMod, 1.05) },
            { 3199, ((int)PropertyFloat.ManaConversionMod, 1.1) },
            { 3202, ((int)PropertyFloat.ManaConversionMod, 1.15) },
            { 3200, ((int)PropertyFloat.ManaConversionMod, 1.2) },
            { 6086, ((int)PropertyFloat.ManaConversionMod, 1.25) },
            { 6087, ((int)PropertyFloat.ManaConversionMod, 1.3) },
        };

        private static readonly PropertyInt[] ratings =
        {
            PropertyInt.GearDamage, PropertyInt.GearDamageResist, PropertyInt.GearCrit, PropertyInt.GearCritResist, PropertyInt.GearCritDamage,
            PropertyInt.GearCritDamageResist, PropertyInt.GearHealingBoost, PropertyInt.GearMaxHealth,
        };

        public static int GetInt(ProfiledItem item, int key)
        {
            if (!item.TryGetInt(key, out var value) || value is not int sum)
                return 0;

            foreach (var spell in item.Appraisal.Spells)
            {
                if (intCantrips.TryGetValue(spell, out var cantrip) && cantrip.Key == key)
                    sum += cantrip.Bonus;
            }

            return sum;
        }

        public static double GetDouble(ProfiledItem item, int key)
        {
            if (!item.TryGetDouble(key, out var value) || value is not double sum)
                return 0;

            foreach (var spell in item.Appraisal.Spells)
            {
                if (doubleCantrips.TryGetValue(spell, out var cantrip) && cantrip.Key == key)
                    sum = key == (int)PropertyFloat.ManaConversionMod ? sum * cantrip.Bonus : sum + cantrip.Bonus;
            }

            return sum;
        }

        /// <summary>
        /// The middle between the least and the most that a weapon does.
        /// </summary>
        public static double GetMedianDamage(ProfiledItem item)
        {
            var most = GetInt(item, ProfiledItem.MaxDamageKey);
            return (most * (1 - GetVariance(item)) + most) / 2;
        }

        public static double GetMissileDamage(ProfiledItem item)
        {
            return GetInt(item, ProfiledItem.MaxDamageKey) + (GetDouble(item, ProfiledItem.DamageModifierKey) - 1) * 100 / 3 + GetPlain(item, PropertyInt.ElementalDamageBonus);
        }

        public static int GetTotalRatings(ProfiledItem item)
        {
            var sum = 0;

            foreach (var rating in ratings)
                sum += GetPlain(item, rating);

            return sum;
        }

        /// <summary>
        /// The damage a weapon does on average, critical hits among it, with the best spell on it and once it has been tinkered for damage as often
        /// as it can be.
        /// </summary>
        public static double GetTinkedDamage(ProfiledItem item)
        {
            return Tinker(item, 0, 0, out _, out _);
        }

        /// <summary>
        /// Whether a weapon can be tinkered until it has so much melee defense and attack bonus, and then still does so much damage.
        /// </summary>
        public static bool CanReach(ProfiledItem item, double damage, double defense, double attack)
        {
            return Tinker(item, defense, attack, out var hasDefense, out var hasAttack) >= damage && hasDefense && hasAttack;
        }

        private static double Tinker(ProfiledItem item, double wantedDefense, double wantedAttack, out bool hasDefense, out bool hasAttack)
        {
            var most = GetInt(item, ProfiledItem.MaxDamageKey);
            var variance = GetVariance(item);
            var defense = GetDouble(item, (int)PropertyFloat.WeaponDefense);
            var attack = GetDouble(item, ProfiledItem.AttackBonusKey);
            var left = Math.Max(MostTinkers - GetPlain(item, PropertyInt.NumTimesTinkered), 0);

            // One is kept for the imbuing.
            if (GetPlain(item, PropertyInt.ImbuedEffect) == 0)
                left--;

            // What no material is named for can't be tinkered.
            if (GetPlain(item, PropertyInt.MaterialType) == 0)
                left = 0;

            for (; left > 0; left--)
            {
                if (defense < wantedDefense)
                    defense += 0.01;
                else if (attack < wantedAttack)
                    attack += 0.01;
                else if (GetAverageDamage(most + BestSpell + 1, variance) >= GetAverageDamage(most + BestSpell, variance * IronOrGranite))
                    most++;
                else
                    variance *= IronOrGranite;
            }

            hasDefense = defense >= wantedDefense;
            hasAttack = attack >= wantedAttack;
            return GetAverageDamage(most + BestSpell, variance);
        }

        // One hit in ten is critical, and does twice the most.
        private static double GetAverageDamage(int most, double variance)
        {
            return most * (0.9 * (2 - variance) / 2 + 0.1 * 2);
        }

        private static double GetVariance(ProfiledItem item)
        {
            return item.TryGetDouble(ProfiledItem.VarianceKey, out var variance) ? variance ?? 0 : 0;
        }

        private static int GetPlain(ProfiledItem item, PropertyInt property)
        {
            return item.TryGetInt((int)property, out var value) ? value ?? 0 : 0;
        }
    }
}
