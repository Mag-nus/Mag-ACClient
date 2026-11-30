using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client;
using ACE.Networking.Common;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// Sends messages both ways through a link that loses datagrams at random, on a test clock.
    /// The losses come from a fixed seed, so a failure repeats.
    /// </summary>
    [TestClass]
    public class LossyExchangeTests
    {
        private const int MessageCount = 150;
        private const double Tick = 0.05;

        [TestMethod]
        [DataRow(0.0)]
        [DataRow(0.05)]
        [DataRow(0.2)]
        [DataRow(0.4)]
        public void EveryMessageArrives_BothWays(double loss)
        {
            var random = new Random(20261129);
            var harness = new Harness();
            harness.Connect();

            var server = new ReliableServer(harness.Server, harness.Now);
            var fromClient = new List<byte[]>();
            var fromServer = new List<byte[]>();
            var lost = 0;
            var time = 0.3;

            for (var tick = 0; time < 600; tick++, time += Tick)
            {
                harness.AdvanceTo(time);

                // A new interval every half second, as a retail server has, so the client reports Flow too.
                harness.Server.Interval = (ushort)(100 + time * 2);

                if (tick % 2 == 0 && fromClient.Count < MessageCount)
                {
                    fromClient.Add(MakeMessage(random, fromClient.Count));
                    harness.Send(fromClient.Last(), GameMessageGroup.WeenieQueue);
                }
                else if (tick % 2 == 1 && fromServer.Count < MessageCount)
                {
                    fromServer.Add(MakeMessage(random, fromServer.Count));
                    server.SendMessage(fromServer.Last());
                }

                server.Update(time);

                foreach (var datagram in harness.Host.TakeSent())
                {
                    if (random.NextDouble() >= loss)
                        server.OnDatagram(datagram.Data);
                    else
                        lost++;
                }

                var toClient = server.Outbox.ToArray();
                server.Outbox.Clear();

                foreach (var datagram in toClient)
                {
                    if (random.NextDouble() >= loss)
                        harness.Deliver(datagram);
                    else
                        lost++;
                }

                if (server.Received.Count == MessageCount && harness.Host.Messages.Count == MessageCount)
                    break;
            }

            Console.WriteLine($"loss {loss:P0}: done at {time:F1} s, {lost} datagrams lost, {harness.Protocol.PacketsResent} resent by the client, " +
                $"{harness.Protocol.DatagramsDropped} dropped by the client");

            CollectionAssert.AreEquivalent(Describe(fromClient), Describe(server.Received), "Not every message reached the server.");
            CollectionAssert.AreEquivalent(Describe(fromServer), Describe(harness.Host.Messages.Select(m => m.Data.ToArray())), "Not every message reached the client.");

            Assert.AreEqual(ClientConnectionState.Connected, harness.Protocol.State);
            Assert.AreEqual(0, harness.Protocol.ChecksumFailures);
            Assert.AreEqual(0, harness.Protocol.PartialMessages);
            Assert.AreEqual(0, server.Rejections);

            if (loss >= 0.2)
                Assert.IsTrue(harness.Protocol.PacketsResent > 0);
        }

        /// <summary>
        /// Mostly short messages, and every tenth one long enough to need several fragments.
        /// </summary>
        private static byte[] MakeMessage(Random random, int index)
        {
            var message = new byte[index % 10 == 9 ? random.Next(500, 1500) : random.Next(8, 200)];
            random.NextBytes(message);
            BitConverter.TryWriteBytes(message, index);
            return message;
        }

        private static List<string> Describe(IEnumerable<byte[]> messages)
        {
            return messages.Select(Convert.ToHexString).ToList();
        }
    }
}
