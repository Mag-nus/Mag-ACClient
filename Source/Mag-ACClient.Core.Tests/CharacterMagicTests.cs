using System;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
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

        private readonly CharacterState character = new CharacterState();
        private uint stamp = 1;

        [TestInitialize]
        public void EnterWorld()
        {
            character.Reset(Player);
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
