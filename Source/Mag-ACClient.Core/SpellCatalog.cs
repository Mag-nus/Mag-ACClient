using System;
using System.Collections.Generic;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What the dat files say about the spells: their names, what each is cast on, and the components each takes.
    /// Nothing in it changes, so one serves every client in the process, from any thread.
    /// </summary>
    public sealed class SpellCatalog
    {
        // Which class of item each spell component is, and which class each school's focus is. retail: DBObj::GetByEnum(3 and 4, 0x10000001)
        // enums of the client's DualDidMappers
        private const uint DualMapperEnumGroup = 0x10000001;
        private const uint ComponentClassesEnum = 3;
        private const uint FocusClassesEnum = 4;

        // By their numbers in the spell component table.
        private const uint Chorizite = 0x6F;
        private const uint PrismaticTaper = 0xBC;

        // A spell with fewer components has no target. retail: SpellFormula::Complete
        private const int LeastComponents = 5;

        /// <summary>
        /// What the levels of one spell have in common.
        /// The category alone isn't enough: Strength Self and Strength Other share one, and so do Flame Bolt and Flame Arc, which differ in their
        /// icons.
        /// </summary>
        private readonly record struct Kind(SpellCategory Category, MagicSchool School, SpellFlags Flags, ItemType TargetType, SpellType Type, uint Icon);

        private SpellTable table;
        private SpellComponentsTable components;
        private Dictionary<uint, uint> componentClasses;
        private Dictionary<uint, uint> focusClasses;
        private Lazy<Dictionary<Kind, List<uint>>> kinds;

        internal SpellCatalog(PortalDatDatabase portal)
        {
            Reload(portal);
        }

        /// <summary>
        /// Takes the spells of the portal file opened again after the dat files were patched.
        /// </summary>
        internal void Reload(PortalDatDatabase portal)
        {
            table = portal.SpellTable;
            components = portal.SpellComponentsTable;
            componentClasses = portal.ReadFromDat<DualDidMapper>(portal.GetDidByEnum(ComponentClassesEnum, DualMapperEnumGroup)).AllEnumToID();
            focusClasses = portal.ReadFromDat<DualDidMapper>(portal.GetDidByEnum(FocusClassesEnum, DualMapperEnumGroup)).AllEnumToID();

            var names = new Dictionary<uint, string>();
            foreach (var (component, classId) in componentClasses)
            {
                if (classId != 0 && components.SpellComponents.TryGetValue(component, out var described))
                    names[classId] = described.Name;
            }

            ComponentNames = names;
            kinds = new Lazy<Dictionary<Kind, List<uint>>>(SortByKind);
        }

        /// <summary>
        /// Whether a weenie class is a pack of spell components, which looks like any other pack to the server's description.
        /// retail: ACCWeenieObject::IsComponentPack
        /// </summary>
        public bool IsComponentPack(uint classId)
        {
            // the dat's component packs are the foci
            return classId != 0 && focusClasses.ContainsValue(classId);
        }

        public bool TryGet(uint spellId, out SpellBase spell)
        {
            return table.Spells.TryGetValue(spellId, out spell);
        }

        /// <summary>
        /// The number of the spell with a name, whatever its case, or 0. A * in the name stands for any run of characters.
        /// Several spells can have one name: a creature's Flame Bolt I is another spell than the one a character learns.
        /// One that the character knows comes first, then one with the name exactly, then the lowest number.
        /// </summary>
        /// <param name="known">The spells the character knows.</param>
        public uint Find(string name, IReadOnlyCollection<uint> known)
        {
            var knownSpells = new HashSet<uint>(known);
            var isPattern = name.Contains('*');
            var best = 0u;
            var bestRank = int.MaxValue;

            foreach (var (spellId, spell) in table.Spells)
            {
                var isExact = string.Equals(spell.Name, name, StringComparison.OrdinalIgnoreCase);
                if (!isExact && !(isPattern && ObjectSearch.FitsPattern(spell.Name, name)))
                    continue;

                var rank = (knownSpells.Contains(spellId) ? 0 : 2) + (isExact ? 0 : 1);
                if (rank < bestRank || rank == bestRank && spellId < best)
                {
                    best = spellId;
                    bestRank = rank;
                }
            }

            return best;
        }

        /// <summary>
        /// A spell of the kind a name is for, whatever its level, or 0. The name is a spell's own, or one without its level, such as Flame Bolt.
        /// </summary>
        /// <param name="known">The spells the character knows.</param>
        public uint FindKind(string name, IReadOnlyCollection<uint> known)
        {
            // Every kind that has levels has a first one with a I after its name. An enchantment for a weapon that is cast on its holder is an aura.
            foreach (var wording in new[] { name, $"{name} I", $"Aura of {name} I" })
            {
                var spellId = Find(wording, known);
                if (spellId != 0)
                    return spellId;
            }

            return 0;
        }

        /// <summary>
        /// The spells of the same kind as one, itself among them, the strongest first. Some of them are spells that no character can learn.
        /// </summary>
        public IReadOnlyList<uint> GetKind(uint spellId)
        {
            return table.Spells.TryGetValue(spellId, out var spell) ? kinds.Value[KindOf(spell)] : Array.Empty<uint>();
        }

        private Dictionary<Kind, List<uint>> SortByKind()
        {
            var sorted = new Dictionary<Kind, List<uint>>();

            foreach (var (spellId, spell) in table.Spells)
            {
                var kind = KindOf(spell);
                if (!sorted.TryGetValue(kind, out var spells))
                    sorted[kind] = spells = new List<uint>();

                spells.Add(spellId);
            }

            foreach (var spells in sorted.Values)
            {
                spells.Sort((a, b) =>
                {
                    var byPower = table.Spells[b].Power.CompareTo(table.Spells[a].Power);
                    return byPower != 0 ? byPower : a.CompareTo(b);
                });
            }

            return sorted;
        }

        private static Kind KindOf(SpellBase spell)
        {
            return new Kind(spell.Category, spell.School, (SpellFlags)spell.Bitfield & (SpellFlags.Beneficial | SpellFlags.SelfTargeted), GetTargetType(spell),
                spell.MetaSpellType, spell.Icon);
        }

        /// <summary>
        /// The level the retail client's spellbook sorts a spell under, from 1 to 8, or 0 for a spell without a scarab. The first component decides it.
        /// retail: CSpellBase::InqSpellLevelByRoughHeuristic, MagicSystem::DeterminePowerLevelOfComponent
        /// </summary>
        public static int GetLevel(SpellBase spell)
        {
            switch (spell.Formula.Count > 0 ? spell.Formula[0] : 0)
            {
                case var scarab and >= 1 and <= 6:
                    return (int)scarab;
                case 0x6E:
                    return 6;
                case 0x70:
                case 0xC0:
                    return 7;
                case 0xC1:
                    return 8;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// What a spell can be cast on, or none for a spell that takes no target. The last component decides it.
        /// It says nothing of a spell that is only cast on oneself (<see cref="SpellFlags.SelfTargeted"/>).
        /// retail: CSpellBase::InqTargetType, SpellComponentTable::GetTargetTypeFromComponentID
        /// </summary>
        public static ItemType GetTargetType(SpellBase spell)
        {
            if (spell.Formula.Count < LeastComponents)
                return ItemType.None;

            switch (spell.Formula[^1])
            {
                case >= 0x31 and <= 0x38:
                case 0x3C:
                case 0x3D:
                case 0x3E:
                case 0xBE:
                    return ItemType.Creature;

                case 0x39:
                    return ItemType.ItemEnchantableTarget;

                case 0x3B:
                    return ItemType.PortalMagicTarget;

                default:
                    return ItemType.None;
            }
        }

        /// <summary>
        /// The class of the focus of a school of magic, or 0.
        /// retail: SpellComponentTable::SchoolOfMagic2WCID
        /// </summary>
        internal uint GetFocusClass(MagicSchool school)
        {
            return focusClasses.GetValueOrDefault((uint)school);
        }

        /// <summary>
        /// The spell components, by the class of the item each is. retail: SpellComponentTable::WCIDtoSCID
        /// </summary>
        public IReadOnlyDictionary<uint, string> ComponentNames { get; private set; }

        /// <summary>
        /// The classes of the items a character needs to have to cast a spell, one for each that it takes.
        /// </summary>
        /// <param name="accountName">The account's name, which decides the tapers for a character without the school's focus.</param>
        /// <param name="hasFocus">Whether the character has the school's focus, or the augmentation that stands in for it.</param>
        internal List<uint> GetComponentClasses(uint spellId, string accountName, bool hasFocus)
        {
            var classes = new List<uint>();

            foreach (var (classId, _) in GetComponents(spellId, accountName, hasFocus))
                classes.Add(classId);

            return classes;
        }

        /// <summary>
        /// The components a character needs to cast a spell, one for each that it takes: the class of the item, and its name.
        /// retail: ClientMagicSystem::GetAppropriateSpellFormula, SpellComponentTable::SCIDtoWCID
        /// </summary>
        /// <param name="accountName">The account's name, which decides the tapers for a character without the school's focus.</param>
        /// <param name="hasFocus">Whether the character has the school's focus, or the augmentation that stands in for it.</param>
        internal List<(uint ClassId, string Name)> GetComponents(uint spellId, string accountName, bool hasFocus)
        {
            // retail: the client keeps the account's name in lower case. accountID::accountID
            var formula = hasFocus ? GetFocusFormula(table.Spells[spellId]) : SpellTable.GetSpellFormula(table, spellId, accountName.ToLowerInvariant());
            var needed = new List<(uint, string)>(formula.Count);

            foreach (var component in formula)
                needed.Add((componentClasses.GetValueOrDefault(component), components.SpellComponents.TryGetValue(component, out var described) ? described.Name : null));

            return needed;
        }

        /// <summary>
        /// The scarabs and the chorizite of a spell, and as many prismatic tapers as its strongest scarab asks for.
        /// retail: CSpellBase::InqScarabOnlyFormula, MagicSystem::DeterminePowerLevelOfComponent
        /// </summary>
        private static List<uint> GetFocusFormula(SpellBase spell)
        {
            var formula = new List<uint>();
            var tapers = 0;

            foreach (var component in spell.Formula)
            {
                var asked = CountTapers(component);
                if (asked == 0 && component != Chorizite)
                    continue;

                formula.Add(component);
                tapers = Math.Max(tapers, asked);
            }

            for (var i = 0; i < tapers; i++)
                formula.Add(PrismaticTaper);

            return formula;
        }

        /// <summary>
        /// How many prismatic tapers a scarab asks for, or 0 for a component that isn't a scarab.
        /// </summary>
        private static int CountTapers(uint component)
        {
            switch (component)
            {
                // Lead, then iron.
                case 1:
                    return 1;

                case 2:
                    return 2;

                // Copper, silver and diamond.
                case 3:
                case 4:
                case 0x6E:
                    return 3;

                // Gold, pyreal, platinum, dark and mana.
                case 5:
                case 6:
                case 0x70:
                case 0xC0:
                case 0xC1:
                    return 4;

                default:
                    return 0;
            }
        }
    }
}
