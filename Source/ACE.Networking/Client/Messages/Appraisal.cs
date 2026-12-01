using System;
using System.Collections.Generic;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.GameEvent;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// What the server tells about an object the character has examined.
    /// How much it tells depends on how well the character's appraisal went.
    /// retail: AppraisalProfile
    /// </summary>
    public sealed class Appraisal
    {
        private static readonly IReadOnlyList<uint> noArmorLevels = Array.Empty<uint>();

        private Appraisal()
        {
        }

        public uint ObjectId { get; private set; }

        /// <summary>
        /// Which parts the appraisal has.
        /// </summary>
        public IdentifyResponseFlags Flags { get; private set; }

        /// <summary>
        /// Whether the character's appraisal succeeded.
        /// A failed one still tells the little that anyone can see.
        /// </summary>
        public bool Succeeded { get; private set; }

        public IReadOnlyDictionary<PropertyInt, int> Ints { get; private set; }

        public IReadOnlyDictionary<PropertyInt64, long> Int64s { get; private set; }

        public IReadOnlyDictionary<PropertyBool, bool> Bools { get; private set; }

        public IReadOnlyDictionary<PropertyFloat, double> Floats { get; private set; }

        public IReadOnlyDictionary<PropertyString, string> Strings { get; private set; }

        public IReadOnlyDictionary<PropertyDataId, uint> DataIds { get; private set; }

        /// <summary>
        /// The spells on the object.
        /// The top bit of each marks a spell that an enchantment on the object gives it.
        /// </summary>
        public IReadOnlyList<uint> Spells { get; private set; } = Array.Empty<uint>();

        public AppraisedArmor? Armor { get; private set; }

        public AppraisedCreature? Creature { get; private set; }

        public AppraisedWeapon? Weapon { get; private set; }

        public AppraisedHook? Hook { get; private set; }

        /// <summary>
        /// Which of the object's armor, weapon and resistance numbers enchantments have raised or lowered.
        /// </summary>
        public uint ArmorEnchantments { get; private set; }

        public uint WeaponEnchantments { get; private set; }

        public uint ResistanceEnchantments { get; private set; }

        /// <summary>
        /// A piece of armor's level on each of nine parts of the body, head to foot, or empty.
        /// </summary>
        public IReadOnlyList<uint> ArmorLevels { get; private set; } = noArmorLevels;

        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, and the appraisal.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out Appraisal appraisal)
        {
            return TryParse(message, out appraisal, out _);
        }

        /// <summary>
        /// The parts come in the retail client's order, which isn't the order of their flags.
        /// retail: AppraisalProfile::UnPack
        /// </summary>
        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out Appraisal appraisal, out int length)
        {
            var reader = GameEventReader.Open(message, GameEventType.IdentifyObjectResponse);

            appraisal = new Appraisal { ObjectId = reader.ReadUInt32() };

            var flags = (IdentifyResponseFlags)reader.ReadUInt32();
            appraisal.Flags = flags;
            appraisal.Succeeded = reader.ReadUInt32() != 0;

            var ints = new Dictionary<PropertyInt, int>();
            var int64s = new Dictionary<PropertyInt64, long>();
            var bools = new Dictionary<PropertyBool, bool>();
            var floats = new Dictionary<PropertyFloat, double>();
            var strings = new Dictionary<PropertyString, string>();
            var dataIds = new Dictionary<PropertyDataId, uint>();

            if ((flags & IdentifyResponseFlags.IntStatsTable) != 0)
            {
                for (var count = reader.ReadTableCount(8); count > 0; count--)
                {
                    var key = (PropertyInt)reader.ReadUInt32();
                    ints[key] = reader.ReadInt32();
                }
            }

            if ((flags & IdentifyResponseFlags.Int64StatsTable) != 0)
            {
                for (var count = reader.ReadTableCount(12); count > 0; count--)
                {
                    var key = (PropertyInt64)reader.ReadUInt32();
                    int64s[key] = reader.ReadInt64();
                }
            }

            if ((flags & IdentifyResponseFlags.BoolStatsTable) != 0)
            {
                for (var count = reader.ReadTableCount(8); count > 0; count--)
                {
                    var key = (PropertyBool)reader.ReadUInt32();
                    bools[key] = reader.ReadUInt32() != 0;
                }
            }

            if ((flags & IdentifyResponseFlags.FloatStatsTable) != 0)
            {
                for (var count = reader.ReadTableCount(12); count > 0; count--)
                {
                    var key = (PropertyFloat)reader.ReadUInt32();
                    floats[key] = reader.ReadDouble();
                }
            }

            if ((flags & IdentifyResponseFlags.StringStatsTable) != 0)
            {
                for (var count = reader.ReadTableCount(8); count > 0; count--)
                {
                    var key = (PropertyString)reader.ReadUInt32();
                    strings[key] = reader.ReadString16();
                }
            }

            if ((flags & IdentifyResponseFlags.DidStatsTable) != 0)
            {
                for (var count = reader.ReadTableCount(8); count > 0; count--)
                {
                    var key = (PropertyDataId)reader.ReadUInt32();
                    dataIds[key] = reader.ReadUInt32();
                }
            }

            appraisal.Ints = ints;
            appraisal.Int64s = int64s;
            appraisal.Bools = bools;
            appraisal.Floats = floats;
            appraisal.Strings = strings;
            appraisal.DataIds = dataIds;

            if ((flags & IdentifyResponseFlags.SpellBook) != 0)
            {
                var spells = new uint[reader.ReadCount(4)];
                for (var i = 0; i < spells.Length; i++)
                    spells[i] = reader.ReadUInt32();

                appraisal.Spells = spells;
            }

            if ((flags & IdentifyResponseFlags.ArmorProfile) != 0)
                appraisal.Armor = AppraisedArmor.Read(ref reader);

            if ((flags & IdentifyResponseFlags.CreatureProfile) != 0)
                appraisal.Creature = AppraisedCreature.Read(ref reader);

            if ((flags & IdentifyResponseFlags.WeaponProfile) != 0)
                appraisal.Weapon = AppraisedWeapon.Read(ref reader);

            if ((flags & IdentifyResponseFlags.HookProfile) != 0)
                appraisal.Hook = AppraisedHook.Read(ref reader);

            if ((flags & IdentifyResponseFlags.ArmorEnchantmentBitfield) != 0)
                appraisal.ArmorEnchantments = reader.ReadUInt32();

            if ((flags & IdentifyResponseFlags.WeaponEnchantmentBitfield) != 0)
                appraisal.WeaponEnchantments = reader.ReadUInt32();

            if ((flags & IdentifyResponseFlags.ResistEnchantmentBitfield) != 0)
                appraisal.ResistanceEnchantments = reader.ReadUInt32();

            if ((flags & IdentifyResponseFlags.ArmorLevels) != 0)
            {
                var levels = new uint[9];
                for (var i = 0; i < levels.Length; i++)
                    levels[i] = reader.ReadUInt32();

                appraisal.ArmorLevels = levels;
            }

            length = reader.Position;
            if (reader.Failed)
                appraisal = null;

            return !reader.Failed;
        }
    }
}
