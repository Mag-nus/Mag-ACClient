using System;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// One of a character's six attributes, before enchantments.
    /// Its value is <paramref name="Initial"/> plus <paramref name="Ranks"/>.
    /// retail: Attribute
    /// </summary>
    /// <param name="Ranks">The levels bought with experience.</param>
    /// <param name="Initial">The value the character was created with.</param>
    public readonly record struct AttributeState(uint Ranks, uint Initial, uint ExperienceSpent)
    {
        internal static AttributeState Read(ref MessageReader reader)
        {
            var ranks = reader.ReadUInt32();
            var initial = reader.ReadUInt32();
            return new AttributeState(ranks, initial, reader.ReadUInt32());
        }
    }
}
