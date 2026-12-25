using System;
using System.Collections.Generic;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.Structures;
using ACE.Physics.Common;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What the enchantments on the character make of its attributes, vitals and skills.
    /// The server sends the values without them, and both sides work out the rest.
    /// retail: CEnchantmentRegistry
    /// </summary>
    internal static class EnchantmentRules
    {
        // The attribute of a character that hasn't been described yet.
        private const int DefaultAttribute = 10;

        /// <summary>
        /// An attribute with the enchantments on it.
        /// retail: CACQualities::InqAttribute, CEnchantmentRegistry::EnchantAttribute
        /// </summary>
        public static int GetAttribute(CharacterState character, PropertyAttribute attribute, Enchantment[] enchantments)
        {
            var value = character.GetAttribute(attribute) is AttributeState state ? (int)(state.Initial + state.Ranks) : DefaultAttribute;
            var least = value < 10 ? 1 : 10;

            return Math.Max(least, Enchant(value, enchantments, EnchantmentTypeFlags.Attribute, (uint)attribute));
        }

        /// <summary>
        /// How much the character can carry before it slows it down, in burden units.
        /// retail: EncumbranceSystem::EncumbranceCapacity
        /// </summary>
        public static int GetCarryingCapacity(CharacterState character, Enchantment[] enchantments)
        {
            return EncumbranceSystem.EncumbranceCapacity(GetAttribute(character, PropertyAttribute.Strength, enchantments),
                character.GetInt(PropertyInt.AugmentationIncreasedCarryingCapacity) ?? 0);
        }

        /// <summary>
        /// A value with the enchantments on it: vitae, then what scales it, then what adds to it. Vitae doesn't touch the attributes.
        /// retail: CEnchantmentRegistry::EnchantSkill, CEnchantmentRegistry::EnchantAttribute, CEnchantmentRegistry::EnchantAttribute2nd
        /// </summary>
        public static int Enchant(int value, Enchantment[] enchantments, EnchantmentTypeFlags kind, uint key)
        {
            var result = (float)value;

            if (kind != EnchantmentTypeFlags.Attribute)
            {
                foreach (var enchantment in enchantments)
                {
                    if ((enchantment.StatModType & EnchantmentTypeFlags.Vitae) != 0)
                        result *= enchantment.StatModValue;
                }
            }

            var affecting = Strongest(enchantments, one => (one.StatModType & kind) != 0
                && ((one.StatModType & EnchantmentTypeFlags.MultipleStat) != 0 || one.StatModKey == key));

            foreach (var enchantment in affecting)
            {
                if ((enchantment.StatModType & EnchantmentTypeFlags.Multiplicative) != 0)
                    result *= enchantment.StatModValue;
                else
                    result += enchantment.StatModValue;
            }

            return result <= 0.5f ? 0 : (int)Math.Floor(result + 0.5f);
        }

        /// <summary>
        /// The enchantments that count: of each spell category only the strongest, and of two as strong the later.
        /// retail: CEnchantmentRegistry::CullEnchantmentsFromList, CEnchantmentRegistry::GetEnchantmentsInEffect, Enchantment::Duel
        /// </summary>
        /// <param name="enchantments">What scales a value before what adds to one, as the character's state gives them.</param>
        /// <param name="isWanted">Which to look at. Vitae and cooldowns never are.</param>
        public static List<Enchantment> Strongest(Enchantment[] enchantments, Predicate<Enchantment> isWanted)
        {
            var strongest = new List<Enchantment>();

            foreach (var enchantment in enchantments)
            {
                if ((enchantment.StatModType & (EnchantmentTypeFlags.Vitae | EnchantmentTypeFlags.Cooldown)) != 0 || !isWanted(enchantment))
                    continue;

                var rival = strongest.FindIndex(other => other.SpellCategory == enchantment.SpellCategory);

                if (rival >= 0)
                {
                    var other = strongest[rival];
                    if (other.PowerLevel > enchantment.PowerLevel || other.PowerLevel == enchantment.PowerLevel && other.StartTime > enchantment.StartTime)
                        continue;

                    strongest.RemoveAt(rival);
                }

                strongest.Add(enchantment);
            }

            return strongest;
        }
    }
}
