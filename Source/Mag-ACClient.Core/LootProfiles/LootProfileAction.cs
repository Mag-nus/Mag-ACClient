using System;

namespace Mag_ACClient.Core.LootProfiles
{
    /// <summary>
    /// What a rule of a Virindi Tank loot profile says to do, by the number the file has for it.
    /// </summary>
    internal enum LootProfileAction
    {
        NoLoot = 0,
        Keep = 1,
        Salvage = 2,
        Sell = 3,
        Read = 4,
        User1 = 5,
        User2 = 6,
        User3 = 7,
        User4 = 8,
        User5 = 9,

        /// <summary>
        /// Keep it while the character has fewer than a number of them.
        /// </summary>
        KeepUpTo = 10,
    }
}
