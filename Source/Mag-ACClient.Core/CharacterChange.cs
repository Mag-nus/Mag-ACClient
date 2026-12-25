using System;

using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// A change to the character itself.
    /// </summary>
    /// <param name="Before">The value before, for one that has a value.</param>
    /// <param name="Now">The value now.</param>
    /// <param name="Enchantment">The enchantment, for one that has begun or ended.</param>
    /// <param name="Name">What has changed, by ACE's name for it, where the kind doesn't say: a skill, an attribute, a vital or a property.</param>
    /// <param name="SpellId">The spell, for one that was learned or forgotten.</param>
    /// <param name="OldValue">A property's value before, or null for one that is new.</param>
    /// <param name="NewValue">A property's value now, or null for one that is gone.</param>
    internal readonly record struct CharacterChange(CharacterChangeKind Kind, long Before = 0, long Now = 0, Enchantment Enchantment = default, string Name = null,
        uint SpellId = 0, object OldValue = null, object NewValue = null);
}
