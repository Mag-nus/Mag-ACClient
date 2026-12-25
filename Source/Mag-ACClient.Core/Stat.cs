using System;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What a character spends experience on: one of its attributes, one of its vitals or one of its skills.
    /// </summary>
    public readonly record struct Stat
    {
        public Stat(PropertyAttribute attribute)
        {
            Attribute = attribute;
        }

        /// <param name="vital">The vital at its most, such as <see cref="PropertyAttribute2nd.MaxHealth"/>: that is the one that is raised.</param>
        public Stat(PropertyAttribute2nd vital)
        {
            Vital = vital;
        }

        public Stat(Skill skill)
        {
            Skill = skill;
        }

        /// <summary>
        /// The attribute, unless it is something else.
        /// </summary>
        public PropertyAttribute Attribute { get; }

        public PropertyAttribute2nd Vital { get; }

        public Skill Skill { get; }

        /// <summary>
        /// Reads a name as ACE spells it, such as Strength, Health or MeleeDefense, whatever its case.
        /// </summary>
        public static bool TryParse(string name, out Stat stat)
        {
            stat = default;

            // Enum.TryParse takes numbers too.
            if (string.IsNullOrEmpty(name) || !char.IsAsciiLetter(name[0]))
                return false;

            if (Enum.TryParse<PropertyAttribute>(name, true, out var attribute) && Enum.IsDefined(attribute) && attribute != PropertyAttribute.Undef)
                stat = new Stat(attribute);
            else if (Enum.TryParse<PropertyAttribute2nd>("Max" + name, true, out var vital) && Enum.IsDefined(vital))
                stat = new Stat(vital);
            else if (Enum.TryParse<Skill>(name, true, out var skill) && Enum.IsDefined(skill) && skill != Skill.None)
                stat = new Stat(skill);
            else
                return false;

            return true;
        }

        public override string ToString()
        {
            if (Attribute != PropertyAttribute.Undef)
                return Attribute.ToString();

            return Vital != PropertyAttribute2nd.Undef ? Vital.ToString()["Max".Length..] : Skill.ToSentence();
        }
    }
}
