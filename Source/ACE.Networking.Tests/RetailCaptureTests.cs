using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Client.Protocol;
using ACE.Networking.Common;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameMessages;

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

        /// <summary>
        /// What the login messages in a capture showed.
        /// </summary>
        private sealed class LoginCheck
        {
            public CharacterList Characters;
            public bool EnteredWorld;
            public int CharacterLists;
            public int ServerNames;
            public int DatAnswers;
            public int WorldEntries;
            public int LoginCompletes;

            /// <summary>
            /// Set when the client enters the world, for the event orderer to start over.
            /// </summary>
            public uint? EnteredAs;
        }

        /// <summary>
        /// How the client's packets with several messages were ordered.
        /// </summary>
        private sealed class SendOrderCheck
        {
            public int Packets;
            public int NotAsQueued;
        }

        /// <summary>
        /// What happened to the game events of a capture when they went through the orderer.
        /// </summary>
        private sealed class EventCheck
        {
            public readonly GameEventOrderer Orderer = new GameEventOrderer();
            public readonly List<InboundMessage> Ready = new List<InboundMessage>();
            public readonly Dictionary<uint, uint> NextStamp = new Dictionary<uint, uint>();
            public int Delivered;
            public int HeldForAWhile;
            public int MostHeld;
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
            var login = new LoginCheck();
            var events = new EventCheck();
            var packets = 0;
            var resends = 0;
            var sendOrder = new SendOrderCheck();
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

                if (!fromServer)
                    CheckSendOrder(sendOrder, packet, where);

                foreach (var fragment in packet.GetFragments())
                {
                    if (stream.Assembler.TryAdd(fragment, out var message))
                    {
                        Assert.IsTrue(message.Length >= 4, where);
                        messages++;

                        if (fromServer)
                        {
                            CheckServerMessage(login, message.Span, where);
                            CheckEventOrder(events, new InboundMessage((GameMessageGroup)fragment.Queue, message), datagram.Time, where);
                        }
                        else
                        {
                            CheckClientMessage(login, message.Span, where);

                            if (login.EnteredAs.HasValue)
                            {
                                events.Orderer.Reset(login.EnteredAs.Value);
                                events.NextStamp.Clear();
                                login.EnteredAs = null;
                            }
                        }
                    }
                }
            }

            Console.WriteLine($"{capture}: {packets} packets, {connections} connections, {messages} messages, {resends} second copies");
            Console.WriteLine($"  login messages: {login.CharacterLists} character lists, {login.ServerNames} server names, {login.DatAnswers} dat check answers, " +
                $"{login.WorldEntries} world entries, {login.LoginCompletes} login completes");

            Console.WriteLine($"  game events: {events.Delivered} delivered in order, {events.HeldForAWhile} of them after being held, at most {events.MostHeld} held at once, " +
                $"{events.Orderer.HeldCount} still held at the end, {events.Orderer.DroppedCount} dropped, {events.Orderer.SkippedCount} skipped");

            Console.WriteLine($"  send order: {sendOrder.Packets} client packets carry several whole messages, {sendOrder.NotAsQueued} of them not in the order they were queued, " +
                $"all in the order of the retail client's send queue");

            Assert.IsTrue(login.CharacterLists > 0 && login.ServerNames > 0 && login.DatAnswers > 0 && login.WorldEntries > 0 && login.LoginCompletes > 0);
            Assert.IsTrue(sendOrder.NotAsQueued > 0, "The capture has no packet that shows the send queue's order.");

            // A retail server's events must all come through: none refused as too old, none given up on.
            Assert.IsTrue(events.Delivered > 500);
            Assert.AreEqual(0, events.Orderer.DroppedCount);
            Assert.AreEqual(0, events.Orderer.SkippedCount);

            Assert.IsTrue(packets > 10000, "The capture is shorter than expected.");
            Assert.IsTrue(connections >= 2);
            Assert.IsTrue(messages > 5000);
        }

        /// <summary>
        /// The messages in a client's packet must be in the order <see cref="SendQueue{T}"/> gives them.
        /// Messages queued together leave first one first and then newest first.
        /// When the first of them filled the packet before, the rest are simply newest first.
        /// </summary>
        private static void CheckSendOrder(SendOrderCheck check, in InboundPacket packet, string where)
        {
            var sequences = new List<uint>();
            foreach (var fragment in packet.GetFragments())
            {
                // A message in several fragments spans packets, which this check doesn't follow.
                if (fragment.Count != 1)
                    return;

                sequences.Add(fragment.Sequence);
            }

            if (sequences.Count < 2)
                return;

            var queue = new SendQueue<uint>();
            foreach (var sequence in sequences.OrderBy(sequence => sequence))
                queue.Insert(5, sequence);

            var expected = new List<uint>();
            while (queue.TryRemoveMin(out var next))
                expected.Add(next);

            var newestFirst = sequences.OrderByDescending(sequence => sequence).ToList();
            Assert.IsTrue(sequences.SequenceEqual(expected) || sequences.SequenceEqual(newestFirst),
                $"{where}: messages {string.Join(" ", sequences)} aren't in the send queue's order, {string.Join(" ", expected)}.");

            check.Packets++;
            if (sequences.Count > 2 || sequences[0] > sequences[1])
                check.NotAsQueued++;
        }

        /// <summary>
        /// The readers must take every character list and server name a retail server sent.
        /// </summary>
        private static void CheckServerMessage(LoginCheck login, ReadOnlySpan<byte> message, string where)
        {
            switch ((GameMessageOpcode)BinaryPrimitives.ReadUInt32LittleEndian(message))
            {
                case GameMessageOpcode.CharacterList:
                    Assert.IsTrue(CharacterList.TryParse(message, out login.Characters), $"{where}: the character list doesn't parse.");
                    login.CharacterLists++;
                    break;

                case GameMessageOpcode.ServerName:
                    Assert.IsTrue(ServerInfo.TryParse(message, out _), $"{where}: the server name doesn't parse.");
                    login.ServerNames++;
                    break;
            }
        }

        /// <summary>
        /// The orderer must let every event out, with the stamps of each world session running 1, 2, 3 and so on.
        /// </summary>
        private static void CheckEventOrder(EventCheck events, InboundMessage message, double time, string where)
        {
            var held = events.Orderer.HeldCount;

            events.Ready.Clear();
            events.Orderer.Process(message, time, events.Ready);

            if (events.Orderer.HeldCount > held)
                events.HeldForAWhile++;

            events.MostHeld = Math.Max(events.MostHeld, events.Orderer.HeldCount);

            foreach (var ready in events.Ready)
            {
                var data = ready.Data.Span;
                if (ready.Opcode != (uint)GameMessageOpcode.GameEvent || ready.Queue != GameMessageGroup.UIQueue || data.Length < 12)
                    continue;

                var objectId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4));
                var stamp = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(8));

                if (events.NextStamp.TryGetValue(objectId, out var expected))
                    Assert.AreEqual(expected, stamp, $"{where}: an event for {objectId:X8} came out of order.");
                else
                    Assert.IsTrue(stamp <= 1, $"{where}: the first event for {objectId:X8} has stamp {stamp}.");

                events.NextStamp[objectId] = stamp + 1;
                events.Delivered++;
            }
        }

        /// <summary>
        /// The writers must reproduce, byte for byte, what the retail client sent.
        /// </summary>
        private static void CheckClientMessage(LoginCheck login, ReadOnlySpan<byte> message, string where)
        {
            var buffer = new byte[Math.Max(LoginMessages.MaxLength, message.Length)];
            var written = -1;

            switch ((GameMessageOpcode)BinaryPrimitives.ReadUInt32LittleEndian(message))
            {
                case GameMessageOpcode.DDD_InterrogationResponse:
                    written = LoginMessages.WriteInterrogationResponse(buffer, DatIterations.EndOfRetail);
                    login.DatAnswers++;
                    break;

                case GameMessageOpcode.DDD_EndDDD:
                case GameMessageOpcode.CharacterEnterWorldRequest:
                    written = LoginMessages.WriteOpcode(buffer, (GameMessageOpcode)BinaryPrimitives.ReadUInt32LittleEndian(message));
                    break;

                case GameMessageOpcode.CharacterEnterWorld:
                    var reader = new MessageReader(message.Slice(4));
                    Assert.IsTrue(reader.TryReadUInt32(out var characterId), where);
                    Assert.IsTrue(reader.TryReadString16(out var account), where);

                    // The account is spelled as the character list spelled it.
                    Assert.AreEqual(login.Characters.AccountName, account, where);

                    written = LoginMessages.WriteEnterWorld(buffer, characterId, account);
                    login.EnteredAs = characterId;
                    login.EnteredWorld = true;
                    login.WorldEntries++;
                    break;

                case GameMessageOpcode.GameAction:
                    var sequence = BinaryPrimitives.ReadUInt32LittleEndian(message.Slice(4));
                    var action = (GameActionType)BinaryPrimitives.ReadUInt32LittleEndian(message.Slice(8));

                    // Actions are numbered from 1 again in each world session.
                    if (login.EnteredWorld)
                    {
                        Assert.AreEqual(1u, sequence, $"{where}: the first action after entering the world.");
                        login.EnteredWorld = false;
                    }

                    if (action == GameActionType.LoginComplete)
                    {
                        Assert.AreEqual(12, message.Length, where);
                        login.LoginCompletes++;
                    }

                    written = LoginMessages.WriteGameAction(buffer, sequence, action, message.Slice(12));
                    break;
            }

            if (written >= 0)
                Assert.IsTrue(message.SequenceEqual(buffer.AsSpan(0, written)), $"{where}: the writer's output differs from the retail client's.");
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
