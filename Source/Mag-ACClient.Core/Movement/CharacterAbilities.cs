using System;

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

            var enchantments = character.GetEnchantments();
            var capacity = EncumbranceSystem.EncumbranceCapacity(EnchantmentRules.GetAttribute(character, PropertyAttribute.Strength, enchantments),
                character.GetInt(PropertyInt.AugmentationIncreasedCarryingCapacity) ?? 0);

            load = EncumbranceSystem.GetBurden(capacity, character.GetInt(PropertyInt.EncumbranceVal) ?? 0);

            // retail: a character with no stamina left runs and jumps as one without the skills.
            var isExhausted = character.Stamina is VitalState stamina && stamina.Current == 0;
            runSkill = isExhausted ? 0 : GetSkill(Skill.Run, enchantments);
            jumpSkill = isExhausted ? 0 : GetSkill(Skill.Jump, enchantments);
        }

        /// <summary>
        /// retail: CACQualities::InqSkill
        /// </summary>
        private int GetSkill(Skill skill, Enchantment[] enchantments)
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
                    var first = formula.X != 0 ? EnchantmentRules.GetAttribute(character, (PropertyAttribute)formula.Attr1, enchantments) : 0;
                    var second = formula.Y != 0 ? EnchantmentRules.GetAttribute(character, (PropertyAttribute)formula.Attr2, enchantments) : 0;

                    value = (int)Math.Floor((double)(formula.W + formula.X * first + formula.Y * second) / formula.Z + 0.5);
                }
            }

            value += (int)(state?.Initial ?? 0) + (state?.Ranks ?? 0);
            value += Math.Max(0, character.GetInt(PropertyInt.LumAugAllSkills) ?? 0);

            value = EnchantmentRules.Enchant(value, enchantments, EnchantmentTypeFlags.Skill, (uint)skill);

            if ((character.GetInt(PropertyInt.AugmentationJackOfAllTrades) ?? 0) > 0)
                value += 5;

            if (advancement == SkillAdvancementClass.Specialized)
                value += 2 * Math.Max(0, character.GetInt(PropertyInt.LumAugSkilledSpec) ?? 0);

            return value;
        }
    }
}
