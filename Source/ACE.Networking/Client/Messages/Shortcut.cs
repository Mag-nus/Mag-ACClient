using System;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// A slot of the shortcut bar: an object, or a spell.
    /// retail: ShortCutData
    /// </summary>
    /// <param name="SpellId">The spell in the low 16 bits and its layer in the high 16, or 0 for an object.</param>
    public readonly record struct Shortcut(uint Index, uint ObjectId, uint SpellId);
}
