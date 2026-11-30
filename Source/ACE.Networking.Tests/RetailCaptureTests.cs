using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client.Protocol;
using ACE.Networking.Common;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// Runs whole retail sessions, both directions, through the parser, the checksum key bookkeeping and the fragment assembler.
    /// The connect request carries both seeds in the clear, so every checksum in a capture can be checked.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailCaptureTests
    {
        /// <summary>
        /// One direction of one connection.
        /// </summary>
        private sealed class Stream
        {
            public InboundSequenceTracker Tracker;
            public readonly FragmentAssembler Assembler = new FragmentAssembler();
            public readonly Dictionary<uint, uint> KeysUsed = new Dictionary<uint, uint>();
        }

        private sealed class Session
        {
            public ushort Iteration;
            public Stream FromServer = new Stream();
            public Stream FromClient = new Stream();
        }

        [TestMethod]
        [DataRow("02-01-2017/Asherons-Call-1/pkt_2017-1-29_1485716588_log.pcap")]
        [DataRow("02-01-2017/Asherons-Call-5/pkt_2017-1-31_1485861182_log.pcap")]
        [DataRow("02-01-2017/baron-of-colier-random-last-day/pkt_2017-1-30_1485816047_log.pcap")]
        public void EveryPacket_ParsesAndVerifies(string capture)
        {
            var path = FindCapture(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            // Keyed by the server's main port.
            // Its second port is the next one up.
            var sessions = new Dictionary<int, Session>();
            var packets = 0;
            var resends = 0;
            var messages = 0;
            var connections = 0;

            foreach (var datagram in PcapReader.Read(path))
            {
                var fromServer = IsServerPort(datagram.SourcePort);
                if (fromServer == IsServerPort(datagram.DestinationPort))
                    continue;

                packets++;
                var where = $"packet {packets} at {datagram.Time:F3}";

                Assert.IsTrue(InboundPacket.TryParse(datagram.Payload, out var packet), $"{where} doesn't parse.");

                var port = (fromServer ? datagram.SourcePort : datagram.DestinationPort) & ~1;

                if (packet.Has(PacketHeaderFlags.ConnectRequest))
                {
                    Assert.IsTrue(packet.IsPlainChecksumValid, where);

                    var session = new Session { Iteration = packet.Iteration };
                    session.FromServer.Tracker = new InboundSequenceTracker(BinaryPrimitives.ReadUInt32LittleEndian(packet.ConnectRequest.Slice(20)));
                    session.FromClient.Tracker = new InboundSequenceTracker(BinaryPrimitives.ReadUInt32LittleEndian(packet.ConnectRequest.Slice(24)));
                    sessions[port] = session;
                    connections++;
                    continue;
                }

                if (packet.Sequence == 0)
                {
                    Assert.IsFalse(packet.Has(PacketHeaderFlags.EncryptedChecksum), where);
                    Assert.IsTrue(packet.IsPlainChecksumValid, $"{where} has a bad plain checksum.");
                    continue;
                }

                Assert.IsTrue(sessions.TryGetValue(port, out var current), $"{where} is sequenced, but no connection has been set up on port {port}.");
                Assert.AreEqual(current.Iteration, packet.Iteration, where);

                var stream = fromServer ? current.FromServer : current.FromClient;

                if (!packet.Has(PacketHeaderFlags.EncryptedChecksum))
                    Assert.IsTrue(packet.IsPlainChecksumValid, $"{where} has a bad plain checksum.");
                else if (stream.Tracker.TryPeekKey(packet.Sequence, out var key))
                {
                    Assert.AreEqual(key, packet.ChecksumKey, $"{where}, sequence {packet.Sequence}, doesn't match its key.");
                    stream.KeysUsed[packet.Sequence] = key;
                }
                else
                {
                    // A second copy.
                    // A resend drops its acks and refreshes its time-sensitive headers, but keeps its key.
                    Assert.AreEqual(stream.KeysUsed[packet.Sequence], packet.ChecksumKey, $"{where}, a resend of sequence {packet.Sequence}, doesn't match the original's key.");
                    resends++;
                    continue;
                }

                stream.Tracker.Accept(packet.Sequence, packet.Has(PacketHeaderFlags.EncryptedChecksum));

                foreach (var fragment in packet.GetFragments())
                {
                    if (stream.Assembler.TryAdd(fragment, out var message))
                    {
                        Assert.IsTrue(message.Length >= 4, where);
                        messages++;
                    }
                }
            }

            Console.WriteLine($"{capture}: {packets} packets, {connections} connections, {messages} messages, {resends} second copies");

            Assert.IsTrue(packets > 10000, "The capture is shorter than expected.");
            Assert.IsTrue(connections >= 2);
            Assert.IsTrue(messages > 5000);
        }

        private static bool IsServerPort(ushort port)
        {
            return port >= 9000 && port <= 9100;
        }

        private static string FindCapture(string relativePath)
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            {
                var path = Path.Combine(directory.FullName, "resources", "Logs Unpacked", relativePath);
                if (File.Exists(path))
                    return path;
            }

            return null;
        }
    }
}
