using System;

using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// How good the player's own character is at a skill.
    /// The server says what the character has raised it by, and both sides work out the rest, from a formula in the dat files.
    /// </summary>
    internal static class SkillRules
    {
        /// <summary>
        /// A skill with the enchantments on the character, or without them.
        /// retail: CACQualities::InqSkill, CACQualities::InqSkillBaseLevel
        /// </summary>
        /// <param name="enchantments">The enchantments on the character, or null for the skill without them, which retail calls raw.</param>
        public static int GetSkill(CharacterState character, SkillTable skills, Skill skill, Enchantment[] enchantments)
        {
            var state = character.GetSkill(skill);
            var advancement = state?.Advancement ?? SkillAdvancementClass.Untrained;
            var isRaw = enchantments == null;
            var onAttributes = enchantments ?? Array.Empty<Enchantment>();

            var value = 0;

            // What the attributes give, for a skill the character may use at all.
            if (skills.SkillBaseHash.TryGetValue((uint)skill, out var skillBase) && (uint)advancement >= skillBase.MinLevel)
            {
                var formula = skillBase.Formula;

                if (formula.Z != 0)
                {
                    var first = formula.X != 0 ? EnchantmentRules.GetAttribute(character, (PropertyAttribute)formula.Attr1, onAttributes) : 0;
                    var second = formula.Y != 0 ? EnchantmentRules.GetAttribute(character, (PropertyAttribute)formula.Attr2, onAttributes) : 0;

                    value = (int)Math.Floor((double)(formula.W + formula.X * first + formula.Y * second) / formula.Z + 0.5);
                }
            }

            value += (int)(state?.Initial ?? 0) + (state?.Ranks ?? 0);
            value += Math.Max(0, character.GetInt(PropertyInt.LumAugAllSkills) ?? 0);

            if (GetAugmentation(skill) is PropertyInt augmentation && (character.GetInt(augmentation) ?? 0) > 0)
                value += 10;

            // The 2013 client is older than enlightenment. The retail server counts it in what it says a skill is, in the captures of 2017.
            if (advancement >= SkillAdvancementClass.Trained)
                value += Math.Max(0, character.GetInt(PropertyInt.Enlightenment) ?? 0);

            if (isRaw)
                return value;

            value = EnchantmentRules.Enchant(value, enchantments, EnchantmentTypeFlags.Skill, (uint)skill);

            if ((character.GetInt(PropertyInt.AugmentationJackOfAllTrades) ?? 0) > 0)
                value += 5;

            if (advancement == SkillAdvancementClass.Specialized)
                value += 2 * Math.Max(0, character.GetInt(PropertyInt.LumAugSkilledSpec) ?? 0);

            return value;
        }

        /// <summary>
        /// The augmentation that adds to a skill, if there is one.
        /// </summary>
        private static PropertyInt? GetAugmentation(Skill skill)
        {
            switch (skill)
            {
                case Skill.TwoHandedCombat:
                case Skill.HeavyWeapons:
                case Skill.LightWeapons:
                case Skill.FinesseWeapons:
                case Skill.DualWield:
                    return PropertyInt.AugmentationSkilledMelee;

                case Skill.MissileWeapons:
                    return PropertyInt.AugmentationSkilledMissile;

                case Skill.CreatureEnchantment:
                case Skill.ItemEnchantment:
                case Skill.LifeMagic:
                case Skill.WarMagic:
                case Skill.VoidMagic:
                    return PropertyInt.AugmentationSkilledMagic;

                default:
                    return null;
            }
        }
    }
}
