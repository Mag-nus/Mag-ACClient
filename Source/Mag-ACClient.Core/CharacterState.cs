using System;
using System.Collections.Generic;
using System.Threading;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    public readonly record struct TrackedContract(ContractTracker Tracker, double ReceivedAtSeconds);

    /// <summary>
    /// What the player's own character is like now: its properties, attributes, vitals and skills.
    /// They start as the description the server sends on entering the world, and follow the server's updates from then on.<para />
    /// So do the spells it knows and the enchantments acting on it.<para />
    /// The values are the character's own, before enchantments.
    /// The most health, stamina or mana it can have isn't here: that takes a formula from the dat files.
    /// </summary>
    public sealed class CharacterState
    {
        // The options a character has until its description says otherwise: EoR 11.6096 PlayerModule::PlayerModule (HearPKDeath default ON).
        private const CharacterOptions1 DefaultOptions1 = (CharacterOptions1)1355064650;
        private const CharacterOptions2 DefaultOptions2 = (CharacterOptions2)0x02948700;
        public const int SpellBarCount = 8;
        public const uint MaxDesiredComponentLevel = 5000;

        private readonly Lock gate = new Lock();
        private long allegianceRefreshVersion;

        public long AllegianceRefreshVersion
        {
            get
            {
                lock (gate)
                    return allegianceRefreshVersion;
            }
        }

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
        private readonly HashSet<uint> titles = new HashSet<uint>();
        private uint displayTitle;
        private readonly Dictionary<uint, TrackedContract> contracts = new Dictionary<uint, TrackedContract>();
        private uint displayContractId;
        private HouseData? houseData;
        private GameEventHouseProfile? activeHouseProfile;
        private long houseProfileVersion;
        private uint? lastHouseTransaction;
        private long houseTransactionVersion;
        private GameEventSalvageOperationsResult? lastSalvageResult;
        private long salvageResultVersion;
        private GameEventStartBarber? activeBarber;
        private long barberVersion;

        // The enchantments, in the retail client's four places for them, with receipt timestamps for live countdown rebasing.
        private readonly List<Enchantment> multiplicative = new List<Enchantment>();
        private readonly List<Enchantment> additive = new List<Enchantment>();
        private readonly List<Enchantment> cooldowns = new List<Enchantment>();
        private readonly Dictionary<uint, double> enchantmentReceivedAt = new Dictionary<uint, double>();
        private Enchantment? vitae;

        // The last sequence applied to each property, as the retail client keeps it with the object.
        private readonly Dictionary<(PropertyUpdateKind Group, uint Property), byte> sequences = new Dictionary<(PropertyUpdateKind, uint), byte>();

        private uint characterId;
        private GameEventPlayerDescription? description;
        private CharacterOptions1? options1Override;
        private CharacterOptions2? options2Override;
        private long version;
        private long staleUpdates;

        internal CharacterState()
        {
        }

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

        public int? GetInt(PropertyInt property)
        {
            lock (gate)
                return ints.TryGetValue(property, out var value) ? value : null;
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

        public double? GetFloat(PropertyFloat property)
        {
            lock (gate)
                return floats.TryGetValue(property, out var value) ? value : null;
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
        /// The character's options, the ones the retail client's options panel shows, as its last description gave them.
        /// A server that changes them sends a new description, as ACE does for its /config command.
        /// retail: PlayerModule::options_
        /// </summary>
        public CharacterOptions1 Options1
        {
            get
            {
                lock (gate)
                    return options1Override ?? description?.Options.Options1 ?? DefaultOptions1;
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
                    return options2Override ?? description?.Options.Options2 ?? DefaultOptions2;
            }
        }

        internal void SetOption(CharacterOption option, bool value)
        {
            var opt1 = option.GetCharacterOptions1Attribute();
            var opt2 = option.GetCharacterOptions2Attribute();
            if (opt1 == null && opt2 == null)
                return;

            lock (gate)
            {
                if (opt1 != null)
                {
                    var cur = options1Override ?? description?.Options.Options1 ?? DefaultOptions1;
                    options1Override = value ? cur | opt1.Option : cur & ~opt1.Option;
                }
                if (opt2 != null)
                {
                    var cur = options2Override ?? description?.Options.Options2 ?? DefaultOptions2;
                    options2Override = value ? cur | opt2.Option : cur & ~opt2.Option;
                }
            }

            Interlocked.Increment(ref version);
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

        internal void SetOptions(CharacterOptions1 options1, CharacterOptions2 options2)
        {
            lock (gate)
            {
                options1Override = options1;
                options2Override = options2;
            }

            Interlocked.Increment(ref version);
        }

        public PlayerOptions BuildPlayerOptions()
        {
            lock (gate)
            {
                var opt1 = options1Override ?? description?.Options.Options1 ?? DefaultOptions1;
                var opt2 = options2Override ?? description?.Options.Options2 ?? DefaultOptions2;

                var scList = new List<Shortcut>(shortcuts.Count);
                foreach (var sc in shortcuts.Values)
                    scList.Add(sc);

                var bars = new uint[SpellBarCount][];
                for (var i = 0; i < SpellBarCount; i++)
                    bars[i] = spellBars[i].ToArray();

                var compList = new List<DesiredComponent>(desiredComponents.Count);
                foreach (var pair in desiredComponents)
                    compList.Add(new DesiredComponent(pair.Key, (int)pair.Value));

                return new PlayerOptions
                {
                    Options1 = opt1,
                    Options2 = opt2,
                    Shortcuts = scList,
                    SpellBars = bars,
                    DesiredComponents = compList,
                    SpellbookFilters = (uint)spellbookFilters,
                    TimestampFormat = description?.Options.TimestampFormat,
                    Generic = description?.Options.Generic,
                    GameplayOptions = description?.Options.GameplayOptions ?? ReadOnlyMemory<byte>.Empty
                };
            }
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
                shortcuts[shortcut.Index] = shortcut;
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

        public uint GetDesiredComponentLevel(uint componentClassId)
        {
            lock (gate)
                return desiredComponents.TryGetValue(componentClassId, out var amount) ? amount : 0u;
        }

        /// <summary>
        /// The character's currently displayed title ID (0 if none).
        /// </summary>
        public uint DisplayTitle
        {
            get
            {
                lock (gate)
                    return displayTitle;
            }
        }

        /// <summary>
        /// Snapshot of all earned title IDs for this character.
        /// </summary>
        public uint[] GetTitles()
        {
            lock (gate)
            {
                var copy = new uint[titles.Count];
                titles.CopyTo(copy);
                return copy;
            }
        }

        internal void SetDisplayTitleLocal(uint titleId)
        {
            lock (gate)
                displayTitle = titleId;

            Interlocked.Increment(ref version);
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
            }

            Interlocked.Increment(ref version);
        }

        /// <summary>
        /// Every enchantment acting on the character now, paired with the monotonic elapsed seconds at which it was received (for live timer rebasing).
        /// </summary>
        public (Enchantment Enchantment, double ReceivedAt)[] GetTimedEnchantments()
        {
            lock (gate)
            {
                var all = new List<(Enchantment, double)>(multiplicative.Count + additive.Count + cooldowns.Count + 1);
                foreach (var one in multiplicative)
                    all.Add((one, enchantmentReceivedAt.GetValueOrDefault(IdOf(one))));
                foreach (var one in additive)
                    all.Add((one, enchantmentReceivedAt.GetValueOrDefault(IdOf(one))));
                foreach (var one in cooldowns)
                    all.Add((one, enchantmentReceivedAt.GetValueOrDefault(IdOf(one))));
                if (vitae is Enchantment penalty)
                    all.Add((penalty, enchantmentReceivedAt.GetValueOrDefault(IdOf(penalty))));

                return all.ToArray();
            }
        }

        /// <summary>
        /// Every enchantment acting on the character now: those that scale a value, those that add to one, cooldowns, and vitae if it has any.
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
        /// Retail Enchantment::AffectsAttackSkills (0x573E10).
        /// </summary>
        public static bool IsAttackSkill(uint skillId) => skillId is 0x21u or 0x22u or 0x29u or 0x2Bu or 0x2Cu or 0x2Du or 0x2Eu or 0x2Fu or 0x31u;

        /// <summary>
        /// Retail Enchantment::AffectsDefenseSkills (0x573E80).
        /// </summary>
        public static bool IsDefenseSkill(uint skillId) => skillId is 6u or 7u or 15u or 0x30u;

        /// <summary>
        /// Retail CEnchantmentRegistry::CullEnchantmentsFromList + Enchantment::Duel:
        /// duels Multiplicative and Additive enchantments together in one per-SpellCategory map, excludes Vitae/Cooldown,
        /// matches AttackSkills/DefenseSkills flags, and breaks equal-PowerLevel ties by newer rebased StartTime.
        /// </summary>
        public static List<Enchantment> DuelEnchantments((Enchantment Enchantment, double ReceivedAt)[] timed, EnchantmentTypeFlags statFlag, uint statKey)
        {
            var winners = new Dictionary<SpellCategory, (Enchantment Ench, double RebasedStart)>();
            var categoryOrder = new List<SpellCategory>();

            foreach (var (ench, receivedAt) in timed)
            {
                var flags = ench.StatModType;
                if ((flags & (EnchantmentTypeFlags.Vitae | EnchantmentTypeFlags.Cooldown)) != 0)
                    continue;
                if ((flags & statFlag) == 0)
                    continue;
                if ((flags & (EnchantmentTypeFlags.Multiplicative | EnchantmentTypeFlags.Additive)) == 0)
                    continue;

                var keyMatch = (flags & EnchantmentTypeFlags.MultipleStat) != 0 || ench.StatModKey == statKey;
                if (!keyMatch && statFlag == EnchantmentTypeFlags.Skill)
                    keyMatch = ((flags & EnchantmentTypeFlags.AttackSkills) != 0 && IsAttackSkill(statKey))
                        || ((flags & EnchantmentTypeFlags.DefenseSkills) != 0 && IsDefenseSkill(statKey));
                if (!keyMatch)
                    continue;

                var rebasedStart = receivedAt + ench.StartTime;
                if (winners.TryGetValue(ench.SpellCategory, out var prev))
                {
                    if (ench.PowerLevel > prev.Ench.PowerLevel
                        || (ench.PowerLevel == prev.Ench.PowerLevel && rebasedStart > prev.RebasedStart))
                        winners[ench.SpellCategory] = (ench, rebasedStart);
                }
                else
                {
                    winners[ench.SpellCategory] = (ench, rebasedStart);
                    categoryOrder.Add(ench.SpellCategory);
                }
            }

            // Apply multiplicative winners before additive winners, matching retail CEnchantmentRegistry.
            var result = new List<Enchantment>(categoryOrder.Count);
            foreach (var cat in categoryOrder)
                if ((winners[cat].Ench.StatModType & EnchantmentTypeFlags.Multiplicative) != 0)
                    result.Add(winners[cat].Ench);
            foreach (var cat in categoryOrder)
                if ((winners[cat].Ench.StatModType & EnchantmentTypeFlags.Multiplicative) == 0)
                    result.Add(winners[cat].Ench);
            return result;
        }

        /// <summary>
        /// Retail CEnchantmentRegistry::GetEnchantmentsInEffect (0x572EB0): duels multiplicative and additive
        /// enchantments per SpellCategory using rebased StartTime so the Effects panel shows only active winners.
        /// </summary>
        public (Enchantment Enchantment, double ReceivedAt)[] GetEnchantmentsInEffect()
        {
            var timed = GetTimedEnchantments();
            var winners = new Dictionary<SpellCategory, (Enchantment Ench, double ReceivedAt, double RebasedStart)>();
            var order = new List<SpellCategory>();

            foreach (var (ench, receivedAt) in timed)
            {
                var flags = ench.StatModType;
                if ((flags & (EnchantmentTypeFlags.Vitae | EnchantmentTypeFlags.Cooldown)) != 0 || ench.SpellId >= 0x8000)
                    continue;
                if ((flags & (EnchantmentTypeFlags.Multiplicative | EnchantmentTypeFlags.Additive)) == 0)
                    continue;

                var rebasedStart = receivedAt + ench.StartTime;
                if (winners.TryGetValue(ench.SpellCategory, out var prev))
                {
                    if (ench.PowerLevel > prev.Ench.PowerLevel
                        || (ench.PowerLevel == prev.Ench.PowerLevel && rebasedStart >= prev.RebasedStart))
                        winners[ench.SpellCategory] = (ench, receivedAt, rebasedStart);
                }
                else
                {
                    winners[ench.SpellCategory] = (ench, receivedAt, rebasedStart);
                    order.Add(ench.SpellCategory);
                }
            }

            var result = new (Enchantment, double)[order.Count];
            for (var i = 0; i < order.Count; i++)
            {
                var w = winners[order[i]];
                result[i] = (w.Ench, w.ReceivedAt);
            }
            return result;
        }

        public (double Mult, double Add) GetDueledModifiers(EnchantmentTypeFlags statFlag, uint statKey)
        {
            var dueled = DuelEnchantments(GetTimedEnchantments(), statFlag, statKey);
            double mult = 1.0;
            double add = 0.0;
            foreach (var e in dueled)
            {
                if ((e.StatModType & EnchantmentTypeFlags.Multiplicative) != 0)
                    mult *= e.StatModValue;
                else
                    add += e.StatModValue;
            }
            return (mult, add);
        }

        /// <summary>
        /// Retail CEnchantmentRegistry::EnchantInt (0x573430).
        /// </summary>
        public int EnchantInt(PropertyInt property, int baseValue)
        {
            var (mult, add) = GetDueledModifiers(EnchantmentTypeFlags.Int, (uint)property);
            return (int)Math.Floor(baseValue * mult + add + 0.5);
        }

        /// <summary>
        /// Retail CEnchantmentRegistry::EnchantFloat (0x573570).
        /// </summary>
        public double EnchantFloat(PropertyFloat property, double baseValue)
        {
            var (mult, add) = GetDueledModifiers(EnchantmentTypeFlags.Float, (uint)property);
            return baseValue * mult + add;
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
                return vitae is Enchantment v && v.SpellId == baseId;
            }
        }

        /// <summary>
        /// The seconds a cooldown still has to run: 0 if there is none, and infinity for one without an end.
        /// retail: CEnchantmentRegistry::OnCooldown
        /// </summary>
        public double CooldownLeft(uint spellId, double nowSeconds)
        {
            var baseId = spellId & 0xFFFFu;
            lock (gate)
            {
                for (var i = 0; i < cooldowns.Count; i++)
                {
                    var cd = cooldowns[i];
                    if (cd.SpellId != baseId)
                        continue;

                    if (cd.Duration < 0.0)
                        return double.PositiveInfinity;

                    var left = enchantmentReceivedAt.GetValueOrDefault(IdOf(cd)) + cd.StartTime + cd.Duration - nowSeconds;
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

        public TrackedContract[] GetContracts()
        {
            lock (gate)
            {
                var copy = new TrackedContract[contracts.Count];
                contracts.Values.CopyTo(copy, 0);
                return copy;
            }
        }

        public uint DisplayContractId
        {
            get
            {
                lock (gate)
                    return displayContractId;
            }
        }

        public HouseData? House
        {
            get
            {
                lock (gate)
                    return houseData;
            }
        }

        public GameEventHouseProfile? ActiveHouseProfile
        {
            get
            {
                lock (gate)
                    return activeHouseProfile;
            }
        }

        public long HouseProfileVersion => Interlocked.Read(ref houseProfileVersion);

        public uint? LastHouseTransaction
        {
            get
            {
                lock (gate)
                    return lastHouseTransaction;
            }
        }

        public long HouseTransactionVersion => Interlocked.Read(ref houseTransactionVersion);

        public GameEventSalvageOperationsResult? LastSalvageResult
        {
            get
            {
                lock (gate)
                    return lastSalvageResult;
            }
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
        /// Starts over for a new world session.
        /// </summary>
        internal void Reset(uint newCharacterId)
        {
            lock (gate)
            {
                characterId = newCharacterId;
                description = null;
                options1Override = null;
                options2Override = null;
                sequences.Clear();
                ClearValues();
            }

            Interlocked.Increment(ref version);
        }

        /// <summary>
        /// Takes a message from the server, in the order the session delivers them.
        /// </summary>
        internal void Process(ArrivedMessage message) => Process(message, 0.0);

        internal void Process(ArrivedMessage message, double nowSeconds)
        {
            switch (message.EventType())
            {
                case GameEventType.PlayerDescription:
                    Describe(message, nowSeconds);
                    break;

                case GameEventType.MagicUpdateSpell:
                    if (message.TryReadEvent(out GameEventMagicUpdateSpell added))
                        Apply(() => spells.Add(IdOf(added.SpellId, added.Layer)));

                    break;

                case GameEventType.MagicRemoveSpell:
                    if (message.TryReadEvent(out GameEventMagicRemoveSpell removed))
                        Apply(() =>
                        {
                            var fullId = IdOf(removed.SpellId, removed.Layer);
                            spells.Remove(fullId);
                            RemoveSpellFromAllBarsLocked(fullId);
                        });

                    break;

                case GameEventType.MagicUpdateEnchantment:
                    if (message.TryReadEvent(out GameEventMagicUpdateEnchantment enchantment))
                        Apply(() => UpdateEnchantment(enchantment.Enchantment, nowSeconds));

                    break;

                case GameEventType.MagicUpdateMultipleEnchantments:
                    if (message.TryReadEvent(out GameEventMagicUpdateMultipleEnchantments enchantments))
                    {
                        Apply(() =>
                        {
                            foreach (var one in enchantments.Enchantments)
                                UpdateEnchantment(one, nowSeconds);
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
                    Apply(() =>
                    {
                        RemoveMatchingEnchantments(multiplicative, one => one.Duration != -1.0);
                        RemoveMatchingEnchantments(additive, one => one.Duration != -1.0);
                    });

                    break;

                // retail: CEnchantmentRegistry::PurgeBadEnchantments keeps those too, and the ones that do the character good.
                case GameEventType.MagicPurgeBadEnchantments:
                    Apply(() =>
                    {
                        RemoveMatchingEnchantments(multiplicative, IsBadAndTemporary);
                        RemoveMatchingEnchantments(additive, IsBadAndTemporary);
                    });

                    break;

                case GameEventType.CharacterTitle:
                    if (message.TryReadEvent(out GameEventCharacterTitle titleList))
                        Apply(() =>
                        {
                            displayTitle = (uint)titleList.DisplayTitle;
                            titles.Clear();
                            if (titleList.Titles != null)
                                foreach (var id in titleList.Titles)
                                    if (id != 0)
                                        titles.Add(id);
                            if (displayTitle != 0)
                                titles.Add(displayTitle);
                        });

                    break;

                case GameEventType.UpdateTitle:
                    if (message.TryReadEvent(out GameEventUpdateTitle updatedTitle))
                        Apply(() =>
                        {
                            if (updatedTitle.TitleId != 0)
                                titles.Add(updatedTitle.TitleId);
                            if (updatedTitle.SetAsDisplayTitle)
                                displayTitle = updatedTitle.TitleId;
                        });

                    break;

                case GameEventType.SendClientContractTrackerTable:
                    if (message.TryReadEvent(out GameEventSendClientContractTrackerTable contractTable))
                        Apply(() =>
                        {
                            contracts.Clear();
                            if (contractTable.Contracts != null)
                                foreach (var entry in contractTable.Contracts)
                                    contracts[entry.ContractId] = new TrackedContract(entry.Tracker, nowSeconds);
                        });

                    break;

                case GameEventType.SendClientContractTracker:
                    if (message.TryReadEvent(out GameEventSendClientContractTracker contractUpdate))
                        Apply(() =>
                        {
                            var id = contractUpdate.Tracker.ContractId;
                            if (contractUpdate.DeleteContract)
                            {
                                contracts.Remove(id);
                                if (displayContractId == id)
                                    displayContractId = 0;
                            }
                            else
                            {
                                contracts[id] = new TrackedContract(contractUpdate.Tracker, nowSeconds);
                                if (contractUpdate.SetAsDisplayContract)
                                    displayContractId = id;
                            }
                        });

                    break;

                case GameEventType.HouseData:
                    if (message.TryReadEvent(out GameEventHouseData houseEvent))
                        Apply(() =>
                        {
                            houseData = houseEvent.Data.Type == HouseType.Undef ? null : houseEvent.Data;
                        });

                    break;

                case GameEventType.HouseStatus:
                    if (message.TryReadEvent(out GameEventHouseStatus houseStatus) && houseStatus.Error != WeenieError.None)
                        Apply(() =>
                        {
                            houseData = null;
                            Interlocked.Increment(ref houseTransactionVersion);
                        });

                    break;

                case GameEventType.UpdateRentTime:
                    if (message.TryReadEvent(out GameEventUpdateRentTime rentTime))
                        Apply(() =>
                        {
                            if (houseData is HouseData existing)
                            {
                                // retail: gmHouseUI::RecvNotice_UpdateRentTime clears prior paid amounts when the rent cycle advances.
                                var cleared = existing.Rent != null && existing.Rent.Count > 0
                                    ? new HousePayment[existing.Rent.Count]
                                    : Array.Empty<HousePayment>();
                                for (var i = 0; i < cleared.Length; i++)
                                    cleared[i] = existing.Rent[i] with { Paid = 0 };
                                houseData = existing with { RentTime = rentTime.RentTime, Rent = cleared };
                            }
                        });

                    break;

                case GameEventType.UpdateRentPayment:
                    if (message.TryReadEvent(out GameEventUpdateRentPayment rentPayment))
                        Apply(() =>
                        {
                            if (houseData is HouseData existing)
                                houseData = existing with { Rent = rentPayment.Rent ?? Array.Empty<HousePayment>() };
                        });

                    break;

                case GameEventType.HouseProfile:
                    if (message.TryReadEvent(out GameEventHouseProfile houseProfile))
                        Apply(() =>
                        {
                            activeHouseProfile = houseProfile;
                            Interlocked.Increment(ref houseProfileVersion);
                        });

                    break;

                case GameEventType.HouseTransaction:
                    if (message.TryReadEvent(out GameEventHouseTransaction houseTransaction))
                        Apply(() =>
                        {
                            houseData = null;
                            lastHouseTransaction = houseTransaction.NoticeType;
                            Interlocked.Increment(ref houseTransactionVersion);
                        });

                    break;

                case GameEventType.SalvageOperationsResult:
                    if (message.TryReadEvent(out GameEventSalvageOperationsResult salvageResult))
                        Apply(() =>
                        {
                            lastSalvageResult = salvageResult;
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

        private void Describe(ArrivedMessage message, double nowSeconds)
        {
            if (!MessageHeader.TryReadGameEvent(message.Data, out var objectId, out _, out _) || !message.TryReadEvent(out GameEventPlayerDescription described))
                return;

            lock (gate)
            {
                if (objectId != characterId)
                    return;

                description = described;
                options1Override = null;
                options2Override = null;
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
                    {
                        multiplicative.Add(one);
                        enchantmentReceivedAt[IdOf(one)] = nowSeconds;
                    }
                    foreach (var one in registry.Additive ?? [])
                    {
                        additive.Add(one);
                        enchantmentReceivedAt[IdOf(one)] = nowSeconds;
                    }
                    foreach (var one in registry.Cooldowns ?? [])
                    {
                        cooldowns.Add(one);
                        enchantmentReceivedAt[IdOf(one)] = nowSeconds;
                    }
                    vitae = registry.Vitae;
                    if (vitae is Enchantment penalty)
                        enchantmentReceivedAt[IdOf(penalty)] = nowSeconds;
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
        private void UpdateEnchantment(Enchantment enchantment, double nowSeconds)
        {
            var type = enchantment.StatModType;
            var isMultiplicative = (type & EnchantmentTypeFlags.Multiplicative) != 0;
            var isAdditive = (type & EnchantmentTypeFlags.Additive) != 0;
            var isCooldown = (type & EnchantmentTypeFlags.Cooldown) != 0;

            // The retail client takes one that is exactly one of the three, or all of them.
            if (!(isMultiplicative ^ isAdditive ^ isCooldown))
                return;

            enchantmentReceivedAt[IdOf(enchantment)] = nowSeconds;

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
                        var oldId = IdOf(list[i]);
                        if (oldId != IdOf(enchantment))
                            enchantmentReceivedAt.Remove(oldId);
                        list[i] = enchantment;
                        return;
                    }
                }
            }

            list.Insert(0, enchantment);
        }

        private void RemoveMatchingEnchantments(List<Enchantment> list, Predicate<Enchantment> match)
        {
            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (match(list[i]))
                {
                    enchantmentReceivedAt.Remove(IdOf(list[i]));
                    list.RemoveAt(i);
                }
            }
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
            enchantmentReceivedAt.Remove(id);

            if (vitae is Enchantment penalty && IdOf(penalty) == id)
            {
                vitae = null;
                return;
            }

            if (!RemoveFirst(cooldowns, id) && !RemoveFirst(multiplicative, id))
                RemoveFirst(additive, id);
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

        private static bool RemoveFirst(List<Enchantment> list, uint id)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (IdOf(list[i]) == id)
                {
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
            lock (gate)
            {
                // The retail client applies an update only to an object it has, and the character's values come with its description.
                if (description == null || (!update.IsPrivate && update.ObjectId != characterId))
                    return;

                // The kinds that change parts of one thing share its sequence.
                var group = update.Kind switch
                {
                    PropertyUpdateKind.SkillLevel or PropertyUpdateKind.SkillAdvancementClass => PropertyUpdateKind.Skill,
                    PropertyUpdateKind.AttributeLevel => PropertyUpdateKind.Attribute,
                    PropertyUpdateKind.VitalLevel => PropertyUpdateKind.Vital,
                    _ => update.Kind,
                };

                if (sequences.TryGetValue((group, update.Property), out var last) && PropertyUpdate.IsStale(last, update.Sequence))
                {
                    Interlocked.Increment(ref staleUpdates);
                    return;
                }

                sequences[(group, update.Property)] = update.Sequence;

                if (update.IsRemoval)
                    Remove(update);
                else
                    Set(update);
            }

            Interlocked.Increment(ref version);
        }

        private void Set(PropertyUpdate update)
        {
            switch (update.Kind)
            {
                case PropertyUpdateKind.Int:
                    ints[(PropertyInt)update.Property] = (int)update.Integer;
                    break;

                case PropertyUpdateKind.Int64:
                    int64s[(PropertyInt64)update.Property] = update.Integer;
                    break;

                case PropertyUpdateKind.Bool:
                    bools[(PropertyBool)update.Property] = update.Integer != 0;
                    break;

                case PropertyUpdateKind.Float:
                    floats[(PropertyFloat)update.Property] = update.Float;
                    break;

                case PropertyUpdateKind.String:
                    strings[(PropertyString)update.Property] = update.Text;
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
                    skills[(Skill)update.Property] = update.Skill;
                    break;

                // retail: CACQualities::SetSkillLevel sets the levels a skill has for free.
                case PropertyUpdateKind.SkillLevel:
                    skills[(Skill)update.Property] = skills.GetValueOrDefault((Skill)update.Property) with { Initial = (uint)update.Integer };
                    break;

                case PropertyUpdateKind.SkillAdvancementClass:
                    skills[(Skill)update.Property] = skills.GetValueOrDefault((Skill)update.Property) with
                    {
                        Advancement = (SkillAdvancementClass)update.Integer,
                    };
                    break;

                case PropertyUpdateKind.Attribute:
                    attributes[(PropertyAttribute)update.Property] = update.Attribute;
                    break;

                // retail: CACQualities::SetAttribute sets the value an attribute starts from.
                case PropertyUpdateKind.AttributeLevel:
                    var attribute = (PropertyAttribute)update.Property;
                    attributes[attribute] = attributes.GetValueOrDefault(attribute) with { Initial = (uint)update.Integer };
                    break;

                case PropertyUpdateKind.Vital:
                    if (TryGetVitalIndex(update.Property, out var index))
                        vitals[index] = update.Vital;

                    break;

                case PropertyUpdateKind.VitalLevel:
                    if (TryGetVitalIndex(update.Property, out index))
                        vitals[index] = vitals[index].GetValueOrDefault() with { Current = (uint)update.Integer };

                    break;
            }
        }

        private void Remove(PropertyUpdate update)
        {
            switch (update.Kind)
            {
                case PropertyUpdateKind.Int:
                    ints.Remove((PropertyInt)update.Property);
                    break;

                case PropertyUpdateKind.Int64:
                    int64s.Remove((PropertyInt64)update.Property);
                    break;

                case PropertyUpdateKind.Bool:
                    bools.Remove((PropertyBool)update.Property);
                    break;

                case PropertyUpdateKind.Float:
                    floats.Remove((PropertyFloat)update.Property);
                    break;

                case PropertyUpdateKind.String:
                    strings.Remove((PropertyString)update.Property);
                    break;

                case PropertyUpdateKind.DataId:
                    dataIds.Remove((PropertyDataId)update.Property);
                    break;

                case PropertyUpdateKind.InstanceId:
                {
                    var iidProp = (PropertyInstanceId)update.Property;
                    instanceIds.Remove(iidProp);
                    // Retail gmAllegianceUI.c:303-315: removing Patron or Monarch IID triggers an allegiance hierarchy refresh.
                    if (iidProp == PropertyInstanceId.Patron || iidProp == PropertyInstanceId.Monarch)
                        allegianceRefreshVersion++;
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
            for (var i = 0; i < SpellBarCount; i++)
                spellBars[i].Clear();
            desiredComponents.Clear();
            spellbookFilters = (SpellBookFilterOptions)PlayerOptions.DefaultSpellbookFilters;
            multiplicative.Clear();
            additive.Clear();
            cooldowns.Clear();
            enchantmentReceivedAt.Clear();
            vitae = null;
            titles.Clear();
            displayTitle = 0;
            contracts.Clear();
            displayContractId = 0;
            houseData = null;
            activeHouseProfile = null;
            lastHouseTransaction = null;
            lastSalvageResult = null;
            activeBarber = null;
        }
    }
}
