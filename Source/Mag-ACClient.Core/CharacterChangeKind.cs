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

        /// <summary>The character has earned experience, or lost some.</summary>
        Experience,

        /// <summary>An attribute, a vital or a skill has been raised: the numbers are the points it had been raised by, and has been now.</summary>
        Raised,

        /// <summary>A skill has been trained, specialized or given up.</summary>
        Trained,

        /// <summary>The character knows a spell that it didn't.</summary>
        SpellLearned,

        /// <summary>The character doesn't know a spell any more.</summary>
        SpellForgotten,

        /// <summary>One of the character's properties has another value, is new or is gone.</summary>
        Property,
    }
}
