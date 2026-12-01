using System;
using System.Collections.Generic;

using ACE.Networking.Common.GameEvent;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// A change to the spells the character knows, or to the enchantments acting on it.
    /// Ten game events say it.
    /// retail: the CM_Magic::DispatchUI functions
    /// </summary>
    public sealed class MagicUpdate
    {
        // An enchantment is at least this long.
        private const int SmallestEnchantment = 60;

        private MagicUpdate()
        {
        }

        public MagicUpdateKind Kind { get; private set; }

        public uint SpellId { get; private set; }

        public IReadOnlyList<Enchantment> Enchantments { get; private set; } = Array.Empty<Enchantment>();

        /// <summary>
        /// Each names an enchantment by its spell, in the low 16 bits, and its layer, in the high 16.
        /// </summary>
        public IReadOnlyList<uint> EnchantmentIds { get; private set; } = Array.Empty<uint>();

        /// <summary>
        /// Whether a game event of this type is one of the ten.
        /// </summary>
        public static bool IsMagicUpdate(GameEventType type)
        {
            switch (type)
            {
                case GameEventType.MagicUpdateSpell:
                case GameEventType.MagicRemoveSpell:
                case GameEventType.MagicUpdateEnchantment:
                case GameEventType.MagicUpdateMultipleEnchantments:
                case GameEventType.MagicRemoveEnchantment:
                case GameEventType.MagicRemoveMultipleEnchantments:
                case GameEventType.MagicDispelEnchantment:
                case GameEventType.MagicDispelMultipleEnchantments:
                case GameEventType.MagicPurgeEnchantments:
                case GameEventType.MagicPurgeBadEnchantments:
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, and the change.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out MagicUpdate update)
        {
            return TryParse(message, out update, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out MagicUpdate update, out int length)
        {
            var reader = new MessageReader(message);
            reader.Skip(12);

            var type = (GameEventType)reader.ReadUInt32();
            reader = GameEventReader.Open(message, type);

            update = new MagicUpdate();

            switch (type)
            {
                case GameEventType.MagicUpdateSpell:
                    update.Kind = MagicUpdateKind.SpellAdded;
                    update.SpellId = reader.ReadUInt32();
                    break;

                case GameEventType.MagicRemoveSpell:
                    update.Kind = MagicUpdateKind.SpellRemoved;
                    update.SpellId = reader.ReadUInt32();
                    break;

                case GameEventType.MagicUpdateEnchantment:
                    update.Kind = MagicUpdateKind.EnchantmentsUpdated;
                    update.Enchantments = new[] { Enchantment.Read(ref reader) };
                    break;

                case GameEventType.MagicUpdateMultipleEnchantments:
                    update.Kind = MagicUpdateKind.EnchantmentsUpdated;

                    var enchantments = new Enchantment[reader.ReadCount(SmallestEnchantment)];
                    for (var i = 0; i < enchantments.Length; i++)
                        enchantments[i] = Enchantment.Read(ref reader);

                    update.Enchantments = enchantments;
                    break;

                case GameEventType.MagicRemoveEnchantment:
                    update.Kind = MagicUpdateKind.EnchantmentsRemoved;
                    update.EnchantmentIds = new[] { reader.ReadUInt32() };
                    break;

                case GameEventType.MagicDispelEnchantment:
                    update.Kind = MagicUpdateKind.EnchantmentsDispelled;
                    update.EnchantmentIds = new[] { reader.ReadUInt32() };
                    break;

                case GameEventType.MagicRemoveMultipleEnchantments:
                    update.Kind = MagicUpdateKind.EnchantmentsRemoved;
                    update.EnchantmentIds = ReadIds(ref reader);
                    break;

                case GameEventType.MagicDispelMultipleEnchantments:
                    update.Kind = MagicUpdateKind.EnchantmentsDispelled;
                    update.EnchantmentIds = ReadIds(ref reader);
                    break;

                case GameEventType.MagicPurgeEnchantments:
                    update.Kind = MagicUpdateKind.EnchantmentsPurged;
                    break;

                case GameEventType.MagicPurgeBadEnchantments:
                    update.Kind = MagicUpdateKind.BadEnchantmentsPurged;
                    break;

                default:
                    reader.Fail();
                    break;
            }

            length = reader.Position;
            if (reader.Failed)
                update = null;

            return !reader.Failed;
        }

        private static uint[] ReadIds(ref MessageReader reader)
        {
            var ids = new uint[reader.ReadCount(4)];
            for (var i = 0; i < ids.Length; i++)
                ids[i] = reader.ReadUInt32();

            return ids;
        }
    }
}
