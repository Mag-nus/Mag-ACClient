using System;
using System.Text.RegularExpressions;

using ACE.Entity.Enum.Properties;

namespace Mag_ACClient.Core.LootProfiles
{
    /// <summary>
    /// One thing that a rule of a loot profile asks of an item, or of the character.
    /// </summary>
    internal sealed class LootRequirement
    {
        /// <summary>
        /// Whether an item is as required, or null when that can't be said before it has been examined.
        /// </summary>
        private delegate bool? Check(ProfiledItem item);

        // A pattern that would take longer than this on one line of text is a mistake.
        private static readonly TimeSpan patternTimeout = TimeSpan.FromSeconds(1);

        private readonly Check check;

        private LootRequirement(Check check, string problem = null, bool needsDats = false)
        {
            this.check = check;
            Problem = problem;
            NeedsDats = needsDats;
        }

        /// <summary>
        /// Whether it is about something that the server gives only a number for, and the dat files have the rest: a spell's name, a skill, a color.
        /// Without them nothing meets it.
        /// </summary>
        public bool NeedsDats { get; }

        /// <summary>
        /// Why it can't be met in this client whatever the item, or null.
        /// </summary>
        public string Problem { get; }

        public bool? Fits(ProfiledItem item)
        {
            return check(item);
        }

        /// <summary>
        /// One of a kind that isn't known. Nothing meets it.
        /// </summary>
        public static LootRequirement Unknown(int kind)
        {
            return new LootRequirement(_ => false, $"has a requirement of kind {kind}, which this client doesn't know");
        }

