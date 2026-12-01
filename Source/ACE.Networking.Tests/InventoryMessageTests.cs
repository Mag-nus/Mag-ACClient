using System;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Client.Messages;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// The inventory readers against messages taken from retail captures.
    /// </summary>
    [TestClass]
    public class InventoryMessageTests
    {
        [TestMethod]
        public void ItemMove_ReadsTheThreeRetailEvents()
        {
            var put = Convert.FromHexString("B0F70000" + "46B70950" + "98060000" + "22000000" + "C0AC6E8E" + "46B70950" + "00000000" + "00000000");
            Assert.IsTrue(ItemMove.TryParse(put, out var move, out var length));
            Assert.AreEqual(put.Length, length);
            Assert.AreEqual(new ItemMove(0x8E6EACC0, 0x5009B746, 0, ContainerType.NonContainer, EquipMask.None), move);
            Assert.IsFalse(move.IsWielded);

            var wield = Convert.FromHexString("B0F70000" + "46B70950" + "9B060000" + "23000000" + "3834068A" + "00000001");
            Assert.IsTrue(ItemMove.TryParse(wield, out move, out length));
            Assert.AreEqual(wield.Length, length);
            Assert.AreEqual(new ItemMove(0x8A063438, 0, 0, ContainerType.NonContainer, (EquipMask)0x01000000), move);
            Assert.IsTrue(move.IsWielded);

            var drop = Convert.FromHexString("B0F70000" + "FC251150" + "A6300000" + "9A010000" + "DF868DDB");
            Assert.IsTrue(ItemMove.TryParse(drop, out move, out length));
            Assert.AreEqual(drop.Length, length);
            Assert.AreEqual(new ItemMove(0xDB8D86DF, 0, 0, ContainerType.NonContainer, EquipMask.None), move);
        }

        [TestMethod]
        public void ItemMove_RefusesOtherEvents_AndCutOnes()
        {
            var closed = Convert.FromHexString("B0F70000" + "46B70950" + "11010000" + "52000000" + "05B03479");
            Assert.IsFalse(ItemMove.TryParse(closed, out _));

            var put = Convert.FromHexString("B0F70000" + "46B70950" + "98060000" + "22000000" + "C0AC6E8E" + "46B70950" + "00000000" + "00000000");
            for (var length = 0; length < put.Length; length++)
                Assert.IsFalse(ItemMove.TryParse(put.AsSpan(0, length), out _), $"{length} bytes");
        }

        [TestMethod]
        public void ItemRemoved_ReadsARetailMessage()
        {
            var message = Convert.FromHexString("24000000" + "BA1252AB");

            Assert.IsTrue(ItemRemoved.TryParse(message, out var removed, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(0xAB5212BAu, removed.ItemId);
            Assert.IsFalse(ItemRemoved.TryParse(message.AsSpan(0, 7), out _));
        }

        [TestMethod]
        public void ObjectPickup_ReadsARetailMessage()
        {
            var message = Convert.FromHexString("4AF70000" + "F5F751AB" + "0000" + "0300");

            Assert.IsTrue(ObjectPickup.TryParse(message, out var pickup, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(new ObjectPickup(0xAB51F7F5, 0, 3), pickup);
            Assert.IsFalse(ObjectPickup.TryParse(message.AsSpan(0, 11), out _));
        }

        [TestMethod]
        public void StackSizeUpdate_ReadsARetailMessage()
        {
            var message = Convert.FromHexString("97010000" + "00" + "4327B5A5" + "4A000000" + "5C060000");

            Assert.IsTrue(StackSizeUpdate.TryParse(message, out var update, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(new StackSizeUpdate(0, 0xA5B52743, 74, 1628), update);
            Assert.IsFalse(StackSizeUpdate.TryParse(message.AsSpan(0, 16), out _));
        }
    }
}
