using System;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// What a <see cref="MagicUpdate"/> does to the character's spells or to what is acting on it.
    /// </summary>
    public enum MagicUpdateKind
    {
        /// <summary>The character learns the spell in <see cref="MagicUpdate.SpellId"/>.</summary>
        SpellAdded,

        /// <summary>The character forgets the spell in <see cref="MagicUpdate.SpellId"/>.</summary>
        SpellRemoved,

        /// <summary>The enchantments in <see cref="MagicUpdate.Enchantments"/> start, or replace the ones they match.</summary>
        EnchantmentsUpdated,

        /// <summary>The enchantments named in <see cref="MagicUpdate.EnchantmentIds"/> end.</summary>
        EnchantmentsRemoved,

        /// <summary>The enchantments named in <see cref="MagicUpdate.EnchantmentIds"/> are dispelled.</summary>
        EnchantmentsDispelled,

        /// <summary>Every enchantment that isn't permanent ends, as on the character's death.</summary>
        EnchantmentsPurged,

        /// <summary>Every harmful enchantment that isn't permanent ends.</summary>
        BadEnchantmentsPurged,
    }
}
