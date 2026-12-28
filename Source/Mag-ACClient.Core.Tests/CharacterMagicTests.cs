using System;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// The spells the character knows and the enchantments on it: from its description, then from the server's events, by the retail client's rules.
    /// </summary>
    [TestClass]
    public class CharacterMagicTests
    {
        private const uint Player = 0x50000001;

        private const EnchantmentTypeFlags Multiplicative = EnchantmentTypeFlags.Multiplicative;
        private const EnchantmentTypeFlags Additive = EnchantmentTypeFlags.Additive;
        private const EnchantmentTypeFlags Cooldown = EnchantmentTypeFlags.Cooldown;
        private const EnchantmentTypeFlags Vitae = EnchantmentTypeFlags.Vitae;
        private const EnchantmentTypeFlags Beneficial = EnchantmentTypeFlags.Beneficial;

        private readonly ManualTimeProvider clock = new ManualTimeProvider();
        private CharacterState character;
        private uint stamp = 1;

        [TestInitialize]
        public void EnterWorld()
        {
            character = new CharacterState(clock);
            character.Reset(Player);
        }

        [TestMethod]
        public void TheTimeLeft_RunsDownFromTheServersStart()
        {
            clock.Advance(100);
            Describe();

            Assert.AreEqual(1800, Left(100), 0.001);
            clock.Advance(300);
            Assert.AreEqual(1500, Left(100), 0.001);

            // One that began a while ago, as the server has it in the description of a character that comes back.
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 100, 1, Multiplicative | Beneficial, start: -600));
            Assert.AreEqual(1200, Left(100), 0.001);

            // It stays until the server says it has ended, with nothing left.
            clock.Advance(1205);
            Assert.AreEqual(0, Left(100));

            // One that worn items give doesn't end.
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 300, 1, Additive, duration: -1));
            Assert.IsNull(character.GetTimeLeft(character.GetEnchantments().Single(one => one.SpellId == 300)));
        }

        [TestMethod]
        public void OnlyTheStrongestOfAKind_IsInEffect()
        {
            Describe();
            Assert.AreEqual(1, character.GetEnchantmentsInEffect().Length, "both are of one kind, and the cooldown doesn't count");

            // Of two as strong the later counts, by when each began and not by where it is in the list.
            Send(GameEventType.MagicPurgeEnchantments);
            clock.Advance(10);
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 101, 1, Additive, category: 5));
            clock.Advance(10);
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 102, 1, Additive, category: 5));
            CollectionAssert.AreEqual(new ushort[] { 102 }, InEffect());

            // A weaker one changes nothing, one of another kind joins it, and a stronger one takes its place.
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 103, 1, Additive, power: 50, category: 5));
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 104, 1, Additive, category: 6));
            CollectionAssert.AreEquivalent(new ushort[] { 102, 104 }, InEffect());

            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 105, 1, Multiplicative, power: 150, category: 5));
            CollectionAssert.AreEquivalent(new ushort[] { 105, 104 }, InEffect());
        }

        [TestMethod]
        public void TheDescription_GivesTheFirstSpellsAndEnchantments()
        {
            Assert.AreEqual(0, character.GetSpells().Length);
            Assert.AreEqual(0, character.GetEnchantments().Length);

            Describe();

            CollectionAssert.AreEquivalent(new uint[] { 1, 2 }, character.GetSpells());
            Assert.IsTrue(character.KnowsSpell(2));
            Assert.IsFalse(character.KnowsSpell(3));
            CollectionAssert.AreEqual(new uint[] { 0x00010064, 0x000100C8, 0x00018001 }, Ids());
            Assert.IsNull(character.Vitae);
        }

        [TestMethod]
        public void Enchantments_ChangeOnlyThePropertiesTheDatFilesList()
        {
            var filter = new QualityFilter();
            character = new CharacterState(clock, () => filter);
            character.Reset(Player);
            Describe();

            const int coins = 1001;
            character.Process(new InboundMessage(GameMessageGroup.UIQueue, TestMessages.PrivateUpdate((uint)GameMessageOpcode.PrivateUpdatePropertyInt, 1,
                (uint)PropertyInt.CoinValue, writer => writer.Write(coins))));
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 500, 1, EnchantmentTypeFlags.Int | Additive,
                value: 10, category: 500, key: (uint)PropertyInt.CoinValue));
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 501, 1, EnchantmentTypeFlags.Int | Multiplicative,
                value: 1.5f, category: 501, key: (uint)PropertyInt.CoinValue));
            Assert.AreEqual(coins, character.GetInt(PropertyInt.CoinValue));

            // What scales it comes before what adds to it, and vitae is nothing to a property.
            filter.IntStatFilter.Add((uint)PropertyInt.CoinValue);
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 666, 0, Multiplicative | Vitae, duration: -1, value: 0.5f));
            Assert.AreEqual(1512, character.GetInt(PropertyInt.CoinValue));
            Assert.AreEqual(coins, character.GetInt(PropertyInt.CoinValue, isRaw: true));

            // It never goes under 0.
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 500, 1, EnchantmentTypeFlags.Int | Additive,
                value: -1e6f, category: 500, key: (uint)PropertyInt.CoinValue));
            Assert.AreEqual(0, character.GetInt(PropertyInt.CoinValue));
        }

        [TestMethod]
        public void SpellEvents_ChangeTheSpellbook()
        {
            Describe();
            var before = character.Version;

            Send(GameEventType.MagicUpdateSpell, writer => writer.Write(3u));
            Send(GameEventType.MagicRemoveSpell, writer => writer.Write(1u));

            CollectionAssert.AreEquivalent(new uint[] { 2, 3 }, character.GetSpells());
            Assert.IsTrue(character.Version > before);
        }

        [TestMethod]
        public void AnEnchantment_StartsOrReplacesTheOneItMatches()
        {
            Describe();

            // The same spell and layer: in place of the one that was there.
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 100, 1, Multiplicative | Beneficial, value: 25));
            CollectionAssert.AreEqual(new uint[] { 0x00010064, 0x000100C8, 0x00018001 }, Ids());
            Assert.AreEqual(25f, character.GetEnchantments()[0].StatModValue);

            // Another layer of it, in its place too, and two more at once.
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 100, 2, Multiplicative | Beneficial));
            Send(GameEventType.MagicUpdateMultipleEnchantments, writer =>
            {
                writer.Write(2u);
                TestMessages.WriteEnchantment(writer, 300, 1, Additive);
                TestMessages.WriteEnchantment(writer, 0x8002, 1, Cooldown);
            });

            // Those that scale a value, those that add to one, then the cooldowns, of each kind the newest first.
            CollectionAssert.AreEqual(new uint[] { 0x00020064, 0x0001012C, 0x000100C8, 0x00018002, 0x00018001 }, Ids());

            // Those without an end, which worn items give, stay side by side.
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 100, 3, Multiplicative | Beneficial, duration: -1));
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 100, 4, Multiplicative | Beneficial, duration: -1));
            CollectionAssert.AreEqual(new uint[] { 0x00040064, 0x00030064, 0x00020064 }, Ids().Take(3).ToArray());

            // One that is neither kind, and one that is both, are dropped, as the retail client drops them.
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 400, 1, Beneficial));
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 401, 1, Multiplicative | Additive));
            Assert.AreEqual(7, character.GetEnchantments().Length);
        }

        [TestMethod]
        public void Vitae_HasItsOwnPlace()
        {
            Describe();

            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 666, 0, Multiplicative | Vitae, duration: -1, value: 0.95f));
            Assert.AreEqual(0.95f, character.Vitae.Value.StatModValue);
            Assert.AreEqual(4, character.GetEnchantments().Length);

            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 666, 0, Multiplicative | Vitae, duration: -1, value: 0.90f));
            Assert.AreEqual(0.90f, character.Vitae.Value.StatModValue);
            Assert.AreEqual(4, character.GetEnchantments().Length);

            // A purge leaves it, and its removal takes it.
            Send(GameEventType.MagicPurgeEnchantments);
            Assert.IsNotNull(character.Vitae);

            Send(GameEventType.MagicRemoveEnchantment, writer => writer.Write(666u));
            Assert.IsNull(character.Vitae);
        }

        [TestMethod]
        public void Enchantments_EndWhenTheServerSaysSo()
        {
            Describe();

            Send(GameEventType.MagicRemoveEnchantment, writer => writer.Write(0x00010064u));
            CollectionAssert.AreEqual(new uint[] { 0x000100C8, 0x00018001 }, Ids());

            // One that isn't there, among two.
            Send(GameEventType.MagicDispelMultipleEnchantments, writer =>
            {
                writer.Write(2u);
                writer.Write(0x00050064u);
                writer.Write(0x00018001u);
            });
            CollectionAssert.AreEqual(new uint[] { 0x000100C8 }, Ids());

            Send(GameEventType.MagicDispelEnchantment, writer => writer.Write(0x000100C8u));
            Send(GameEventType.MagicRemoveMultipleEnchantments, writer => writer.Write(0u));
            Assert.AreEqual(0, character.GetEnchantments().Length);
        }

        [TestMethod]
        public void APurge_LeavesWhatIsPermanent()
        {
            Describe();
            Send(GameEventType.MagicUpdateMultipleEnchantments, writer =>
            {
                writer.Write(3u);
                TestMessages.WriteEnchantment(writer, 500, 1, Additive, duration: -1);
                TestMessages.WriteEnchantment(writer, 501, 1, Additive | Beneficial);
                TestMessages.WriteEnchantment(writer, 502, 1, Multiplicative);
            });

            // Only the harmful ones that end: the description's second, and the last of these.
            Send(GameEventType.MagicPurgeBadEnchantments);
            CollectionAssert.AreEqual(new uint[] { 0x00010064, 0x000101F5, 0x000101F4, 0x00018001 }, Ids());

            // Everything that ends, but for the cooldowns.
            Send(GameEventType.MagicPurgeEnchantments);
            CollectionAssert.AreEqual(new uint[] { 0x000101F4, 0x00018001 }, Ids());
        }

        [TestMethod]
        public void BeforeTheDescription_EventsDoNothing_AndANewSessionStartsOver()
        {
            Send(GameEventType.MagicUpdateSpell, writer => writer.Write(3u));
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 100, 1, Multiplicative));
            Assert.AreEqual(0, character.GetSpells().Length);
            Assert.AreEqual(0, character.GetEnchantments().Length);

            Describe();
            Send(GameEventType.MagicUpdateEnchantment, writer => TestMessages.WriteEnchantment(writer, 666, 0, Multiplicative | Vitae, duration: -1));

            character.Reset(Player);
            Assert.AreEqual(0, character.GetSpells().Length);
            Assert.AreEqual(0, character.GetEnchantments().Length);
            Assert.IsNull(character.Vitae);
        }

        /// <summary>
        /// Two spells, and three enchantments: a helpful one that scales a value, a harmful one that adds to one, and a cooldown.
        /// </summary>
        private void Describe()
        {
            character.Process(Event(TestMessages.PlayerDescriptionWithMagic(Player, new uint[] { 1, 2 }, writer =>
            {
                writer.Write((uint)(EnchantmentMask.Multiplicative | EnchantmentMask.Additive | EnchantmentMask.Cooldown));

                writer.Write(1u);
                TestMessages.WriteEnchantment(writer, 100, 1, Multiplicative | Beneficial);

                writer.Write(1u);
                TestMessages.WriteEnchantment(writer, 200, 1, Additive);

                writer.Write(1u);
                TestMessages.WriteEnchantment(writer, 0x8001, 1, Cooldown);
            })));
        }

        private void Send(GameEventType type, Action<BinaryWriter> write = null)
        {
            character.Process(Event(TestMessages.CharacterEvent(Player, ++stamp, type, write)));
        }

        private double Left(ushort spellId)
        {
            return character.GetTimeLeft(character.GetEnchantments().Single(one => one.SpellId == spellId)).Value;
        }

        private ushort[] InEffect()
        {
            return character.GetEnchantmentsInEffect().Select(one => one.SpellId).ToArray();
        }

        private uint[] Ids()
        {
            return character.GetEnchantments().Select(enchantment => enchantment.SpellId | ((uint)enchantment.Layer << 16)).ToArray();
        }

        private static InboundMessage Event(byte[] data)
        {
            return new InboundMessage(GameMessageGroup.UIQueue, data);
        }
    }
}
