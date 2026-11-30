using System;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// One of a character's skills, before enchantments.
    /// retail: Skill
    /// </summary>
    /// <param name="Ranks">The levels bought with experience.</param>
    /// <param name="Initial">The levels the skill has for free, from being trained or specialized.</param>
    /// <param name="SecondsSinceLastUse">How long before the message was sent the skill was last used.</param>
    public readonly record struct SkillState(
        ushort Ranks,
        SkillAdvancementClass Advancement,
        uint ExperienceSpent,
        uint Initial,
        uint ResistanceAtLastCheck,
        double SecondsSinceLastUse)
    {
        /// <summary>
        /// retail: Skill::UnPack
        /// </summary>
        internal static SkillState Read(ref MessageReader reader)
        {
            // The high 16 bits mark the current layout, which is the only one retail servers and ACE send.
            var ranks = (ushort)reader.ReadUInt32();
            var advancement = (SkillAdvancementClass)reader.ReadUInt32();
            var experienceSpent = reader.ReadUInt32();
            var initial = reader.ReadUInt32();
            var resistanceAtLastCheck = reader.ReadUInt32();

            return new SkillState(ranks, advancement, experienceSpent, initial, resistanceAtLastCheck, reader.ReadDouble());
        }
    }
}
