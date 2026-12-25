using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What a <see cref="CharacterChange"/> is about.
    /// </summary>
    internal enum CharacterChangeKind
    {
        // The three vitals, in the order the character's state has them.
        Health,
        Stamina,
        Mana,
        Level,

        /// <summary>An enchantment is on the character now, or has been cast on it again.</summary>
        EnchantmentBegun,

        /// <summary>An enchantment has ended.</summary>
        EnchantmentEnded,
    }
}
