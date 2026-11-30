using System;
using System.Numerics;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// The retail client's rules for which creates, deletes and position updates to act on.
    /// </summary>
    [TestClass]
    public class ObjectTableTests
    {
        private const uint Player = 0x50000001;
        private const uint Drudge = 0x80000010;
        private const uint Here = 0xA9B40019;
        private const uint There = 0xA9B4001A;

        private readonly ObjectTable table = new ObjectTable(ObjectTracking.All);
        private double now;

        [TestInitialize]
        public void EnterWorld()
        {
            table.Reset(Player);
        }

        [TestMethod]
        public void ACreate_AddsTheObject()
        {
            Assert.IsFalse(table.Contains(Drudge));
            Assert.IsNull(table.Player);

            Create(Drudge, instance: 1, position: 10, teleport: 0, Here, "Drudge");
            Create(Player, instance: 4, position: 1, teleport: 0, Here, "Me");

            Assert.AreEqual(2, table.Count);
            Assert.IsTrue(table.TryGet(Drudge, out var drudge));
            Assert.AreEqual("Drudge", drudge.Name);
            Assert.AreEqual(Here, drudge.Position.Cell);
            Assert.AreEqual((ushort)1, drudge.InstanceSequence);
            Assert.AreEqual("Me", table.Player.Name);
            Assert.AreEqual(2, table.ToArray().Length);
        }

        [TestMethod]
        public void ANewerCreation_ReplacesTheObject_AndAnOlderOneIsIgnored()
        {
            Create(Drudge, instance: 5, position: 10, teleport: 0, Here, "Second");

            Create(Drudge, instance: 4, position: 99, teleport: 0, There, "First");
            Assert.AreEqual("Second", Get(Drudge).Name);

            Create(Drudge, instance: 6, position: 1, teleport: 0, There, "Third");
            Assert.AreEqual("Third", Get(Drudge).Name);
            Assert.AreEqual(There, Get(Drudge).Position.Cell);
        }

        [TestMethod]
        public void TheSameCreationDescribedAgain_ReplacesTheDescription_ButNotALaterMove()
        {
            Create(Drudge, instance: 5, position: 10, teleport: 0, Here, "Drudge");
            Move(Drudge, instance: 5, position: 12, teleport: 0, There);

            // Described again from before the move.
            Create(Drudge, instance: 5, position: 11, teleport: 0, Here, "Drudge Slinker");
            Assert.AreEqual("Drudge Slinker", Get(Drudge).Name);
            Assert.AreEqual(There, Get(Drudge).Position.Cell);
            Assert.AreEqual((ushort)12, Get(Drudge).PositionSequence);

            // Described again from after it.
            Create(Drudge, instance: 5, position: 13, teleport: 0, Here, "Drudge Slinker");
            Assert.AreEqual(Here, Get(Drudge).Position.Cell);
        }

        [TestMethod]
        public void ADelete_RemovesTheCreationItNames()
        {
            Create(Drudge, instance: 5, position: 10, teleport: 0, Here);

            // A late delete of an earlier creation.
            Delete(Drudge, instance: 4);
            Assert.IsTrue(table.Contains(Drudge));

            Delete(Drudge, instance: 5);
            Assert.IsFalse(table.Contains(Drudge));
        }

        [TestMethod]
        public void ADeleteOfThePlayer_IsIgnored()
        {
            Create(Player, instance: 4, position: 1, teleport: 0, Here);
            Delete(Player, instance: 4);

            Assert.IsNotNull(table.Player);
            Assert.AreEqual(0, table.WaitingCount);
        }

        [TestMethod]
        public void ADeleteThatArrivesBeforeItsCreate_WaitsForIt()
        {
            Delete(Drudge, instance: 5);
            Assert.AreEqual(1, table.WaitingCount);

            // The creation it names is deleted as soon as it arrives.
            Create(Drudge, instance: 5, position: 10, teleport: 0, Here);
            Assert.IsFalse(table.Contains(Drudge));
            Assert.AreEqual(0, table.WaitingCount);

            // A delete that waited for an earlier creation doesn't touch a later one.
            Delete(Drudge, instance: 6);
            Create(Drudge, instance: 7, position: 10, teleport: 0, Here);
            Assert.IsTrue(table.Contains(Drudge));
        }

        [TestMethod]
        public void ADeleteOfALaterCreation_WaitsForIt()
        {
            Create(Drudge, instance: 5, position: 10, teleport: 0, Here);

            Delete(Drudge, instance: 6);
            Assert.IsTrue(table.Contains(Drudge));
            Assert.AreEqual(1, table.WaitingCount);

            Create(Drudge, instance: 6, position: 10, teleport: 0, Here);
            Assert.IsFalse(table.Contains(Drudge));
        }

        [TestMethod]
        public void APositionUpdate_MovesTheObject_IfItIsNewer()
        {
            Create(Drudge, instance: 5, position: 10, teleport: 3, Here);
            var before = Get(Drudge);

            Move(Drudge, instance: 5, position: 11, teleport: 3, There);
            Assert.AreEqual(There, Get(Drudge).Position.Cell);
            Assert.AreEqual((ushort)11, Get(Drudge).PositionSequence);

            // What was read before the move hasn't changed.
            Assert.AreEqual(Here, before.Position.Cell);

            // The same update again, and an older one.
            Move(Drudge, instance: 5, position: 11, teleport: 3, Here);
            Move(Drudge, instance: 5, position: 9, teleport: 3, Here);
            Assert.AreEqual(There, Get(Drudge).Position.Cell);

            // One for an earlier creation of the object.
            Move(Drudge, instance: 4, position: 50, teleport: 3, Here);
            Assert.AreEqual(There, Get(Drudge).Position.Cell);
            Assert.AreEqual(0, table.WaitingCount);
        }

        [TestMethod]
        public void APositionUpdateFromBeforeATeleport_IsIgnored()
        {
            Create(Drudge, instance: 5, position: 10, teleport: 3, Here);

            Move(Drudge, instance: 5, position: 11, teleport: 2, There);
            Assert.AreEqual(Here, Get(Drudge).Position.Cell);

            // A teleport carries a newer teleport number, which later updates must keep up with.
            Move(Drudge, instance: 5, position: 12, teleport: 4, There);
            Assert.AreEqual((ushort)4, Get(Drudge).TeleportSequence);

            Move(Drudge, instance: 5, position: 13, teleport: 3, Here);
            Assert.AreEqual(There, Get(Drudge).Position.Cell);
        }

        [TestMethod]
        public void SequenceNumbers_WrapAround()
        {
            Create(Drudge, instance: 0xFFFF, position: 0xFFFE, teleport: 0, Here);

            Move(Drudge, instance: 0xFFFF, position: 2, teleport: 0, There);
            Assert.AreEqual(There, Get(Drudge).Position.Cell);

            // Half the range back is older, not newer.
            Move(Drudge, instance: 0xFFFF, position: 0x9000, teleport: 0, Here);
            Assert.AreEqual(There, Get(Drudge).Position.Cell);

            // The creation after 0xFFFF is 0.
            Create(Drudge, instance: 0, position: 1, teleport: 0, Here, "Again");
            Assert.AreEqual("Again", Get(Drudge).Name);

            Assert.IsTrue(ObjectSequences.IsNewer(0xFFFF, 0));
            Assert.IsFalse(ObjectSequences.IsNewer(0, 0xFFFF));
            Assert.IsFalse(ObjectSequences.IsNewer(7, 7));
            Assert.IsTrue(ObjectSequences.IsNewer(7, 8));
        }

        [TestMethod]
        public void APositionUpdateThatArrivesBeforeItsCreate_IsAppliedAfterIt()
        {
            Move(Drudge, instance: 5, position: 11, teleport: 0, There);
            Assert.AreEqual(1, table.WaitingCount);

            Create(Drudge, instance: 5, position: 10, teleport: 0, Here);
            Assert.AreEqual(There, Get(Drudge).Position.Cell);
            Assert.AreEqual(0, table.WaitingCount);
        }

        [TestMethod]
        public void AMessageWaitsForItsObject_ForTwentyFiveSeconds()
        {
            Delete(Drudge, instance: 5);

            // Any later message gives the table the time.
            now = 24;
            Create(0x80000099, instance: 1, position: 1, teleport: 0, Here);
            Assert.AreEqual(1, table.WaitingCount);

            now = 31;
            Create(0x8000009A, instance: 1, position: 1, teleport: 0, Here);
            Assert.AreEqual(0, table.WaitingCount);

            Create(Drudge, instance: 5, position: 10, teleport: 0, Here);
            Assert.IsTrue(table.Contains(Drudge));
        }

        [TestMethod]
        public void TrackingTheOwnCharacter_KeepsNothingElse()
        {
            var own = new ObjectTable(ObjectTracking.OwnCharacter);
            own.Reset(Player);

            own.Process(Message(TestMessages.ObjectCreate(Drudge, Here, Vector3.Zero, Quaternion.Identity, Sequences(1, 1, 0))), 0);
            own.Process(Message(TestMessages.PositionUpdate(Drudge, There, Vector3.Zero, 1, 2, 0)), 0);
            own.Process(Message(TestMessages.ObjectDelete(0x80000077, 1)), 0);
            own.Process(Message(TestMessages.ObjectCreate(Player, Here, Vector3.Zero, Quaternion.Identity, Sequences(4, 1, 0))), 0);
            own.Process(Message(TestMessages.PositionUpdate(Player, There, Vector3.Zero, 4, 2, 0)), 0);

            Assert.AreEqual(1, own.Count);
            Assert.AreEqual(There, own.Player.Position.Cell);
            Assert.AreEqual(0, own.WaitingCount);

            var none = new ObjectTable(ObjectTracking.None);
            none.Reset(Player);
            none.Process(Message(TestMessages.ObjectCreate(Player, Here, Vector3.Zero, Quaternion.Identity, Sequences(4, 1, 0))), 0);
            Assert.AreEqual(0, none.Count);
        }

        [TestMethod]
        public void ANewWorldSession_StartsEmpty()
        {
            Create(Drudge, instance: 5, position: 10, teleport: 0, Here);
            Delete(0x80000077, instance: 1);

            table.Reset(Player + 1);
            Assert.AreEqual(0, table.Count);
            Assert.AreEqual(0, table.WaitingCount);
            Assert.AreEqual(Player + 1, table.PlayerId);

            // The server's own word on which object is the player's is taken over the session's.
            table.Process(new InboundMessage(GameMessageGroup.SmartboxQueue, TestMessages.PlayerCreate(Player + 2)), now);
            Assert.AreEqual(Player + 2, table.PlayerId);
        }

        [TestMethod]
        public void AnObjectWithNoPlace_IsKnownButNotInTheWorld()
        {
            Create(Drudge, instance: 1, position: 1, teleport: 0, cell: 0);

            Assert.IsTrue(table.Contains(Drudge));
            Assert.IsFalse(Get(Drudge).Position.IsInWorld);
        }

        [TestMethod]
        public void Distance_CrossesLandblocks()
        {
            var a = new WorldPosition(0xA9B40019, new Vector3(10, 20, 5), Quaternion.Identity);
            var b = new WorldPosition(0xA9B4001A, new Vector3(13, 24, 5), Quaternion.Identity);
            Assert.AreEqual(5.0f, a.DistanceTo(b), 0.001f);

            // One landblock east and one north: 192 metres each way.
            var c = new WorldPosition(0xAAB50001, new Vector3(10, 20, 5), Quaternion.Identity);
            Assert.AreEqual(192.0f * MathF.Sqrt(2), a.DistanceTo(c), 0.01f);
            Assert.AreEqual(a.DistanceTo(c), c.DistanceTo(a), 0.001f);
        }

        private void Create(uint objectId, ushort instance, ushort position, ushort teleport, uint cell, string name = "Object")
        {
            table.Process(Message(TestMessages.ObjectCreate(objectId, cell, new Vector3(1, 2, 3), Quaternion.Identity, Sequences(instance, position, teleport), name)), now);
        }

        private void Move(uint objectId, ushort instance, ushort position, ushort teleport, uint cell)
        {
            table.Process(Message(TestMessages.PositionUpdate(objectId, cell, new Vector3(4, 5, 6), instance, position, teleport)), now);
        }

        private void Delete(uint objectId, ushort instance)
        {
            table.Process(Message(TestMessages.ObjectDelete(objectId, instance)), now);
        }

        private KnownObject Get(uint objectId)
        {
            Assert.IsTrue(table.TryGet(objectId, out var known));
            return known;
        }

        private static ObjectSequences Sequences(ushort instance, ushort position, ushort teleport)
        {
            return new ObjectSequences(position, 0, 0, 0, teleport, 0, 0, 0, instance);
        }

        private static InboundMessage Message(byte[] data)
        {
            return new InboundMessage(GameMessageGroup.SmartboxQueue, data);
        }
    }
}
