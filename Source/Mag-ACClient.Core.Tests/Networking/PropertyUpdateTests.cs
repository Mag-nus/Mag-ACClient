using System;
using System.Numerics;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core.Tests.Networking
{
    /// <summary>
    /// The property update reader against messages taken from retail captures.
    /// </summary>
    [TestClass]
    public class PropertyUpdateTests
    {
        [TestMethod]
        public void ReadsRetailNumbers()
        {
            var update = Read("CD020000" + "00" + "72010000" + "00000000");
            Assert.AreEqual(PropertyUpdateKind.Int, update.Kind);
            Assert.IsTrue(update.IsPrivate);
            Assert.IsFalse(update.IsRemoval);
            Assert.AreEqual(0u, update.ObjectId);
            Assert.AreEqual(0x172u, update.Property);
            Assert.AreEqual(0, update.Integer);

            update = Read("CE020000" + "00" + "46F851AB" + "86000000" + "08000000");
            Assert.AreEqual(PropertyUpdateKind.Int, update.Kind);
            Assert.IsFalse(update.IsPrivate);
            Assert.AreEqual(0xAB51F846u, update.ObjectId);
            Assert.AreEqual((uint)PropertyInt.PlayerKillerStatus, update.Property);
            Assert.AreEqual(8, update.Integer);

            update = Read("CF020000" + "01" + "01000000" + "57C1C22204000000");
            Assert.AreEqual(PropertyUpdateKind.Int64, update.Kind);
            Assert.AreEqual((byte)1, update.Sequence);
            Assert.AreEqual((uint)PropertyInt64.TotalExperience, update.Property);
            Assert.AreEqual(0x422C2C157L, update.Integer);

            update = Read("D1020000" + "00" + "7F000000" + "01000000");
            Assert.AreEqual(PropertyUpdateKind.Bool, update.Kind);
            Assert.AreEqual(0x7Fu, update.Property);
            Assert.AreEqual(1, update.Integer);

            update = Read("D4020000" + "00" + "9B96B5BB" + "8A000000" + "000000000000F83F");
            Assert.AreEqual(PropertyUpdateKind.Float, update.Kind);
            Assert.AreEqual(0xBBB5969Bu, update.ObjectId);
            Assert.AreEqual(0x8Au, update.Property);
            Assert.AreEqual(1.5, update.Float);

            update = Read("D8020000" + "00" + "85F851AB" + "08000000" + "D71D0006");
            Assert.AreEqual(PropertyUpdateKind.DataId, update.Kind);
            Assert.AreEqual((uint)PropertyDataId.Icon, update.Property);
            Assert.AreEqual(0x06001DD7, update.Integer);

            update = Read("D9020000" + "00" + "0B000000" + "0DF851AB");
            Assert.AreEqual(PropertyUpdateKind.InstanceId, update.Kind);
            Assert.IsTrue(update.IsPrivate);
            Assert.AreEqual(0xAB51F80DL, update.Integer);

            update = Read("DA020000" + "00" + "00B06C7A" + "20000000" + "00000000");
            Assert.AreEqual(PropertyUpdateKind.InstanceId, update.Kind);
            Assert.AreEqual(0x7A6CB000u, update.ObjectId);
            Assert.AreEqual((uint)PropertyInstanceId.HouseOwner, update.Property);
        }

        [TestMethod]
        public void ReadsARetailPosition()
        {
            var update = Read("DB020000" + "00" + "0E000000" + "2C0048B5" + "9AC40643" + "6222BC42" + "3866E642" + "18EC7F3F" + "00000000" + "00000000" + "3CE3C9BC");

            Assert.AreEqual(PropertyUpdateKind.Position, update.Kind);
            Assert.AreEqual(0xEu, update.Property);
            Assert.AreEqual(0xB548002Cu, update.Position.Cell);
            Assert.AreEqual(new Vector3(BitConverter.Int32BitsToSingle(0x4306C49A), BitConverter.Int32BitsToSingle(0x42BC2262), BitConverter.Int32BitsToSingle(0x42E66638)),
                update.Position.Frame.Origin);
            Assert.AreEqual(BitConverter.Int32BitsToSingle(0x3F7FEC18), update.Position.Frame.Orientation.W);
            Assert.AreEqual(BitConverter.Int32BitsToSingle(unchecked((int)0xBCC9E33C)), update.Position.Frame.Orientation.Z);
        }

        [TestMethod]
        public void ReadsRetailSkillsAndVitals()
        {
            var update = Read("DD020000" + "00" + "10000000" + "AD000100" + "02000000" + "3290AA11" + "00000000" + "AF000000" + "0000000000000000");
            Assert.AreEqual(PropertyUpdateKind.Skill, update.Kind);
            Assert.AreEqual(0x10u, update.Property);
            Assert.AreEqual(new SkillState((Skill)0x10, 173, SkillAdvancementClass.Trained, 0x11AA9032, 0, 0xAF, 0), update.Skill);

            update = Read("E2020000" + "00" + "8FE80E50" + "36000000" + "02000000");
            Assert.AreEqual(PropertyUpdateKind.SkillAdvancementClass, update.Kind);
            Assert.AreEqual(0x500EE88Fu, update.ObjectId);
            Assert.AreEqual(0x36u, update.Property);
            Assert.AreEqual((long)SkillAdvancementClass.Trained, update.Integer);

            update = Read("E9020000" + "00" + "06000000" + "B3010000");
            Assert.AreEqual(PropertyUpdateKind.VitalLevel, update.Kind);
            Assert.AreEqual((uint)PropertyAttribute2nd.Mana, update.Property);
            Assert.AreEqual(435, update.Integer);

            // Built by hand: no capture at hand has these two.
            update = Read("E7020000" + "05" + "01000000" + "0A000000" + "00000000" + "E8030000" + "64000000");
            Assert.AreEqual(PropertyUpdateKind.Vital, update.Kind);
            Assert.AreEqual((uint)PropertyAttribute2nd.MaxHealth, update.Property);
            Assert.AreEqual(new VitalState(10, 0, 1000, 100), update.Vital);

            update = Read("E3020000" + "05" + "02000000" + "0A000000" + "64000000" + "E8030000");
            Assert.AreEqual(PropertyUpdateKind.Attribute, update.Kind);
            Assert.AreEqual((uint)PropertyAttribute.Endurance, update.Property);
            Assert.AreEqual(new AttributeState(10, 100, 1000), update.Attribute);
        }

        [TestMethod]
        public void ReadsARetailString_WithItsPropertyBeforeItsObject()
        {
            var update = Read("D6020000" + "00" + "01000000" + "49DB2082" + "000000" + "0C0041636164656D7920466C61670000");

            Assert.AreEqual(PropertyUpdateKind.String, update.Kind);
            Assert.IsFalse(update.IsPrivate);
            Assert.AreEqual((uint)PropertyString.Name, update.Property);
            Assert.AreEqual(0x8220DB49u, update.ObjectId);
            Assert.AreEqual("Academy Flag", update.Text);

            // Built by hand: the private one has no object, and is padded after the property.
            update = Read("D5020000" + "07" + "05000000" + "000000" + "0300416263000000");
            Assert.IsTrue(update.IsPrivate);
            Assert.AreEqual(5u, update.Property);
            Assert.AreEqual("Abc", update.Text);
        }

        [TestMethod]
        public void ReadsRemovals()
        {
            // Built by hand, from the retail client's readers.
            var update = Read("D1010000" + "03" + "19000000");
            Assert.AreEqual(PropertyUpdateKind.Int, update.Kind);
            Assert.IsTrue(update.IsRemoval);
            Assert.IsTrue(update.IsPrivate);
            Assert.AreEqual(0x19u, update.Property);

            update = Read("D4010000" + "03" + "46F851AB" + "19000000");
            Assert.AreEqual(PropertyUpdateKind.Bool, update.Kind);
            Assert.IsTrue(update.IsRemoval);
            Assert.AreEqual(0xAB51F846u, update.ObjectId);

            update = Read("DE010000" + "03" + "46F851AB" + "0E000000");
            Assert.AreEqual(PropertyUpdateKind.Position, update.Kind);
            Assert.IsTrue(update.IsRemoval);
            Assert.IsFalse(update.IsPrivate);

            update = Read("B8020000" + "03" + "06000000");
            Assert.AreEqual(PropertyUpdateKind.Int64, update.Kind);
            Assert.IsTrue(update.IsRemoval);
            Assert.IsTrue(update.IsPrivate);

            update = Read("B9020000" + "03" + "46F851AB" + "06000000");
            Assert.AreEqual(PropertyUpdateKind.Int64, update.Kind);
            Assert.IsFalse(update.IsPrivate);
            Assert.AreEqual(6u, update.Property);
        }

        [TestMethod]
        public void EveryOpcode_IsOneKind()
        {
            // 15 kinds of update, 7 of removal and the 64-bit removal, each private and public.
            var count = 0;
            for (var opcode = 0u; opcode < 0x400; opcode++)
                count += PropertyUpdate.IsPropertyUpdate(opcode) ? 1 : 0;

            Assert.AreEqual(46, count);
            Assert.IsFalse(PropertyUpdate.IsPropertyUpdate(0x02CC));
            Assert.IsFalse(PropertyUpdate.IsPropertyUpdate(0x02EB));
            Assert.IsFalse(PropertyUpdate.IsPropertyUpdate(0x01D0));
            Assert.IsFalse(PropertyUpdate.IsPropertyUpdate(0x01DF));
        }

        [TestMethod]
        public void RefusesOtherMessages_AndCutOnes()
        {
            Assert.IsFalse(PropertyUpdate.TryRead(Message(Convert.FromHexString("24000000BA1252AB")), out _));

            var message = Convert.FromHexString("DD020000" + "00" + "10000000" + "AD000100" + "02000000" + "3290AA11" + "00000000" + "AF000000" + "0000000000000000");
            for (var length = 4; length < message.Length; length++)
                Assert.IsFalse(PropertyUpdate.TryRead(Message(message.AsSpan(0, length).ToArray()), out _), $"{length} bytes");
        }

        [TestMethod]
        public void IsStale_FollowsTheSequenceAroundItsWrap()
        {
            // retail: WTimeStamper::UpdateTS
            Assert.IsFalse(PropertyUpdate.IsStale(5, 5));
            Assert.IsFalse(PropertyUpdate.IsStale(5, 6));
            Assert.IsTrue(PropertyUpdate.IsStale(6, 5));
            Assert.IsFalse(PropertyUpdate.IsStale(5, 132));
            Assert.IsTrue(PropertyUpdate.IsStale(5, 133));
            Assert.IsFalse(PropertyUpdate.IsStale(250, 3));
            Assert.IsTrue(PropertyUpdate.IsStale(3, 250));
            Assert.IsFalse(PropertyUpdate.IsStale(255, 0));
            Assert.IsTrue(PropertyUpdate.IsStale(0, 255));
        }

        private static PropertyUpdate Read(string hex)
        {
            Assert.IsTrue(PropertyUpdate.TryRead(Message(Convert.FromHexString(hex)), out var update, out var unread), hex);
            Assert.AreEqual(0, unread, hex);
            return update;
        }

        private static InboundMessage Message(byte[] data)
        {
            return new InboundMessage(GameMessageGroup.UIQueue, data);
        }
    }
}
