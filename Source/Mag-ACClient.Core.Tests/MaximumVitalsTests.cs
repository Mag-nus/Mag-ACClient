using System;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;

using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// The most health the character can have, by the retail client's sum. The formulas come from the dat files.
    /// </summary>
    [TestClass]
    public class MaximumVitalsTests
    {
        private const uint Player = 0x50000001;
        private const uint PrivateUpdateInt = (uint)GameMessageOpcode.PrivateUpdatePropertyInt;

        private readonly CharacterState character = new CharacterState(enchantable: () => DatFiles.Physics.Enchantable);
        private MaximumVitals vitals;
        private uint stamp = 1;

        [TestInitialize]
        public void EnterWorld()
        {
            if (DatFiles.Physics == null)
                Assert.Inconclusive("The dat files weren't found.");

            vitals = new MaximumVitals(character, DatFiles.Physics.Data.PortalDat.SecondaryAttributeTable);
            character.Reset(Player);
        }

        [TestMethod]
        public void Health_ComesFromEnduranceAndWhatWasRaised()
        {
            Assert.IsNull(vitals.Health, "it hasn't been described");

            // An endurance of 100, half of which counts, and 30 raised.
            Describe();
            Assert.AreEqual(80u, vitals.Health);

            // What is worn can add to it.
            character.Process(Message(TestMessages.PrivateUpdate(PrivateUpdateInt, 1, (uint)PropertyInt.GearMaxHealth, writer => writer.Write(5))));
            Assert.AreEqual(85u, vitals.Health);

            // And so does each enlightenment, by 2.
            character.Process(Message(TestMessages.PrivateUpdate(PrivateUpdateInt, 1, (uint)PropertyInt.Enlightenment, writer => writer.Write(3))));
            Assert.AreEqual(91u, vitals.Health);

            Assert.IsNull(vitals.Mana, "nothing said what mana it has");
            Assert.IsNull(new MaximumVitals(character, null).Health, "there are no dat files");
        }

        [TestMethod]
        public void Enchantments_CountOnTheAttributeAndOnTheVital()
        {
            Describe();

            // 21 more endurance is 121, and half of that is rounded up: 61 and 30.
            Enchant(1, EnchantmentTypeFlags.Attribute | EnchantmentTypeFlags.Additive, (uint)PropertyAttribute.Endurance, 21);
            Assert.AreEqual(91u, vitals.Health);

            // One for another attribute, and one for the vital's present value and not the most of it, are nothing to it.
            Enchant(2, EnchantmentTypeFlags.Attribute | EnchantmentTypeFlags.Additive, (uint)PropertyAttribute.Strength, 50);
            Enchant(3, EnchantmentTypeFlags.SecondAtt | EnchantmentTypeFlags.Additive, (uint)PropertyAttribute2nd.Health, 50);
            Assert.AreEqual(91u, vitals.Health);

            // What scales it comes before what adds to it: 91 * 1.1 + 10.
            Enchant(4, EnchantmentTypeFlags.SecondAtt | EnchantmentTypeFlags.Additive, (uint)PropertyAttribute2nd.MaxHealth, 10);
            Enchant(5, EnchantmentTypeFlags.SecondAtt | EnchantmentTypeFlags.Multiplicative, (uint)PropertyAttribute2nd.MaxHealth, 1.1f);
            Assert.AreEqual(110u, vitals.Health);

            // Vitae comes first of all: 91 * 0.9 * 1.1 + 10.
            Enchant(6, EnchantmentTypeFlags.Vitae | EnchantmentTypeFlags.Multiplicative, 0, 0.9f);
            Assert.AreEqual(100u, vitals.Health);

            // It never goes under 5.
            Enchant(7, EnchantmentTypeFlags.SecondAtt | EnchantmentTypeFlags.Additive, (uint)PropertyAttribute2nd.MaxHealth, -500);
            Assert.AreEqual(5u, vitals.Health);
        }

        private void Describe()
        {
            character.Process(Message(TestMessages.PlayerDescriptionWithValues(Player, level: 1, strength: 10, health: 60, maxHealthRanks: 30)));
        }

        /// <summary>
        /// An enchantment of a kind of its own.
        /// </summary>
        private void Enchant(ushort id, EnchantmentTypeFlags type, uint key, float value)
        {
            character.Process(Message(TestMessages.CharacterEvent(Player, ++stamp, GameEventType.MagicUpdateEnchantment,
                writer => TestMessages.WriteEnchantment(writer, id, 1, type, value: value, category: id, key: key))));
        }

        private static InboundMessage Message(byte[] data)
        {
            return new InboundMessage(GameMessageGroup.UIQueue, data);
        }

        [TestMethod]
        public void WhatThereIsOfAVital_IsKeptToTheMost()
        {
            character.MaximumVitals = vitals;
            Describe();

            character.Process(Message(TestMessages.PrivateUpdate((uint)GameMessageOpcode.PrivateUpdateAttribute2ndLevel, 1, (uint)PropertyAttribute2nd.Health,
                writer => writer.Write(450))));

            Assert.AreEqual(80u, character.Health?.Current);
        }
    }
}
