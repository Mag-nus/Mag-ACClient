using System;

using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The most health, stamina and mana the player's own character can have now, with the enchantments on it.
    /// The server says only what it has. The client works out the most from its attributes, by a formula in the dat files.
    /// retail: CACQualities::InqAttribute2nd
    /// </summary>
    public sealed class MaximumVitals
    {
        private readonly CharacterState character;
        private readonly SecondaryAttributeTable table;

        /// <param name="table">The formulas, or null for a client without the dat files.</param>
        internal MaximumVitals(CharacterState character, SecondaryAttributeTable table)
        {
            this.character = character;
            this.table = table;
        }

        /// <summary>
        /// Null without the dat files, and until the character has been described.
        /// </summary>
        public uint? Health => Get(PropertyAttribute2nd.MaxHealth, table?.MaxHealth, character.Health);

        public uint? Stamina => Get(PropertyAttribute2nd.MaxStamina, table?.MaxStamina, character.Stamina);

        public uint? Mana => Get(PropertyAttribute2nd.MaxMana, table?.MaxMana, character.Mana);

        private uint? Get(PropertyAttribute2nd vital, Attribute2ndBase vitalBase, VitalState? known)
        {
            if (vitalBase == null || known is not VitalState state)
                return null;

            var enchantments = character.GetEnchantments();
            var formula = vitalBase.Formula;
            var value = (int)(state.Initial + state.Ranks);

            // retail: SkillFormula::Calculate
            if (formula.Z != 0)
            {
                var first = formula.X != 0 ? EnchantmentRules.GetAttribute(character, (PropertyAttribute)formula.Attr1, enchantments) : 0;
                var second = formula.Y != 0 ? EnchantmentRules.GetAttribute(character, (PropertyAttribute)formula.Attr2, enchantments) : 0;

                value += (int)Math.Floor((double)(formula.W + formula.X * first + formula.Y * second) / formula.Z + 0.5);
            }

            // retail: CACQualities::InqAttribute2nd, of 11.6096 for the enlightenments
            if (vital == PropertyAttribute2nd.MaxHealth)
                value += (character.GetInt(PropertyInt.GearMaxHealth) ?? 0) + 2 * Math.Max(0, character.GetInt(PropertyInt.Enlightenment) ?? 0);

            // retail: CEnchantmentRegistry::EnchantAttribute2nd
            if (character.Enchantable?.Attribute2ndStatFilter.Contains((uint)vital) != true)
                return (uint)value;

            var least = value < 5 ? 1 : 5;
            return (uint)Math.Max(least, EnchantmentRules.Enchant(value, enchantments, EnchantmentTypeFlags.SecondAtt, (uint)vital));
        }
    }
}
