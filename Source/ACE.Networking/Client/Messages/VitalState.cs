using System;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// A character's health, stamina or mana.
    /// The most it can be is worked out from the attributes, <paramref name="Initial"/> and <paramref name="Ranks"/>.
    /// retail: SecondaryAttribute
    /// </summary>
    /// <param name="Ranks">The levels bought with experience.</param>
    /// <param name="Current">How much the character has right now.</param>
    public readonly record struct VitalState(uint Ranks, uint Initial, uint ExperienceSpent, uint Current)
    {
        internal static VitalState Read(ref MessageReader reader)
        {
            var ranks = reader.ReadUInt32();
            var initial = reader.ReadUInt32();
            var experienceSpent = reader.ReadUInt32();
            return new VitalState(ranks, initial, experienceSpent, reader.ReadUInt32());
        }
    }
}
