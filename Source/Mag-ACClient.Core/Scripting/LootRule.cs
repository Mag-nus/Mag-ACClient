using System;
using System.Collections.Generic;
using System.Linq;

using Lua;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;

namespace Mag_ACClient.Core.Scripting
{
    /// <summary>
    /// One of a script's rules for loot: what to do with an item, and what the item has to be like for that.
    /// Its conditions have the names that the same things have in the tables a script gets for an object and for its appraisal.
    /// </summary>
    internal sealed class LootRule
    {
        /// <summary>
        /// What there is to do with an item that no rule fits, and with one whose rule says so.
        /// </summary>
        public const string Leave = "leave";

        private delegate bool Condition(KnownObject item, AppraisedItem appraisal);

        private static readonly string[] actions = { "keep", "salvage", "sell", Leave };

        // What the server tells of an item before anybody examines it.
        private static readonly Dictionary<string, Func<LuaValue, Condition>> described = new Dictionary<string, Func<LuaValue, Condition>>(StringComparer.Ordinal)
        {
            { "name", value => HasText(value, null, (item, _) => new[] { item.Weenie.Name }) },
            { "type", HasType },
            { "wcid", HasClass },
            { "material", value => HasText(value, Enum.GetNames<MaterialType>(), (item, _) => Known(item.Weenie.Material ?? MaterialType.Unknown, MaterialType.Unknown)) },
            { "workmanship", value => HasNumber(value, (item, _) => item.Weenie.Workmanship) },
            { "value", value => HasNumber(value, (item, _) => item.Value) },
            { "burden", value => HasNumber(value, (item, _) => item.Weenie.Burden ?? 0) },
            { "stack", value => HasNumber(value, (item, _) => item.StackSize) },
        };

        private static readonly Dictionary<string, Func<LuaValue, Condition>> appraised = new Dictionary<string, Func<LuaValue, Condition>>(StringComparer.Ordinal)
        {
            { "max_damage", value => HasNumber(value, (_, appraisal) => appraisal.MaxDamage) },
            { "min_damage", value => HasNumber(value, (_, appraisal) => appraisal.MinDamage) },
            { "damage_type", value => HasText(value, AppraisedItem.GetNames((DamageType)(-1)), (_, appraisal) => AppraisedItem.GetNames(appraisal.DamageType)) },
            { "damage_modifier", value => HasNumber(value, (_, appraisal) => appraisal.DamageModifier) },
            { "elemental_bonus", value => HasNumber(value, (_, appraisal) => appraisal.ElementalBonus) },
            { "speed", value => HasNumber(value, (_, appraisal) => appraisal.Speed) },
            { "skill", value => HasText(value, Enum.GetNames<Skill>(), (_, appraisal) => Known(appraisal.Skill, Skill.None)) },
            { "attack_bonus", value => HasNumber(value, (_, appraisal) => appraisal.AttackBonus) },
            { "melee_defense", value => HasNumber(value, (_, appraisal) => appraisal.MeleeDefense) },
            { "missile_defense", value => HasNumber(value, (_, appraisal) => appraisal.MissileDefense) },
            { "magic_defense", value => HasNumber(value, (_, appraisal) => appraisal.MagicDefense) },
            { "mana_conversion", value => HasNumber(value, (_, appraisal) => appraisal.ManaConversion) },
            { "spell_damage", value => HasNumber(value, (_, appraisal) => appraisal.SpellDamage) },
            { "armor", value => HasNumber(value, (_, appraisal) => appraisal.ArmorLevel) },
            { "set", value => HasText(value, Enum.GetNames<EquipmentSet>(), (_, appraisal) => Known(appraisal.Set, EquipmentSet.Invalid)) },
            { "wield_level", value => HasNumber(value, (_, appraisal) => appraisal.WieldLevel) },
            { "wield_skill", value => HasNumber(value, (_, appraisal) => appraisal.WieldSkill) },
        };

        private readonly List<Condition> beforeAppraisal = new List<Condition>();
        private readonly List<Condition> afterAppraisal = new List<Condition>();

        private LootRule()
        {
        }

        /// <summary>
        /// What to do with an item that fits: one word.
        /// </summary>
        public string Action { get; private set; }

        /// <summary>
        /// The rule is for no more than this many of a thing, those that the character has already among them. Null for any number.
        /// </summary>
        public int? UpTo { get; private set; }

        /// <summary>
        /// Whether an item has to be examined to say if it fits.
        /// </summary>
        public bool NeedsAppraisal => afterAppraisal.Count > 0;

