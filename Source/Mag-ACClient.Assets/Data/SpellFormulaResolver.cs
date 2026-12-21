using System.Collections.Generic;

using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// Resolves per-account spell component formulas (retail versions 1..3 via <see cref="SpellTable"/>),
    /// spell level/school filter matching, and retail target-type resolution.
    /// </summary>
    public static class SpellFormulaResolver
    {
        public const uint SpellFlagBeneficial = 0x00000004u;
        public const uint SpellFlagSelfTargeted = 0x00000008u;
        public const ItemType ItemEnchantableTarget = (ItemType)0x00088B8Fu;
        public const ItemType RedirectableItemTarget = (ItemType)0x00008107u;
        public const ItemType PortalMagicTarget = (ItemType)0x10010000u;
        public const uint PrismaticTaperComponentId = 0xBCu;
        public const uint SpellComponentDidMapperId = 0x27000002u;

        private static Dictionary<uint, uint> cachedScidToWcid;
        private static Dictionary<uint, uint> cachedWcidToScid;
        private static bool componentDidMapLoaded;

        /// <summary>
        /// Retail SpellComponentTable::SCIDtoWCID via DualDidMapper 0x27000002.
        /// </summary>
        public static uint ScidToWcid(uint scid)
        {
            if (scid == 0)
                return 0;
            EnsureComponentDidMapLoaded();
            return cachedScidToWcid != null && cachedScidToWcid.TryGetValue(scid, out var wcid) ? wcid : 0;
        }

        /// <summary>
        /// Retail SpellComponentTable::WCIDtoSCID via DualDidMapper 0x27000002.
        /// </summary>
        public static uint WcidToScid(uint wcid)
        {
            if (wcid == 0)
                return 0;
            EnsureComponentDidMapLoaded();
            return cachedWcidToScid != null && cachedWcidToScid.TryGetValue(wcid, out var scid) ? scid : 0;
        }

        private static void EnsureComponentDidMapLoaded()
        {
            if (componentDidMapLoaded)
                return;
            var portal = ACE.DatLoader.DatManager.PortalDat;
            if (portal == null || !portal.AllFiles.ContainsKey(SpellComponentDidMapperId))
                return;
            componentDidMapLoaded = true;
            var map = portal.ReadFromDat<DualDidMapper>(SpellComponentDidMapperId);
            if (map?.ClientEnumToID == null || map.ClientEnumToID.Count == 0)
                return;
            cachedScidToWcid = new Dictionary<uint, uint>(map.ClientEnumToID.Count);
            cachedWcidToScid = new Dictionary<uint, uint>(map.ClientEnumToID.Count);
            foreach (var (scid, wcid) in map.ClientEnumToID)
            {
                if (scid == 0 || wcid == 0)
                    continue;
                cachedScidToWcid[scid] = wcid;
                cachedWcidToScid.TryAdd(wcid, scid);
            }
        }

        /// <summary>
        /// Retail CSpellBase::InqScarabOnlyFormula (0x00597050): keeps only scarab components and appends 1..4 prismatic tapers (0xBC)
        /// based on the highest scarab power level when the player holds a matching Focus or Infused Magic augmentation.
        /// </summary>
        public static List<uint> ResolveScarabOnly(IReadOnlyList<uint> decryptedFormula)
        {
            var result = new List<uint>(8);
            if (decryptedFormula == null)
                return result;

            var maxPower = 0u;
            var limit = System.Math.Min(8, decryptedFormula.Count);
            for (var i = 0; i < limit; i++)
            {
                var comp = decryptedFormula[i];
                if (comp == 0)
                    break;

                var power = GetScarabPowerLevel(comp);
                if (power > 0)
                {
                    result.Add(comp);
                    if (power > maxPower)
                        maxPower = power;
                }
            }

            var taperCount = maxPower switch
            {
                1u => 1,
                2u => 2,
                3u or 4u or 7u => 3,
                5u or 6u or 8u or 9u or 10u => 4,
                _ => 0
            };
            for (var i = 0; i < taperCount && result.Count < 8; i++)
                result.Add(PrismaticTaperComponentId);

            return result;
        }

        private static uint GetScarabPowerLevel(uint componentId) => componentId switch
        {
            1u => 1u,
            2u => 2u,
            3u => 3u,
            4u => 4u,
            5u => 5u,
            6u => 6u,
            0x6Eu => 7u,
            0x6Fu => 7u,
            0x70u => 8u,
            0xC0u => 9u,
            0xC1u => 10u,
            _ => 0u
        };

        /// <summary>
        /// Retail ClientMagicSystem::GetAppropriateSpellFormula Infused Magic PropertyInt mapping by school.
        /// </summary>
        public static ACE.Entity.Enum.Properties.PropertyInt? GetInfusedMagicProperty(MagicSchool school) => school switch
        {
            MagicSchool.WarMagic => ACE.Entity.Enum.Properties.PropertyInt.AugmentationInfusedWarMagic,
            MagicSchool.LifeMagic => ACE.Entity.Enum.Properties.PropertyInt.AugmentationInfusedLifeMagic,
            MagicSchool.ItemEnchantment => ACE.Entity.Enum.Properties.PropertyInt.AugmentationInfusedItemMagic,
            MagicSchool.CreatureEnchantment => ACE.Entity.Enum.Properties.PropertyInt.AugmentationInfusedCreatureMagic,
            MagicSchool.VoidMagic => ACE.Entity.Enum.Properties.PropertyInt.AugmentationInfusedVoidMagic,
            _ => null
        };

        /// <summary>
        /// Retail SpellComponentTable::SchoolOfMagic2WCID: returns the Foci WCID for a magic school.
        /// </summary>
        public static uint GetFocusWcidForSchool(MagicSchool school) => school switch
        {
            MagicSchool.WarMagic => 15271u,
            MagicSchool.LifeMagic => 15270u,
            MagicSchool.ItemEnchantment => 15269u,
            MagicSchool.CreatureEnchantment => 15268u,
            MagicSchool.VoidMagic => 43129u,
            _ => 0u
        };

        /// <summary>
        /// Retail ClientMagicSystem::ObjectCompatibleWithSpellTargetType (0x00567230):
        /// returns null when compatible, or the retail error message when incompatible.
        /// Allows redirectable item-enchantment spells (0x8107) on players and attackable creatures.
        /// </summary>
        public static string CheckTargetCompatibility(
            ItemType spellTargetType,
            ItemType objType,
            ObjectDescriptionFlag objFlags,
            bool isSelf,
            uint stackSize,
            string targetName)
        {
            if (spellTargetType == ItemType.None)
                return null;

            if ((spellTargetType & RedirectableItemTarget) == 0 && isSelf)
                return "You cannot cast that spell on yourself.";

            if (stackSize >= 2)
                return "You cannot cast a spell on a stack of items.";

            var isPlayer = isSelf || objFlags.HasFlag(ObjectDescriptionFlag.Player);
            var isAttackableCreature = (objType & ItemType.Creature) != 0 && objFlags.HasFlag(ObjectDescriptionFlag.Attackable);
            var typeMismatch = (spellTargetType & objType) == 0
                && !((spellTargetType & RedirectableItemTarget) != 0 && (isPlayer || isAttackableCreature));
            var nonAttackableNpc = (objType & ItemType.Creature) != 0 && !isPlayer && !objFlags.HasFlag(ObjectDescriptionFlag.Attackable);

            if (typeMismatch || nonAttackableNpc)
                return $"That spell cannot be cast on {targetName}.";

            return null;
        }

        public static List<uint> Resolve(SpellTable spellTable, uint spellId, string accountName)
        {
            if (spellTable == null || !spellTable.Spells.TryGetValue(spellId, out var spell))
                return new List<uint>();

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
    }
}
