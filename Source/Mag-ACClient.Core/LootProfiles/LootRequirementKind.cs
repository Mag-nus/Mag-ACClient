using System;

namespace Mag_ACClient.Core.LootProfiles
{
    /// <summary>
    /// The kinds of requirement that a rule of a Virindi Tank loot profile can have, by the number the file has for each.
    /// </summary>
    internal enum LootRequirementKind
    {
        SpellNameMatch = 0,
        StringMatch = 1,
        IntAtMost = 2,
        IntAtLeast = 3,
        DoubleAtMost = 4,
        DoubleAtLeast = 5,
        DamagePercentAtLeast = 6,
        ObjectClass = 7,
        SpellCountAtLeast = 8,
        SpellMatch = 9,
        MinDamageAtLeast = 10,
        IntHasFlag = 11,
        IntIs = 12,
        IntIsNot = 13,
        AnySimilarColor = 14,
        SimilarColorOfArmorType = 15,
        SimilarColorInSlot = 16,
        PaletteInSlot = 17,
        CharacterSkillAtLeast = 1000,
        FreeSlotsAtLeast = 1001,
        CharacterLevelAtLeast = 1002,
        CharacterLevelAtMost = 1003,
        CharacterBaseSkillBetween = 1004,
        BuffedMedianDamageAtLeast = 2000,
        BuffedMissileDamageAtLeast = 2001,
        BuffedIntAtLeast = 2003,
        BuffedDoubleAtLeast = 2005,
        TinkedDamageAtLeast = 2006,
        TotalRatingsAtLeast = 2007,
        TinkedMeleeTarget = 2008,

        /// <summary>
        /// The rule is switched off, or isn't.
        /// </summary>
        Disabled = 9999,
    }
}
