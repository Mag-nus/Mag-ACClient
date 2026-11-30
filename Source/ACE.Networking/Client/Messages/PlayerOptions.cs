using System;
using System.Collections.Generic;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// A character's settings and the layout of its interface, which the server keeps for the client.
    /// retail: PlayerModule
    /// </summary>
    public sealed class PlayerOptions
    {
        /// <summary>
        /// retail: what PlayerModule::UnPack uses when the server sends none.
        /// </summary>
        private const uint DefaultSpellbookFilters = 0x3FFF;

        private const CharacterOptions2 DefaultOptions2 = (CharacterOptions2)0x948700;

        /// <summary>
        /// The string among the extra settings that holds the format of chat timestamps.
        /// </summary>
        private const uint TimestampFormatString = 1;

        private PlayerOptions()
        {
        }

        public CharacterOptions1 Options1 { get; private set; }

        public CharacterOptions2 Options2 { get; private set; } = DefaultOptions2;

        public IReadOnlyList<Shortcut> Shortcuts { get; private set; } = Array.Empty<Shortcut>();

        /// <summary>
        /// The spells on each tab of the spell bar: the spell in the low 16 bits and its layer in the high 16.
        /// A server sends 1, 5, 7 or 8 tabs.
        /// </summary>
        public IReadOnlyList<IReadOnlyList<uint>> SpellBars { get; private set; }

        /// <summary>
        /// How many of each spell component the character wants to carry, by the component's weenie class ID.
        /// </summary>
        public IReadOnlyDictionary<uint, int> DesiredComponents { get; private set; }

        public uint SpellbookFilters { get; private set; } = DefaultSpellbookFilters;

        /// <summary>
        /// Null if the server sent none.
        /// </summary>
        public string TimestampFormat { get; private set; }

        /// <summary>
        /// The positions of the retail client's windows, in the format of the client's own archives, or empty.
        /// </summary>
        public ReadOnlyMemory<byte> GameplayOptions { get; private set; }

        /// <summary>
        /// The order of the values is the retail client's, and isn't the order of the flags.
        /// retail: PlayerModule::UnPack
        /// </summary>
        internal static PlayerOptions Read(ref MessageReader reader, ReadOnlySpan<byte> message)
        {
            var flags = (CharacterOptionDataFlag)reader.ReadUInt32();
            var options = new PlayerOptions { Options1 = (CharacterOptions1)reader.ReadUInt32() };

            if ((flags & CharacterOptionDataFlag.Shortcut) != 0)
            {
                var shortcuts = new Shortcut[reader.ReadCount(12)];
                for (var i = 0; i < shortcuts.Length; i++)
                {
                    var index = reader.ReadUInt32();
                    var objectId = reader.ReadUInt32();
                    shortcuts[i] = new Shortcut(index, objectId, reader.ReadUInt32());
                }

                options.Shortcuts = shortcuts;
            }

            // The first tab is always sent, and the flags say how many follow it.
            var spellBars = 1;
            if ((flags & CharacterOptionDataFlag.MultiSpellList) != 0)
                spellBars = 5;
            else if ((flags & CharacterOptionDataFlag.ExtendedMultiSpellLists) != 0)
                spellBars = 7;
            else if ((flags & CharacterOptionDataFlag.SpellLists8) != 0)
                spellBars = 8;

            var bars = new IReadOnlyList<uint>[spellBars];
            for (var i = 0; i < bars.Length; i++)
            {
                var spells = new uint[reader.ReadCount(4)];
                for (var j = 0; j < spells.Length; j++)
                    spells[j] = reader.ReadUInt32();

                bars[i] = spells;
            }

            options.SpellBars = bars;

            var desiredComponents = new Dictionary<uint, int>();
            if ((flags & CharacterOptionDataFlag.DesiredComps) != 0)
            {
                var count = reader.ReadTableCount(8);
                for (var i = 0; i < count; i++)
                {
                    var classId = reader.ReadUInt32();
                    desiredComponents[classId] = reader.ReadInt32();
                }
            }

            options.DesiredComponents = desiredComponents;

            if ((flags & CharacterOptionDataFlag.SpellbookFilters) != 0)
                options.SpellbookFilters = reader.ReadUInt32();

            if ((flags & CharacterOptionDataFlag.CharacterOptions2) != 0)
                options.Options2 = (CharacterOptions2)reader.ReadUInt32();

            if ((flags & CharacterOptionDataFlag.TimestampFormat) != 0)
                options.TimestampFormat = reader.ReadString16();

            if ((flags & CharacterOptionDataFlag.GenericQualitiesData) != 0)
                ReadExtraSettings(ref reader, options);

            if ((flags & CharacterOptionDataFlag.GameplayOptions) != 0)
            {
                var start = reader.Position;
                GameplayOptionsReader.Skip(ref reader);

                if (!reader.Failed)
                    options.GameplayOptions = message.Slice(start, reader.Position - start).ToArray();
            }

            reader.Align();
            return options;
        }

        /// <summary>
        /// Reads four tables of settings by number.
        /// The retail client uses one of them: the string that holds the timestamp format.
        /// retail: GenericQualitiesData::UnPack
        /// </summary>
        private static void ReadExtraSettings(ref MessageReader reader, PlayerOptions options)
        {
            var flags = reader.ReadUInt32();

            // Integers, then booleans.
            for (var table = 0; table < 2; table++)
            {
                if ((flags & (1u << table)) != 0)
                    reader.Skip(reader.ReadTableCount(8) * 8);
            }

            // Floating-point numbers.
            if ((flags & 0x4) != 0)
                reader.Skip(reader.ReadTableCount(12) * 12);

            if ((flags & 0x8) == 0)
                return;

            var count = reader.ReadTableCount(6);
            for (var i = 0; i < count; i++)
            {
                var key = reader.ReadUInt32();
                var value = reader.ReadString16();

                if (key == TimestampFormatString)
                    options.TimestampFormat = value;
            }
        }
    }
}
