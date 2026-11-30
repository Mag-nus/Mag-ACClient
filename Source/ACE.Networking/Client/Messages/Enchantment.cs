using System;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// A spell that is acting on a character, or a cooldown the character is waiting out.
    /// retail: Enchantment
    /// </summary>
    public sealed class Enchantment
    {
        private Enchantment()
        {
        }

        public ushort SpellId { get; private set; }

        /// <summary>
        /// Tells apart several casts of the same spell on the character.
        /// </summary>
        public ushort Layer { get; private set; }

        public SpellCategory Category { get; private set; }

        public uint PowerLevel { get; private set; }

        /// <summary>
        /// When the spell took hold, in seconds from when the message was sent, so it is zero or less.
        /// </summary>
        public double StartTime { get; private set; }

        /// <summary>
        /// In seconds, or -1 for a spell that doesn't run out.
        /// </summary>
        public double Duration { get; private set; }

        public uint CasterId { get; private set; }

        public float DegradeModifier { get; private set; }

        public float DegradeLimit { get; private set; }

        /// <summary>
        /// In seconds from when the message was sent.
        /// </summary>
        public double LastDegradedTime { get; private set; }

        /// <summary>
        /// What kind of value the spell changes, and how.
        /// </summary>
        public EnchantmentTypeFlags StatModType { get; private set; }

        /// <summary>
        /// Which value of that kind: an attribute, a skill or a property.
        /// </summary>
        public uint StatModKey { get; private set; }

        public float StatModValue { get; private set; }

        /// <summary>
        /// The equipment set the spell comes from, or 0.
        /// </summary>
        public EquipmentSet SpellSet { get; private set; }

        /// <summary>
        /// retail: Enchantment::UnPack
        /// </summary>
        internal static Enchantment Read(ref MessageReader reader)
        {
            var enchantment = new Enchantment();
            enchantment.SpellId = reader.ReadUInt16();
            enchantment.Layer = reader.ReadUInt16();
            enchantment.Category = (SpellCategory)reader.ReadUInt16();
            var hasSpellSet = reader.ReadUInt16();
            enchantment.PowerLevel = reader.ReadUInt32();
            enchantment.StartTime = reader.ReadDouble();
            enchantment.Duration = reader.ReadDouble();
            enchantment.CasterId = reader.ReadUInt32();
            enchantment.DegradeModifier = reader.ReadSingle();
            enchantment.DegradeLimit = reader.ReadSingle();
            enchantment.LastDegradedTime = reader.ReadDouble();
            enchantment.StatModType = (EnchantmentTypeFlags)reader.ReadUInt32();
            enchantment.StatModKey = reader.ReadUInt32();
            enchantment.StatModValue = reader.ReadSingle();

            if (hasSpellSet != 0)
                enchantment.SpellSet = (EquipmentSet)reader.ReadUInt32();

            return enchantment;
        }
    }
}
