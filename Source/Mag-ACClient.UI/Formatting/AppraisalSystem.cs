using System;
using System.Collections.Generic;
using System.Globalization;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// The names and wording retail gives to appraised values. retail: AppraisalSystem, SkillSystem
    /// </summary>
    public static class AppraisalSystem
    {
        // Where the dat lists each name table: its enum, and the enum's group
        private static readonly (uint Enum, uint Group) MaterialNameTable = (1u, 0x10000001u);
        private static readonly (uint Enum, uint Group) GenderNameTable = (0x10000001u, 1u);
        private static readonly (uint Enum, uint Group) HeritageNameTable = (0x10000002u, 1u);
        private static readonly (uint Enum, uint Group) CreatureNameTable = (0x10000005u, 1u);

        private static Dictionary<uint, string> materialNames, genderNames, heritageNames, creatureNames;

        private static readonly string[] WorkmanshipAdjectives =
        {
            "crafted", "Poorly crafted", "Well-crafted", "Finely crafted", "Exquisitely crafted", "Magnificent",
            "Nearly flawless", "Flawless", "Utterly flawless", "Incomparable", "Priceless"
        };

        // retail: AppraisalSystem::SkillToString
        private static readonly Dictionary<Skill, string> WeaponSkillNames = new()
        {
            [(Skill)1] = "Axe", [(Skill)2] = "Bow", [(Skill)3] = "Crossbow", [(Skill)4] = "Dagger", [(Skill)5] = "Mace",
            [(Skill)6] = "Melee Defense", [(Skill)7] = "Missile Defense", [(Skill)8] = "Sling", [(Skill)9] = "Spear", [(Skill)10] = "Staff",
            [(Skill)11] = "Sword", [(Skill)12] = "Thrown Weapon", [(Skill)13] = "Unarmed Combat", [(Skill)14] = "Arcane Lore", [(Skill)15] = "Magic Defense",
            [(Skill)16] = "Mana Conversion", [(Skill)17] = "Spellcraft", [(Skill)18] = "Item Tinkering", [(Skill)19] = "Person Appraisal", [(Skill)20] = "Deception",
            [(Skill)21] = "Healing", [(Skill)22] = "Jump", [(Skill)23] = "Lockpick", [(Skill)24] = "Run", [(Skill)25] = "Awareness",
            [(Skill)26] = "Armor Repair", [(Skill)27] = "Creature Appraisal", [(Skill)28] = "Weapon Tinkering", [(Skill)29] = "Armor Tinkering", [(Skill)30] = "Magic Item Tinkering",
            [(Skill)31] = "Creature Enchantment", [(Skill)32] = "Item Enchantment", [(Skill)33] = "Life Magic", [(Skill)34] = "War Magic", [(Skill)35] = "Leadership",
            [(Skill)36] = "Loyalty", [(Skill)37] = "Fletching", [(Skill)38] = "Alchemy", [(Skill)39] = "Cooking", [(Skill)40] = "Salvaging",
            [(Skill)41] = "Two Handed Combat", [(Skill)42] = "Gearcraft", [(Skill)43] = "Void Magic", [(Skill)44] = "Heavy Weapons", [(Skill)45] = "Light Weapons",
            [(Skill)46] = "Finesse Weapons", [(Skill)47] = "Missile Weapons", [(Skill)49] = "Dual Wield", [(Skill)50] = "Recklessness", [(Skill)51] = "Sneak Attack",
            [(Skill)52] = "Dirty Fighting", [(Skill)53] = "Challenge", [(Skill)54] = "Summoning"
        };

        // retail: ItemExamineUI::Appraisal_ShowSet
        private static readonly Dictionary<int, string> EquipmentSetNames = new()
        {
            [4] = "Carraida's Benediction",
            [5] = "Noble Relic",
            [6] = "Ancient Relic",
            [7] = "Alduressa Relic",
            [8] = "Shou-jen",
            [9] = "Empyrean Rings",
            [10] = "Arm, Mind, Heart",
            [11] = "Coat of Perfect Light",
            [12] = "Leggings of Perfect Light",
            [13] = "Soldier's",
            [14] = "Adept's",
            [15] = "Archer's",
            [16] = "Defender's",
            [17] = "Tinker's",
            [18] = "Crafter's",
            [19] = "Hearty",
            [20] = "Dexterous",
            [21] = "Wise",
            [22] = "Swift",
            [23] = "Hardened",
            [24] = "Reinforced",
            [25] = "Interlocking",
            [26] = "Flame Proof",
            [27] = "Acid Proof",
            [28] = "Cold Proof",
            [29] = "Lightning Proof",
            [30] = "Dedication",
            [31] = "Gladiatorial Clothing",
            [32] = "Ceremonial Clothing",
            [33] = "Protective Clothing",
            [35] = "Sigil of Defense",
            [36] = "Sigil of Destruction",
            [37] = "Sigil of Fury",
            [38] = "Sigil of Growth",
            [39] = "Sigil of Vigor",
            [40] = "Heroic Protector",
            [41] = "Heroic Destroyer",
            [49] = "Weave of Alchemy",
            [50] = "Weave of Arcane Lore",
            [51] = "Weave of Armor Tinkering",
            [52] = "Weave of Assess Person",
            [53] = "Weave of Light Weapons",
            [54] = "Weave of Missile Weapons",
            [55] = "Weave of Cooking",
            [56] = "Weave of Creature Enchantment",
            [57] = "Weave of Missile Weapons",
            [58] = "Weave of Finesse Weapons",
            [59] = "Weave of Deception",
            [60] = "Weave of Fletching",
            [61] = "Weave of Healing",
            [62] = "Weave of Item Enchantment",
            [63] = "Weave of Item Tinkering",
            [64] = "Weave of Leadership",
            [65] = "Weave of Life Magic",
            [66] = "Weave of Loyalty",
            [67] = "Weave of Light Weapons",
            [68] = "Weave of Magic Defense",
            [69] = "Weave of Magic Item Tinkering",
            [70] = "Weave of Mana Conversion",
            [71] = "Weave of Melee Defense",
            [72] = "Weave of Missile Defense",
            [73] = "Weave of Salvaging",
            [74] = "Weave of Light Weapons",
            [75] = "Weave of Light Weapons",
            [76] = "Weave of Heavy Weapons",
            [77] = "Weave of Missile Weapons",
            [78] = "Weave of Two Handed Combat",
            [79] = "Weave of Light Weapons",
            [80] = "Weave of Void Magic",
            [81] = "Weave of War Magic",
            [82] = "Weave of Weapon Tinkering",
            [83] = "Weave of Assess Creature",
            [84] = "Weave of Dirty Fighting",
            [85] = "Weave of Dual Wield",
            [86] = "Weave of Recklessness",
            [87] = "Weave of Shield",
            [88] = "Weave of Sneak Attack",
            [89] = "Shou-jen Shozoku",
            [90] = "Weave of Summoning",
            [91] = "Shrouded Soul",
            [92] = "Darkened Mind",
            [93] = "Clouded Spirit",
            [94] = "Minor Stinging Shrouded Soul",
            [95] = "Minor Sparking Shrouded Soul",
            [96] = "Minor Smoldering Shrouded Soul",
            [97] = "Minor Shivering Shrouded Soul",
            [98] = "Minor Stinging Darkened Mind",
            [99] = "Minor Sparking Darkened Mind",
            [100] = "Minor Smoldering Darkened Mind",
            [101] = "Minor Shivering Darkened Mind",
            [102] = "Minor Stinging Clouded Spirit",
            [103] = "Minor Sparking Clouded Spirit",
            [104] = "Minor Smoldering Clouded Spirit",
            [105] = "Minor Shivering Clouded Spirit",
            [106] = "Major Stinging Shrouded Soul",
            [107] = "Major Sparking Shrouded Soul",
            [108] = "Major Smoldering Shrouded Soul",
            [109] = "Major Shivering Shrouded Soul",
            [110] = "Major Stinging Darkened Mind",
            [111] = "Major Sparking Darkened Mind",
            [112] = "Major Smoldering Darkened Mind",
            [113] = "Major Shivering Darkened Mind",
            [114] = "Major Stinging Clouded Spirit",
            [115] = "Major Sparking Clouded Spirit",
            [116] = "Major Smoldering Clouded Spirit",
            [117] = "Major Shivering Clouded Spirit",
            [118] = "Blackfire Stinging Shrouded Soul",
            [119] = "Blackfire Sparking Shrouded Soul",
            [120] = "Blackfire Smoldering Shrouded Soul",
            [121] = "Blackfire Shivering Shrouded Soul",
            [122] = "Blackfire Stinging Darkened Mind",
            [123] = "Blackfire Sparking Darkened Mind",
            [124] = "Blackfire Smoldering Darkened Mind",
            [125] = "Blackfire Shivering Darkened Mind",
            [126] = "Blackfire Stinging Clouded Spirit",
            [127] = "Blackfire Sparking Clouded Spirit",
            [128] = "Blackfire Smoldering Clouded Spirit",
            [129] = "Blackfire Shivering Clouded Spirit",
            [130] = "Shimmering Shadows",
        };

        public static string EquipmentSetName(int setId) => EquipmentSetNames.GetValueOrDefault(setId);

        public static string WeaponSkillName(Skill skill) => WeaponSkillNames.GetValueOrDefault(skill);

        public static string SkillName(int skill) => InqSkillName(skill) ?? "Unknown Skill";

        // retail: SkillSystem::InqSkillName, which fails for a skill the table lacks
        public static string InqSkillName(int skill) =>
            DatManager.PortalDat?.SkillTable?.SkillBaseHash.TryGetValue((uint)skill, out var entry) == true ? entry.Name : null;

        public static string AttributeName(int attribute) => attribute switch
        {
            1 => "Strength",
            2 => "Endurance",
            3 => "Quickness",
            4 => "Coordination",
            5 => "Focus",
            6 => "Self",
            _ => string.Empty
        };

        public static string VitalName(int vital) => vital switch
        {
            1 => "Maximum Health",
            2 => "Health",
            3 => "Maximum Stamina",
            4 => "Stamina",
            5 => "Maximum Mana",
            6 => "Mana",
            _ => string.Empty
        };

        public static string MaterialName(int material)
        {
            materialNames ??= Read<DualDidMapper>(MaterialNameTable)?.ClientEnumToName;
            return Name(materialNames, material)?.Replace('_', ' ');
        }

        public static string CreatureName(int creature)
        {
            creatureNames ??= Read<EnumMapper>(CreatureNameTable)?.IdToStringMap;
            return Name(creatureNames, creature)?.Replace('_', ' ');
        }

        public static string HeritageName(int heritage)
        {
            switch (heritage)
            {
                case 2:
                    return "Gharu'ndim";
                case 5:
                    return "Umbraen";
                case 13:
                    return "Olthoi";
            }
            heritageNames ??= Read<EnumMapper>(HeritageNameTable)?.IdToStringMap;
            return Name(heritageNames, heritage);
        }

        public static string GenderName(int gender)
        {
            genderNames ??= Read<EnumMapper>(GenderNameTable)?.IdToStringMap;
            return Name(genderNames, gender);
        }

        private static T Read<T>((uint Enum, uint Group) table) where T : FileType, new() =>
            DatManager.PortalDat?.GetDidByEnum(table.Enum, table.Group) is { } id and not 0 ? DatManager.PortalDat.ReadFromDat<T>(id) : null;

        private static string Name(Dictionary<uint, string> names, int id) =>
            names != null && names.TryGetValue((uint)id, out var name) ? name : null;

        public static string GemName(int material, int count)
        {
            var name = MaterialName(material) ?? string.Empty;
            if (count == 1)
                return name;

            return material switch
            {
                38 => "Rubies",
                11 or 24 or 27 or 29 or 32 or 36 or 37 or 40 or 45 or 46 => "pieces of " + name,
                26 or 49 => name + "es",
                28 => name,
                _ => name + "s"
            };
        }

        // retail: AppraisalSystem::InqWorkmanshipAdjective takes it as unsigned, so a negative one is the highest.
        public static string WorkmanshipAdjective(int workmanship) => WorkmanshipAdjectives[Math.Min((uint)workmanship, 10u)];

        public static string DamageTypeName(DamageType type)
        {
            var names = new List<string>();
            foreach (var (flag, name) in new[]
            {
                (DamageType.Slash, "Slashing"), (DamageType.Pierce, "Piercing"), (DamageType.Bludgeon, "Bludgeoning"), (DamageType.Cold, "Cold"),
                (DamageType.Fire, "Fire"), (DamageType.Acid, "Acid"), (DamageType.Electric, "Electrical"), (DamageType.Nether, "Nether"), (DamageType.Base, "Prismatic")
            })
            {
                if ((type & flag) != 0)
                    names.Add(name);
            }
            return string.Join("/", names);
        }

        public static string WeaponTimeName(int time) => time < 11 ? "Very Fast" : time < 31 ? "Fast" : time < 50 ? "Average" : time < 80 ? "Slow" : "Very Slow";

        // retail: AppraisalSystem::DamageResistanceToString
        public static string DamageResistance(string damageName, string vulnerability, int armorLevel, float modifier)
        {
            const float Epsilon = 0.0002f;
            string text;
            if (modifier < -Epsilon)
                text = vulnerability;
            else if (MathF.Abs(modifier) <= Epsilon)
                text = $"{damageName}: No";
            else
            {
                // Doubles, as retail: a resistance of 0.4f or 0.8f is just over its bound.
                var rating = modifier <= 0.4 ? "Poor"
                    : modifier <= 0.8 ? "Below Average"
                    : modifier < 1.2 ? "Average"
                    : modifier < 1.6 ? "Above Average"
                    : modifier < 2.0 ? "Excellent"
                    : "Unparalleled";
                modifier = MathF.Min(modifier, 2.0f);
                text = $"{damageName}: {rating}";
            }
            return text + string.Create(CultureInfo.InvariantCulture, $"  ({(double)armorLevel * modifier:0})");
        }

        // retail: AppraisalSystem::ClothingPriorityToString
        public static string Coverage(CoverageMask priority)
        {
            var parts = new List<string>();
            foreach (var (mask, name) in new[]
            {
                (CoverageMask.Head, "Head"),
                (CoverageMask.OuterwearChest | CoverageMask.UnderwearChest, "Chest"),
                (CoverageMask.OuterwearAbdomen | CoverageMask.UnderwearAbdomen, "Abdomen"),
                (CoverageMask.OuterwearUpperArms | CoverageMask.UnderwearUpperArms, "Upper Arms"),
                (CoverageMask.OuterwearLowerArms | CoverageMask.UnderwearLowerArms, "Lower Arms"),
                (CoverageMask.Hands, "Hands"),
                (CoverageMask.OuterwearUpperLegs | CoverageMask.UnderwearUpperLegs, "Upper Legs"),
                (CoverageMask.OuterwearLowerLegs | CoverageMask.UnderwearLowerLegs, "Lower Legs"),
                (CoverageMask.Feet, "Feet")
            })
            {
                if ((priority & mask) != 0)
                    parts.Add(name);
            }
            return parts.Count > 0 ? "Covers " + string.Join(", ", parts) : null;
        }

        public static string LockpickDifficulty(int successPercent) => successPercent switch
        {
            < 0 => null,
            0 => "impossible",
            < 5 => "ridiculously difficult",
            < 15 => "extremely difficult",
            < 35 => "quite difficult",
            < 50 => "difficult",
            < 70 => "challenging",
            < 85 => "mildly challenging",
            < 95 => "easy",
            _ => "trivial"
        };

        public static string BondedName(int bonded) => bonded switch
        {
            -2 => "Destroyed on Death",
            -1 => "Dropped on Death",
            1 => "Bonded",
            _ => null
        };

        // retail: ModifierToString
        public static string Modifier(double modifier) =>
            (modifier < 1.0 ? "-" : "+") + (int)(Math.Abs(1.0 - modifier) * 100.0 + 0.5) + "%";

        // retail: SmallModifierToString
        public static string SmallModifier(double modifier) =>
            (modifier < 1.0 ? "-" : "+") + (Math.Abs(1.0 - modifier) * 100.0).ToString("0.0", CultureInfo.InvariantCulture) + "%";

        // retail: ClientUISystem::DeltaTimeToString
        public static string DeltaTime(long seconds)
        {
            const long Month = 30 * 86400;
            var parts = new List<string>();
            if (seconds / Month > 0)
                parts.Add($"{seconds / Month}mo");
            if (seconds % Month / 86400 > 0)
                parts.Add($"{seconds % Month / 86400}d");
            if (seconds % Month % 86400 / 3600 > 0)
                parts.Add($"{seconds % Month % 86400 / 3600}h");
            if (seconds % 3600 / 60 > 0)
                parts.Add($"{seconds % 3600 / 60}m");
            parts.Add($"{seconds % 60}s");
            return string.Join(" ", parts);
        }

        public static string Commas(long value) => value.ToString("N0", CultureInfo.InvariantCulture);
    }
}
