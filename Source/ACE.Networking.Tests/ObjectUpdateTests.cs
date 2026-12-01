using System;
using System.Numerics;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client.Messages;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// The readers for what changes about an object after its creation, and for appraisals, against messages taken from retail captures.
    /// </summary>
    [TestClass]
    public class ObjectUpdateTests
    {
        [TestMethod]
        public void MotionUpdate_ReadsARetailState()
        {
            // Running forward, with one action on top.
            var message = Convert.FromHexString("4CF70000" + "46B70950" + "810E" + "1520" + "1501" + "0100" + "0000" + "3D00" + "86000000" +
                "0700" + "905A3240" + "5700" + "1E00" + "0000803F" + "0000");

            Assert.IsTrue(MotionUpdate.TryParse(message, out var update, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(0x5009B746u, update.ObjectId);
            Assert.AreEqual((ushort)0x0E81, update.InstanceSequence);
            Assert.AreEqual((ushort)0x2015, update.MovementSequence);
            Assert.AreEqual((ushort)0x0115, update.ServerControlSequence);
            Assert.IsTrue(update.IsAutonomous);

            var motion = update.Motion;
            Assert.AreEqual(MovementType.Invalid, motion.Type);
            Assert.AreEqual(MotionStance.NonCombat, motion.Stance);
            Assert.AreEqual(MotionCommand.RunForward, motion.ForwardCommand);
            Assert.AreEqual(BitConverter.Int32BitsToSingle(0x40325A90), motion.ForwardSpeed);
            Assert.AreEqual(MotionCommand.Invalid, motion.TurnCommand);
            Assert.AreEqual(1f, motion.TurnSpeed);
            Assert.AreEqual(1, motion.Actions.Count);
            Assert.AreEqual((ushort)0x57, (ushort)motion.Actions[0].Command);
            Assert.AreEqual((ushort)0x1E, motion.Actions[0].Stamp);
            Assert.IsFalse(motion.Actions[0].IsAutonomous);
            Assert.AreEqual(1f, motion.Actions[0].Speed);

            for (var cut = 0; cut < message.Length - 2; cut++)
                Assert.IsFalse(MotionUpdate.TryParse(message.AsSpan(0, cut), out _), $"{cut} bytes");
        }

        [TestMethod]
        public void MotionUpdate_ReadsARetailStateStuckToAnObject()
        {
            var message = Convert.FromHexString("4CF70000" + "38AF8DDB" + "0000" + "3C00" + "3300" + "0000" + "0001" + "3C00" + "01000000" + "3C00" + "0000" + "FC251150");

            Assert.IsTrue(MotionUpdate.TryParse(message, out var update, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.IsFalse(update.IsAutonomous);
            Assert.AreEqual(MotionStance.HandCombat, update.Motion.Stance);
            Assert.AreEqual(MotionCommand.Ready, update.Motion.ForwardCommand);
            Assert.AreEqual(0x501125FCu, update.Motion.StickyObjectId);
        }

        [TestMethod]
        public void MotionUpdate_TakesTheStanceFromTheState()
        {
            // An ACE server's answer to a client's movement state: no stance ahead of the state, and none in it.
            var fromAce = Convert.FromHexString("4CF70000" + "63900050" + "0500" + "0100" + "0000" + "0100" + "0000" + "0000" + "00000000");

            Assert.IsTrue(MotionUpdate.TryParse(fromAce, out var update, out var length));
            Assert.AreEqual(fromAce.Length, length);
            Assert.IsTrue(update.IsAutonomous);
            Assert.AreEqual(MotionStance.NonCombat, update.Motion.Stance);
            Assert.AreEqual(MotionCommand.Ready, update.Motion.ForwardCommand);

            // A move has no state, and its stance is the one sent.
            var move = Convert.FromHexString("4CF70000" + "63B03479" + "CF36" + "0900" + "0800" + "0000" + "0900" + "3C00" + "0FEE4100" + "0000803F" + "93422E40");
            Assert.IsTrue(MotionUpdate.TryParse(move, out update));
            Assert.AreEqual(MotionStance.HandCombat, update.Motion.Stance);
        }

        [TestMethod]
        public void MotionUpdate_ReadsRetailMovesAndTurns()
        {
            var toObject = Convert.FromHexString("4CF70000" + "ABF151AB" + "0000" + "0400" + "0300" + "0000" + "0600" + "3C00" + "46B70950" +
                "11004B93" + "E7247B42" + "21518F41" + "7A146041" + "F0EF4100" + "03ACB43F" + "CDCCCC3D" + "0000C842" + "0000803F" + "00007041" + "00000000" + "515E1340");

            Assert.IsTrue(MotionUpdate.TryParse(toObject, out var update, out var length));
            Assert.AreEqual(toObject.Length, length);
            Assert.AreEqual(MovementType.MoveToObject, update.Motion.Type);
            Assert.AreEqual(0x5009B746u, update.Motion.TargetId);
            Assert.AreEqual(0x934B0011u, update.Motion.TargetCell);
            Assert.AreEqual(new Vector3(BitConverter.Int32BitsToSingle(0x427B24E7), BitConverter.Int32BitsToSingle(0x418F5121), BitConverter.Int32BitsToSingle(0x4160147A)),
                update.Motion.TargetOrigin);
            Assert.AreEqual(0x0041EFF0u, update.Motion.ParameterFlags);
            Assert.AreEqual(0.1f, update.Motion.MinDistance);
            Assert.AreEqual(100f, update.Motion.FailDistance);
            Assert.AreEqual(15f, update.Motion.WalkRunThreshold);
            Assert.AreEqual(BitConverter.Int32BitsToSingle(0x40135E51), update.Motion.RunRate);

            var toPosition = Convert.FromHexString("4CF70000" + "C1EF51AB" + "0000" + "1500" + "1400" + "0000" + "0700" + "3D00" +
                "0400B3AA" + "376C8641" + "9BE2A042" + "9002E842" + "4FEE4100" + "00000040" + "00000000" + "FFFF7F7F" + "0000803F" + "00007041" + "00000000" + "78780840");

            Assert.IsTrue(MotionUpdate.TryParse(toPosition, out update, out length));
            Assert.AreEqual(toPosition.Length, length);
            Assert.AreEqual(MovementType.MoveToPosition, update.Motion.Type);
            Assert.AreEqual(0u, update.Motion.TargetId);
            Assert.AreEqual(0xAAB30004u, update.Motion.TargetCell);
            Assert.AreEqual(2f, update.Motion.DistanceToObject);
            Assert.AreEqual(float.MaxValue, update.Motion.FailDistance);

            var toFace = Convert.FromHexString("4CF70000" + "46B70950" + "810E" + "4900" + "0100" + "0000" + "0800" + "3D00" + "77F151AB" + "1FB2B542" +
                "0FEE4100" + "0000803F" + "00000000");

            Assert.IsTrue(MotionUpdate.TryParse(toFace, out update, out length));
            Assert.AreEqual(toFace.Length, length);
            Assert.AreEqual(MovementType.TurnToObject, update.Motion.Type);
            Assert.AreEqual(0xAB51F177u, update.Motion.TargetId);
            Assert.AreEqual(1f, update.Motion.Speed);

            var toHeading = Convert.FromHexString("4CF70000" + "63B03479" + "CF36" + "0900" + "0800" + "0000" + "0900" + "3D00" + "0FEE4100" + "0000803F" + "93422E40");

            Assert.IsTrue(MotionUpdate.TryParse(toHeading, out update, out length));
            Assert.AreEqual(toHeading.Length, length);
            Assert.AreEqual(MovementType.TurnToHeading, update.Motion.Type);
            Assert.AreEqual(BitConverter.Int32BitsToSingle(0x402E4293), update.Motion.DesiredHeading);
        }

        [TestMethod]
        public void ParentStateAndAppearance_ReadRetailMessages()
        {
            var parent = Convert.FromHexString("49F70000" + "F4F751AB" + "F5F751AB" + "01000000" + "01000000" + "0000" + "0500");
            Assert.IsTrue(ParentUpdate.TryParse(parent, out var attached, out var length));
            Assert.AreEqual(parent.Length, length);
            Assert.AreEqual(new ParentUpdate(0xAB51F7F4, 0xAB51F7F5, ParentLocation.RightHand, 1, 0, 5), attached);
            Assert.IsFalse(ParentUpdate.TryParse(parent.AsSpan(0, 23), out _));

            var state = Convert.FromHexString("4BF70000" + "63900050" + "08044000" + "0500" + "0100");
            Assert.IsTrue(StateUpdate.TryParse(state, out var changed, out length));
            Assert.AreEqual(state.Length, length);
            Assert.AreEqual(new StateUpdate(0x50009063, PhysicsState.ReportCollisions | PhysicsState.Gravity | PhysicsState.EdgeSlide, 5, 1), changed);
            Assert.IsFalse(StateUpdate.TryParse(state.AsSpan(0, 15), out _));

            var appearance = Convert.FromHexString("25F60000" + "909186DB" + "11000000" + "0600" + "0200");
            Assert.IsTrue(AppearanceUpdate.TryParse(appearance, out var look, out length));
            Assert.AreEqual(appearance.Length, length);
            Assert.AreEqual(0xDB869190u, look.ObjectId);
            Assert.AreEqual((ushort)6, look.InstanceSequence);
            Assert.AreEqual((ushort)2, look.AppearanceSequence);
            Assert.IsFalse(AppearanceUpdate.TryParse(appearance.AsSpan(0, 15), out _));
        }

        [TestMethod]
        public void MagicUpdate_ReadsRetailEvents()
        {
            var learned = Read("B0F70000" + "46B70950" + "CF070000" + "C1020000" + "B20D0000");
            Assert.AreEqual(MagicUpdateKind.SpellAdded, learned.Kind);
            Assert.AreEqual(0x0DB2u, learned.SpellId);

            var removed = Read("B0F70000" + "46B70950" + "66030000" + "C3020000" + "03800100");
            Assert.AreEqual(MagicUpdateKind.EnchantmentsRemoved, removed.Kind);
            CollectionAssert.AreEqual(new[] { 0x00018003u }, (uint[])removed.EnchantmentIds);

            var removedTwo = Read("B0F70000" + "F95D0D50" + "90100000" + "C5020000" + "02000000" + "32020100" + "92050100");
            Assert.AreEqual(MagicUpdateKind.EnchantmentsRemoved, removedTwo.Kind);
            CollectionAssert.AreEqual(new[] { 0x00010232u, 0x00010592u }, (uint[])removedTwo.EnchantmentIds);

            var dispelled = Read("B0F70000" + "F95D0D50" + "35040000" + "C7020000" + "C7050100");
            Assert.AreEqual(MagicUpdateKind.EnchantmentsDispelled, dispelled.Kind);

            var dispelledTwo = Read("B0F70000" + "FC251150" + "6E000000" + "C8020000" + "02000000" + "30080100" + "27080100");
            Assert.AreEqual(MagicUpdateKind.EnchantmentsDispelled, dispelledTwo.Kind);
            Assert.AreEqual(2, dispelledTwo.EnchantmentIds.Count);

            var purged = Read("B0F70000" + "FC251150" + "37390000" + "12030000");
            Assert.AreEqual(MagicUpdateKind.BadEnchantmentsPurged, purged.Kind);

            var updated = Read("B0F70000" + "46B70950" + "87010000" + "C2020000" + "A7080C00" + "2B000100" + "2C010000" + "0000000000000000" +
                "000000000020AC40" + "46B70950" + "00000000" + "008026C4" + "1F370A4C291AC0C1" + "10900002" + "1F000000" + "00002042" + "00000000");
            Assert.AreEqual(MagicUpdateKind.EnchantmentsUpdated, updated.Kind);
            Assert.AreEqual(1, updated.Enchantments.Count);
            Assert.AreEqual((ushort)0x08A7, updated.Enchantments[0].SpellId);
            Assert.AreEqual((ushort)0x000C, updated.Enchantments[0].Layer);
            Assert.AreEqual(3600.0, updated.Enchantments[0].Duration);
            Assert.AreEqual(0x5009B746u, updated.Enchantments[0].CasterId);
            Assert.AreEqual(40f, updated.Enchantments[0].StatModValue);
            Assert.IsTrue((updated.Enchantments[0].StatModType & EnchantmentTypeFlags.Beneficial) != 0);

            // Another event isn't one, and a list can't claim more than the message holds.
            Assert.IsFalse(MagicUpdate.TryParse(Convert.FromHexString("B0F70000" + "46B70950" + "66030000" + "C9000000" + "03800100"), out _));
            Assert.IsFalse(MagicUpdate.TryParse(Convert.FromHexString("B0F70000" + "F95D0D50" + "90100000" + "C5020000" + "03000000" + "32020100" + "92050100"), out _));
        }

        [TestMethod]
        public void Appraisal_ReadsRetailAppraisals()
        {
            // A failed appraisal of a creature: two numbers anyone can see, and its health.
            var failed = Convert.FromHexString("B0F70000" + "46B70950" + "C3000000" + "C9000000" + "ABF151AB" + "01010000" + "00000000" +
                "02001000" + "02000000" + "36000000" + "19000000" + "28000000" + "00000000" + "A0000000" + "A0000000");

            Assert.IsTrue(Appraisal.TryParse(failed, out var appraisal, out var length));
            Assert.AreEqual(failed.Length, length);
            Assert.AreEqual(0xAB51F1ABu, appraisal.ObjectId);
            Assert.IsFalse(appraisal.Succeeded);
            Assert.AreEqual(IdentifyResponseFlags.IntStatsTable | IdentifyResponseFlags.CreatureProfile, appraisal.Flags);
            Assert.AreEqual(54, appraisal.Ints[PropertyInt.CreatureType]);
            Assert.AreEqual(40, appraisal.Ints[PropertyInt.Level]);
            Assert.AreEqual(160u, appraisal.Creature.Value.Health);
            Assert.AreEqual(160u, appraisal.Creature.Value.MaxHealth);
            Assert.IsFalse(appraisal.Creature.Value.HasAttributes);
            Assert.IsNull(appraisal.Weapon);

            // One that succeeded: a name, and the creature's attributes and vitals.
            var creature = Convert.FromHexString("B0F70000" + "46B70950" + "0E0B0000" + "C9000000" + "723C52AB" + "09010000" + "01000000" +
                "03001000" + "02000000" + "39000000" + "86000000" + "10000000" + "19000000" + "48000000" + "01000800" + "05000000" +
                "0D00506F7274616C2057617264656E00" + "08000000" + "36010000" + "36010000" + "96000000" + "C8000000" + "96000000" + "78000000" + "E6000000" + "E6000000" +
                "26020000" + "12020000" + "26020000" + "12020000");

            Assert.IsTrue(Appraisal.TryParse(creature, out appraisal, out length));
            Assert.AreEqual(creature.Length, length);
            Assert.IsTrue(appraisal.Succeeded);
            Assert.AreEqual(3, appraisal.Ints.Count);
            Assert.AreEqual(72, appraisal.Ints[PropertyInt.Level]);
            Assert.AreEqual("Portal Warden", appraisal.Strings[(PropertyString)5]);
            Assert.AreEqual(new AppraisedCreature(310, 310, true, 150, 200, 150, 120, 230, 230, 550, 530, 550, 530, 0), appraisal.Creature.Value);

            // A weapon.
            var weapon = Convert.FromHexString("B0F70000" + "46B70950" + "F40A0000" + "C9000000" + "123552AB" + "21000000" + "01000000" +
                "04001000" + "61010000" + "04000000" + "13000000" + "0A000000" + "05000000" + "0A000000" + "2F000000" + "04000000" +
                "10000000" + "28000000" + "2D000000" + "02000000" + "000000000000E03F" + "000000000000F03F" + "0000000000000000" + "0000000000000000" +
                "000000000000F03F" + "00000000");

            Assert.IsTrue(Appraisal.TryParse(weapon, out appraisal, out length));
            Assert.AreEqual(weapon.Length, length);
            Assert.AreEqual(4, appraisal.Ints.Count);
            Assert.AreEqual(10, appraisal.Ints[PropertyInt.Value]);
            Assert.AreEqual(new AppraisedWeapon((DamageType)0x10, 40, (Skill)0x2D, 2, 0.5, 1.0, 0, 0, 1.0, 0), appraisal.Weapon.Value);
            Assert.IsNull(appraisal.Creature);
            Assert.AreEqual(0, appraisal.ArmorLevels.Count);

            for (var cut = 0; cut < weapon.Length; cut++)
                Assert.IsFalse(Appraisal.TryParse(weapon.AsSpan(0, cut), out _), $"{cut} bytes");
        }

        [TestMethod]
        public void ItemActions_HaveTheRetailLayouts()
        {
            Assert.AreEqual("C0AC6E8E" + "46B70950" + "02000000", Convert.ToHexString(InventoryMessages.PutItemInContainer(0x8E6EACC0, 0x5009B746, 2)));
            Assert.AreEqual("3834068A" + "00000001", Convert.ToHexString(InventoryMessages.GetAndWieldItem(0x8A063438, (EquipMask)0x01000000)));
            Assert.AreEqual("DF868DDB", Convert.ToHexString(InventoryMessages.DropItem(0xDB8D86DF)));

            var refused = Convert.FromHexString("B0F70000" + "46B70950" + "DC0B0000" + "A0000000" + "5DF551AB" + "CD040000");
            Assert.IsTrue(ItemMoveFailed.TryParse(refused, out var failed, out var length));
            Assert.AreEqual(refused.Length, length);
            Assert.AreEqual(new ItemMoveFailed(0xAB51F55D, (WeenieError)0x4CD), failed);
            Assert.IsFalse(ItemMoveFailed.TryParse(refused.AsSpan(0, 23), out _));
        }

        private static MagicUpdate Read(string hex)
        {
            var message = Convert.FromHexString(hex);

            Assert.IsTrue(MagicUpdate.TryParse(message, out var update, out var length), hex);
            Assert.AreEqual(message.Length, length, hex);
            return update;
        }
    }
}
