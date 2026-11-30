using System;
using System.Collections.Generic;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// What only a character's owner is told about it: properties, attributes, skills, spells, settings and what it carries.
    /// The server sends it once, on entering the world.
    /// It is the character's first game event.
    /// </summary>
    public sealed class PlayerDescription
    {
        // retail: the parts of CBaseQualities, by the bit that says they are there.
        private const uint IntProperties = 0x01;
        private const uint BoolProperties = 0x02;
        private const uint FloatProperties = 0x04;
        private const uint DataIdProperties = 0x08;
        private const uint StringProperties = 0x10;
        private const uint PositionProperties = 0x20;
        private const uint InstanceIdProperties = 0x40;
        private const uint Int64Properties = 0x80;

        // retail: the parts of CACQualities.
        // A creature can have others, which a server doesn't send for a player and which aren't read here.
        private const uint AttributesPart = 0x001;
        private const uint SkillsPart = 0x002;
        private const uint SpellsPart = 0x100;
        private const uint EnchantmentsPart = 0x200;

        private PlayerDescription()
        {
        }

        /// <summary>
        /// The character the description is for.
        /// </summary>
        public uint ObjectId { get; private set; }

        public WeenieType WeenieType { get; private set; }

        public IReadOnlyDictionary<PropertyInt, int> Ints { get; private set; }

        public IReadOnlyDictionary<PropertyInt64, long> Int64s { get; private set; }

        public IReadOnlyDictionary<PropertyBool, bool> Bools { get; private set; }

        public IReadOnlyDictionary<PropertyFloat, double> Floats { get; private set; }

        public IReadOnlyDictionary<PropertyString, string> Strings { get; private set; }

        public IReadOnlyDictionary<PropertyDataId, uint> DataIds { get; private set; }

        public IReadOnlyDictionary<PropertyInstanceId, uint> InstanceIds { get; private set; }

        public IReadOnlyDictionary<PositionType, WorldPosition> Positions { get; private set; }

        public bool HasHealth { get; private set; }

        // Each attribute and vital is null if the server didn't send it.
        public AttributeState? Strength { get; private set; }

        public AttributeState? Endurance { get; private set; }

        public AttributeState? Quickness { get; private set; }

        public AttributeState? Coordination { get; private set; }

        public AttributeState? Focus { get; private set; }

        public AttributeState? Self { get; private set; }

        public VitalState? Health { get; private set; }

        public VitalState? Stamina { get; private set; }

        public VitalState? Mana { get; private set; }

        public IReadOnlyDictionary<Skill, SkillState> Skills { get; private set; }

        /// <summary>
        /// The spells the character knows, each with how likely a creature that knew it would be to cast it, which means nothing for a player.
        /// </summary>
        public IReadOnlyDictionary<uint, float> Spells { get; private set; }

        /// <summary>
        /// Null if nothing is acting on the character.
        /// </summary>
        public EnchantmentRegistry Enchantments { get; private set; }

        public PlayerOptions Options { get; private set; }

        /// <summary>
        /// What the character carries in its main pack, and its side packs themselves.
        /// </summary>
        public IReadOnlyList<InventoryEntry> Inventory { get; private set; }

        /// <summary>
        /// What the character wears and wields.
        /// </summary>
        public IReadOnlyList<EquippedEntry> Equipped { get; private set; }

        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, and the description.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out PlayerDescription description)
        {
            return TryParse(message, out description, out _);
        }

        /// <summary>
        /// retail: CPlayerSystem::Handle_PlayerDescription
        /// </summary>
        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out PlayerDescription description, out int length)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.GameEvent)
                reader.Fail();

            description = new PlayerDescription { ObjectId = reader.ReadUInt32() };

            // The stamp, which the session has already put the events in order by.
            reader.ReadUInt32();

            if (reader.ReadUInt32() != (uint)GameEventType.PlayerDescription)
                reader.Fail();

            description.ReadProperties(ref reader);
            description.ReadCharacter(ref reader);
            description.Options = PlayerOptions.Read(ref reader, message);

            var inventory = new InventoryEntry[reader.ReadCount(8)];
            for (var i = 0; i < inventory.Length; i++)
            {
                var objectId = reader.ReadUInt32();
                inventory[i] = new InventoryEntry(objectId, (ContainerType)reader.ReadUInt32());
            }

            var equipped = new EquippedEntry[reader.ReadCount(12)];
            for (var i = 0; i < equipped.Length; i++)
            {
                var objectId = reader.ReadUInt32();
                var location = (EquipMask)reader.ReadUInt32();
                equipped[i] = new EquippedEntry(objectId, location, (CoverageMask)reader.ReadUInt32());
            }

            description.Inventory = inventory;
            description.Equipped = equipped;

            length = reader.Position;
            if (reader.Failed)
                description = null;

            return !reader.Failed;
        }

        /// <summary>
        /// The order of the tables is the retail client's, and isn't the order of the flags.
        /// retail: CBaseQualities::UnPack
        /// </summary>
        private void ReadProperties(ref MessageReader reader)
        {
            var flags = reader.ReadUInt32();
            WeenieType = (WeenieType)reader.ReadUInt32();

            var ints = new Dictionary<PropertyInt, int>();
            var int64s = new Dictionary<PropertyInt64, long>();
            var bools = new Dictionary<PropertyBool, bool>();
            var floats = new Dictionary<PropertyFloat, double>();
            var strings = new Dictionary<PropertyString, string>();
            var dataIds = new Dictionary<PropertyDataId, uint>();
            var instanceIds = new Dictionary<PropertyInstanceId, uint>();
            var positions = new Dictionary<PositionType, WorldPosition>();

            if ((flags & IntProperties) != 0)
            {
                var count = reader.ReadTableCount(8);
                for (var i = 0; i < count; i++)
                {
                    var key = (PropertyInt)reader.ReadUInt32();
                    ints[key] = reader.ReadInt32();
                }
            }

            if ((flags & Int64Properties) != 0)
            {
                var count = reader.ReadTableCount(12);
                for (var i = 0; i < count; i++)
                {
                    var key = (PropertyInt64)reader.ReadUInt32();
                    int64s[key] = reader.ReadInt64();
                }
            }

            if ((flags & BoolProperties) != 0)
            {
                var count = reader.ReadTableCount(8);
                for (var i = 0; i < count; i++)
                {
                    var key = (PropertyBool)reader.ReadUInt32();
                    bools[key] = reader.ReadUInt32() != 0;
                }
            }

            if ((flags & FloatProperties) != 0)
            {
                var count = reader.ReadTableCount(12);
                for (var i = 0; i < count; i++)
                {
                    var key = (PropertyFloat)reader.ReadUInt32();
                    floats[key] = reader.ReadDouble();
                }
            }

            if ((flags & StringProperties) != 0)
            {
                var count = reader.ReadTableCount(8);
                for (var i = 0; i < count; i++)
                {
                    var key = (PropertyString)reader.ReadUInt32();
                    strings[key] = reader.ReadString16();
                }
            }

            if ((flags & DataIdProperties) != 0)
            {
                var count = reader.ReadTableCount(8);
                for (var i = 0; i < count; i++)
                {
                    var key = (PropertyDataId)reader.ReadUInt32();
                    dataIds[key] = reader.ReadUInt32();
                }
            }

            if ((flags & InstanceIdProperties) != 0)
            {
                var count = reader.ReadTableCount(8);
                for (var i = 0; i < count; i++)
                {
                    var key = (PropertyInstanceId)reader.ReadUInt32();
                    instanceIds[key] = reader.ReadUInt32();
                }
            }

            if ((flags & PositionProperties) != 0)
            {
                var count = reader.ReadTableCount(36);
                for (var i = 0; i < count; i++)
                {
                    var key = (PositionType)reader.ReadUInt32();
                    positions[key] = WorldPosition.Read(ref reader);
                }
            }

            Ints = ints;
            Int64s = int64s;
            Bools = bools;
            Floats = floats;
            Strings = strings;
            DataIds = dataIds;
            InstanceIds = instanceIds;
            Positions = positions;
        }

        /// <summary>
        /// retail: CACQualities::UnPack
        /// </summary>
        private void ReadCharacter(ref MessageReader reader)
        {
            var flags = reader.ReadUInt32();
            HasHealth = reader.ReadUInt32() != 0;

            if ((flags & ~(AttributesPart | SkillsPart | SpellsPart | EnchantmentsPart)) != 0)
                reader.Fail();

            if ((flags & AttributesPart) != 0)
                ReadAttributes(ref reader);

            var skills = new Dictionary<Skill, SkillState>();
            if ((flags & SkillsPart) != 0)
            {
                var count = reader.ReadTableCount(32);
                for (var i = 0; i < count; i++)
                {
                    var key = (Skill)reader.ReadUInt32();
                    skills[key] = SkillState.Read(ref reader);
                }
            }

            var spells = new Dictionary<uint, float>();
            if ((flags & SpellsPart) != 0)
            {
                var count = reader.ReadTableCount(8);
                for (var i = 0; i < count; i++)
                {
                    var key = reader.ReadUInt32();
                    spells[key] = ReadSpellLikelihood(ref reader);
                }
            }

            if ((flags & EnchantmentsPart) != 0)
                Enchantments = EnchantmentRegistry.Read(ref reader);

            Skills = skills;
            Spells = spells;
        }

        /// <summary>
        /// retail: AttributeCache::UnPack
        /// </summary>
        private void ReadAttributes(ref MessageReader reader)
        {
            var sent = (AttributeCache)reader.ReadUInt32();

            if ((sent & AttributeCache.Strength) != 0)
                Strength = AttributeState.Read(ref reader);

            if ((sent & AttributeCache.Endurance) != 0)
                Endurance = AttributeState.Read(ref reader);

            if ((sent & AttributeCache.Quickness) != 0)
                Quickness = AttributeState.Read(ref reader);

            if ((sent & AttributeCache.Coordination) != 0)
                Coordination = AttributeState.Read(ref reader);

            if ((sent & AttributeCache.Focus) != 0)
                Focus = AttributeState.Read(ref reader);

            if ((sent & AttributeCache.Self) != 0)
                Self = AttributeState.Read(ref reader);

            if ((sent & AttributeCache.Health) != 0)
                Health = VitalState.Read(ref reader);

            if ((sent & AttributeCache.Stamina) != 0)
                Stamina = VitalState.Read(ref reader);

            if ((sent & AttributeCache.Mana) != 0)
                Mana = VitalState.Read(ref reader);
        }

        /// <summary>
        /// A likelihood is sent with 2 added to it.
        /// A value under 2 is an older layout: 8 more bytes, the last 4 of them the likelihood.
        /// retail: SpellBookPage::UnPack
        /// </summary>
        private static float ReadSpellLikelihood(ref MessageReader reader)
        {
            var value = reader.ReadSingle();
            if (value >= 2.0f)
                return value - 2.0f;

            reader.Skip(4);
            return reader.ReadSingle();
        }
    }
}
