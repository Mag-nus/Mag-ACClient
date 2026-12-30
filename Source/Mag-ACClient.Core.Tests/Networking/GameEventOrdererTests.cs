using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests.Networking
{
    [TestClass]
    public class GameEventOrdererTests
    {
        private const uint Player = 0x50000001;

        private readonly GameEventOrderer orderer = new GameEventOrderer();
        // Not zero: like retail, the orderer reads a hold time of zero as "not holding".
        private double now = 1000;

        [TestInitialize]
        public void EnterWorld()
        {
            orderer.Reset(Player);
        }

        [TestMethod]
        public void EventsInOrder_PassStraightThrough()
        {
            Created(Player);

            CollectionAssert.AreEqual(new uint[] { 1 }, Event(1));
            CollectionAssert.AreEqual(new uint[] { 2 }, Event(2));
            CollectionAssert.AreEqual(new uint[] { 3 }, Event(3));
            Assert.AreEqual(0, orderer.HeldCount);
        }

        [TestMethod]
        public void ALaterEvent_WaitsForTheOnesBeforeIt()
        {
            Created(Player);
            Event(1);

            // 2 was lost and is on its way again.
            Assert.AreEqual(0, Event(4).Length);
            Assert.AreEqual(0, Event(3).Length);
            Assert.AreEqual(2, orderer.HeldCount);

            CollectionAssert.AreEqual(new uint[] { 2, 3, 4 }, Event(2));
            Assert.AreEqual(0, orderer.HeldCount);

            CollectionAssert.AreEqual(new uint[] { 5 }, Event(5));
        }

        [TestMethod]
        public void AnEarlierEvent_IsDropped()
        {
            Created(Player);
            Event(1);
            Event(2);

            Assert.AreEqual(0, Event(2).Length);
            Assert.AreEqual(0, Event(1).Length);
            Assert.AreEqual(2, orderer.DroppedCount);

            CollectionAssert.AreEqual(new uint[] { 3 }, Event(3));
        }

        [TestMethod]
        public void Events_WaitForThePlayersObject()
        {
            // The description and what follows it can arrive before the object they are for.
            Assert.AreEqual(0, Event(2).Length);
            Assert.AreEqual(0, Event(1).Length);
            Assert.AreEqual(2, orderer.HeldCount);

            // The create message itself comes out first, then the events, in order.
            var ready = Process(new InboundMessage(GameMessageGroup.SmartboxQueue, TestMessages.ObjectCreate(Player)));
            Assert.AreEqual((uint)GameMessageOpcode.ObjectCreate, ready[0].Opcode);
            CollectionAssert.AreEqual(new uint[] { 1, 2 }, Stamps(ready));
            Assert.AreEqual(0, orderer.HeldCount);

            CollectionAssert.AreEqual(new uint[] { 3 }, Event(3));
        }

        [TestMethod]
        public void TheFirstEvent_MustBeTheFirstOne()
        {
            Created(Player);

            // Stamp 1 hasn't come, so nothing can.
            Assert.AreEqual(0, Event(2).Length);
            CollectionAssert.AreEqual(new uint[] { 1, 2 }, Event(1));
        }

        [TestMethod]
        public void OtherMessages_AreNeverHeld()
        {
            // Not a game event, a game event on another queue, and one for no object.
            Assert.AreEqual(1, Process(new InboundMessage(GameMessageGroup.UIQueue, TestMessages.ServerName("Test", 1, 2))).Count);
            Assert.AreEqual(1, Process(new InboundMessage(GameMessageGroup.SmartboxQueue, TestMessages.GameEvent(Player, 9))).Count);
            Assert.AreEqual(1, Process(new InboundMessage(GameMessageGroup.UIQueue, TestMessages.GameEvent(0, 9))).Count);

            // Another object's creation doesn't release the player's events.
            Event(1);
            Assert.AreEqual(1, Process(new InboundMessage(GameMessageGroup.SmartboxQueue, TestMessages.ObjectCreate(Player + 1))).Count);
            Assert.AreEqual(1, orderer.HeldCount);
        }

        [TestMethod]
        public void AMissingEvent_IsGivenUpAfterTwentyWaitFiveMinutes()
        {
            Created(Player);
            Event(1);

            // 2 never comes. 3 to 21 are held: 19 of them.
            for (uint stamp = 3; stamp <= 21; stamp++)
                Assert.AreEqual(0, Event(stamp).Length);

            // The twentieth, but not yet five minutes.
            now += 299;
            Assert.AreEqual(0, Event(22).Length);
            Assert.AreEqual(20, orderer.HeldCount);

            // The next one to arrive after five minutes gives up on 2 and frees everything.
            now += 2;
            var released = Event(23);
            CollectionAssert.AreEqual(Enumerable.Range(3, 21).Select(i => (uint)i).ToArray(), released);
            Assert.AreEqual(1, orderer.SkippedCount);
            Assert.AreEqual(0, orderer.HeldCount);

            CollectionAssert.AreEqual(new uint[] { 24 }, Event(24));
        }

        [TestMethod]
        public void ANewWorldSession_StartsAtOneAgain()
        {
            Created(Player);
            Event(1);
            Event(2);
            Event(5);

            orderer.Reset(Player + 1);
            Assert.AreEqual(0, orderer.HeldCount);

            Created(Player + 1);
            CollectionAssert.AreEqual(new uint[] { 1 }, Stamps(Process(new InboundMessage(GameMessageGroup.UIQueue, TestMessages.GameEvent(Player + 1, 1)))));
        }

        [TestMethod]
        public void ADeleteOfThePlayer_ChangesNothing()
        {
            Created(Player);
            Event(1);

            // Retail servers send one during some logins.
            Assert.AreEqual(1, Process(new InboundMessage(GameMessageGroup.SmartboxQueue, TestMessages.ObjectDelete(Player, 0))).Count);
            CollectionAssert.AreEqual(new uint[] { 2 }, Event(2));
        }

        [TestMethod]
        public void AnUpdateOfThePlayer_CountsAsItsCreation_AndTheCountGoesOn()
        {
            Assert.AreEqual(0, Event(1).Length);
            CollectionAssert.AreEqual(new uint[] { 1 }, UpdatePlayer());

            UpdatePlayer();
            CollectionAssert.AreEqual(new uint[] { 2 }, Event(2));
        }

        [TestMethod]
        public void AfterAnUpdateOfThePlayer_TheServerMayCountFromOneAgain()
        {
            Created(Player);
            for (uint stamp = 1; stamp <= 5; stamp++)
                Event(stamp);

            // One that never comes before the update leaves another held.
            Event(7);
            UpdatePlayer();

            // Sent before the update, it comes after it. The new count's first event was lost and is on its way again.
            CollectionAssert.AreEqual(new uint[] { 6, 7 }, Event(6));
            Event(9);
            Assert.AreEqual(0, Event(2).Length);
            Assert.AreEqual(2, orderer.HeldCount);
            CollectionAssert.AreEqual(new uint[] { 1, 2 }, Event(1));
            Assert.AreEqual(0, orderer.HeldCount);

            for (uint stamp = 3; stamp <= 10; stamp++)
                CollectionAssert.AreEqual(new[] { stamp }, Event(stamp));

            // Only another update starts it over again.
            Assert.AreEqual(0, Event(1).Length);
            Assert.AreEqual(1, orderer.DroppedCount);
            UpdatePlayer();
            CollectionAssert.AreEqual(new uint[] { 1 }, Event(1));
        }

        private uint[] UpdatePlayer()
        {
            var update = TestMessages.ObjectCreate(Player);
            BitConverter.TryWriteBytes(update, (uint)GameMessageOpcode.UpdateObject);

            return Stamps(Process(new InboundMessage(GameMessageGroup.SmartboxQueue, update)));
        }

        [TestMethod]
        public void EventsOfAnotherObject_WaitForItAndStartOverWithIt()
        {
            const uint chest = 0x80000001;

            // Its events wait for its creation, apart from the player's.
            Assert.AreEqual(0, Event(1, chest).Length);
            CollectionAssert.AreEqual(new uint[] { 1 }, Created(chest, instance: 5));
            CollectionAssert.AreEqual(new uint[] { 2 }, Event(2, chest));

            // A delete of an earlier creation is ignored, and so is an earlier creation.
            Process(new InboundMessage(GameMessageGroup.SmartboxQueue, TestMessages.ObjectDelete(chest, 4)));
            Created(chest, instance: 4);
            CollectionAssert.AreEqual(new uint[] { 3 }, Event(3, chest));

            // A later creation counts from 1.
            Created(chest, instance: 6);
            CollectionAssert.AreEqual(new uint[] { 1 }, Event(1, chest));

            // Once it is gone its events wait again.
            Process(new InboundMessage(GameMessageGroup.SmartboxQueue, TestMessages.ObjectDelete(chest, 6)));
            Assert.AreEqual(0, Event(2, chest).Length);
            Assert.AreEqual(1, orderer.HeldCount);
        }

        private uint[] Created(uint objectId, ushort instance)
        {
            var sequences = new ObjectSequences { Instance = instance };

            return Stamps(Process(new InboundMessage(GameMessageGroup.SmartboxQueue, TestMessages.ObjectCreate(objectId, 0, Vector3.Zero, Quaternion.Identity, sequences))));
        }

        private void Created(uint objectId)
        {
            Process(new InboundMessage(GameMessageGroup.SmartboxQueue, TestMessages.ObjectCreate(objectId)));
        }

        [TestMethod]
        public void AHeldEvent_IsACopy()
        {
            var buffer = TestMessages.GameEvent(Player, 1);
            var sent = (byte[])buffer.Clone();
            var released = new List<InboundMessage>();

            Assert.IsFalse(orderer.Process(new ArrivedMessage(GameMessageGroup.UIQueue, buffer), now, released));

            // The connection puts the next message in the same buffer.
            Array.Clear(buffer);
            Assert.IsTrue(orderer.Process(new ArrivedMessage(GameMessageGroup.SmartboxQueue, TestMessages.ObjectCreate(Player)), now, released));
            CollectionAssert.AreEqual(sent, released.Single().Data.ToArray());
        }

        /// <summary>
        /// Hands the orderer an event for an object, by default the player, and returns the stamps of the events it lets out.
        /// </summary>
        private uint[] Event(uint stamp, uint objectId = Player)
        {
            return Stamps(Process(new InboundMessage(GameMessageGroup.UIQueue, TestMessages.GameEvent(objectId, stamp))));
        }

        private List<InboundMessage> Process(InboundMessage message)
        {
            var delivered = new List<InboundMessage>();

            if (orderer.Process(message, now, delivered))
                delivered.Insert(0, message);

            return delivered;
        }

        private static uint[] Stamps(List<InboundMessage> messages)
        {
            return messages.Where(m => m.Opcode == (uint)GameMessageOpcode.GameEvent).Select(m => BitConverter.ToUInt32(m.Data.Span.Slice(8, 4))).ToArray();
        }
    }
}
