using System;
using System.Collections.Generic;

namespace Mag_ACClient.Core.LootProfiles
{
    /// <summary>
    /// A rule of a Virindi Tank loot profile: what to do with an item that meets all of its requirements.
    /// </summary>
    /// <param name="UpTo">How many to keep, for <see cref="LootProfileAction.KeepUpTo"/>.</param>
    internal sealed record LootProfileRule(string Name, LootProfileAction Action, int UpTo, IReadOnlyList<LootRequirement> Requirements)
    {
        /// <summary>
        /// Whether an item meets them all, or null when it has to be examined to say so.
        /// </summary>
        public bool? Fits(ProfiledItem item)
        {
            var fits = (bool?)true;

            foreach (var requirement in Requirements)
            {
                switch (requirement.Fits(item))
                {
                    case false:
                        return false;

                    case null:
                        fits = null;
                        break;
                }
            }

            return fits;
        }
    }
}
