using System.Collections.Generic;

using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// Resolves per-account spell component formulas (retail versions 1..3 via <see cref="SpellTable"/>, plus CustomDM version 4 under flag).
    /// </summary>
    public static class SpellFormulaResolver
    {
        private const uint LowestTaperId = 63;

        public static List<uint> Resolve(SpellTable spellTable, uint spellId, string accountName, bool enableVersion4 = false)
        {
            if (spellTable == null || !spellTable.Spells.TryGetValue(spellId, out var spell))
                return new List<uint>();

            if (spell.FormulaVersion == 4)
                return enableVersion4 ? RandomizeVersion4(spell.Formula, accountName ?? string.Empty) : new List<uint>(spell.Formula);

            return SpellTable.GetSpellFormula(spellTable, spellId, accountName ?? string.Empty);
        }

        /// <summary>
        /// CustomDM spell formula version 4 (ACE.ClientPatcher spell-formula-v4 / ClassicACE RandomizeVersion4):
        /// 7 components without a potion (scarab, taper, taper, herb, powder, taper, talisman), randomizing taper slots 1, 2, 5 per account.
        /// </summary>
        public static List<uint> RandomizeVersion4(IReadOnlyList<uint> formula, string accountName)
        {
            var comps = new List<uint>(formula);
            if (comps.Count < 7)
                return comps;

            var key = SpellTable.ComputeHash(accountName ?? string.Empty);
            var seed1 = key % 0x13D573u;
            var seed2 = key % 0x4AEFDu;
            var seed3 = key % 0x96A7Fu;

            var scarab = comps[0];
            var herb = comps[3];
            var powder = comps[4];
            var talisman = comps[6];

            comps[1] = (seed1 + herb + 2u * powder + talisman + scarab) % 0xCu + LowestTaperId;
            comps[2] = (seed2 + 2u * herb + powder + scarab * talisman) % 0xCu + LowestTaperId;
            comps[5] = (seed3 + herb * powder + 2u * scarab + talisman) % 0xCu + LowestTaperId;
            return comps;
        }
    }
}
