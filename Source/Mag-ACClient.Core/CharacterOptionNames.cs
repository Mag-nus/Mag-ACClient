using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The names of the character's options, which are the names ACE's /config command takes.
    /// Each is the name of the flag that carries the option, except HearPKDeaths, whose flag is HearPKDeath.
    /// Case doesn't matter.
    /// </summary>
    public static class CharacterOptionNames
    {
        private static readonly Dictionary<string, (CharacterOptions1 First, CharacterOptions2 Second)> byName = Build();

        /// <summary>
        /// Every option's name, in no particular order.
        /// </summary>
        public static IReadOnlyCollection<string> All => byName.Keys;

        /// <summary>
        /// The flag that carries an option, which is in one of the two sets: the other comes back 0.
        /// </summary>
        public static bool TryParse(string name, out CharacterOptions1 first, out CharacterOptions2 second)
        {
            first = 0;
            second = 0;

            if (name == null)
                return false;

            // The flag's own name, which /config doesn't take.
            if (name.Equals(nameof(CharacterOptions2.HearPKDeath), StringComparison.OrdinalIgnoreCase))
                name = "HearPKDeaths";

            if (!byName.TryGetValue(name, out var flag))
                return false;

            (first, second) = flag;
            return true;
        }

        private static Dictionary<string, (CharacterOptions1, CharacterOptions2)> Build()
        {
            var names = new Dictionary<string, (CharacterOptions1, CharacterOptions2)>(StringComparer.OrdinalIgnoreCase);

            // The bits that carry no option are named NotUsed, and Default is several bits at once.
            foreach (var flag in Enum.GetValues<CharacterOptions1>())
            {
                var name = Enum.GetName(flag);
                if (BitOperations.IsPow2((uint)flag) && !name.StartsWith("NotUsed", StringComparison.Ordinal))
                    names[name] = (flag, 0);
            }

            foreach (var flag in Enum.GetValues<CharacterOptions2>())
            {
                var name = Enum.GetName(flag);
                if (!BitOperations.IsPow2((uint)flag) || name.StartsWith("NotUsed", StringComparison.Ordinal))
                    continue;

                names[flag == CharacterOptions2.HearPKDeath ? "HearPKDeaths" : name] = (0, flag);
            }

            return names;
        }
    }
}
