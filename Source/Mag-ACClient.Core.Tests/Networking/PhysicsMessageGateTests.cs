using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client;
using ACE.Networking.Common;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests.Networking
{
    [TestClass]
    public class PhysicsMessageGateTests
    {
        private const uint Player = 0x50000001;

        private readonly PhysicsMessageGate gate = new PhysicsMessageGate();

        [TestMethod]
        public void MessagesAboutObjects_WaitForThePlayerToBeNamed()
        {
            Assert.AreEqual(0, Pass(GameMessageGroup.SmartboxQueue, TestMessages.ObjectCreate(Player)).Count);
            Assert.AreEqual(0, Pass(GameMessageGroup.SmartboxQueue, TestMessages.ObjectCreate(0x80000001)).Count);
            Assert.AreEqual(2, gate.HeldCount);

            // The player create goes first, then what was held, in the order it came.
            var released = Pass(GameMessageGroup.SmartboxQueue, TestMessages.PlayerCreate(Player));
            CollectionAssert.AreEqual(new uint[] { 0xF746, 0xF745, 0xF745 }, released.Select(m => m.Opcode).ToArray());
            Assert.AreEqual(Player, BitConverter.ToUInt32(released[1].Data.Span.Slice(4)));
            Assert.AreEqual(0, gate.HeldCount);

            // After that nothing is held.
            Assert.AreEqual(1, Pass(GameMessageGroup.SmartboxQueue, TestMessages.ObjectCreate(0x80000002)).Count);
        }

        [TestMethod]
        public void OtherQueues_ArentHeld()
        {
            Assert.AreEqual(1, Pass(GameMessageGroup.UIQueue, TestMessages.PlayerDescription(Player)).Count);
            Assert.AreEqual(1, Pass(GameMessageGroup.DatabaseQueue, TestMessages.Interrogation()).Count);

            // An object create on another queue isn't the physics queue's.
            Assert.AreEqual(1, Pass(GameMessageGroup.UIQueue, TestMessages.ObjectCreate(Player)).Count);
            Assert.AreEqual(0, gate.HeldCount);
        }

        [TestMethod]
        public void ANewWorldSession_WaitsAgain()
        {
            Pass(GameMessageGroup.SmartboxQueue, TestMessages.PlayerCreate(Player));
            Assert.AreEqual(1, Pass(GameMessageGroup.SmartboxQueue, TestMessages.ObjectCreate(Player)).Count);

            gate.Reset();
            Assert.AreEqual(0, Pass(GameMessageGroup.SmartboxQueue, TestMessages.ObjectCreate(Player)).Count);
            Assert.AreEqual(2, Pass(GameMessageGroup.SmartboxQueue, TestMessages.PlayerCreate(Player)).Count);
        }

        private List<InboundMessage> Pass(GameMessageGroup queue, byte[] message)
        {
            var ready = new List<InboundMessage>();
            gate.Process(new InboundMessage(queue, message), ready);
            return ready;
        }
    }
}
