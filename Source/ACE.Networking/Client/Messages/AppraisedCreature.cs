using System;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// What an appraisal tells about a creature or a character.
    /// retail: CreatureAppraisalProfile
    /// </summary>
    /// <param name="HasAttributes">Whether the appraisal went well enough to tell more than health.</param>
    /// <param name="EnchantmentBitfield">Which of the numbers are raised or lowered by enchantments, or 0 if the appraisal doesn't say.</param>
    public readonly record struct AppraisedCreature(uint Health, uint MaxHealth, bool HasAttributes, uint Strength, uint Endurance, uint Quickness,
        uint Coordination, uint Focus, uint Self, uint Stamina, uint Mana, uint MaxStamina, uint MaxMana, uint EnchantmentBitfield)
    {
        /// <summary>
        /// retail: CreatureAppraisalProfile::UnPack
        /// </summary>
        internal static AppraisedCreature Read(ref MessageReader reader)
        {
            var flags = reader.ReadUInt32();
            var health = reader.ReadUInt32();
            var maxHealth = reader.ReadUInt32();

            var hasAttributes = (flags & 0x8) != 0;
            uint strength = 0, endurance = 0, quickness = 0, coordination = 0, focus = 0, self = 0, stamina = 0, mana = 0, maxStamina = 0, maxMana = 0;

            if (hasAttributes)
            {
                strength = reader.ReadUInt32();
                endurance = reader.ReadUInt32();
                quickness = reader.ReadUInt32();
                coordination = reader.ReadUInt32();
                focus = reader.ReadUInt32();
                self = reader.ReadUInt32();
                stamina = reader.ReadUInt32();
                mana = reader.ReadUInt32();
                maxStamina = reader.ReadUInt32();
                maxMana = reader.ReadUInt32();
            }

            var enchantments = (flags & 0x1) != 0 ? reader.ReadUInt32() : 0;

            return new AppraisedCreature(health, maxHealth, hasAttributes, strength, endurance, quickness, coordination, focus, self, stamina, mana,
                maxStamina, maxMana, enchantments);
        }
    }
}
