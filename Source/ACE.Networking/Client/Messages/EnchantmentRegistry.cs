using System;
using System.Collections.Generic;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// Everything that is acting on a character.
    /// retail: CEnchantmentRegistry
    /// </summary>
    public sealed class EnchantmentRegistry
    {
        /// <summary>
        /// The smallest an enchantment can be: one without a spell set.
        /// </summary>
        private const int SmallestEnchantment = 60;

        private EnchantmentRegistry()
        {
        }

        /// <summary>
        /// The spells that multiply a value.
        /// </summary>
        public IReadOnlyList<Enchantment> Multiplicative { get; private set; } = Array.Empty<Enchantment>();

        /// <summary>
        /// The spells that add to a value.
        /// </summary>
        public IReadOnlyList<Enchantment> Additive { get; private set; } = Array.Empty<Enchantment>();

        public IReadOnlyList<Enchantment> Cooldowns { get; private set; } = Array.Empty<Enchantment>();

        /// <summary>
        /// The penalty for having died, or null.
        /// </summary>
        public Enchantment Vitae { get; private set; }

        /// <summary>
        /// The order of the lists is the retail client's, and isn't the order of the flags.
        /// retail: CEnchantmentRegistry::UnPack
        /// </summary>
        internal static EnchantmentRegistry Read(ref MessageReader reader)
        {
            var registry = new EnchantmentRegistry();
            var flags = (EnchantmentMask)reader.ReadUInt32();

            if ((flags & EnchantmentMask.Multiplicative) != 0)
                registry.Multiplicative = ReadList(ref reader);

            if ((flags & EnchantmentMask.Additive) != 0)
                registry.Additive = ReadList(ref reader);

            if ((flags & EnchantmentMask.Cooldown) != 0)
                registry.Cooldowns = ReadList(ref reader);

            if ((flags & EnchantmentMask.Vitae) != 0)
                registry.Vitae = Enchantment.Read(ref reader);

            return registry;
        }

        private static Enchantment[] ReadList(ref MessageReader reader)
        {
            var list = new Enchantment[reader.ReadCount(SmallestEnchantment)];
            for (var i = 0; i < list.Length; i++)
                list[i] = Enchantment.Read(ref reader);

            return list;
        }
    }
}
