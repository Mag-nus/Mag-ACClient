using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using ACE.DatLoader.FileTypes;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What the player's own character is like now: its properties, attributes, vitals and skills.
    /// They start as the description the server sends on entering the world, and follow the server's updates from then on.<para />
    /// So do the spells it knows and the enchantments acting on it.<para />
    /// The values are the character's own, before enchantments, except for what <see cref="GetInt"/> and <see cref="GetFloat"/> give.
    /// The most health, stamina or mana it can have takes a formula from the dat files: <see cref="MaximumVitals"/>.
    /// </summary>
    public sealed class CharacterState
    {
        // The options a character has until its description says otherwise: EoR 11.6096 PlayerModule::PlayerModule (HearPKDeath default ON).
        private const CharacterOptions1 DefaultOptions1 = (CharacterOptions1)1355064650;
        private const CharacterOptions2 DefaultOptions2 = (CharacterOptions2)0x02948700;
        public const int SpellBarCount = 8;
        private const int KeptSalvageResults = 32;
        public const uint MaxDesiredComponentLevel = 5000;

        private readonly TimeProvider timeProvider;
        private readonly Func<QualityFilter> enchantable;
        private readonly XpTable experience;

        // retail: PlayerModule's tables of shortcuts and wanted components exist once there has been something for them, and only then are sent.
        private bool hasShortcuts;
        private bool hasDesiredComponents;
        private readonly long startTimestamp;
        private readonly Lock gate = new Lock();
        private readonly Dictionary<PropertyInt, int> ints = new Dictionary<PropertyInt, int>();
        private readonly Dictionary<PropertyInt64, long> int64s = new Dictionary<PropertyInt64, long>();
        private readonly Dictionary<PropertyBool, bool> bools = new Dictionary<PropertyBool, bool>();
        private readonly Dictionary<PropertyFloat, double> floats = new Dictionary<PropertyFloat, double>();
        private readonly Dictionary<PropertyString, string> strings = new Dictionary<PropertyString, string>();
        private readonly Dictionary<PropertyDataId, uint> dataIds = new Dictionary<PropertyDataId, uint>();
        private readonly Dictionary<PropertyInstanceId, uint> instanceIds = new Dictionary<PropertyInstanceId, uint>();
        private readonly Dictionary<PositionType, WorldPosition> positions = new Dictionary<PositionType, WorldPosition>();
        private readonly Dictionary<PropertyAttribute, AttributeState> attributes = new Dictionary<PropertyAttribute, AttributeState>();
        private readonly Dictionary<Skill, SkillState> skills = new Dictionary<Skill, SkillState>();

        // Health, stamina and mana.
        private readonly VitalState?[] vitals = new VitalState?[3];

        private readonly HashSet<uint> spells = new HashSet<uint>();
        private readonly Dictionary<uint, Shortcut> shortcuts = new Dictionary<uint, Shortcut>();
        private readonly List<uint>[] spellBars = CreateEmptySpellBars();
        private readonly Dictionary<uint, uint> desiredComponents = new Dictionary<uint, uint>();
        private SpellBookFilterOptions spellbookFilters = (SpellBookFilterOptions)PlayerOptions.DefaultSpellbookFilters;
        private readonly Queue<GameEventSalvageOperationsResult> salvageResults = new Queue<GameEventSalvageOperationsResult>();
        private long salvageResultVersion;
        private GameEventStartBarber? activeBarber;
        private long barberVersion;

        // The enchantments, in the retail client's four places for them.
        private readonly List<Enchantment> multiplicative = new List<Enchantment>();
        private readonly List<Enchantment> additive = new List<Enchantment>();
        private readonly List<Enchantment> cooldowns = new List<Enchantment>();
        private Enchantment? vitae;

        // The last sequence applied to each property, as the retail client keeps it with the object.
        private readonly PropertySequences sequences = new PropertySequences();

        private uint characterId;
        private GameEventPlayerDescription? description;
        private GameplayOptions gameplayOptions;
        private long version;
        private long staleUpdates;

        // What has happened to the character since the listeners were last told.
        private readonly List<CharacterChange> changes = new List<CharacterChange>();

        /// <param name="timeProvider">The clock the enchantments run by. By default, the system's.</param>
        /// <param name="enchantable">Gives <see cref="ClientPhysics.Enchantable"/>, or null for a client without the dat files.</param>
        /// <param name="experience">What raising costs, or null for a client without the dat files.</param>
        internal CharacterState(TimeProvider timeProvider = null, Func<QualityFilter> enchantable = null, XpTable experience = null)
        {
            this.timeProvider = timeProvider ?? TimeProvider.System;
            this.enchantable = enchantable;
            this.experience = experience;
            startTimestamp = this.timeProvider.GetTimestamp();
        }

        /// <summary>
        /// Raised when the server has set or removed one of the character's instance IDs, even to what it was, and even before its description.
        /// It is raised on the thread that takes the server's messages, with no lock of this class held.
        /// retail: QualityChangeHandler
        /// </summary>
        internal event Action<PropertyInstanceId> InstanceIdChanged;

        /// <summary>
        /// Raised when something about the character has changed: its vitals, its level, what it has learned, the enchantments on it, a property.
        /// What its description brings isn't told, since that is what it already was.
        /// It is raised on the thread that takes the server's messages, with no lock of this class held.
        /// </summary>
        internal event Action<CharacterChange> Changed;

        /// <summary>
        /// The description the server sent on entering the world, as it was then, or null if it hasn't come.
        /// What it lists besides the values kept here, such as spells, enchantments and settings, is only there.
        /// </summary>
        public GameEventPlayerDescription? Description
        {
            get
            {
                lock (gate)
                    return description;
            }
        }

        /// <summary>
        /// Goes up each time something here changes, so a caller can tell whether to look again.
        /// </summary>
        public long Version => Interlocked.Read(ref version);

        /// <summary>
        /// How many updates were ignored because a newer one for the same property had already been applied.
        /// </summary>
        public long StaleUpdates => Interlocked.Read(ref staleUpdates);

        public VitalState? Health => GetVital(0);

        public VitalState? Stamina => GetVital(1);

        public VitalState? Mana => GetVital(2);

        /// <summary>
        /// Which values enchantments may change, or null for none.
        /// </summary>
        internal QualityFilter Enchantable => enchantable?.Invoke();

        /// <summary>
        /// Set by the client, which makes it from this: what a vital that there is now is kept to.
        /// </summary>
        internal MaximumVitals MaximumVitals { get; set; }

        /// <summary>
        /// A property with the enchantments on it, if the dat files let enchantments change that one. Null if the character doesn't have it.
        /// retail: CBaseQualities::InqInt
        /// </summary>
        /// <param name="isRaw">Whether to leave the enchantments out.</param>
        public int? GetInt(PropertyInt property, bool isRaw = false)
        {
            lock (gate)
            {
                if (!ints.TryGetValue(property, out var value))
                    return null;

                if (isRaw || Enchantable?.IntStatFilter.Contains((uint)property) != true)
                    return value;

                // retail: CACQualities::EnchantInt leaves the value as it is, even under 0, for a character without enchantments.
                var enchantments = GetEnchantments();
                return enchantments.Length == 0 ? value : EnchantmentRules.Enchant(value, enchantments, EnchantmentTypeFlags.Int, (uint)property);
            }
        }

        public long? GetInt64(PropertyInt64 property)
        {
            lock (gate)
                return int64s.TryGetValue(property, out var value) ? value : null;
        }

        public bool? GetBool(PropertyBool property)
        {
            lock (gate)
                return bools.TryGetValue(property, out var value) ? value : null;
        }

        /// <summary>
        /// A property with the enchantments on it, as <see cref="GetInt"/> gives one.
        /// retail: CBaseQualities::InqFloat
        /// </summary>
        public double? GetFloat(PropertyFloat property)
        {
            lock (gate)
            {
                if (!floats.TryGetValue(property, out var value))
                    return null;

                if (Enchantable?.FloatStatFilter.Contains((uint)property) != true)
                    return value;

                var enchantments = GetEnchantments();
                return enchantments.Length == 0 ? value : EnchantmentRules.Enchant((float)value, enchantments, EnchantmentTypeFlags.Float, (uint)property);
            }
        }

        /// <summary>
        /// Null if the character doesn't have the property.
        /// </summary>
        public string GetString(PropertyString property)
        {
            lock (gate)
                return strings.TryGetValue(property, out var value) ? value : null;
        }

        public uint? GetDataId(PropertyDataId property)
        {
            lock (gate)
                return dataIds.TryGetValue(property, out var value) ? value : null;
        }

        public uint? GetInstanceId(PropertyInstanceId property)
        {
            lock (gate)
                return instanceIds.TryGetValue(property, out var value) ? value : null;
        }

        public WorldPosition? GetPosition(PositionType type)
        {
            lock (gate)
                return positions.TryGetValue(type, out var value) ? value : null;
        }

        public AttributeState? GetAttribute(PropertyAttribute attribute)
        {
            lock (gate)
                return attributes.TryGetValue(attribute, out var value) ? value : null;
        }

        public SkillState? GetSkill(Skill skill)
        {
            lock (gate)
                return skills.TryGetValue(skill, out var value) ? value : null;
        }

        /// <summary>
        /// A copy of every skill, as they are now.
        /// </summary>
        public Dictionary<Skill, SkillState> GetSkills()
        {
            lock (gate)
                return new Dictionary<Skill, SkillState>(skills);
        }

        /// <summary>
        /// The character's options, the ones the retail client's options panel shows. <see cref="CharacterSettings"/> changes them.
        /// A server that changes them sends a new description, as ACE does for its /config command.
        /// retail: PlayerModule::options_
        /// </summary>
        public CharacterOptions1 Options1
        {
            get
            {
                lock (gate)
                    return description?.Options.Options1 ?? DefaultOptions1;
            }
        }

        /// <summary>
        /// The rest of the character's options.
        /// retail: PlayerModule::options2_
        /// </summary>
        public CharacterOptions2 Options2
        {
            get
            {
                lock (gate)
                    return description?.Options.Options2 ?? DefaultOptions2;
            }
        }

        /// <summary>
        /// Whether the character has the option on.
        /// retail: PlayerModule::GetOption
        /// </summary>
        public bool HasOption(CharacterOptions1 option)
        {
            return (Options1 & option) == option;
        }

        public bool HasOption(CharacterOptions2 option)
        {
            return (Options2 & option) == option;
        }

        public bool HasOption(CharacterOption option)
        {
            return HasOption(Options1, Options2, option);
        }

        /// <summary>Whether the option is on in these two option words.</summary>
        public static bool HasOption(CharacterOptions1 options1, CharacterOptions2 options2, CharacterOption option)
        {
            if (option.GetCharacterOptions1Attribute() is { } one)
                return (options1 & one.Option) == one.Option;
            return option.GetCharacterOptions2Attribute() is { } two && (options2 & two.Option) == two.Option;
        }

        public PlayerOptions BuildPlayerOptions()
        {
            lock (gate)
            {
                var scList = new List<Shortcut>(shortcuts.Count);
                foreach (var sc in shortcuts.Values)
                    scList.Add(sc);

                var bars = new uint[SpellBarCount][];
                for (var i = 0; i < SpellBarCount; i++)
                    bars[i] = spellBars[i].ToArray();

                var compList = new List<DesiredComponent>(desiredComponents.Count);
                foreach (var pair in desiredComponents)
                    compList.Add(new DesiredComponent(pair.Key, (int)pair.Value));

                // retail: PlayerModule::SetPackHeader never sends the old timestamp format, whose successor is in Generic.
                return new PlayerOptions
                {
                    Options1 = description?.Options.Options1 ?? DefaultOptions1,
                    Options2 = description?.Options.Options2 ?? DefaultOptions2,
                    Shortcuts = hasShortcuts ? scList : null,
                    SpellBars = bars,
                    DesiredComponents = hasDesiredComponents ? compList : null,
                    SpellbookFilters = (uint)spellbookFilters,
                    Generic = description?.Options.Generic,
                    GameplayOptions = gameplayOptions?.ToBytes() ?? ReadOnlyMemory<byte>.Empty
                };
            }
        }

        /// <summary>
        /// Turns an option on or off here, and returns the character's options as they are then: null when the server hasn't described the character.
        /// </summary>
        /// <param name="first">The option, or 0 when it is <paramref name="second"/>.</param>
        internal PlayerOptions? SetOption(CharacterOptions1 first, CharacterOptions2 second, bool on)
        {
            lock (gate)
            {
                if (description is not { } described)
                    return null;

                var options = described.Options;
                var options2 = options.Options2 ?? DefaultOptions2;

                options = options with
                {
                    Options1 = on ? options.Options1 | first : options.Options1 & ~first,
                    Options2 = on ? options2 | second : options2 & ~second,
                };

                description = described with { Options = options };
                Interlocked.Increment(ref version);
                return options;
            }
        }

        /// <summary>
        /// What the gameplay options say about a window of the retail client, by its number there.
        /// </summary>
        public GameplayWindow GetGameplayWindow(int number)
        {
            lock (gate)
                return gameplayOptions?.GetWindow(number) ?? default;
        }

        public float? InactiveChatOpacity
        {
            get
            {
                lock (gate)
                    return gameplayOptions?.InactiveOpacity;
            }
        }

        public float? ActiveChatOpacity
        {
            get
            {
                lock (gate)
                    return gameplayOptions?.ActiveOpacity;
            }
        }

        /// <summary>
        /// Puts values into the gameplay options here. Returns whether any of them differs from what was there, or null when nothing can be stored:
        /// the server hasn't described the character, or its options can't be read.
        /// </summary>
        internal bool? SetGameplayWindow(int number, GameplayWindow values)
        {
            lock (gate)
            {
                if (gameplayOptions is not { CanChange: true })
                    return null;

                var before = gameplayOptions.GetWindow(number);
                gameplayOptions.SetWindow(number, values);
                return NoteChange(gameplayOptions.GetWindow(number) != before);
            }
        }

        /// <inheritdoc cref="SetGameplayWindow"/>
        internal bool? SetChatOpacities(float? inactive, float? active)
        {
            lock (gate)
            {
                if (gameplayOptions is not { CanChange: true })
                    return null;

                var before = (gameplayOptions.InactiveOpacity, gameplayOptions.ActiveOpacity);
                gameplayOptions.InactiveOpacity = inactive;
                gameplayOptions.ActiveOpacity = active;
                return NoteChange((gameplayOptions.InactiveOpacity, gameplayOptions.ActiveOpacity) != before);
            }
        }

        private bool NoteChange(bool changed)
        {
            if (changed)
                Interlocked.Increment(ref version);

            return changed;
        }

        /// <summary>
        /// Whether the character has the spell in its spellbook now.
        /// </summary>
        public bool KnowsSpell(uint spellId)
        {
            lock (gate)
                return spells.Contains(spellId);
        }

        /// <summary>
        /// A copy of the character's spellbook, as it is now.
        /// </summary>
        public uint[] GetSpells()
        {
            lock (gate)
            {
                var copy = new uint[spells.Count];
                spells.CopyTo(copy);
                return copy;
            }
        }

        /// <summary>
        /// A copy of the character's toolbar shortcuts, as they are now.
        /// </summary>
        public Shortcut[] GetShortcuts()
        {
            lock (gate)
            {
                var copy = new Shortcut[shortcuts.Count];
                shortcuts.Values.CopyTo(copy, 0);
                return copy;
            }
        }

        internal void SetShortcut(Shortcut shortcut)
        {
            lock (gate)
            {
                shortcuts[shortcut.Index] = shortcut;
                hasShortcuts = true;
            }

            Interlocked.Increment(ref version);
        }

        internal void RemoveShortcut(uint index)
        {
            bool removed;
            lock (gate)
                removed = shortcuts.Remove(index);
            if (removed)
                Interlocked.Increment(ref version);
        }

        /// <summary>
        /// The spells on one spell bar tab (0..7), in bar order.
        /// </summary>
        public uint[] GetSpellBar(int barIndex)
        {
            if (barIndex < 0 || barIndex >= SpellBarCount)
                return Array.Empty<uint>();

            lock (gate)
                return spellBars[barIndex].ToArray();
        }

        /// <summary>
        /// All 8 spell bar tabs, in bar order.
        /// </summary>
        public uint[][] GetSpellBars()
        {
            lock (gate)
            {
                var copy = new uint[SpellBarCount][];
                for (var i = 0; i < SpellBarCount; i++)
                    copy[i] = spellBars[i].ToArray();
                return copy;
            }
        }

        /// <summary>
        /// The active spellbook school/level filter bitmask (retail default 0x3FFF).
        /// </summary>
        public SpellBookFilterOptions SpellbookFilters
        {
            get
            {
                lock (gate)
                    return spellbookFilters;
            }
        }

        /// <summary>
        /// Desired component keep levels (component WCID -> amount), for the spellbook Components tab.
        /// </summary>
        public Dictionary<uint, uint> GetDesiredComponents()
        {
            lock (gate)
                return new Dictionary<uint, uint>(desiredComponents);
        }

        internal void ClearDesiredComponents()
        {
            lock (gate)
            {
                desiredComponents.Clear();

                // retail: PlayerModule::ClearDesiredCompList drops the table.
                hasDesiredComponents = false;
            }

            Interlocked.Increment(ref version);
        }

        public uint GetDesiredComponentLevel(uint componentClassId)
        {
            lock (gate)
                return desiredComponents.TryGetValue(componentClassId, out var amount) ? amount : 0u;
        }

        public bool HasSpellOnBar(uint spellBar, uint spellId)
        {
            if (spellBar >= SpellBarCount)
                return false;

            var baseId = spellId & 0xFFFFu;
            lock (gate)
                return spellBars[spellBar].Exists(id => (id & 0xFFFFu) == baseId);
        }

        internal void AddSpellFavorite(uint spellId, uint position, uint spellBar)
        {
            if (spellBar >= SpellBarCount)
                return;

            var baseId = spellId & 0xFFFFu;
            lock (gate)
            {
                var bar = spellBars[spellBar];
                var existing = bar.FindIndex(id => (id & 0xFFFFu) == baseId);
                if (existing >= 0)
                    bar.RemoveAt(existing);

                var insertAt = Math.Clamp((int)position, 0, bar.Count);
                bar.Insert(insertAt, spellId);
            }

            Interlocked.Increment(ref version);
        }

        internal void RemoveSpellFavorite(uint spellId, uint spellBar)
        {
            if (spellBar >= SpellBarCount)
                return;

            var baseId = spellId & 0xFFFFu;
            bool removed;
            lock (gate)
                removed = spellBars[spellBar].RemoveAll(id => (id & 0xFFFFu) == baseId) > 0;

            if (removed)
                Interlocked.Increment(ref version);
        }

        internal void SetSpellbookFilters(SpellBookFilterOptions filters)
        {
            lock (gate)
                spellbookFilters = filters;
            Interlocked.Increment(ref version);
        }

        internal void SetDesiredComponentLevel(uint componentClassId, uint amount)
        {
            var clamped = Math.Min(amount, MaxDesiredComponentLevel);
            lock (gate)
            {
                if (clamped == 0)
                    desiredComponents.Remove(componentClassId);
                else
                    desiredComponents[componentClassId] = clamped;

                hasDesiredComponents = true;
            }

            Interlocked.Increment(ref version);
        }

        /// <summary>
        /// Every enchantment on the character now: those that scale a value, those that add to one, cooldowns, and vitae if it has any.
        /// Their times are on the client's own clock, which only <see cref="GetTimeLeft"/> knows how to read.
        /// </summary>
        public Enchantment[] GetEnchantments()
        {
            lock (gate)
            {
                var all = new List<Enchantment>(multiplicative.Count + additive.Count + cooldowns.Count + 1);
                all.AddRange(multiplicative);
                all.AddRange(additive);
                all.AddRange(cooldowns);

                if (vitae is Enchantment penalty)
                    all.Add(penalty);

                return all.ToArray();
            }
        }

        /// <summary>
        /// The enchantments that do something to the character now: of several of one kind only the strongest works. Vitae and cooldowns aren't
        /// among them.
        /// retail: CEnchantmentRegistry::GetEnchantmentsInEffect
        /// </summary>
        public Enchantment[] GetEnchantmentsInEffect()
        {
            return EnchantmentRules.Strongest(GetEnchantments(), _ => true).ToArray();
        }

        /// <summary>
        /// How many seconds one of the enchantments has left, or null for one that doesn't end by itself.
        /// It stays on the character until the server says that it has ended: 10 to 16 s later, in the retail captures.
        /// retail: CEnchantmentRegistry::OnCooldown, by Enchantment::_start_time and Enchantment::_duration
        /// </summary>
        public double? GetTimeLeft(in Enchantment enchantment)
        {
            return enchantment.Duration < 0 ? null : Math.Max(0, enchantment.StartTime + enchantment.Duration - Now);
        }


        /// <summary>
        /// Retail CEnchantmentRegistry::IsEnchanted (0x5726D0).
        /// </summary>
        public bool IsEnchanted(uint spellId)
        {
            var baseId = spellId & 0xFFFFu;
            lock (gate)
            {
                foreach (var e in multiplicative)
                    if (e.SpellId == baseId)
                        return true;
                foreach (var e in additive)
                    if (e.SpellId == baseId)
                        return true;
                foreach (var e in cooldowns)
                    if (e.SpellId == baseId)
                        return true;
                return vitae is Enchantment v && v.SpellId == baseId;
            }
        }

        /// <summary>
        /// The seconds a cooldown still has to run: 0 if there is none, and infinity for one without an end.
        /// retail: CEnchantmentRegistry::OnCooldown
        /// </summary>
        public double CooldownLeft(uint spellId)
        {
            var baseId = spellId & 0xFFFFu;
            lock (gate)
            {
                foreach (var cooldown in cooldowns)
                {
                    if (cooldown.SpellId != baseId)
                        continue;

                    var left = GetTimeLeft(cooldown) ?? double.PositiveInfinity;
                    if (left > 0)
                        return left;
                }

                return 0;
            }
        }

        /// <summary>
        /// The penalty the character carries after dying, or null.
        /// </summary>
        public Enchantment? Vitae
        {
            get
            {
                lock (gate)
                    return vitae;
            }
        }

        public GameEventSalvageOperationsResult? LastSalvageResult
        {
            get
            {
                lock (gate)
                    return salvageResults.Count > 0 ? salvageResults.Last() : null;
            }
        }

        /// <summary>
        /// The results that arrived since <see cref="SalvageResultVersion"/> was the one given, oldest first.
        /// </summary>
        public GameEventSalvageOperationsResult[] SalvageResultsSince(long version)
        {
            lock (gate)
                return salvageResults.TakeLast((int)Math.Clamp(salvageResultVersion - version, 0, salvageResults.Count)).ToArray();
        }

        public long SalvageResultVersion => Interlocked.Read(ref salvageResultVersion);

        public GameEventStartBarber? ActiveBarber
        {
            get
            {
                lock (gate)
                    return activeBarber;
            }
        }

        public long BarberVersion => Interlocked.Read(ref barberVersion);

        /// <summary>
        /// One of the character's properties by its name in ACE's enums: a number, text, or true or false; or null when it doesn't have it.
        /// </summary>
        /// <param name="isProperty">Whether there is such a property at all.</param>
        public object GetProperty(string name, out bool isProperty)
        {
            isProperty = false;
            object found = null;

            lock (gate)
            {
                Look(ints, name, ref found, ref isProperty);
                Look(int64s, name, ref found, ref isProperty);
                Look(bools, name, ref found, ref isProperty);
                Look(floats, name, ref found, ref isProperty);
                Look(strings, name, ref found, ref isProperty);
            }

            return found;
        }

        private static void Look<TProperty, TValue>(Dictionary<TProperty, TValue> values, string name, ref object found, ref bool isProperty) where TProperty : struct, Enum
        {
            if (!Enum.TryParse<TProperty>(name, true, out var property) || !Enum.IsDefined(property))
                return;

            isProperty = true;

            if (found == null && values.TryGetValue(property, out var value))
                found = value;
        }

        /// <summary>
        /// The character's properties, each with its name in ACE's enums and its value: a number, text, or true or false.
        /// </summary>
        public List<KeyValuePair<string, object>> GetProperties()
        {
            var all = new List<KeyValuePair<string, object>>();

            lock (gate)
            {
                foreach (var (property, value) in ints)
                    all.Add(new KeyValuePair<string, object>(property.ToString(), value));

                foreach (var (property, value) in int64s)
                    all.Add(new KeyValuePair<string, object>(property.ToString(), value));

                foreach (var (property, value) in bools)
                    all.Add(new KeyValuePair<string, object>(property.ToString(), value));

                foreach (var (property, value) in floats)
                    all.Add(new KeyValuePair<string, object>(property.ToString(), value));

                foreach (var (property, value) in strings)
                    all.Add(new KeyValuePair<string, object>(property.ToString(), value));
            }

            return all;
        }

        /// <summary>
        /// Starts over for a new world session.
        /// </summary>
        internal void Reset(uint newCharacterId)
        {
            lock (gate)
            {
                characterId = newCharacterId;
                description = null;
                gameplayOptions = null;
                sequences.Clear();
                changes.Clear();
                ClearValues();
            }

            Interlocked.Increment(ref version);
        }

        /// <summary>
        /// Takes a message from the server, in the order the session delivers them.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            Take(message);

            if (Changed == null)
                return;

            CharacterChange[] news;

            lock (gate)
            {
                if (changes.Count == 0)
                    return;

                news = changes.ToArray();
                changes.Clear();
            }

            foreach (var one in news)
                Changed?.Invoke(one);
        }

        private void Take(ArrivedMessage message)
        {
            switch (message.EventType())
            {
                case GameEventType.PlayerDescription:
                    Describe(message);
                    break;

                case GameEventType.MagicUpdateSpell:
                    if (message.TryReadEvent(out GameEventMagicUpdateSpell added))
                    {
                        Apply(() =>
                        {
                            if (spells.Add(IdOf(added.SpellId, added.Layer)) && Changed != null)
                                changes.Add(new CharacterChange(CharacterChangeKind.SpellLearned, SpellId: added.SpellId));
                        });
                    }

                    break;

                case GameEventType.MagicRemoveSpell:
                    if (message.TryReadEvent(out GameEventMagicRemoveSpell removed))
                    {
                        Apply(() =>
                        {
                            var fullId = IdOf(removed.SpellId, removed.Layer);
                            if (spells.Remove(fullId) && Changed != null)
                                changes.Add(new CharacterChange(CharacterChangeKind.SpellForgotten, SpellId: removed.SpellId));
                            RemoveSpellFromAllBarsLocked(fullId);
                        });
                    }

                    break;

                case GameEventType.MagicUpdateEnchantment:
                    if (message.TryReadEvent(out GameEventMagicUpdateEnchantment enchantment))
                        Apply(() => UpdateEnchantment(enchantment.Enchantment));

                    break;

                case GameEventType.MagicUpdateMultipleEnchantments:
                    if (message.TryReadEvent(out GameEventMagicUpdateMultipleEnchantments enchantments))
                    {
                        Apply(() =>
                        {
                            foreach (var one in enchantments.Enchantments)
                                UpdateEnchantment(one);
                        });
                    }

                    break;

                case GameEventType.MagicRemoveEnchantment:
                    if (message.TryReadEvent(out GameEventMagicRemoveEnchantment ended))
                        Apply(() => RemoveEnchantment(IdOf(ended.SpellId, ended.Layer)));

                    break;

                case GameEventType.MagicDispelEnchantment:
                    if (message.TryReadEvent(out GameEventMagicDispelEnchantment dispelled))
                        Apply(() => RemoveEnchantment(IdOf(dispelled.SpellId, dispelled.Layer)));

                    break;

                case GameEventType.MagicRemoveMultipleEnchantments:
                    if (message.TryReadEvent(out GameEventMagicRemoveMultipleEnchantments allEnded))
                        Apply(() => RemoveEnchantments(allEnded.Enchantments));

                    break;

                case GameEventType.MagicDispelMultipleEnchantments:
                    if (message.TryReadEvent(out GameEventMagicDispelMultipleEnchantments allDispelled))
                        Apply(() => RemoveEnchantments(allDispelled.Enchantments));

                    break;

                // retail: CEnchantmentRegistry::PurgeEnchantments keeps the permanent ones, whose duration is -1.
                case GameEventType.MagicPurgeEnchantments:
                    Apply(() => RemoveEnchantments(one => one.Duration != -1.0));

                    break;

                // retail: CEnchantmentRegistry::PurgeBadEnchantments keeps those too, and the ones that do the character good.
                case GameEventType.MagicPurgeBadEnchantments:
                    Apply(() => RemoveEnchantments(IsBadAndTemporary));

                    break;

                case GameEventType.SalvageOperationsResult:
                    if (message.TryReadEvent(out GameEventSalvageOperationsResult salvageResult))
                        Apply(() =>
                        {
                            // several can arrive between two looks at them
                            salvageResults.Enqueue(salvageResult);
                            if (salvageResults.Count > KeptSalvageResults)
                                salvageResults.Dequeue();
                            Interlocked.Increment(ref salvageResultVersion);
                        });

                    break;

                case GameEventType.StartBarber:
                    if (message.TryReadEvent(out GameEventStartBarber barber))
                        Apply(() =>
                        {
                            activeBarber = barber;
                            Interlocked.Increment(ref barberVersion);
                        });

                    break;

                case null:
                    if (PropertyUpdate.TryRead(message, out var update))
                        Apply(update);

                    break;
            }
        }

        private void Describe(ArrivedMessage message)
        {
            if (!MessageHeader.TryReadGameEvent(message.Data, out var objectId, out _, out _) || !message.TryReadEvent(out GameEventPlayerDescription described))
                return;

            lock (gate)
            {
                if (objectId != characterId)
                    return;

                description = described;
                gameplayOptions = GameplayOptions.Read(described.Options.GameplayOptions);
                ClearValues();

                foreach (var pair in described.Ints ?? [])
                    ints[pair.Property] = pair.Value;

                foreach (var pair in described.Int64s ?? [])
                    int64s[pair.Property] = pair.Value;

                foreach (var pair in described.Bools ?? [])
                    bools[pair.Property] = pair.Value;

                foreach (var pair in described.Floats ?? [])
                    floats[pair.Property] = pair.Value;

                foreach (var pair in described.Strings ?? [])
                    strings[pair.Property] = pair.Value;

                foreach (var pair in described.DataIds ?? [])
                    dataIds[pair.Property] = pair.Value;

                foreach (var pair in described.InstanceIds ?? [])
                    instanceIds[pair.Property] = pair.Value;

                foreach (var pair in described.Positions ?? [])
                    positions[pair.Property] = pair.Value;

                foreach (var skill in described.Skills ?? [])
                    skills[skill.Skill] = skill;

                if (described.Attributes is AttributeSet set)
                {
                    SetAttribute(PropertyAttribute.Strength, set.Strength);
                    SetAttribute(PropertyAttribute.Endurance, set.Endurance);
                    SetAttribute(PropertyAttribute.Quickness, set.Quickness);
                    SetAttribute(PropertyAttribute.Coordination, set.Coordination);
                    SetAttribute(PropertyAttribute.Focus, set.Focus);
                    SetAttribute(PropertyAttribute.Self, set.Self);

                    vitals[0] = set.Health;
                    vitals[1] = set.Stamina;
                    vitals[2] = set.Mana;
                }

                foreach (var page in described.Spells ?? [])
                    spells.Add(page.SpellId);

                hasShortcuts = described.Options.Shortcuts != null;
                hasDesiredComponents = described.Options.DesiredComponents != null;

                foreach (var shortcut in described.Options.Shortcuts ?? [])
                    shortcuts[shortcut.Index] = shortcut;

                if (described.Options.SpellBars != null)
                {
                    var count = Math.Min(described.Options.SpellBars.Count, SpellBarCount);
                    for (var i = 0; i < count; i++)
                        if (described.Options.SpellBars[i] != null)
                            spellBars[i].AddRange(described.Options.SpellBars[i]);
                }

                foreach (var comp in described.Options.DesiredComponents ?? [])
                    if (comp.Amount > 0)
                        desiredComponents[comp.ClassId] = Math.Min((uint)comp.Amount, MaxDesiredComponentLevel);

                spellbookFilters = (SpellBookFilterOptions)(described.Options.SpellbookFilters ?? PlayerOptions.DefaultSpellbookFilters);

                if (described.Enchantments is EnchantmentRegistry registry)
                {
                    foreach (var one in registry.Multiplicative ?? [])
                        multiplicative.Add(OnOwnClock(one));

                    foreach (var one in registry.Additive ?? [])
                        additive.Add(OnOwnClock(one));

                    foreach (var one in registry.Cooldowns ?? [])
                        cooldowns.Add(OnOwnClock(one));

                    vitae = registry.Vitae is Enchantment penalty ? OnOwnClock(penalty) : null;
                }
            }

            Interlocked.Increment(ref version);
        }

        /// <summary>
        /// Makes a change to the character's spellbook or its enchantments, which come with its description.
        /// retail: the ClientMagicSystem handlers, which change the character's spellbook and its CEnchantmentRegistry
        /// </summary>
        private void Apply(Action change)
        {
            lock (gate)
            {
                if (description == null)
                    return;

                change();
            }

            Interlocked.Increment(ref version);
        }

        /// <summary>
        /// Puts an enchantment in its place, over the one with the same spell and layer if there is one.
        /// retail: CEnchantmentRegistry::UpdateEnchantment
        /// </summary>
        private void UpdateEnchantment(Enchantment enchantment)
        {
            enchantment = OnOwnClock(enchantment);

            var type = enchantment.StatModType;
            var isMultiplicative = (type & EnchantmentTypeFlags.Multiplicative) != 0;
            var isAdditive = (type & EnchantmentTypeFlags.Additive) != 0;
            var isCooldown = (type & EnchantmentTypeFlags.Cooldown) != 0;

            // The retail client takes one that is exactly one of the three, or all of them.
            if (!(isMultiplicative ^ isAdditive ^ isCooldown))
                return;

            Note(CharacterChangeKind.EnchantmentBegun, enchantment);

            if ((type & EnchantmentTypeFlags.Vitae) != 0)
            {
                vitae = enchantment;
                return;
            }

            if (isCooldown && Replace(cooldowns, enchantment))
                return;

            if (isMultiplicative)
            {
                if (Replace(multiplicative, enchantment))
                    return;
            }
            else if (isAdditive && Replace(additive, enchantment))
            {
                return;
            }

            if (isCooldown)
                Add(cooldowns, enchantment);
            else if (isMultiplicative)
                Add(multiplicative, enchantment);
            else if (isAdditive)
                Add(additive, enchantment);
        }

        private double Now => timeProvider.GetElapsedTime(startTimestamp).TotalSeconds;

        /// <summary>
        /// The server gives an enchantment's times as seconds from now, so those before now are negative.
        /// retail: Enchantment::UnPack
        /// </summary>
        private Enchantment OnOwnClock(in Enchantment enchantment)
        {
            var now = Now;
            return enchantment with { StartTime = now + enchantment.StartTime, LastTimeDegraded = now + enchantment.LastTimeDegraded };
        }

        /// <summary>
        /// Adds an enchantment, in the place of another layer of the same spell if there is one.
        /// The server says only of the newest layer that it has ended.
        /// Those without an end, which worn items give, stay side by side.
        /// retail: CEnchantmentRegistry::AddEnchantmentToList, CEnchantmentRegistry::AttemptToReplaceSpellInList
        /// </summary>
        private void Add(List<Enchantment> list, Enchantment enchantment)
        {
            if (enchantment.Duration > 0)
            {
                for (var i = 0; i < list.Count; i++)
                {
                    if (list[i].SpellId == enchantment.SpellId && list[i].Duration > 0)
                    {
                        list[i] = enchantment;
                        return;
                    }
                }
            }

            list.Insert(0, enchantment);
        }

        private void RemoveEnchantments(IReadOnlyList<LayeredSpell> ended)
        {
            foreach (var one in ended)
                RemoveEnchantment(IdOf(one.SpellId, one.Layer));
        }

        /// <summary>
        /// retail: CEnchantmentRegistry::RemoveEnchantment
        /// </summary>
        private void RemoveEnchantment(uint id)
        {
            if (vitae is Enchantment penalty && IdOf(penalty) == id)
            {
                Note(CharacterChangeKind.EnchantmentEnded, penalty);
                vitae = null;
                return;
            }

            if (!RemoveFirst(cooldowns, id) && !RemoveFirst(multiplicative, id))
                RemoveFirst(additive, id);
        }

        private void RemoveEnchantments(Predicate<Enchantment> ended)
        {
            foreach (var one in multiplicative.FindAll(ended))
                Note(CharacterChangeKind.EnchantmentEnded, one);

            foreach (var one in additive.FindAll(ended))
                Note(CharacterChangeKind.EnchantmentEnded, one);

            multiplicative.RemoveAll(ended);
            additive.RemoveAll(ended);
        }

        private void Note(CharacterChangeKind kind, in Enchantment enchantment)
        {
            if (Changed != null)
                changes.Add(new CharacterChange(kind, Enchantment: enchantment));
        }

        private void Note(CharacterChangeKind kind, long before, long now, string name = null)
        {
            if (Changed != null && before != now)
                changes.Add(new CharacterChange(kind, before, now, Name: name));
        }

        private static bool Replace(List<Enchantment> list, Enchantment enchantment)
        {
            var replaced = false;
            var id = IdOf(enchantment);

            for (var i = 0; i < list.Count; i++)
            {
                if (IdOf(list[i]) == id)
                {
                    list[i] = enchantment;
                    replaced = true;
                }
            }

            return replaced;
        }

        private bool RemoveFirst(List<Enchantment> list, uint id)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (IdOf(list[i]) == id)
                {
                    Note(CharacterChangeKind.EnchantmentEnded, list[i]);
                    list.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }

        private static bool IsBadAndTemporary(Enchantment enchantment)
        {
            return (enchantment.StatModType & EnchantmentTypeFlags.Beneficial) == 0 && enchantment.Duration != -1.0;
        }

        /// <summary>
        /// An enchantment is named by its spell, in the low 16 bits, and its layer, in the high 16.
        /// </summary>
        private static uint IdOf(Enchantment enchantment)
        {
            return IdOf(enchantment.SpellId, enchantment.Layer);
        }

        private static uint IdOf(ushort spellId, ushort layer)
        {
            return spellId | ((uint)layer << 16);
        }

        /// <summary>
        /// retail: the ClientObjMaintSystem::UpdateStat and RemoveStat functions
        /// </summary>
        private void Apply(PropertyUpdate update)
        {
            if (!TryApply(update))
                return;

            if (update.Kind == PropertyUpdateKind.InstanceId)
                InstanceIdChanged?.Invoke((PropertyInstanceId)update.Property);
        }

        /// <summary>
        /// False when the update is about something else, or is older than the last one.
        /// </summary>
        private bool TryApply(PropertyUpdate update)
        {
            lock (gate)
            {
                if (!update.IsPrivate && update.ObjectId != characterId)
                    return false;

                // The character's values come with its description.
                if (description == null)
                    return true;

                if (!sequences.Accept(update.Kind, update.Property, update.Sequence))
                {
                    Interlocked.Increment(ref staleUpdates);
                    return false;
                }

                if (update.IsRemoval)
                    Remove(update);
                else
                    Set(update);
            }

            Interlocked.Increment(ref version);
            return true;
        }

        private void Set(PropertyUpdate update)
        {
            switch (update.Kind)
            {
                case PropertyUpdateKind.Int:
                    if (update.Property == (uint)PropertyInt.Level)
                        Note(CharacterChangeKind.Level, ints.GetValueOrDefault(PropertyInt.Level), update.Integer);

                    SetProperty(ints, (PropertyInt)update.Property, (int)update.Integer);
                    break;

                case PropertyUpdateKind.Int64:
                    if (update.Property == (uint)PropertyInt64.TotalExperience)
                        Note(CharacterChangeKind.Experience, int64s.GetValueOrDefault(PropertyInt64.TotalExperience), update.Integer);

                    SetProperty(int64s, (PropertyInt64)update.Property, update.Integer);
                    break;

                case PropertyUpdateKind.Bool:
                    SetProperty(bools, (PropertyBool)update.Property, update.Integer != 0);
                    break;

                case PropertyUpdateKind.Float:
                    SetProperty(floats, (PropertyFloat)update.Property, update.Float);
                    break;

                case PropertyUpdateKind.String:
                    SetProperty(strings, (PropertyString)update.Property, update.Text);
                    break;

                case PropertyUpdateKind.DataId:
                    dataIds[(PropertyDataId)update.Property] = (uint)update.Integer;
                    break;

                case PropertyUpdateKind.InstanceId:
                    instanceIds[(PropertyInstanceId)update.Property] = (uint)update.Integer;
                    break;

                case PropertyUpdateKind.Position:
                    positions[(PositionType)update.Property] = update.Position;
                    break;

                case PropertyUpdateKind.Skill:
                    var had = skills.GetValueOrDefault((Skill)update.Property);
                    skills[(Skill)update.Property] = update.Skill;
                    Note(CharacterChangeKind.Raised, had.Ranks, update.Skill.Ranks, ((Skill)update.Property).ToString());
                    NoteTraining((Skill)update.Property, had.Advancement, update.Skill.Advancement);
                    break;

                // retail: CACQualities::SetSkillLevel sets the levels a skill has for free.
                case PropertyUpdateKind.SkillLevel:
                    skills[(Skill)update.Property] = skills.GetValueOrDefault((Skill)update.Property) with { Initial = (uint)update.Integer };
                    break;

                // retail: Skill::SetSkillAdvancementClass works the ranks out again from the experience spent.
                case PropertyUpdateKind.SkillAdvancementClass:
                    var skill = skills.GetValueOrDefault((Skill)update.Property);
                    var advancement = (SkillAdvancementClass)update.Integer;
                    NoteTraining((Skill)update.Property, skill.Advancement, advancement);
                    skills[(Skill)update.Property] = skill with
                    {
                        Advancement = advancement,
                        Ranks = RanksFor(advancement, skill.ExperienceSpent) ?? skill.Ranks,
                    };
                    break;

                case PropertyUpdateKind.Attribute:
                    Note(CharacterChangeKind.Raised, attributes.GetValueOrDefault((PropertyAttribute)update.Property).Ranks, update.Attribute.Ranks,
                        ((PropertyAttribute)update.Property).ToString());
                    attributes[(PropertyAttribute)update.Property] = update.Attribute;
                    break;

                // retail: CACQualities::SetAttribute sets the value an attribute starts from.
                case PropertyUpdateKind.AttributeLevel:
                    var attribute = (PropertyAttribute)update.Property;
                    attributes[attribute] = attributes.GetValueOrDefault(attribute) with { Initial = (uint)update.Integer };
                    break;

                // retail: CACQualities::SetAttribute2nd keeps what there is now to the most there can be.
                case PropertyUpdateKind.Vital:
                    if (TryGetVitalIndex(update.Property, out var index))
                    {
                        var vital = update.Vital;

                        if (IsAmountLeft(update.Property))
                            vital = vital with { Current = Math.Min(vital.Current, (uint)Most(index)) };

                        SetVital(index, vital);
                    }

                    break;

                // retail: CACQualities::SetAttribute2nd and BoundsCheck, AttributeCache::SetAttribute2nd
                case PropertyUpdateKind.VitalLevel:
                    if (TryGetVitalIndex(update.Property, out index))
                    {
                        var held = vitals[index].GetValueOrDefault();

                        SetVital(index, IsAmountLeft(update.Property)
                            ? held with { Current = (uint)Math.Clamp((int)update.Integer, 0, Most(index)) }
                            : held with { Initial = (uint)update.Integer });
                    }

                    break;
            }
        }

        /// <summary>
        /// The most of a vital there can be now, or no limit when that isn't known.
        /// </summary>
        private int Most(int index)
        {
            var most = index switch
            {
                0 => MaximumVitals?.Health,
                1 => MaximumVitals?.Stamina,
                _ => MaximumVitals?.Mana
            };

            return (int?)most ?? int.MaxValue;
        }

        /// <summary>
        /// The ranks that the experience spent on a skill comes to, or null without the dat files.
        /// retail: ExperienceSystem::SkillLevelFromExperience
        /// </summary>
        private ushort? RanksFor(SkillAdvancementClass advancement, uint spent)
        {
            if (experience == null)
                return null;

            var costs = advancement switch
            {
                SkillAdvancementClass.Trained => experience.TrainedSkillXpList,
                SkillAdvancementClass.Specialized => experience.SpecializedSkillXpList,
                _ => null
            };

            return (ushort)(costs?.FindLastIndex(cost => cost <= spent) ?? 0);
        }

        private void SetVital(int index, VitalState now)
        {
            Note(CharacterChangeKind.Health + index, vitals[index]?.Current ?? 0, now.Current);
            Note(CharacterChangeKind.Raised, vitals[index]?.Ranks ?? 0, now.Ranks, (CharacterChangeKind.Health + index).ToString());
            vitals[index] = now;
        }

        private void SetProperty<TProperty, TValue>(Dictionary<TProperty, TValue> values, TProperty property, TValue value) where TProperty : struct, Enum
        {
            if (Changed != null)
            {
                var isKnown = values.TryGetValue(property, out var before);

                if (!isKnown || !EqualityComparer<TValue>.Default.Equals(before, value))
                    changes.Add(new CharacterChange(CharacterChangeKind.Property, Name: property.ToString(), OldValue: isKnown ? before : null, NewValue: value));
            }

            values[property] = value;
        }

        private void RemoveProperty<TProperty, TValue>(Dictionary<TProperty, TValue> values, TProperty property) where TProperty : struct, Enum
        {
            if (values.Remove(property, out var before) && Changed != null)
                changes.Add(new CharacterChange(CharacterChangeKind.Property, Name: property.ToString(), OldValue: before));
        }

        private void NoteTraining(Skill skill, SkillAdvancementClass before, SkillAdvancementClass now)
        {
            Note(CharacterChangeKind.Trained, (long)before, (long)now, skill.ToString());
        }

        private void Remove(PropertyUpdate update)
        {
            switch (update.Kind)
            {
                case PropertyUpdateKind.Int:
                    RemoveProperty(ints, (PropertyInt)update.Property);
                    break;

                case PropertyUpdateKind.Int64:
                    RemoveProperty(int64s, (PropertyInt64)update.Property);
                    break;

                case PropertyUpdateKind.Bool:
                    RemoveProperty(bools, (PropertyBool)update.Property);
                    break;

                case PropertyUpdateKind.Float:
                    RemoveProperty(floats, (PropertyFloat)update.Property);
                    break;

                case PropertyUpdateKind.String:
                    RemoveProperty(strings, (PropertyString)update.Property);
                    break;

                case PropertyUpdateKind.DataId:
                    dataIds.Remove((PropertyDataId)update.Property);
                    break;

                case PropertyUpdateKind.InstanceId:
                {
                    var iidProp = (PropertyInstanceId)update.Property;
                    instanceIds.Remove(iidProp);
                    break;
                }

                case PropertyUpdateKind.Position:
                    positions.Remove((PositionType)update.Property);
                    break;
            }
        }

        /// <summary>
        /// A vital has two numbers: an odd one for the vital, and the even one after it for how much of it there is now.
        /// Both are in one place here, as in the retail client.
        /// retail: CACQualities::SetAttribute2nd
        /// </summary>
        private static bool TryGetVitalIndex(uint property, out int index)
        {
            index = ((int)property - 1) / 2;
            return property >= (uint)PropertyAttribute2nd.MaxHealth && property <= (uint)PropertyAttribute2nd.Mana;
        }

        private static bool IsAmountLeft(uint vital) => vital % 2 == 0;

        private VitalState? GetVital(int index)
        {
            lock (gate)
                return vitals[index];
        }

        private void SetAttribute(PropertyAttribute attribute, AttributeState? state)
        {
            if (state.HasValue)
                attributes[attribute] = state.Value;
        }

        private static List<uint>[] CreateEmptySpellBars()
        {
            var bars = new List<uint>[SpellBarCount];
            for (var i = 0; i < SpellBarCount; i++)
                bars[i] = new List<uint>();
            return bars;
        }

        private void RemoveSpellFromAllBarsLocked(uint spellId)
        {
            var baseId = spellId & 0xFFFFu;
            for (var i = 0; i < SpellBarCount; i++)
                spellBars[i].RemoveAll(id => (id & 0xFFFFu) == baseId);
        }

        private void ClearValues()
        {
            ints.Clear();
            int64s.Clear();
            bools.Clear();
            floats.Clear();
            strings.Clear();
            dataIds.Clear();
            instanceIds.Clear();
            positions.Clear();
            attributes.Clear();
            skills.Clear();
            Array.Clear(vitals);
            spells.Clear();
            shortcuts.Clear();
            hasShortcuts = false;
            hasDesiredComponents = false;
            for (var i = 0; i < SpellBarCount; i++)
                spellBars[i].Clear();
            desiredComponents.Clear();
            spellbookFilters = (SpellBookFilterOptions)PlayerOptions.DefaultSpellbookFilters;
            multiplicative.Clear();
            additive.Clear();
            cooldowns.Clear();
            vitae = null;
            salvageResults.Clear();
            activeBarber = null;
        }
    }
}
