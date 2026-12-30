using System;
using System.Numerics;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// The retail client's rules for what changes about an object after its creation: its motion, physics state, parent and appearance.
    /// </summary>
    [TestClass]
    public class ObjectTableUpdateTests
    {
        private const uint Player = 0x50000001;
        private const uint Other = 0x50000002;
        private const uint Sword = 0x80000010;
        private const uint Here = 0xA9B40019;

        private const ushort RunForward = 0x0007;
        private const ushort WalkForward = 0x0005;
        private const ushort HandCombat = 0x003C;
        private const ushort NonCombat = 0x003D;

        private readonly ObjectTable table = new ObjectTable(ObjectTracking.All);

        /// <summary>
        /// Both characters are created with their numbers at 10: position, movement, state and so on, and which creation it is.
        /// </summary>
        [TestInitialize]
        public void EnterWorld()
        {
            table.Reset(Player);
            Send(TestMessages.PlayerCreate(Player));
            Send(TestMessages.ObjectCreate(Player, Here, Vector3.Zero, Quaternion.Identity, AllAt(10)));
            Send(TestMessages.ObjectCreate(Other, Here, Vector3.One, Quaternion.Identity, AllAt(10)));
        }

        [TestMethod]
        public void AMotion_AppliesIfItIsNewer()
        {
            Assert.IsNull(Get(Other).Motion);

            Send(TestMessages.Motion(Other, 10, 11, 10, HandCombat, RunForward));
            var running = Get(Other).Motion;
            Assert.AreEqual(MotionStance.HandCombat, running.Value.CurrentStyle);
            Assert.AreEqual(MotionCommand.RunForward, running.Value.State.ForwardCommand);

            // One that arrives late, and the same one again.
            Send(TestMessages.Motion(Other, 10, 10, 10, NonCombat, WalkForward));
            Send(TestMessages.Motion(Other, 10, 11, 10, NonCombat, WalkForward));
            Assert.AreEqual(running, Get(Other).Motion);

            // One from before the server last moved the object: its number counts, and what it says doesn't.
            Send(TestMessages.Motion(Other, 10, 13, 9, NonCombat, WalkForward));
            Assert.AreEqual(running, Get(Other).Motion);
            Send(TestMessages.Motion(Other, 10, 12, 10, NonCombat, WalkForward));
            Assert.AreEqual(running, Get(Other).Motion);

            Send(TestMessages.Motion(Other, 10, 14, 11, NonCombat, WalkForward));
            Assert.AreEqual(MotionCommand.WalkForward, Get(Other).Motion.Value.State.ForwardCommand);
            Assert.AreEqual(MotionStance.NonCombat, Get(Other).Motion.Value.CurrentStyle);

            // For another creation of the object: an older one is dropped.
            Send(TestMessages.Motion(Other, 9, 20, 11, HandCombat, RunForward));
            Assert.AreEqual(MotionCommand.WalkForward, Get(Other).Motion.Value.State.ForwardCommand);
            Assert.AreEqual(0, table.WaitingCount);
        }

        [TestMethod]
        public void ThePlayersOwnMotion_IsntTakenFromTheServer()
        {
            // What the server makes the character do is taken.
            Send(TestMessages.Motion(Player, 10, 11, 10, HandCombat, RunForward));
            Assert.AreEqual(MotionCommand.RunForward, Get(Player).Motion.Value.State.ForwardCommand);

            // What the character did of itself comes back from the server, and changes nothing but the numbers.
            Send(TestMessages.Motion(Player, 10, 12, 10, NonCombat, WalkForward, isAutonomous: true));
            Assert.AreEqual(MotionCommand.RunForward, Get(Player).Motion.Value.State.ForwardCommand);
            Send(TestMessages.Motion(Player, 10, 12, 10, NonCombat, WalkForward));
            Assert.AreEqual(MotionCommand.RunForward, Get(Player).Motion.Value.State.ForwardCommand);

            // Another character's own motion is taken.
            Send(TestMessages.Motion(Other, 10, 11, 10, NonCombat, WalkForward, isAutonomous: true));
            Assert.AreEqual(MotionCommand.WalkForward, Get(Other).Motion.Value.State.ForwardCommand);
        }

        [TestMethod]
        public void AState_AppliesIfItIsNewer()
        {
            Send(TestMessages.State(Other, PhysicsState.Hidden | PhysicsState.Ethereal, 10, 11));
            Assert.AreEqual(PhysicsState.Hidden | PhysicsState.Ethereal, Get(Other).State);

            Send(TestMessages.State(Other, PhysicsState.Gravity, 10, 11));
            Send(TestMessages.State(Other, PhysicsState.Gravity, 10, 9));
            Send(TestMessages.State(Other, PhysicsState.Gravity, 9, 12));
            Assert.AreEqual(PhysicsState.Hidden | PhysicsState.Ethereal, Get(Other).State);

            Send(TestMessages.State(Other, PhysicsState.Gravity, 10, 12));
            Assert.AreEqual(PhysicsState.Gravity, Get(Other).State);
        }

        [TestMethod]
        public void AnAppearance_AppliesIfItIsNewer()
        {
            var first = Get(Other).Appearance;

            Send(TestMessages.Appearance(Other, 0x04001234, 10, 10));
            Assert.AreEqual(first, Get(Other).Appearance);

            Send(TestMessages.Appearance(Other, 0x04001234, 10, 11));
            var changed = Get(Other).Appearance;
            Assert.AreNotEqual(first, changed);
            Assert.AreEqual(0x04001234u, changed.PaletteId);
        }

        [TestMethod]
        public void AnUpdateOfAnObject_MakesItAnew_WhicheverCreationItIsOf()
        {
            var older = TestMessages.ObjectCreate(Other, Here, Vector3.One, Quaternion.Identity, AllAt(9), name: "Changed");
            Send(older);
            Assert.AreEqual("Tester", Get(Other).Name);

            BitConverter.GetBytes((uint)ACE.Networking.Common.Messages.GameMessageOpcode.UpdateObject).CopyTo(older, 0);
            Send(older);
            Assert.AreEqual("Changed", Get(Other).Name);
            Assert.AreEqual((ushort)9, Get(Other).InstanceSequence);
        }

        /// <summary>
        /// The player's own object is no exception to it.
        /// </summary>
        [TestMethod]
        [DataRow(Other)]
        [DataRow(Player)]
        public void ANewModel_IsTakenFromAnUpdate_AndNotFromTheSameCreationDescribedAgain(uint id)
        {
            var created = new GameMessageObjectCreate
            {
                ObjectId = id,
                Physics = new PhysicsDescription { SetupId = 0x02000001, Scale = 1f, Sequences = AllAt(20) },
                Weenie = new WeenieDescription { Name = "First" },
            };
            Send(RecordingSender.Write(created));
            var first = Get(id);

            var physics = created.Physics with { SetupId = 0x02000002, Scale = 2f };
            var weenie = created.Weenie with { Name = "Second" };
            Send(RecordingSender.Write(created with { Physics = physics, Weenie = weenie }));
            Assert.AreEqual("Second", Get(id).Name);
            Assert.AreEqual(0x02000001u, Get(id).Physics.SetupId);
            Assert.AreEqual(1f, Get(id).Physics.Scale);
            Assert.IsTrue(Get(id).IsSameMaking(first));

            Send(RecordingSender.Write(new GameMessageUpdateObject(id, default, physics, weenie)));
            Assert.AreEqual(0x02000002u, Get(id).Physics.SetupId);
            Assert.AreEqual(2f, Get(id).Physics.Scale);
            Assert.IsFalse(Get(id).IsSameMaking(first));
        }

        [TestMethod]
        public void AChild_IsAttachedToItsParent()
        {
            Send(TestMessages.ItemCreate(Sword, "Sword", containerId: 0, wielderId: Other, location: EquipMask.MeleeWeapon));
            Assert.AreEqual(0u, Get(Sword).ParentId);

            Send(TestMessages.Parent(Other, Sword, ParentLocation.RightHand, 10, 1));
            var held = Get(Sword);
            Assert.AreEqual(Other, held.ParentId);
            Assert.AreEqual(ParentLocation.RightHand, held.ParentLocation);
            Assert.AreEqual(0u, held.Position.Cell);

            // One that arrives late, and one for another creation of the parent.
            Send(TestMessages.Parent(Player, Sword, ParentLocation.LeftHand, 10, 1));
            Send(TestMessages.Parent(Player, Sword, ParentLocation.LeftHand, 9, 2));
            Assert.AreEqual(Other, Get(Sword).ParentId);
            Assert.AreEqual(0, table.WaitingCount);

            // An object with a place of its own has no parent.
            Send(TestMessages.PositionUpdate(Sword, Here, Vector3.UnitX, instance: 1, position: 2, teleport: 0));
            var dropped = Get(Sword);
            Assert.AreEqual(0u, dropped.ParentId);
            Assert.AreEqual(ParentLocation.None, dropped.ParentLocation);
            Assert.AreEqual(Here, dropped.Position.Cell);
        }

        [TestMethod]
        public void AnUpdate_WaitsForItsObject()
        {
            const uint Late = 0x50000003;
            const uint Shield = 0x80000020;

            Send(TestMessages.Motion(Late, 10, 11, 10, HandCombat, RunForward));
            Send(TestMessages.State(Late, PhysicsState.Hidden, 10, 11));
            Send(TestMessages.Appearance(Late, 0x04001234, 10, 11));

            // A parent update waits for the parent, and then for the child.
            Send(TestMessages.Parent(Late, Shield, ParentLocation.Shield, 10, 1));
            Assert.AreEqual(4, table.WaitingCount);

            Send(TestMessages.ObjectCreate(Late, Here, Vector3.One, Quaternion.Identity, AllAt(10)));
            var arrived = Get(Late);
            Assert.AreEqual(MotionCommand.RunForward, arrived.Motion.Value.State.ForwardCommand);
            Assert.AreEqual(PhysicsState.Hidden, arrived.State);
            Assert.AreEqual(0x04001234u, arrived.Appearance.PaletteId);
            Assert.AreEqual(1, table.WaitingCount);

            Send(TestMessages.ItemCreate(Shield, "Shield", containerId: 0, wielderId: Late, location: EquipMask.Shield));
            Assert.AreEqual(Late, Get(Shield).ParentId);
            Assert.AreEqual(0, table.WaitingCount);
        }

        [TestMethod]
        public void AnObjectDescribedAgain_TakesOnlyWhatIsNewer()
        {
            Send(TestMessages.Motion(Other, 10, 12, 10, HandCombat, RunForward));
            Send(TestMessages.State(Other, PhysicsState.Hidden, 10, 12));
            Send(TestMessages.Appearance(Other, 0x04001234, 10, 12));
            Send(TestMessages.PositionUpdate(Other, Here, Vector3.UnitX, instance: 10, position: 12, teleport: 10));

            // The description is older in every part: its name is taken, and nothing else.
            Send(TestMessages.ObjectCreate(Other, Here, Vector3.UnitY, Quaternion.Identity, SameCreationAt(11), name: "Renamed"));
            var same = Get(Other);
            Assert.AreEqual("Renamed", same.Name);
            Assert.AreEqual(PhysicsState.Hidden, same.State);
            Assert.AreEqual(0x04001234u, same.Appearance.PaletteId);
            Assert.AreEqual(Vector3.UnitX, same.Position.Frame.Origin);
            Assert.AreEqual(MotionCommand.RunForward, same.Motion.Value.State.ForwardCommand);

            // One that is newer: its place and its state are taken.
            Send(TestMessages.ObjectCreate(Other, Here, Vector3.UnitZ, Quaternion.Identity, SameCreationAt(13)));
            var newer = Get(Other);
            Assert.AreEqual(Vector3.UnitZ, newer.Position.Frame.Origin);
            Assert.AreEqual((PhysicsState)0, newer.State);
            Assert.AreEqual(0u, newer.Appearance.PaletteId);

            // And the next update has to be newer than the description.
            Send(TestMessages.State(Other, PhysicsState.Ethereal, 10, 13));
            Assert.AreEqual((PhysicsState)0, Get(Other).State);
            Send(TestMessages.State(Other, PhysicsState.Ethereal, 10, 14));
            Assert.AreEqual(PhysicsState.Ethereal, Get(Other).State);
        }

        [TestMethod]
        public void WhatTheCharacterLeavesBehind_IsForgotten()
        {
            const uint TheirSword = 0x80000051;
            const uint Newcomer = 0x70000052;

            // Ten landblocks east, which is a long way out of view.
            const uint There = 0xB3B40019;

            // The player has an item, and so has the other character.
            Send(TestMessages.ItemCreate(Sword, "Sword", Player));
            Send(TestMessages.ItemCreate(TheirSword, "Their Sword", 0, Other, EquipMask.MeleeWeapon));

            // Nothing is out of view while the player stands where it was.
            Assert.AreEqual(0, table.ForgetWhatIsOutOfView(50));
            Assert.AreEqual(0, table.ForgetWhatIsOutOfView(90));

            // The player is teleported away, and something is there.
            Send(TestMessages.PositionUpdate(Player, There, Vector3.Zero, 10, 11, 11));
            Send(TestMessages.ObjectCreate(Newcomer, There, Vector3.One, Quaternion.Identity, AllAt(10)));
            Assert.AreEqual(There, Get(Player).Position.Cell);

            // What was left behind is kept for 25 s from when it is found out of view, as the retail client keeps it.
            Assert.AreEqual(0, table.ForgetWhatIsOutOfView(100));
            Assert.AreEqual(0, table.ForgetWhatIsOutOfView(124));
            Assert.IsTrue(table.Contains(Other));

            // Back in view before then, it starts over.
            Send(TestMessages.PositionUpdate(Player, Here, Vector3.Zero, 10, 12, 12));
            Assert.AreEqual(0, table.ForgetWhatIsOutOfView(126));
            Send(TestMessages.PositionUpdate(Player, There, Vector3.Zero, 10, 13, 13));
            Assert.AreEqual(0, table.ForgetWhatIsOutOfView(130));
            Assert.AreEqual(0, table.ForgetWhatIsOutOfView(154));

            // Then it goes, and what it held goes with it. The player's own things and what is near stay.
            Assert.AreEqual(2, table.ForgetWhatIsOutOfView(155));
            Assert.IsFalse(table.Contains(Other));
            Assert.IsFalse(table.Contains(TheirSword));
            Assert.IsTrue(table.Contains(Player));
            Assert.IsTrue(table.Contains(Sword));
            Assert.IsTrue(table.Contains(Newcomer));
            Assert.AreEqual(3, table.Count);
        }

        /// <summary>
        /// Each property counts its own changes, and one that arrives late isn't applied.
        /// </summary>
        [TestMethod]
        public void APropertyUpdate_AppliesUnlessALaterOneHas()
        {
            Send(RecordingSender.Write(new GameMessagePublicUpdatePropertyInt(10, Other, PropertyInt.Value, 100)));
            Send(RecordingSender.Write(new GameMessagePublicUpdatePropertyInt(9, Other, PropertyInt.Value, 50)));
            Assert.AreEqual(100u, Get(Other).Value);

            // Another property has numbers of its own, and another object too.
            Send(RecordingSender.Write(new GameMessagePublicUpdatePropertyInt(1, Other, PropertyInt.UiEffects, (int)UiEffects.Magical)));
            Assert.AreEqual(UiEffects.Magical, Get(Other).Weenie.UiEffects);
            Send(RecordingSender.Write(new GameMessagePublicUpdatePropertyInt(1, Player, PropertyInt.Value, 7)));
            Assert.AreEqual(7u, Get(Player).Value);

            // The stack size message is numbered with the property.
            Send(RecordingSender.Write(new GameMessagePublicUpdatePropertyInt(1, Other, PropertyInt.MaxStackSize, 100)));
            Send(TestMessages.StackSize(10, Other, 5, 25));
            Send(RecordingSender.Write(new GameMessagePublicUpdatePropertyInt(9, Other, PropertyInt.StackSize, 10)));
            Assert.AreEqual(5u, Get(Other).StackSize);
            Send(RecordingSender.Write(new GameMessagePublicUpdatePropertyInt(11, Other, PropertyInt.StackSize, 10)));
            Send(TestMessages.StackSize(10, Other, 5, 25));
            Assert.AreEqual(10u, Get(Other).StackSize);

            // Described again, the object goes on counting. Made anew, it starts over.
            Send(TestMessages.ObjectCreate(Other, Here, Vector3.One, Quaternion.Identity, SameCreationAt(11)));
            Send(RecordingSender.Write(new GameMessagePublicUpdatePropertyInt(9, Other, PropertyInt.Value, 50)));
            Assert.AreEqual(0u, Get(Other).Value);
            Send(TestMessages.ObjectCreate(Other, Here, Vector3.One, Quaternion.Identity, AllAt(12)));
            Send(RecordingSender.Write(new GameMessagePublicUpdatePropertyInt(9, Other, PropertyInt.Value, 50)));
            Assert.AreEqual(50u, Get(Other).Value);
        }

        private void Send(byte[] data)
        {
            table.Process(Message(data), 0);
        }

        private KnownObject Get(uint objectId)
        {
            Assert.IsTrue(table.TryGet(objectId, out var known));
            return known;
        }

        private static ObjectSequences AllAt(ushort number)
        {
            return new ObjectSequences(number, number, number, number, number, number, number, number, number);
        }

        /// <summary>
        /// The creation the test's objects start with, and every other number at <paramref name="number"/>.
        /// </summary>
        private static ObjectSequences SameCreationAt(ushort number)
        {
            return new ObjectSequences(number, number, number, number, number, number, number, number, 10);
        }

        private static InboundMessage Message(byte[] data)
        {
            return new InboundMessage(GameMessageGroup.SmartboxQueue, data);
        }
    }
}
