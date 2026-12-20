using System;
using System.Collections.Generic;

using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.Structures;
using ACE.Physics.Common;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// How fast the player's own character runs and how high it jumps, from its skills, its load and the enchantments on it.
    /// The server doesn't say: the client works it out, and the server checks the moves that come of it.
    /// </summary>
    internal sealed class CharacterAbilities
    {
        // The attribute and the burden of a character that hasn't been described yet.
        private const int DefaultStrength = 10;

        private readonly CharacterState character;
        private readonly SkillTable skills;

        private long version = -1;
        private float load;
        private int runSkill;
        private int jumpSkill;

        public CharacterAbilities(CharacterState character, SkillTable skills)
        {
            this.character = character;
            this.skills = skills;
        }

        /// <summary>
        /// The character's burden against what it carries without penalty.
        /// </summary>
        public float Load
        {
            get
            {
                Refresh();
                return load;
            }
        }

        public int RunSkill
        {
            get
            {
                Refresh();
                return runSkill;
            }
        }

        public int JumpSkill
        {
            get
            {
                Refresh();
                return jumpSkill;
            }
        }

        /// <summary>
        /// retail: ACCWeenieObject::InqRunRate
        /// </summary>
        public float RunRate => (float)MovementSystem.GetRunRate(Load, RunSkill, 1.0f);

        /// <summary>
        /// The speed upwards, in meters a second, of a jump of this power, from 0 to 1.
        /// retail: ACCWeenieObject::InqJumpVelocity
        /// </summary>
        public float GetJumpSpeed(float power)
        {
            return MathF.Sqrt(MovementSystem.GetJumpHeight(Load, (uint)JumpSkill, power, 1.0f) * 19.6f);
        }

        private void Refresh()
        {
            // Read first, so that a change that comes in between is worked out the next time.
            var current = character.Version;
            if (current == version)
                return;

            version = current;

            var enchantments = character.GetTimedEnchantments();
            var capacity = EncumbranceSystem.EncumbranceCapacity(GetAttribute(PropertyAttribute.Strength, enchantments),
                character.GetInt(PropertyInt.AugmentationIncreasedCarryingCapacity) ?? 0);

            load = EncumbranceSystem.GetBurden(capacity, character.GetInt(PropertyInt.EncumbranceVal) ?? 0);

            // retail: a character with no stamina left runs and jumps as one without the skills.
            var isExhausted = character.Stamina is VitalState stamina && stamina.Current == 0;
            runSkill = isExhausted ? 0 : GetSkill(Skill.Run, enchantments);
            jumpSkill = isExhausted ? 0 : GetSkill(Skill.Jump, enchantments);
        }

        /// <summary>
        /// retail: CACQualities::InqAttribute
        /// </summary>
        private int GetAttribute(PropertyAttribute attribute, (Enchantment Enchantment, double ReceivedAt)[] enchantments)
        {
            var value = character.GetAttribute(attribute) is AttributeState state ? (int)(state.Initial + state.Ranks) : DefaultStrength;
            var least = value < 10 ? 1 : 10;

            return Math.Max(least, Enchant(value, enchantments, EnchantmentTypeFlags.Attribute, (uint)attribute));
        }

        /// <summary>
        /// retail: CACQualities::InqSkill
        /// </summary>
        private int GetSkill(Skill skill, (Enchantment Enchantment, double ReceivedAt)[] enchantments)
        {
            var state = character.GetSkill(skill);
            var advancement = state?.Advancement ?? SkillAdvancementClass.Untrained;

            var value = 0;

            // What the attributes give, for a skill the character may use at all.
            if (skills.SkillBaseHash.TryGetValue((uint)skill, out var skillBase) && (uint)advancement >= skillBase.MinLevel)
            {
                var formula = skillBase.Formula;

                if (formula.Z != 0)
                {
                    var first = formula.X != 0 ? GetAttribute((PropertyAttribute)formula.Attr1, enchantments) : 0;
                    var second = formula.Y != 0 ? GetAttribute((PropertyAttribute)formula.Attr2, enchantments) : 0;

                    value = (int)Math.Floor((double)(formula.W + formula.X * first + formula.Y * second) / formula.Z + 0.5);
                }
            }

            value += (int)(state?.Initial ?? 0) + (state?.Ranks ?? 0);
            value += Math.Max(0, character.GetInt(PropertyInt.LumAugAllSkills) ?? 0);

            // Retail EoR 11.6096 CACQualities::InqSkill / InqRunRate / InqJumpVelocity: Enlightenment (0x186) adds to every Trained+ skill before EnchantSkill.
            if (advancement >= SkillAdvancementClass.Trained)
                value += Math.Max(0, character.GetInt(PropertyInt.Enlightenment) ?? 0);

            value = Enchant(value, enchantments, EnchantmentTypeFlags.Skill, (uint)skill);

            if ((character.GetInt(PropertyInt.AugmentationJackOfAllTrades) ?? 0) > 0)
                value += 5;

            if (advancement == SkillAdvancementClass.Specialized)
                value += 2 * Math.Max(0, character.GetInt(PropertyInt.LumAugSkilledSpec) ?? 0);

            return value;
        }

        /// <summary>
        /// A value with the enchantments on it: vitae, then what scales it, then what adds to it.
        /// retail: CEnchantmentRegistry::EnchantSkill, CEnchantmentRegistry::EnchantAttribute
        /// </summary>
        private static int Enchant(int value, (Enchantment Enchantment, double ReceivedAt)[] enchantments, EnchantmentTypeFlags kind, uint key)
        {
            var result = (float)value;

            if (kind == EnchantmentTypeFlags.Skill)
            {
                foreach (var (enchantment, _) in enchantments)
                {
                    if ((enchantment.StatModType & EnchantmentTypeFlags.Vitae) != 0)
                        result *= enchantment.StatModValue;
                }
            }

            foreach (var enchantment in CharacterState.DuelEnchantments(enchantments, kind, key))
            {
                if ((enchantment.StatModType & EnchantmentTypeFlags.Multiplicative) != 0)
                    result *= enchantment.StatModValue;
                else
                    result += enchantment.StatModValue;
            }

            return result <= 0.5f ? 0 : (int)Math.Floor(result + 0.5f);
        }
    }
}
