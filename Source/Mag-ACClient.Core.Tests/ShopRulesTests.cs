using System;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// A vendor's prices and what it buys, by the retail client's rules.
    /// <see cref="RetailShopTests"/> has them against what retail servers charged and paid.
    /// </summary>
    [TestClass]
    public class ShopRulesTests
    {
        private static readonly VendorProfile vendor = new VendorProfile(ItemType.Gem | ItemType.PromissoryNote, MinValue: 10, MaxValue: 1000, DealsMagic: true,
            BuyPrice: 0.75f, SellPrice: 1.05f, 0, 0, string.Empty);

        [TestMethod]
        [DataRow(1u, 1, 1L, DisplayName = "A tenth over is dropped")]
        [DataRow(3u, 1, 4L, DisplayName = "More is rounded up")]
        [DataRow(3u, 3, 10L, DisplayName = "The total is rounded, and not each")]
        [DataRow(0u, 1, 1L, DisplayName = "Nothing is free")]
        public void ACost_IsRoundedUp(uint value, int amount, long cost)
        {
            Assert.AreEqual(cost, ShopRules.GetCost(vendor, Item(value), amount));
        }

        [TestMethod]
        [DataRow(10u, 7L)]
        [DataRow(100u, 75L)]
        [DataRow(1u, 1L)]
        public void APayment_IsRoundedDown(uint value, long payment)
        {
            Assert.AreEqual(payment, ShopRules.GetPayment(vendor, Item(value)));
        }

        [TestMethod]
        public void AStack_GoesByTheValueOfOne()
        {
            var gems = Item(value: 200, stackSize: 10);

            // What is sold from a stack is priced by the piece, and what is bought from the character by all of it.
            Assert.AreEqual(63, ShopRules.GetCost(vendor, gems, 3));
            Assert.AreEqual(150, ShopRules.GetPayment(vendor, gems));
            Assert.AreEqual(10, ShopRules.GetAmount(gems));
        }

        [TestMethod]
        public void ATradeNote_HasTheSamePricesEverywhere()
        {
            var note = Item(value: 100000, type: ItemType.PromissoryNote);

            Assert.AreEqual(115000, ShopRules.GetCost(vendor, note, 1));
            Assert.AreEqual(100000, ShopRules.GetPayment(vendor, note));
            Assert.IsNull(ShopRules.WhyNotTaken(vendor, note), "No note is too valuable.");
        }

        [TestMethod]
        public void WhatAVendorBuys_GoesByItsKindAndItsValue()
        {
            Assert.IsNull(ShopRules.WhyNotTaken(vendor, Item(10)));
            Assert.IsNull(ShopRules.WhyNotTaken(vendor, Item(1000)));

            Assert.AreEqual("That item is too cheap to sell here", ShopRules.WhyNotTaken(vendor, Item(9)));
            Assert.AreEqual("That item is too valuable to sell here", ShopRules.WhyNotTaken(vendor, Item(1001)));
            Assert.AreEqual("That item has no value and cannot be sold", ShopRules.WhyNotTaken(vendor, Item(0)));
            Assert.AreEqual("That item cannot be sold here", ShopRules.WhyNotTaken(vendor, Item(100, type: ItemType.Food)));
            Assert.AreEqual("That item cannot be sold here", ShopRules.WhyNotTaken(vendor, Item(100, flags: ObjectDescriptionFlag.Retained)));

            // The value of one of a stack counts, and -1 is no limit.
            Assert.IsNull(ShopRules.WhyNotTaken(vendor, Item(5000, stackSize: 10)));
            Assert.IsNull(ShopRules.WhyNotTaken(vendor with { MinValue = uint.MaxValue, MaxValue = uint.MaxValue }, Item(5000000)));
        }

        private static KnownObject Item(uint value, ushort? stackSize = null, ItemType type = ItemType.Gem, ObjectDescriptionFlag flags = ObjectDescriptionFlag.None)
        {
            return KnownObject.InShop(0x80000001, new WeenieDescription { Name = "Thing", Type = type, Value = value, StackSize = stackSize, ObjectFlags = flags }, 0x70000001);
        }
    }
}
