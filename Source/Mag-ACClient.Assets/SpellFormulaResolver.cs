using System.Collections.Generic;

using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// Resolves per-account spell component formulas (retail versions 1..3 via <see cref="SpellTable"/>, plus CustomDM version 4 under flag),
    /// spell level/school filter matching, and retail target-type resolution.
    /// </summary>
    public static class SpellFormulaResolver
    {
        public const uint SpellFlagBeneficial = 0x00000004u;
        public const uint SpellFlagSelfTargeted = 0x00000008u;
        public const ItemType ItemEnchantableTarget = (ItemType)0x00088B8Fu;
        public const ItemType PortalMagicTarget = (ItemType)0x10010000u;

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
        /// Retail client spell level (1..8) from the first scarab component of the spell's formula, falling back to spell power bands.
        /// </summary>
        public static uint GetSpellLevel(SpellBase spell)
        {
            if (spell == null)
                return 1;

            if (spell.Formula != null && spell.Formula.Count > 0)
            {
                var scarabLevel = spell.Formula[0] switch
                {
                    1u => 1u,
                    2u => 2u,
                    3u => 3u,
                    4u => 4u,
                    5u => 5u,
                    6u or 110u => 6u,
                    112u or 192u => 7u,
                    193u => 8u,
                    _ => 0u
                };
                if (scarabLevel != 0)
                    return scarabLevel;
            }

            if (spell.Power >= 350)
                return 8;
            if (spell.Power >= 300)
                return 7;
            if (spell.Power >= 250)
                return 6;
            if (spell.Power >= 200)
                return 5;
            if (spell.Power >= 150)
                return 4;
            if (spell.Power >= 100)
                return 3;
            if (spell.Power >= 50)
                return 2;
            return 1;
        }

        /// <summary>
        /// Maps a decrypted spell formula's target component to the retail <see cref="ItemType"/> target mask (0 = untargeted).
        /// retail: SpellBase::GetTargetType
        /// </summary>
        public static ItemType GetFormulaTargetType(IReadOnlyList<uint> decryptedFormula)
        {
            if (decryptedFormula == null || decryptedFormula.Count < 5)
                return ItemType.None;

            for (var i = 0; i < 5; i++)
                if (decryptedFormula[i] == 0)
                    return ItemType.None;

            var end = 5;
            while (end < 8 && end < decryptedFormula.Count && decryptedFormula[end] != 0)
                end++;

            return decryptedFormula[end - 1] switch
            {
                >= 0x31u and <= 0x38u => ItemType.Creature,
                >= 0x3Cu and <= 0x3Eu => ItemType.Creature,
                0xBEu => ItemType.Creature,
                0x39u => ItemEnchantableTarget,
                0x3Bu => PortalMagicTarget,
                _ => ItemType.None
            };
        }

        public static ItemType GetSpellTargetType(SpellBase spell)
        {
            if (spell == null || (spell.Bitfield & SpellFlagSelfTargeted) != 0)
                return ItemType.None;

            return GetFormulaTargetType(spell.Formula);
        }

        public static SpellBookFilterOptions GetSchoolFilterBit(MagicSchool school) => school switch
        {
            MagicSchool.CreatureEnchantment => SpellBookFilterOptions.Creature,
            MagicSchool.ItemEnchantment => SpellBookFilterOptions.Item,
            MagicSchool.LifeMagic => SpellBookFilterOptions.Life,
            MagicSchool.WarMagic => SpellBookFilterOptions.War,
            MagicSchool.VoidMagic => SpellBookFilterOptions.Void,
            _ => SpellBookFilterOptions.None
        };

        public static SpellBookFilterOptions GetLevelFilterBit(uint level) =>
            level is >= 1 and <= 9 ? (SpellBookFilterOptions)(0x10u << (int)(level - 1)) : SpellBookFilterOptions.None;

        /// <summary>
        /// Retail intersection test: a spell is shown when BOTH its school bit and its level bit are enabled in <paramref name="filters"/>.
        /// </summary>
        public static bool AcceptsFilter(SpellBookFilterOptions filters, MagicSchool school, uint level)
        {
            var schoolBit = GetSchoolFilterBit(school);
            var levelBit = GetLevelFilterBit(level);
            return schoolBit != SpellBookFilterOptions.None
                && levelBit != SpellBookFilterOptions.None
                && (filters & schoolBit) != 0
                && (filters & levelBit) != 0;
        }

        /// <summary>
        /// Formats enchantment remaining seconds using retail's InfoRegion duration format (<c>m:ss</c> or <c>h:mm:ss</c> for &gt;= 3600 s).
        /// </summary>
        public static string FormatEnchantmentDuration(double? remainingSeconds, bool showDuration = true)
        {
            if (!showDuration || !remainingSeconds.HasValue)
                return string.Empty;

            var total = (int)System.Math.Max(0.0, System.Math.Truncate(remainingSeconds.Value));
            var seconds = total % 60;
            var minutes = (total / 60) % 60;
            var hours = total / 3600;
            return hours > 0 ? $"{hours}:{minutes:D2}:{seconds:D2}" : $"{minutes}:{seconds:D2}";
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
