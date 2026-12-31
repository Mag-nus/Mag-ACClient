using System;
using System.Numerics;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// The retail client's rules for who holds an item, how many are in a stack, and an object that is picked up.
    /// </summary>
    [TestClass]
    public class ObjectTableInventoryTests
    {
        private const uint Player = 0x50000001;
        private const uint Other = 0x50000002;
        private const uint Sword = 0x80000010;
        private const uint Pack = 0x80000020;
        private const uint Arrows = 0x80000030;
        private const uint Chest = 0x80000040;
        private const uint Here = 0xA9B40019;

        private const uint PublicUpdateInstanceId = 0x02DA;

        private readonly ObjectTable table = new ObjectTable(ObjectTracking.All);

        [TestInitialize]
        public void EnterWorld()
        {
            table.Reset(Player);
            Send(TestMessages.PlayerCreate(Player));
            Send(TestMessages.ObjectCreate(Player, Here, Vector3.Zero, Quaternion.Identity, firstSequence: 1));
        }

        [TestMethod]
        public void AnItem_IsWhereItsCreateSays()
        {
            Send(TestMessages.ItemCreate(Sword, "Sword", containerId: Player, value: 250));
            Send(TestMessages.ItemCreate(Pack, "Pack", containerId: Player));
            Send(TestMessages.ItemCreate(Arrows, "Arrows", containerId: Pack, stackSize: 40, maxStackSize: 250, value: 80));

            Assert.AreEqual(2, table.GetContents(Player).Count);
            Assert.AreEqual(Arrows, table.GetContents(Pack)[0].Id);
            Assert.AreEqual(0, table.GetWielded(Player).Count);
            Assert.AreEqual(0, table.GetContents(0).Count);

            var arrows = Get(Arrows);
            Assert.AreEqual(Pack, arrows.ContainerId);
            Assert.AreEqual(40u, arrows.StackSize);
            Assert.AreEqual(80u, arrows.Value);
            Assert.AreEqual(250u, Get(Sword).Value);
        }

        [TestMethod]
        public void AnItem_FollowsTheServersMoves()
        {
            Send(TestMessages.ItemCreate(Sword, "Sword", containerId: Player));
            Send(TestMessages.ItemCreate(Pack, "Pack", containerId: Player));
            var before = Get(Sword);

            // Into the side pack.
            Send(TestMessages.ItemPutInContainer(Player, 2, Sword, Pack));
            Assert.AreEqual(Pack, Get(Sword).ContainerId);
            Assert.AreEqual(1, table.GetContents(Player).Count);
            Assert.AreEqual(Player, before.ContainerId, "What was read before the move changed.");

            // Into the hand.
            Send(TestMessages.ItemWielded(Player, 3, Sword, EquipMask.MeleeWeapon));
            var wielded = Get(Sword);
            Assert.AreEqual(0u, wielded.ContainerId);
            Assert.AreEqual(Player, wielded.WielderId);
            Assert.AreEqual(EquipMask.MeleeWeapon, wielded.WieldLocation);
            Assert.AreEqual(Sword, table.GetWielded(Player)[0].Id);
            Assert.AreEqual(0, table.GetContents(Pack).Count);

            // Back into the main pack.
            Send(TestMessages.ItemPutInContainer(Player, 4, Sword, Player));
            var packed = Get(Sword);
            Assert.AreEqual(Player, packed.ContainerId);
            Assert.AreEqual(0u, packed.WielderId);
            Assert.AreEqual(EquipMask.None, packed.WieldLocation);

            // Onto the ground.
            Send(TestMessages.ItemPutInWorld(Player, 5, Sword));
            Assert.AreEqual(0u, Get(Sword).ContainerId);
            Assert.AreEqual(0, table.GetContents(Player).Count - 1);

            // Out of the inventory.
            Send(TestMessages.ItemRemoved(Pack));
            Assert.AreEqual(0u, Get(Pack).ContainerId);
            Assert.IsTrue(table.Contains(Sword));
        }

        [TestMethod]
        public void AMove_LeavesAnotherWielderAlone_AndAMoveOfAnUnknownItemDoesNothing()
        {
            // Someone else's sword: the retail client only follows what its own character wields.
            Send(TestMessages.ItemCreate(Sword, "Sword", containerId: 0, wielderId: Other, location: EquipMask.MeleeWeapon));
            Send(TestMessages.ItemPutInContainer(Player, 2, Sword, Chest));

            Assert.AreEqual(Chest, Get(Sword).ContainerId);
            Assert.AreEqual(Other, Get(Sword).WielderId);

            Send(TestMessages.ItemPutInContainer(Player, 3, Arrows, Player));
            Send(TestMessages.ItemRemoved(Arrows));
            Assert.IsFalse(table.Contains(Arrows));
            Assert.AreEqual(0, table.WaitingCount);

            // The character's own object is never removed.
            Send(TestMessages.ItemRemoved(Player));
            Assert.IsNotNull(table.Player);
        }

        [TestMethod]
        public void APickup_TakesTheObjectOutOfTheWorld()
        {
            Send(TestMessages.ObjectCreate(Sword, Here, new Vector3(1, 2, 3), Quaternion.Identity, Sequences(instance: 4, position: 10), "Sword"));
            Assert.AreEqual(Here, Get(Sword).Position.Cell);

            // An older move, and another creation, do nothing.
            Send(TestMessages.Pickup(Sword, instance: 4, position: 10));
            Send(TestMessages.Pickup(Sword, instance: 3, position: 50));
            Assert.AreEqual(Here, Get(Sword).Position.Cell);

            Send(TestMessages.Pickup(Sword, instance: 4, position: 11));
            Assert.AreEqual(0u, Get(Sword).Position.Cell);
            Assert.AreEqual((ushort)11, Get(Sword).PositionSequence);
            Assert.IsFalse(Get(Sword).Position.IsInWorld);

            // A position update from before the pickup doesn't put it back.
            Send(TestMessages.PositionUpdate(Sword, Here, Vector3.One, instance: 4, position: 11, teleport: 0));
            Assert.AreEqual(0u, Get(Sword).Position.Cell);
        }

        [TestMethod]
        public void APickup_WaitsForItsObject()
        {
            Send(TestMessages.Pickup(Sword, instance: 4, position: 11));
            Assert.AreEqual(1, table.WaitingCount);

            Send(TestMessages.ObjectCreate(Sword, Here, new Vector3(1, 2, 3), Quaternion.Identity, Sequences(instance: 4, position: 10), "Sword"));
            Assert.AreEqual(0, table.WaitingCount);
            Assert.AreEqual(0u, Get(Sword).Position.Cell);
        }

        [TestMethod]
        public void AStack_FollowsItsSize()
        {
            Send(TestMessages.ItemCreate(Arrows, "Arrows", containerId: Player, stackSize: 40, maxStackSize: 250, value: 80));

            Send(TestMessages.StackSize(5, Arrows, 39, 78));
            Assert.AreEqual(39u, Get(Arrows).StackSize);
            Assert.AreEqual(78u, Get(Arrows).Value);

            // Older than the last, then more than the stack holds.
            Send(TestMessages.StackSize(4, Arrows, 100, 200));
            Assert.AreEqual(39u, Get(Arrows).StackSize);

            Send(TestMessages.StackSize(6, Arrows, 251, 502));
            Assert.AreEqual(39u, Get(Arrows).StackSize);

            Send(TestMessages.StackSize(7, Arrows, 250, 500));
            Assert.AreEqual(250u, Get(Arrows).StackSize);
            Assert.AreEqual(500u, Get(Arrows).Value);

            // A stack that isn't known.
            Send(TestMessages.StackSize(1, Sword, 2, 2));
            Assert.IsFalse(table.Contains(Sword));
        }

        [TestMethod]
        public void APublicUpdate_SaysWhoHoldsSomethingThatIsntThePlayers()
        {
            Send(TestMessages.ObjectCreate(Sword, Here, new Vector3(1, 2, 3), Quaternion.Identity, Sequences(instance: 1, position: 1), "Sword"));

            Send(TestMessages.PublicUpdate(PublicUpdateInstanceId, 3, Sword, (uint)PropertyInstanceId.Container, writer => writer.Write(Chest)));
            Assert.AreEqual(Chest, Get(Sword).ContainerId);

            // Older than the last.
            Send(TestMessages.PublicUpdate(PublicUpdateInstanceId, 2, Sword, (uint)PropertyInstanceId.Container, writer => writer.Write(0u)));
            Assert.AreEqual(Chest, Get(Sword).ContainerId);

            // The wielder has a sequence of its own.
            Send(TestMessages.PublicUpdate(PublicUpdateInstanceId, 1, Sword, (uint)PropertyInstanceId.Wielder, writer => writer.Write(Other)));
            Assert.AreEqual(Other, Get(Sword).WielderId);

            // Another property, and another object.
            Send(TestMessages.PublicUpdate(PublicUpdateInstanceId, 9, Sword, (uint)PropertyInstanceId.HouseOwner, writer => writer.Write(Player)));
            Send(TestMessages.PublicUpdate(PublicUpdateInstanceId, 9, Arrows, (uint)PropertyInstanceId.Container, writer => writer.Write(Player)));
            Assert.AreEqual(Chest, Get(Sword).ContainerId);
            Assert.IsFalse(table.Contains(Arrows));
        }

        [TestMethod]
        public void APublicUpdate_DoesntMoveWhatThePlayerHolds()
        {
            Send(TestMessages.ItemCreate(Pack, "Pack", containerId: Player));
            Send(TestMessages.ItemCreate(Sword, "Sword", containerId: Pack));
            Send(TestMessages.ItemCreate(Arrows, "Arrows", containerId: 0, wielderId: Player, location: EquipMask.MissileAmmo));

            // The retail client goes by the item moves for these.
            Send(TestMessages.PublicUpdate(PublicUpdateInstanceId, 1, Pack, (uint)PropertyInstanceId.Container, writer => writer.Write(Chest)));
            Send(TestMessages.PublicUpdate(PublicUpdateInstanceId, 1, Sword, (uint)PropertyInstanceId.Container, writer => writer.Write(Chest)));
            Send(TestMessages.PublicUpdate(PublicUpdateInstanceId, 1, Arrows, (uint)PropertyInstanceId.Wielder, writer => writer.Write(Other)));

            Assert.AreEqual(Player, Get(Pack).ContainerId);
            Assert.AreEqual(Pack, Get(Sword).ContainerId);
            Assert.AreEqual(Player, Get(Arrows).WielderId);
        }

        [TestMethod]
        public void APropertyUpdate_ChangesTheObjectsDescription()
        {
            Send(TestMessages.ObjectCreate(Sword, Here, new Vector3(1, 2, 3), Quaternion.Identity, Sequences(instance: 1, position: 1), "Sword"));

            SendInt(PropertyInt.PlayerKillerStatus, (int)PlayerKillerStatus.PK);
            SendInt(PropertyInt.RadarBlipColor, (int)RadarColor.Red);
            SendInt(PropertyInt.ShowableOnRadar, (int)RadarBehavior.ShowAlways);
            Send(TestMessages.PublicUpdate((uint)GameMessageOpcode.PublicUpdatePropertyBool, 1, Sword, (uint)PropertyBool.Locked, writer => writer.Write(0u)));
            Send(TestMessages.PublicUpdate((uint)GameMessageOpcode.PublicUpdatePropertyDataID, 1, Sword, (uint)PropertyDataId.Icon, writer => writer.Write(0x06001234u)));
            Send(TestMessages.PublicUpdate(PublicUpdateInstanceId, 1, Sword, (uint)PropertyInstanceId.Monarch, writer => writer.Write(Other)));

            var weenie = Get(Sword).Weenie;
            Assert.IsTrue(weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.PlayerKiller | ObjectDescriptionFlag.Openable));
            Assert.AreEqual(RadarColor.Red, weenie.RadarColor);
            Assert.AreEqual(RadarBehavior.ShowAlways, weenie.RadarBehavior);
            Assert.AreEqual(0x06001234u, weenie.IconId);
            Assert.AreEqual(Other, weenie.MonarchId);

            SendInt(PropertyInt.PlayerKillerStatus, (int)PlayerKillerStatus.PKLite);
            var flags = Get(Sword).Weenie.ObjectFlags;
            Assert.IsTrue(flags.HasFlag(ObjectDescriptionFlag.PkLiteStatus));
            Assert.IsFalse(flags.HasFlag(ObjectDescriptionFlag.PlayerKiller));

            // A private update is about the player's own character.
            Send(TestMessages.PrivateUpdate((uint)GameMessageOpcode.PrivateUpdatePropertyInt, 1, (uint)PropertyInt.PlayerKillerStatus,
                writer => writer.Write((int)PlayerKillerStatus.Free)));
            Assert.IsTrue(Get(Player).Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.FreePkStatus));

            void SendInt(PropertyInt property, int value)
            {
                Send(TestMessages.PublicUpdate((uint)GameMessageOpcode.PublicUpdatePropertyInt, 1, Sword, (uint)property, writer => writer.Write(value)));
            }
        }

        [TestMethod]
        public void WhatIsInAClosedContainer_IsForgottenAfterAWhile()
        {
            Send(TestMessages.ObjectCreate(Chest, Here, Vector3.One, Quaternion.Identity, Sequences(instance: 1, position: 1), "Chest"));
            Send(TestMessages.ItemCreate(Sword, "Sword", containerId: Chest));
            Send(TestMessages.ItemCreate(Pack, "Sack", containerId: Chest));
            Send(TestMessages.ItemCreate(Arrows, "Arrows", containerId: Pack));

            // As long as it is open, for good.
            Assert.AreEqual(0, table.ForgetWhatIsOutOfView(100));
            Assert.AreEqual(0, table.ForgetWhatIsOutOfView(200));

            // Opened again in time, it is all kept.
            table.CloseContents(Chest);
            Assert.AreEqual(0, table.ForgetWhatIsOutOfView(200));
            Send(TestMessages.ViewContents(Player, 2, Chest, Sword, Pack));
            Assert.AreEqual(0, table.ForgetWhatIsOutOfView(230));

            // What the character has taken by then is kept, and what is in the sack goes with it.
            table.CloseContents(Chest);
            Assert.AreEqual(0, table.ForgetWhatIsOutOfView(300));
            Send(TestMessages.ItemPutInContainer(Player, 3, Sword, Player));
            Assert.AreEqual(0, table.ForgetWhatIsOutOfView(324));
            Assert.AreEqual(2, table.ForgetWhatIsOutOfView(326));
            Assert.IsTrue(table.Contains(Sword));
            Assert.IsTrue(table.Contains(Chest));
            Assert.IsFalse(table.Contains(Arrows));
        }

        [TestMethod]
        public void AListOfAContainer_IsAllThereIsInIt()
        {
            Send(TestMessages.ObjectCreate(Chest, Here, Vector3.One, Quaternion.Identity, Sequences(instance: 1, position: 1), "Chest"));
            Send(TestMessages.ItemCreate(Sword, "Sword", containerId: Chest));
            Send(TestMessages.ItemCreate(Arrows, "Arrows", containerId: Chest));

            // Somebody else has had the sword.
            Send(TestMessages.ViewContents(Player, 2, Chest, Arrows));
            Assert.IsFalse(table.Contains(Sword));
            Assert.AreEqual(1, table.GetContents(Chest).Count);

            // The character's own packs are followed move by move, and a list takes nothing out of them.
            Send(TestMessages.ItemCreate(Pack, "Pack", containerId: Player));
            Send(TestMessages.ItemCreate(Sword, "Sword", containerId: Pack));
            Send(TestMessages.ViewContents(Player, 3, Pack));
            Assert.AreEqual(1, table.GetContents(Pack).Count);
        }

        [TestMethod]
        public void ALock_ShowsInTheObjectsFlags()
        {
            Send(TestMessages.ObjectCreate(Chest, Here, Vector3.One, Quaternion.Identity, Sequences(instance: 1, position: 1), "Chest", ItemType.Container, ObjectDescriptionFlag.Stuck));

            SetLocked(1, 0);
            Assert.AreEqual(ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Openable, Get(Chest).Weenie.ObjectFlags);

            SetLocked(3, 1);
            Assert.AreEqual(ObjectDescriptionFlag.Stuck, Get(Chest).Weenie.ObjectFlags);

            // Older than the last.
            SetLocked(2, 0);
            Assert.AreEqual(ObjectDescriptionFlag.Stuck, Get(Chest).Weenie.ObjectFlags);
        }

        private void SetLocked(byte sequence, uint value)
        {
            Send(TestMessages.PublicUpdate((uint)GameMessageOpcode.PublicUpdatePropertyBool, sequence, Chest, (uint)PropertyBool.Locked, writer => writer.Write(value)));
        }

        /// <summary>
        /// Two players may fight when both are player killers of the same kind, which the server says of each as it changes.
        /// </summary>
        [TestMethod]
        public void APlayerKillersStatus_DecidesWhoMayBeAttacked()
        {
            const ObjectDescriptionFlag Flags = ObjectDescriptionFlag.Player | ObjectDescriptionFlag.Attackable;

            Send(TestMessages.ObjectCreate(Other, Here, Vector3.One, Quaternion.Identity, Sequences(instance: 1, position: 1), "A player", ItemType.Creature, Flags));
            var ownFlags = Get(Player).Weenie.ObjectFlags;
            Assert.IsFalse(CombatRules.IsAttackable(table, Other));

            SetStatusOfOther(1, PlayerKillerStatus.PKLite);
            Assert.AreEqual(Flags | ObjectDescriptionFlag.PkLiteStatus, Get(Other).Weenie.ObjectFlags);
            Assert.IsFalse(CombatRules.IsAttackable(table, Other));

            SetOwnStatus(1, PlayerKillerStatus.PK);
            Assert.AreEqual(ownFlags | ObjectDescriptionFlag.PlayerKiller, Get(Player).Weenie.ObjectFlags);
            Assert.IsFalse(CombatRules.IsAttackable(table, Other));

            SetOwnStatus(2, PlayerKillerStatus.PKLite);
            Assert.IsTrue(CombatRules.IsAttackable(table, Other));

            SetStatusOfOther(3, PlayerKillerStatus.NPK);
            Assert.AreEqual(Flags, Get(Other).Weenie.ObjectFlags);
            Assert.IsFalse(CombatRules.IsAttackable(table, Other));

            // Older than the last.
            SetStatusOfOther(2, PlayerKillerStatus.PKLite);
            Assert.IsFalse(CombatRules.IsAttackable(table, Other));

            // Anybody may attack one of these.
            SetStatusOfOther(4, PlayerKillerStatus.Free);
            Assert.IsTrue(CombatRules.IsAttackable(table, Other));
        }

        private void SetStatusOfOther(byte sequence, PlayerKillerStatus status)
        {
            Send(TestMessages.PublicUpdate((uint)GameMessageOpcode.PublicUpdatePropertyInt, sequence, Other, (uint)PropertyInt.PlayerKillerStatus, writer => writer.Write((uint)status)));
        }

        private void SetOwnStatus(byte sequence, PlayerKillerStatus status)
        {
            Send(TestMessages.PrivateUpdate((uint)GameMessageOpcode.PrivateUpdatePropertyInt, sequence, (uint)PropertyInt.PlayerKillerStatus, writer => writer.Write((uint)status)));
        }

        [TestMethod]
        public void TrackingTheOwnCharacter_FollowsNoItems()
        {
            var own = new ObjectTable(ObjectTracking.OwnCharacter);
            own.Reset(Player);
            own.Process(Message(TestMessages.PlayerCreate(Player)), 0);
            own.Process(Message(TestMessages.ObjectCreate(Player, Here, Vector3.Zero, Quaternion.Identity, firstSequence: 1)), 0);
            own.Process(Message(TestMessages.ItemCreate(Sword, "Sword", containerId: Player)), 0);
            own.Process(Message(TestMessages.ItemPutInContainer(Player, 2, Sword, Pack)), 0);
            own.Process(Message(TestMessages.Pickup(Sword, 1, 5)), 0);
            own.Process(Message(TestMessages.StackSize(1, Sword, 2, 2)), 0);

            Assert.AreEqual(1, own.Count);
            Assert.AreEqual(0, own.WaitingCount);
            Assert.AreEqual(0, own.GetContents(Player).Count);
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

        private static ObjectSequences Sequences(ushort instance, ushort position)
        {
            return new ObjectSequences(position, 0, 0, 0, 0, 0, 0, 0, instance);
        }

        private static InboundMessage Message(byte[] data)
        {
            return new InboundMessage(GameMessageGroup.SmartboxQueue, data);
        }

        [TestMethod]
        public void APublicUpdate_ThatPutsAnItemInThePlayersPack_MovesIt()
        {
            Send(TestMessages.ItemCreate(Sword, "Sword", containerId: Chest));

            Send(TestMessages.PublicUpdate(PublicUpdateInstanceId, 1, Sword, (uint)PropertyInstanceId.Container, writer => writer.Write(Player)));

            Assert.AreEqual(Player, Get(Sword).ContainerId);
            Assert.AreEqual(Sword, table.GetContents(Player)[0].Id);
        }

        [TestMethod]
        public void APublicUpdate_LeavesTheItemOfTheRequestInHandToTheServersAnswer()
        {
            Send(TestMessages.ItemCreate(Sword, "Sword", containerId: Chest));
            table.RequestedItem = () => Sword;

            Send(TestMessages.PublicUpdate(PublicUpdateInstanceId, 1, Sword, (uint)PropertyInstanceId.Container, writer => writer.Write(Player)));
            Send(TestMessages.PublicUpdate(PublicUpdateInstanceId, 1, Sword, (uint)PropertyInstanceId.Wielder, writer => writer.Write(Other)));

            Assert.AreEqual(Chest, Get(Sword).ContainerId);
            Assert.AreEqual(0u, Get(Sword).WielderId);
        }
    }
}
