using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;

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
        /// Hands the orderer an event for the player, and returns the stamps of the events it lets out.
        /// </summary>
        private uint[] Event(uint stamp)
        {
            return Stamps(Process(new InboundMessage(GameMessageGroup.UIQueue, TestMessages.GameEvent(Player, stamp))));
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
