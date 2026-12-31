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
            var value = Unenchanted(vital, vitalBase, state, attribute => EnchantmentRules.GetAttribute(character, attribute, enchantments));

            // retail: CEnchantmentRegistry::EnchantAttribute2nd
            if (character.Enchantable?.Attribute2ndStatFilter.Contains((uint)vital) != true)
                return (uint)value;

            var least = value < 5 ? 1 : 5;
            return (uint)Math.Max(least, EnchantmentRules.Enchant(value, enchantments, EnchantmentTypeFlags.SecondAtt, (uint)vital));
        }

        /// <summary>
        /// The maximum from the attributes as trained, with no enchantment on them or on the vital.
        /// Null until the character has the vital and the dat files say what goes into it.
        /// </summary>
        internal int? Base(PropertyAttribute2nd vital)
        {
            var (vitalBase, known) = vital switch
            {
                PropertyAttribute2nd.MaxHealth => (table?.MaxHealth, character.Health),
                PropertyAttribute2nd.MaxStamina => (table?.MaxStamina, character.Stamina),
                _ => (table?.MaxMana, character.Mana)
            };

            if (vitalBase == null || known is not VitalState state)
                return null;

            return Unenchanted(vital, vitalBase, state, attribute => character.GetAttribute(attribute) is { } trained ? (int)(trained.Initial + trained.Ranks) : 0);
        }

        private int Unenchanted(PropertyAttribute2nd vital, Attribute2ndBase vitalBase, VitalState state, Func<PropertyAttribute, int> attributeValue)
        {
            var formula = vitalBase.Formula;
            var value = (int)(state.Initial + state.Ranks);

            // retail: SkillFormula::Calculate
            if (formula.Z != 0)
            {
                var first = formula.Attr1 != 0 ? attributeValue((PropertyAttribute)formula.Attr1) : 0;
                var second = formula.Attr2 != 0 ? attributeValue((PropertyAttribute)formula.Attr2) : 0;

                value += (int)Math.Floor((double)(formula.W + formula.X * first + formula.Y * second) / formula.Z + 0.5);
            }

            // retail: CACQualities::InqAttribute2nd, of 11.6096 for the enlightenments
            if (vital == PropertyAttribute2nd.MaxHealth)
                value += (character.GetInt(PropertyInt.GearMaxHealth) ?? 0) + 2 * Math.Max(0, character.GetInt(PropertyInt.Enlightenment) ?? 0);

            return value;
        }
    }
}
