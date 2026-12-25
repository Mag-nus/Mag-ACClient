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
    internal readonly record struct CharacterChange(CharacterChangeKind Kind, long Before = 0, long Now = 0, Enchantment Enchantment = default);
}
