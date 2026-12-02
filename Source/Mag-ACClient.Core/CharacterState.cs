using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What the player's own character is like now: its properties, attributes, vitals and skills.
    /// They start as the description the server sends on entering the world, and follow the server's updates from then on.<para />
    /// So do the spells it knows and the enchantments acting on it.<para />
    /// The values are the character's own, before enchantments.
    /// The most health, stamina or mana it can have isn't here: that takes a formula from the dat files.
    /// </summary>
    public sealed class CharacterState
    {
        // The options a character has until its description says otherwise: those of a new character.
        // retail: PlayerModule::PlayerModule
        private const CharacterOptions1 DefaultOptions1 = (CharacterOptions1)1355064650;
        private const CharacterOptions2 DefaultOptions2 = (CharacterOptions2)9733888;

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

        // The enchantments, in the retail client's four places for them.
        private readonly List<Enchantment> multiplicative = new List<Enchantment>();
        private readonly List<Enchantment> additive = new List<Enchantment>();
        private readonly List<Enchantment> cooldowns = new List<Enchantment>();
        private Enchantment vitae;

        // The last sequence applied to each property, as the retail client keeps it with the object.
        private readonly Dictionary<(PropertyUpdateKind Group, uint Property), byte> sequences = new Dictionary<(PropertyUpdateKind, uint), byte>();

        private uint characterId;
        private PlayerDescription description;
        private long version;
        private long staleUpdates;

        internal CharacterState()
        {
        }

        /// <summary>
        /// The description the server sent on entering the world, as it was then, or null if it hasn't come.
        /// What it lists besides the values kept here, such as spells, enchantments and settings, is only there.
        /// </summary>
        public PlayerDescription Description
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

                if (vitae != null)
                    all.Add(vitae);

                return all.ToArray();
            }
        }

        /// <summary>
        /// The penalty the character carries after dying, or null.
        /// </summary>
        public Enchantment Vitae
        {
            get
            {
                lock (gate)
                    return vitae;
            }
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
                sequences.Clear();
                ClearValues();
            }

            Interlocked.Increment(ref version);
        }

        /// <summary>
        /// Takes a message from the server, in the order the session delivers them.
        /// </summary>
        internal void Process(InboundMessage message)
        {
            var opcode = message.Opcode;

            if (opcode == (uint)GameMessageOpcode.GameEvent)
            {
                // The opcode, the character, the event's number, then which event it is.
                var data = message.Data.Span;
                if (data.Length < 16)
                    return;

                var type = (GameEventType)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12));
                if (type == GameEventType.PlayerDescription)
                    Describe(data);
                else if (MagicUpdate.IsMagicUpdate(type) && MagicUpdate.TryParse(data, out var magic))
                    Apply(magic);
            }
            else if (PropertyUpdate.IsPropertyUpdate(opcode))
            {
                if (PropertyUpdate.TryParse(message.Data.Span, out var update))
                    Apply(update);
            }
        }

        private void Describe(ReadOnlySpan<byte> data)
        {
            if (!PlayerDescription.TryParse(data, out var described))
                return;

            lock (gate)
            {
                if (described.ObjectId != characterId)
                    return;

                description = described;
                ClearValues();

                foreach (var pair in described.Ints)
                    ints[pair.Key] = pair.Value;

                foreach (var pair in described.Int64s)
                    int64s[pair.Key] = pair.Value;

                foreach (var pair in described.Bools)
                    bools[pair.Key] = pair.Value;

                foreach (var pair in described.Floats)
                    floats[pair.Key] = pair.Value;

                foreach (var pair in described.Strings)
                    strings[pair.Key] = pair.Value;

                foreach (var pair in described.DataIds)
                    dataIds[pair.Key] = pair.Value;

                foreach (var pair in described.InstanceIds)
                    instanceIds[pair.Key] = pair.Value;

                foreach (var pair in described.Positions)
                    positions[pair.Key] = pair.Value;

                foreach (var pair in described.Skills)
                    skills[pair.Key] = pair.Value;

                SetAttribute(PropertyAttribute.Strength, described.Strength);
                SetAttribute(PropertyAttribute.Endurance, described.Endurance);
                SetAttribute(PropertyAttribute.Quickness, described.Quickness);
                SetAttribute(PropertyAttribute.Coordination, described.Coordination);
                SetAttribute(PropertyAttribute.Focus, described.Focus);
                SetAttribute(PropertyAttribute.Self, described.Self);

                vitals[0] = described.Health;
                vitals[1] = described.Stamina;
                vitals[2] = described.Mana;

                foreach (var spell in described.Spells.Keys)
                    spells.Add(spell);

                if (described.Enchantments != null)
                {
                    multiplicative.AddRange(described.Enchantments.Multiplicative);
                    additive.AddRange(described.Enchantments.Additive);
                    cooldowns.AddRange(described.Enchantments.Cooldowns);
                    vitae = described.Enchantments.Vitae;
                }
            }

            Interlocked.Increment(ref version);
        }

        /// <summary>
        /// retail: the ClientMagicSystem handlers, which change the character's spellbook and its CEnchantmentRegistry
        /// </summary>
        private void Apply(MagicUpdate update)
        {
            lock (gate)
            {
                if (description == null)
                    return;

                switch (update.Kind)
                {
                    case MagicUpdateKind.SpellAdded:
                        spells.Add(update.SpellId);
                        break;

                    case MagicUpdateKind.SpellRemoved:
                        spells.Remove(update.SpellId);
                        break;

                    case MagicUpdateKind.EnchantmentsUpdated:
                        foreach (var enchantment in update.Enchantments)
                            UpdateEnchantment(enchantment);

                        break;

                    case MagicUpdateKind.EnchantmentsRemoved:
                    case MagicUpdateKind.EnchantmentsDispelled:
                        foreach (var id in update.EnchantmentIds)
                            RemoveEnchantment(id);

                        break;

                    // retail: CEnchantmentRegistry::PurgeEnchantments keeps the permanent ones, whose duration is -1.
                    case MagicUpdateKind.EnchantmentsPurged:
                        multiplicative.RemoveAll(enchantment => enchantment.Duration != -1.0);
                        additive.RemoveAll(enchantment => enchantment.Duration != -1.0);
                        break;

                    // retail: CEnchantmentRegistry::PurgeBadEnchantments keeps those too, and the ones that do the character good.
                    case MagicUpdateKind.BadEnchantmentsPurged:
                        multiplicative.RemoveAll(IsBadAndTemporary);
                        additive.RemoveAll(IsBadAndTemporary);
                        break;
                }
            }

            Interlocked.Increment(ref version);
        }

        /// <summary>
        /// Puts an enchantment in its place, over the one with the same spell and layer if there is one.
        /// retail: CEnchantmentRegistry::UpdateEnchantment
        /// </summary>
        private void UpdateEnchantment(Enchantment enchantment)
        {
            var type = enchantment.StatModType;
            var isMultiplicative = (type & EnchantmentTypeFlags.Multiplicative) != 0;
            var isAdditive = (type & EnchantmentTypeFlags.Additive) != 0;
            var isCooldown = (type & EnchantmentTypeFlags.Cooldown) != 0;

            // The retail client takes one that is exactly one of the three, or all of them.
            if (!(isMultiplicative ^ isAdditive ^ isCooldown))
                return;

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
                cooldowns.Add(enchantment);
            else if (isMultiplicative)
                multiplicative.Add(enchantment);
            else if (isAdditive)
                additive.Add(enchantment);
        }

        /// <summary>
        /// retail: CEnchantmentRegistry::RemoveEnchantment
        /// </summary>
        private void RemoveEnchantment(uint id)
        {
            if (vitae != null && IdOf(vitae) == id)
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
            return enchantment.SpellId | ((uint)enchantment.Layer << 16);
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
                    instanceIds.Remove((PropertyInstanceId)update.Property);
                    break;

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
            multiplicative.Clear();
            additive.Clear();
            cooldowns.Clear();
            vitae = null;
        }
    }
}