        /// <summary>
        /// Reads a rule as a script writes it.
        /// </summary>
        /// <param name="spells">The spells' names, or null without the dat files.</param>
        /// <exception cref="FormatException">It isn't a rule. The message says why.</exception>
        public static LootRule Read(LuaTable table, SpellCatalog spells)
        {
            var rule = new LootRule();
            var spell = LuaValue.Nil;
            var spellCount = LuaValue.Nil;

            foreach (var (key, value) in table)
            {
                if (key.Type != LuaValueType.String)
                    throw new FormatException("everything in a rule needs a name, such as name = \"Pyreal\"");

                var name = key.Read<string>();

                if (Array.IndexOf(actions, name) >= 0)
                {
                    if (!value.TryRead<bool>(out var isSet) || !isSet)
                        throw new FormatException($"{name} can only be true");

                    if (rule.Action != null)
                        throw new FormatException($"it has both {rule.Action} and {name}");

                    rule.Action = name;
                }
                else if (name == "up_to")
                {
                    if (!value.TryRead<double>(out var most) || !(most >= 1 && most <= int.MaxValue) || most != Math.Floor(most))
                        throw new FormatException("up_to is a whole number from 1");

                    rule.UpTo = (int)most;
                }
                else if (name == "spell")
                {
                    spell = value;
                }
                else if (name == "spell_count")
                {
                    spellCount = value;
                }
                else if (described.TryGetValue(name, out var describe))
                {
                    rule.beforeAppraisal.Add(Make(name, describe, value));
                }
                else if ((appraised.TryGetValue(name, out var make) ? make : OfProperty(name)) is Func<LuaValue, Condition> appraise)
                {
                    rule.afterAppraisal.Add(Make(name, appraise, value));
                }
                else
                {
                    throw new FormatException($"there is no condition called {name}");
                }
            }

            if (rule.Action == null)
                throw new FormatException($"it has to say what to do: one of {string.Join(", ", actions)}, such as keep = true");

            if (spell.Type != LuaValueType.Nil || spellCount.Type != LuaValueType.Nil)
                rule.afterAppraisal.Add(HasSpells(spell, spellCount, spells));

            return rule;
        }

        /// <summary>
        /// Whether an item fits, by what is known of it before it is examined.
        /// </summary>
        public bool FitsUnexamined(KnownObject item)
        {
            return beforeAppraisal.TrueForAll(condition => condition(item, null));
        }

        /// <summary>
        /// Whether an item fits by what its appraisal says. When the character couldn't tell all about it, it doesn't.
        /// </summary>
        public bool FitsExamined(KnownObject item, AppraisedItem appraisal)
        {
            return appraisal.Success && afterAppraisal.TrueForAll(condition => condition(item, appraisal));
        }

        /// <summary>
        /// Reads what a condition is given, and puts the condition's name before what is wrong with it.
        /// </summary>
        private static T Make<T>(string name, Func<LuaValue, T> make, LuaValue value)
        {
            try
            {
                return make(value);
            }
            catch (FormatException ex)
            {
                throw new FormatException($"{name} {ex.Message}");
            }
        }

        /// <summary>
        /// A number that has to be at least so much, or a table with the least, the most or both. An item without the number doesn't fit.
        /// </summary>
        private static Condition HasNumber(LuaValue value, Func<KnownObject, AppraisedItem, double?> read)
        {
            var isInRange = Range(value);
            return (item, appraisal) => read(item, appraisal) is double number && isInRange(number);
        }

        private static Predicate<double> Range(LuaValue value)
        {
            const string Expected = "is a number, for at least that much, or { min = a number, max = a number }";

            if (value.TryRead<double>(out var least))
                return number => number >= least;

            if (!value.TryRead<LuaTable>(out var range))
                throw new FormatException(Expected);

            double? min = null;
            double? max = null;

            foreach (var (key, bound) in range)
            {
                if (!key.TryRead<string>(out var name) || name != "min" && name != "max" || !bound.TryRead<double>(out var number))
                    throw new FormatException(Expected);

                if (name == "min")
                    min = number;
                else
                    max = number;
            }

            if (min == null && max == null)
                throw new FormatException(Expected);

            return number => !(number < min) && !(number > max);
        }

        /// <summary>
        /// Text that has to be a name or fit a pattern with *, or one of a list of them.
        /// </summary>
        /// <param name="possible">All that the text can be, to find a name that is written wrong, or null.</param>
        private static Condition HasText(LuaValue value, IReadOnlyCollection<string> possible, Func<KnownObject, AppraisedItem, IReadOnlyList<string>> read)
        {
            var patterns = Texts(value);

            foreach (var pattern in patterns)
            {
                if (possible != null && !possible.Any(one => ObjectSearch.FitsPattern(one, pattern)))
                    throw new FormatException($"can't be '{pattern}': there is no such name");
            }

            return (item, appraisal) => read(item, appraisal).Any(text => text != null && patterns.Exists(pattern => ObjectSearch.FitsPattern(text, pattern)));
        }

