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
            runSkill = isExhausted ? 0 : SkillRules.GetSkill(character, skills, Skill.Run, enchantments);
            jumpSkill = isExhausted ? 0 : SkillRules.GetSkill(character, skills, Skill.Jump, enchantments);
        }
    }
}