        /// <summary>
        /// Reads what a requirement of a kind says.
        /// </summary>
        /// <exception cref="FormatException">It isn't what such a requirement says.</exception>
        public static LootRequirement Read(LootRequirementKind kind, ProfileText text)
        {
            switch (kind)
            {
                case LootRequirementKind.SpellNameMatch:
                    var spellName = ReadPattern(text);
                    return new LootRequirement(item => OfSpells(item, () => item.GetSpellNames().Exists(spellName.IsMatch)), needsDats: true);

                case LootRequirementKind.SpellMatch:
                    var wanted = ReadPattern(text);
                    var unwanted = ReadPattern(text);
                    var count = text.ReadInt();
                    var hasUnwanted = unwanted.ToString().Trim().Length > 0;

                    return new LootRequirement(item => OfSpells(item, () =>
                        item.GetSpellNames().FindAll(name => wanted.IsMatch(name) && !(hasUnwanted && unwanted.IsMatch(name))).Count >= Math.Max(1, count)), needsDats: true);

                case LootRequirementKind.SpellCountAtLeast:
                    var spells = text.ReadInt();
                    return new LootRequirement(item => OfSpells(item, () => item.Appraisal.Spells.Count >= spells));

                case LootRequirementKind.StringMatch:
                    var pattern = ReadPattern(text);
                    var textKey = text.ReadInt();
                    return new LootRequirement(item => item.TryGetText(textKey, out var value) ? pattern.IsMatch(value ?? string.Empty) : null);

                case LootRequirementKind.IntAtMost:
                    return OfInt(text, (value, number) => value <= number);

                case LootRequirementKind.IntAtLeast:
                    return OfInt(text, (value, number) => value >= number);

                case LootRequirementKind.IntIs:
                    return OfInt(text, (value, number) => value == number);

                case LootRequirementKind.IntIsNot:
                    return OfInt(text, (value, number) => value != number);

                case LootRequirementKind.IntHasFlag:
                    return OfInt(text, (value, number) => (value & number) > 0);

                case LootRequirementKind.DoubleAtMost:
                    return OfDouble(text, (value, number) => value <= number);

                case LootRequirementKind.DoubleAtLeast:
                    return OfDouble(text, (value, number) => value >= number);

                // VTClassic never had it work either.
                case LootRequirementKind.DamagePercentAtLeast:
                    text.ReadDouble();
                    return new LootRequirement(_ => false, "asks for a damage percentage, which no version of VTClassic works out");

                case LootRequirementKind.ObjectClass:
                    var wantedClass = (DecalObjectClass)text.ReadInt();
                    return new LootRequirement(item => item.Class == wantedClass);

                case LootRequirementKind.MinDamageAtLeast:
                    var minDamage = text.ReadDouble();

                    return OfWeapon(false, true, item =>
                    {
                        item.TryGetInt(ProfiledItem.MaxDamageKey, out var most);
                        item.TryGetDouble(ProfiledItem.VarianceKey, out var variance);
                        return (most ?? 0) * (1 - (variance ?? 0)) >= minDamage;
                    });

                case LootRequirementKind.AnySimilarColor:
                case LootRequirementKind.SimilarColorInSlot:
                case LootRequirementKind.SimilarColorOfArmorType:
                    return ReadColor(kind, text);

                case LootRequirementKind.PaletteInSlot:
                    var paletteSlot = text.ReadInt();
                    var paletteId = (uint)text.ReadInt() & 0xFFFFFF;

                    return new LootRequirement(item =>
                    {
                        var palettes = item.GetPalettes();
                        return paletteSlot >= 0 && paletteSlot < palettes.Count && (palettes[paletteSlot].PaletteId & 0xFFFFFF) == paletteId;
                    });

                case LootRequirementKind.CharacterSkillAtLeast:
                    var leastSkill = text.ReadInt();
                    var skill = text.ReadInt();
                    return new LootRequirement(item => item.GetSkill(skill)?.Current >= leastSkill, needsDats: true);

                case LootRequirementKind.CharacterBaseSkillBetween:
                    var baseSkill = text.ReadInt();
                    var from = text.ReadInt();
                    var to = text.ReadInt();
                    return new LootRequirement(item => item.GetSkill(baseSkill) is (int value, _) && value >= from && value <= to, needsDats: true);

                case LootRequirementKind.FreeSlotsAtLeast:
                    var slots = text.ReadInt();
                    return new LootRequirement(item => item.GetFreeSlots() >= slots);

                case LootRequirementKind.CharacterLevelAtLeast:
                    var leastLevel = text.ReadInt();
                    return new LootRequirement(item => (item.Character.GetInt(PropertyInt.Level) ?? 0) >= leastLevel);

                case LootRequirementKind.CharacterLevelAtMost:
                    var mostLevel = text.ReadInt();
                    return new LootRequirement(item => (item.Character.GetInt(PropertyInt.Level) ?? 0) <= mostLevel);

                case LootRequirementKind.BuffedMedianDamageAtLeast:
                    var median = text.ReadDouble();
                    return OfWeapon(true, true, item => BuffedValues.GetMedianDamage(item) >= median);

                case LootRequirementKind.BuffedMissileDamageAtLeast:
                    var missile = text.ReadDouble();
                    return OfWeapon(true, false, item => BuffedValues.GetMissileDamage(item) >= missile);

                case LootRequirementKind.TinkedDamageAtLeast:
                    var tinked = text.ReadDouble();
                    return OfWeapon(true, true, item => BuffedValues.GetTinkedDamage(item) >= tinked);

                case LootRequirementKind.TinkedMeleeTarget:
                    var damage = text.ReadDouble();
                    var defense = text.ReadDouble();
                    var attack = text.ReadDouble();
                    return OfWeapon(false, true, item => BuffedValues.CanReach(item, damage, defense, attack));

                case LootRequirementKind.TotalRatingsAtLeast:
                    var ratings = text.ReadDouble();
                    return OfAppraisal(item => BuffedValues.GetTotalRatings(item) >= ratings);

                case LootRequirementKind.BuffedIntAtLeast:
                    var leastInt = text.ReadDouble();
                    var intKey = text.ReadInt();
                    return new LootRequirement(item => item.Appraisal == null ? null : BuffedValues.GetInt(item, intKey) >= leastInt, ProblemWithInt(intKey));

                case LootRequirementKind.BuffedDoubleAtLeast:
                    var leastDouble = text.ReadDouble();
                    var doubleKey = text.ReadInt();

                    return new LootRequirement(item => item.Appraisal == null ? null : (float)BuffedValues.GetDouble(item, doubleKey) >= (float)leastDouble,
                        ProblemWithDouble(doubleKey));

                case LootRequirementKind.Disabled:
                    var isDisabled = text.ReadLine().Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
                    return new LootRequirement(_ => !isDisabled);

                default:
                    throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        private static LootRequirement OfInt(ProfileText text, Func<int, int, bool> compare)
        {
            var number = text.ReadInt();
            var key = text.ReadInt();

            return new LootRequirement(item => item.TryGetInt(key, out var value) ? compare(value ?? 0, number) : null, ProblemWithInt(key));
        }

        private static LootRequirement OfDouble(ProfileText text, Func<float, float, bool> compare)
        {
            var number = (float)text.ReadDouble();
            var key = text.ReadInt();

            return new LootRequirement(item => item.TryGetDouble(key, out var value) ? compare((float)(value ?? 0), number) : null, ProblemWithDouble(key));
        }

        private static LootRequirement OfAppraisal(Func<ProfiledItem, bool> fits)
        {
            return new LootRequirement(item => item.Appraisal == null ? null : fits(item));
        }

        /// <summary>
        /// Something that only a missile weapon or only a melee weapon can have.
        /// </summary>
        private static LootRequirement OfWeapon(bool isForMissile, bool isForMelee, Func<ProfiledItem, bool> fits)
        {
            return new LootRequirement(item =>
            {
                if (!(isForMissile && item.Class == DecalObjectClass.MissileWeapon) && !(isForMelee && item.Class == DecalObjectClass.MeleeWeapon))
                    return false;

                return item.Appraisal == null ? null : fits(item);
            });
        }

        /// <summary>
        /// An item that isn't magical has no spells, and needn't be examined for them.
        /// </summary>
        private static bool? OfSpells(ProfiledItem item, Func<bool> fits)
        {
            if (!item.IsMagical)
                return false;

            return item.Appraisal == null ? null : fits();
        }

        private static LootRequirement ReadColor(LootRequirementKind kind, ProfileText text)
        {
            var red = (uint)text.ReadInt() & 0xFF;
            var green = (uint)text.ReadInt() & 0xFF;
            var blue = (uint)text.ReadInt() & 0xFF;
            var color = ItemColor.From(red << 16 | green << 8 | blue);
            var mostHue = text.ReadDouble();
            var mostRest = text.ReadDouble();

            if (kind == LootRequirementKind.SimilarColorOfArmorType)
            {
                text.ReadLine();
                return new LootRequirement(_ => false, "asks for the color of a kind of armor, which VTClassic looks up in a list of its own that this client doesn't have");
            }

            var slot = kind == LootRequirementKind.SimilarColorInSlot ? text.ReadInt() : -1;

            return new LootRequirement(item =>
            {
                var palettes = item.GetPalettes();

                for (var i = 0; i < palettes.Count; i++)
                {
                    if ((slot < 0 || i == slot) && palettes[i].Color is uint one && ItemColor.From(one).IsLike(color, mostHue, mostRest))
                        return true;
                }

                return false;
            }, needsDats: true);
        }

        private static Regex ReadPattern(ProfileText text)
        {
            var pattern = text.ReadLine();

            try
            {
                return new Regex(pattern, RegexOptions.CultureInvariant, patternTimeout);
            }
            catch (ArgumentException e)
            {
                throw new FormatException($"'{pattern}' isn't a pattern: {e.Message}", e);
            }
        }

        private static string ProblemWithInt(int key)
        {
            return ProfiledItem.IsKnownInt(key) ? null : $"asks for the number {key}, which this client doesn't have";
        }

        private static string ProblemWithDouble(int key)
        {
            return ProfiledItem.IsKnownDouble(key) ? null : $"asks for the number {key}, which this client doesn't have";
        }
    }
}