        private static List<string> Texts(LuaValue value)
        {
            var texts = List(value);

            if (texts.Count == 0 || texts.Exists(text => text.Type != LuaValueType.String))
                throw new FormatException("is a text, or a list of texts");

            return texts.ConvertAll(text => text.Read<string>());
        }

        /// <summary>
        /// The entries of a list, or the value itself as the only one.
        /// </summary>
        private static List<LuaValue> List(LuaValue value)
        {
            if (!value.TryRead<LuaTable>(out var table))
                return new List<LuaValue> { value };

            var list = new List<LuaValue>();
            for (var i = 1; table[i].Type != LuaValueType.Nil; i++)
                list.Add(table[i]);

            return list;
        }

        private static Condition HasType(LuaValue value)
        {
            var wanted = ItemType.None;

            foreach (var name in Texts(value))
            {
                if (!Enum.GetNames<ItemType>().Contains(name, StringComparer.OrdinalIgnoreCase))
                    throw new FormatException($"can't be '{name}': there is no such type");

                wanted |= Enum.Parse<ItemType>(name, ignoreCase: true);
            }

            return (item, _) => (item.Weenie.Type & wanted) != 0;
        }

        private static Condition HasClass(LuaValue value)
        {
            var ids = new HashSet<double>();

            foreach (var one in List(value))
            {
                if (!one.TryRead<double>(out var id))
                    throw new FormatException("is a number, or a list of numbers");

                ids.Add(id);
            }

            return (item, _) => ids.Contains(item.Weenie.ClassId);
        }

        /// <summary>
        /// So many of the item's own spells, or of those that have one of the names: at least one unless the rule says.
        /// </summary>
        private static Condition HasSpells(LuaValue spell, LuaValue count, SpellCatalog spells)
        {
            Predicate<double> isEnough = count.Type == LuaValueType.Nil ? number => number >= 1 : Make("spell_count", Range, count);

            if (spell.Type == LuaValueType.Nil)
                return (_, appraisal) => isEnough(appraisal.Spells.Count);

            if (spells == null)
                throw new FormatException("the names of spells are in the dat files, and the client was started without them");

            var patterns = Make("spell", Texts, spell);

            foreach (var pattern in patterns)
            {
                if (spells.Find(pattern, Array.Empty<uint>()) == 0)
                    throw new FormatException($"spell can't be '{pattern}': there is no such spell");
            }

            return (_, appraisal) => isEnough(appraisal.Spells.Count(id => spells.TryGet(id, out var known) && patterns.Exists(pattern => ObjectSearch.FitsPattern(known.Name, pattern))));
        }

        /// <summary>
        /// A condition on any of ACE's properties, by its name there, or null when there is none of that name.
        /// </summary>
        private static Func<LuaValue, Condition> OfProperty(string name)
        {
            if (TryGetProperty<PropertyInt>(name, out var ofInt))
            {
                return value => value.Type == LuaValueType.String || value.TryRead<LuaTable>(out var list) && list[1].Type != LuaValueType.Nil
                    ? HasText(value, null, (_, appraisal) => new[] { appraisal.GetInt(ofInt) is int number ? ofInt.GetValueEnumName(number) : null })
                    : HasNumber(value, (_, appraisal) => appraisal.GetInt(ofInt));
            }

            if (TryGetProperty<PropertyInt64>(name, out var ofInt64))
                return value => HasNumber(value, (_, appraisal) => appraisal.GetInt64(ofInt64));

            if (TryGetProperty<PropertyFloat>(name, out var ofFloat))
                return value => HasNumber(value, (_, appraisal) => appraisal.GetFloat(ofFloat));

            if (TryGetProperty<PropertyString>(name, out var ofString))
                return value => HasText(value, null, (_, appraisal) => new[] { appraisal.GetString(ofString) });

            if (TryGetProperty<PropertyBool>(name, out var ofBool))
            {
                return value => value.TryRead<bool>(out var wanted)
                    ? (_, appraisal) => (appraisal.GetBool(ofBool) ?? false) == wanted
                    : throw new FormatException("is true or false");
            }

            return null;
        }

        private static bool TryGetProperty<T>(string name, out T property) where T : struct, Enum
        {
            property = default;
            return Enum.GetNames<T>().Contains(name) && Enum.TryParse(name, out property);
        }

        private static string[] Known<T>(T value, T none) where T : struct, Enum
        {
            return EqualityComparer<T>.Default.Equals(value, none) ? Array.Empty<string>() : new[] { value.ToString() };
        }
    }
}
