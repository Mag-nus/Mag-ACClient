using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Common.Cryptography;
using ACE.Networking.Client;
using ACE.Networking.Client.Protocol;
using ACE.Networking.Common;
using ACE.Networking.Common.Enum;
using ACE.Networking.Common.Packets;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// Drives the protocol on a test clock against a server built from ACE's own packet classes.
    /// Wherever ACE can parse a client packet, ACE's code does the checking.
    /// </summary>
    [TestClass]
    public class ClientProtocolTests
    {
        private const PacketHeaderFlags Encrypted = PacketHeaderFlags.EncryptedChecksum;

        [TestMethod]
        public void Login_SendsARequestThatAceReads()
        {
            var harness = new Harness();
            harness.Start();

            var sent = harness.Host.TakeSent();
            Assert.AreEqual(1, sent.Length);
            Assert.AreEqual(ServerPort.Primary, sent[0].Port);
            Assert.AreEqual(PacketHeaderFlags.LoginRequest, sent[0].Flags);
            Assert.AreEqual(0u, sent[0].Sequence);
            Assert.AreEqual((ushort)0, sent[0].RecipientId);
            Assert.AreEqual((ushort)0, sent[0].Interval);
            Assert.AreEqual((ushort)0, sent[0].Iteration);

            var login = new PacketInboundLoginRequest(harness.Server.Read(sent[0]));
            Assert.AreEqual("1802", login.ClientVersion);
            Assert.AreEqual(NetAuthType.AccountPassword, login.NetAuthType);
            Assert.AreEqual(Harness.UnixTime, login.Timestamp);
            Assert.AreEqual(Harness.Account, login.Account);
            Assert.AreEqual(Harness.Password, login.Password);
            Assert.AreEqual(ClientConnectionState.LoggingIn, harness.Protocol.State);
        }

        [TestMethod]
        public void Login_ResendsEveryTwoSeconds_AndGivesUpAfterTwenty()
        {
            var harness = new Harness();
            harness.Start();
            harness.AdvanceTo(39.9);

            var sent = harness.Host.TakeSent();
            Assert.AreEqual(20, sent.Length);
            for (var i = 0; i < sent.Length; i++)
            {
                Assert.AreEqual(PacketHeaderFlags.LoginRequest, sent[i].Flags);
                // Each one runs a millisecond late, and the next is timed from when it actually went.
                Assert.AreEqual(i * 2.0, sent[i].Time, 0.03);
            }

            Assert.AreEqual(ClientConnectionState.LoggingIn, harness.Protocol.State);

            harness.AdvanceTo(40.1);
            Assert.AreEqual(0, harness.Host.Sent.Count);
            Assert.AreEqual(ClientConnectionState.Closed, harness.Protocol.State);
            Assert.AreEqual(DisconnectReason.LoginTimedOut, harness.Host.Closed.Reason);
        }

        [TestMethod]
        public void ConnectRequest_IsAnsweredOnTheSecondPort_UntilTheServerSpeaks()
        {
            var harness = new Harness();
            harness.Start();
            harness.Host.TakeSent();

            harness.Now = 0.1;
            harness.Deliver(harness.Server.ConnectRequest());
            Assert.AreEqual(ClientConnectionState.Connecting, harness.Protocol.State);

            // A repeat of the same request changes nothing.
            harness.Deliver(harness.Server.ConnectRequest());

            harness.AdvanceTo(1.0);
            var sent = harness.Host.TakeSent();

            // Sent at once, then every third of a second.
            Assert.AreEqual(3, sent.Length);
            Assert.AreEqual(0.1, sent[0].Time, 0.001);
            Assert.AreEqual(0.434, sent[1].Time, 0.002);
            Assert.AreEqual(0.768, sent[2].Time, 0.003);

            foreach (var datagram in sent)
            {
                Assert.AreEqual(ServerPort.Secondary, datagram.Port);
                Assert.AreEqual(PacketHeaderFlags.ConnectResponse, datagram.Flags);
                Assert.AreEqual(0u, datagram.Sequence);
                Assert.AreEqual(TestServer.ClientNetId, datagram.RecipientId);
                Assert.AreEqual(harness.Server.Iteration, datagram.Iteration);
                Assert.AreEqual((ushort)0, datagram.Interval);
                Assert.AreEqual(TestServer.Cookie, new PacketInboundConnectResponse(harness.Server.Read(datagram)).Check);
            }

            harness.Deliver(harness.Server.Send(new ServerPacketSpec { TimeSync = TestServer.StartTime }));
            Assert.AreEqual(ClientConnectionState.Connected, harness.Protocol.State);

            harness.Host.TakeSent();
            harness.AdvanceTo(1.9);
            Assert.IsFalse(harness.Host.Sent.Any(d => d.Has(PacketHeaderFlags.ConnectResponse)));
        }

        [TestMethod]
        public void FirstTimeSync_BringsAnAckAtOnce_ThenOneEveryTwoSeconds()
        {
            var harness = new Harness();
            harness.Start();
            harness.Deliver(harness.Server.ConnectRequest());
            harness.Host.TakeSent();

            harness.Now = 0.25;
            harness.Deliver(harness.Server.Send(new ServerPacketSpec { TimeSync = TestServer.StartTime + 0.25 }));

            // Nothing sequenced has gone out yet, so the ack repeats sequence 1 in the clear.
            var first = harness.Host.TakeSent().Single();
            Assert.AreEqual(PacketHeaderFlags.AckSequence, first.Flags);
            Assert.AreEqual(1u, first.Sequence);
            Assert.AreEqual(TestServer.ClientNetId, first.RecipientId);
            Assert.AreEqual((ushort)1, first.Interval);
            Assert.AreEqual(2u, harness.Server.Read(first).HeaderOptional.AckSequence);

            harness.AdvanceTo(6.5);
            var acks = harness.Host.TakeSent().Where(d => d.Has(PacketHeaderFlags.AckSequence)).ToArray();

            Assert.AreEqual(3, acks.Length);
            Assert.AreEqual(2.25, acks[0].Time, 0.01);
            Assert.AreEqual(4.25, acks[1].Time, 0.01);
            Assert.AreEqual(6.25, acks[2].Time, 0.01);
        }

        [TestMethod]
        public void Send_GoesOutSequencedAndEncrypted()
        {
            var harness = new Harness();
            harness.Connect();

            harness.Send(new byte[] { 0xB1, 0xF7, 0x00, 0x00, 0x01, 0x02 }, GameMessageGroup.WeenieQueue);
            harness.Send(new byte[] { 0xC8, 0xF7, 0x00, 0x00 }, GameMessageGroup.LoginQueue);

            var sent = harness.Host.TakeSent();
            Assert.AreEqual(2, sent.Length);

            // The first sequenced packet of a connection is 2.
            Assert.AreEqual(PacketHeaderFlags.BlobFragments | Encrypted, sent[0].Flags);
            Assert.AreEqual(2u, sent[0].Sequence);
            Assert.AreEqual(ServerPort.Primary, sent[0].Port);
            Assert.AreEqual(3u, sent[1].Sequence);

            var first = (ClientPacketFragment)harness.Server.Read(sent[0]).Fragments.Single();
            Assert.AreEqual(1u, first.Header.Sequence);
            Assert.AreEqual(0x03000001u, first.Header.Id);
            Assert.AreEqual((ushort)1, first.Header.Count);
            Assert.AreEqual((ushort)0, first.Header.Index);
            Assert.AreEqual((ushort)GameMessageGroup.WeenieQueue, first.Header.Queue);
            CollectionAssert.AreEqual(new byte[] { 0xB1, 0xF7, 0x00, 0x00, 0x01, 0x02 }, first.Data);

            // Queues 4, 5 and 8 are marked for the logon connection, and the stamp follows the message number.
            var second = (ClientPacketFragment)harness.Server.Read(sent[1]).Fragments.Single();
            Assert.AreEqual(2u, second.Header.Sequence);
            Assert.AreEqual(0x23000002u, second.Header.Id);
            Assert.AreEqual((ushort)GameMessageGroup.LoginQueue, second.Header.Queue);
        }

        [TestMethod]
        public void Send_MessagesQueuedTogether_ShareAPacketInRetailsOrder()
        {
            var harness = new Harness();
            harness.Connect();

            // Four messages before one update, as a retail client queues several within one frame.
            for (byte i = 1; i <= 4; i++)
                harness.Protocol.Send(new byte[] { i, 0, 0, 0 }, GameMessageGroup.WeenieQueue);

            harness.Protocol.Update(harness.Now);

            var packet = harness.Server.Read(harness.Host.TakeSent().Single());
            var order = packet.Fragments.Select(fragment => ((ClientPacketFragment)fragment).Header.Sequence).ToArray();

            // retail: the first queued leaves first, and then the rest, newest first.
            CollectionAssert.AreEqual(new uint[] { 1, 4, 3, 2 }, order);
            CollectionAssert.AreEqual(new byte[] { 4, 0, 0, 0 }, ((ClientPacketFragment)packet.Fragments[1]).Data);
        }

        [TestMethod]
        public void Send_SplitsALongMessageIntoFragments()
        {
            var harness = new Harness();
            harness.Connect();

            var message = new byte[1000];
            new Random(1).NextBytes(message);
            harness.Send(message, GameMessageGroup.WeenieQueue);

            var sent = harness.Host.TakeSent();
            Assert.AreEqual(3, sent.Length);

            var received = new List<byte>();
            for (var i = 0; i < sent.Length; i++)
            {
                Assert.AreEqual((uint)(2 + i), sent[i].Sequence);

                var fragment = (ClientPacketFragment)harness.Server.Read(sent[i]).Fragments.Single();
                Assert.AreEqual(1u, fragment.Header.Sequence);
                Assert.AreEqual((ushort)3, fragment.Header.Count);
                Assert.AreEqual((ushort)i, fragment.Header.Index);
                Assert.AreEqual(i < 2 ? 448 : 104, fragment.Data.Length);
                received.AddRange(fragment.Data);
            }

            CollectionAssert.AreEqual(message, received);
        }

        [TestMethod]
        public void Receive_ReassemblesFragmentsInAnyOrder()
        {
            var harness = new Harness();
            harness.Connect();

            var message = new byte[1000];
            new Random(2).NextBytes(message);

            var first = harness.Server.Send(new ServerPacketSpec().AddFragment(50, 3, 0, GameMessageGroup.UIQueue, message.AsSpan(0, 448).ToArray()));
            var second = harness.Server.Send(new ServerPacketSpec().AddFragment(50, 3, 1, GameMessageGroup.UIQueue, message.AsSpan(448, 448).ToArray()));
            var third = harness.Server.Send(new ServerPacketSpec().AddFragment(50, 3, 2, GameMessageGroup.UIQueue, message.AsSpan(896).ToArray()));

            harness.Deliver(third);
            harness.Deliver(first);
            Assert.AreEqual(0, harness.Host.Messages.Count);
            Assert.AreEqual(1, harness.Protocol.PartialMessages);

            harness.Deliver(second);
            Assert.AreEqual(1, harness.Host.Messages.Count);
            Assert.AreEqual(0, harness.Protocol.PartialMessages);
            Assert.AreEqual(GameMessageGroup.UIQueue, harness.Host.Messages[0].Queue);
            CollectionAssert.AreEqual(message, harness.Host.Messages[0].Data.ToArray());
        }

        [TestMethod]
        public void Receive_AGapBringsARetransmitRequest_AndTheResendIsAccepted()
        {
            var harness = new Harness();
            harness.Connect();

            var lost = harness.Server.Send(new ServerPacketSpec().AddFragment(60, 1, 0, GameMessageGroup.UIQueue, new byte[] { 1, 0, 0, 0 }));
            Assert.IsNotNull(lost);

            harness.Now = 0.3;
            harness.Deliver(harness.Server.Send(new ServerPacketSpec().AddFragment(61, 1, 0, GameMessageGroup.UIQueue, new byte[] { 2, 0, 0, 0 })));
            Assert.AreEqual(1, harness.Host.Messages.Count);

            // Requests share the ack's timer: none until 0.6 s after the ack that went out on connecting.
            Assert.AreEqual(0, harness.Host.Sent.Count);
            harness.AdvanceTo(0.84);
            Assert.AreEqual(0, harness.Host.Sent.Count);

            harness.AdvanceTo(0.9);
            var request = harness.Host.TakeSent().Single();

            // A request on its own has a plain checksum, which is the only kind ACE acts on.
            Assert.AreEqual(PacketHeaderFlags.RequestRetransmit, request.Flags);
            Assert.AreEqual(1u, request.Sequence);
            CollectionAssert.AreEqual(new uint[] { 3 }, harness.Server.Read(request).HeaderOptional.RetransmitData);

            // Still missing, so it asks again, and doesn't ack.
            harness.AdvanceTo(1.5);
            Assert.AreEqual(PacketHeaderFlags.RequestRetransmit, harness.Host.TakeSent().Single().Flags);

            harness.Deliver(harness.Server.Resend(3));
            Assert.AreEqual(2, harness.Host.Messages.Count);

            // A second copy is dropped.
            var dropped = harness.Protocol.DatagramsDropped;
            harness.Deliver(harness.Server.Resend(3));
            Assert.AreEqual(dropped + 1, harness.Protocol.DatagramsDropped);
            Assert.AreEqual(2, harness.Host.Messages.Count);

            harness.AdvanceTo(4.0);
            var ack = harness.Host.TakeSent().First();
            Assert.IsTrue(ack.Has(PacketHeaderFlags.AckSequence));
            Assert.IsFalse(ack.Has(PacketHeaderFlags.RequestRetransmit));
            Assert.AreEqual(4u, harness.Server.Read(ack).HeaderOptional.AckSequence);
        }

        [TestMethod]
        public void ServerReject_StopsTheRequestsForThatSequence()
        {
            var harness = new Harness();
            harness.Connect();

            // Sequence 3 is lost.
            harness.Server.Send(new ServerPacketSpec().AddFragment(60, 1, 0, GameMessageGroup.UIQueue, new byte[] { 1, 0, 0, 0 }));

            harness.Now = 0.3;
            harness.Deliver(harness.Server.Send(new ServerPacketSpec().AddFragment(61, 1, 0, GameMessageGroup.UIQueue, new byte[] { 2, 0, 0, 0 })));

            harness.AdvanceTo(0.9);
            Assert.AreEqual(PacketHeaderFlags.RequestRetransmit, harness.Host.TakeSent().Single().Flags);

            // The server no longer has it.
            harness.Deliver(harness.Server.SendPlain(new ServerPacketSpec { RetransmitReject = new uint[] { 3 } }));

            harness.AdvanceTo(4.0);
            var sent = harness.Host.TakeSent();
            Assert.IsFalse(sent.Any(d => d.Has(PacketHeaderFlags.RequestRetransmit)));
            Assert.AreEqual(4u, harness.Server.Read(sent.First(d => d.Has(PacketHeaderFlags.AckSequence))).HeaderOptional.AckSequence);
        }

        [TestMethod]
        public void ServerRetransmitRequest_ResendsWithTheSameKey_OrRejects()
        {
            var harness = new Harness();
            harness.Connect();

            // The server never sees the original.
            harness.Send(new byte[] { 0xB1, 0xF7, 0x00, 0x00 }, GameMessageGroup.WeenieQueue);
            var original = harness.Host.TakeSent().Single();

            harness.Now = 0.5;
            harness.Deliver(harness.Server.SendPlain(new ServerPacketSpec { RetransmitRequest = new uint[] { 2, 99 } }));

            var sent = harness.Host.TakeSent();
            Assert.AreEqual(2, sent.Length);

            // The resend: same sequence, same key, marked as a retransmission.
            Assert.AreEqual(PacketHeaderFlags.Retransmission | Encrypted | PacketHeaderFlags.BlobFragments, sent[0].Flags);
            Assert.AreEqual(2u, sent[0].Sequence);
            Assert.AreEqual(1, harness.Protocol.PacketsResent);

            Assert.IsTrue(InboundPacket.TryParse(original.Data, out var first));
            Assert.IsTrue(InboundPacket.TryParse(sent[0].Data, out var again));
            Assert.AreEqual(first.ChecksumKey, again.ChecksumKey);

            // ACE takes it as the packet it was missing.
            var fragment = (ClientPacketFragment)harness.Server.Read(sent[0]).Fragments.Single();
            CollectionAssert.AreEqual(new byte[] { 0xB1, 0xF7, 0x00, 0x00 }, fragment.Data);

            // Sequence 99 was never sent, so it is rejected, in the clear.
            Assert.AreEqual(PacketHeaderFlags.RejectRetransmit, sent[1].Flags);
            Assert.IsTrue(InboundPacket.TryParse(sent[1].Data, out var reject));
            Assert.IsTrue(reject.IsPlainChecksumValid);
            Assert.AreEqual(99u, BitConverter.ToUInt32(reject.RetransmitReject));
        }

        [TestMethod]
        public void ServerAck_ReleasesOlderSentPackets()
        {
            var harness = new Harness();
            harness.Connect();

            harness.Send(new byte[] { 1, 0, 0, 0 }, GameMessageGroup.WeenieQueue);
            harness.Send(new byte[] { 2, 0, 0, 0 }, GameMessageGroup.WeenieQueue);
            Assert.AreEqual(2, harness.Protocol.UnacknowledgedPackets);

            // Like retail, the packet with the acknowledged sequence itself is kept.
            harness.Deliver(harness.Server.SendPlain(new ServerPacketSpec { Ack = 3 }));
            Assert.AreEqual(1, harness.Protocol.UnacknowledgedPackets);
        }

        [TestMethod]
        public void Flow_ReportsTheBytesOfEachServerInterval_AndWaitsForAnAck()
        {
            var harness = new Harness();
            harness.Connect();

            harness.Now = 0.5;
            harness.Server.Interval = 100;
            var counted = harness.Server.Send(new ServerPacketSpec().AddFragment(70, 1, 0, GameMessageGroup.UIQueue, new byte[40]));
            harness.Deliver(counted);

            harness.Now = 1.0;
            harness.Server.Interval = 101;
            harness.Deliver(harness.Server.Send(new ServerPacketSpec().AddFragment(71, 1, 0, GameMessageGroup.UIQueue, new byte[8])));

            // A Flow report doesn't go out on its own.
            harness.AdvanceTo(2.2);
            Assert.AreEqual(0, harness.Host.Sent.Count);

            harness.AdvanceTo(2.3);
            var sent = harness.Host.TakeSent().Single();
            Assert.AreEqual(PacketHeaderFlags.AckSequence | PacketHeaderFlags.Flow | Encrypted, sent.Flags);
            Assert.AreEqual(2u, sent.Sequence);

            var packet = harness.Server.Read(sent);
            Assert.AreEqual((uint)counted.Length, packet.HeaderOptional.FlowBytes);
            Assert.AreEqual((ushort)100, packet.HeaderOptional.FlowInterval);
            Assert.AreEqual(4u, packet.HeaderOptional.AckSequence);
        }

        [TestMethod]
        public void TimeSyncAndEcho_GoEverySixIntervals()
        {
            var harness = new Harness();
            harness.Connect();

            // A server that sends something every second, each in a new interval, as ACE does.
            var sent = new List<SentDatagram>();
            for (var second = 1; second <= 31; second++)
            {
                harness.AdvanceTo(second);
                harness.Server.Interval = (ushort)(100 + second);
                harness.Deliver(harness.Server.SendPlain(new ServerPacketSpec { Ack = 1 }));
                sent.AddRange(harness.Host.TakeSent());
            }

            var syncs = sent.Where(d => d.Has(PacketHeaderFlags.TimeSync)).ToArray();
            var times = string.Join(", ", syncs.Select(d => d.Time.ToString("F2")));
            Console.WriteLine("TimeSync sent at: " + times);

            // Queued every 3 seconds, then sent with the next packet that goes out, so the gaps vary around that.
            Assert.AreEqual(10, syncs.Length, times);
            for (var i = 1; i < syncs.Length; i++)
            {
                var gap = syncs[i].Time - syncs[i - 1].Time;
                Assert.IsTrue(gap > 1.9 && gap < 4.1, times);
            }

            foreach (var datagram in syncs)
            {
                Assert.IsTrue(datagram.Has(PacketHeaderFlags.EchoRequest));
                Assert.IsTrue(datagram.Has(Encrypted));

                // The time sync carries the server's clock, the echo the client's own.
                var packet = harness.Server.Read(datagram);
                Assert.AreEqual(TestServer.StartTime + datagram.Time, packet.HeaderOptional.TimeSynch, 0.001);
                Assert.AreEqual(datagram.Time, packet.HeaderOptional.EchoRequestClientTime, 0.001);
            }
        }

        [TestMethod]
        public void KeepAlive_GoesToTheSecondPortEvery220Intervals()
        {
            var harness = new Harness();
            harness.Connect();

            // The interval counter passes 220 half-seconds 109.5 s after the connect request, because the first step counts at once.
            // A retail capture shows the same: 109.86 s.
            harness.AdvanceTo(109.4);
            Assert.IsFalse(harness.Host.TakeSent().Any(d => d.Has(PacketHeaderFlags.CICMDCommand)));

            harness.AdvanceTo(113);
            var keepAlive = harness.Host.TakeSent().Single(d => d.Has(PacketHeaderFlags.CICMDCommand));

            Assert.AreEqual(ServerPort.Secondary, keepAlive.Port);
            Assert.AreEqual(PacketHeaderFlags.CICMDCommand, keepAlive.Flags);
            Assert.AreEqual(0u, keepAlive.Sequence);
            Assert.AreEqual((ushort)0, keepAlive.RecipientId);
            Assert.AreEqual((ushort)0, keepAlive.Iteration);
            CollectionAssert.AreEqual(new byte[] { 1, 0, 0, 0, 0, 0, 0, 0 }, keepAlive.Data.AsSpan(WireFormat.HeaderSize).ToArray());
            Assert.IsTrue(harness.Server.Read(keepAlive).Header.HasFlag(PacketHeaderFlags.CICMDCommand));
        }

        [TestMethod]
        public void LogOff_SendsTheEmptyDisconnectHeader()
        {
            var harness = new Harness();
            harness.Connect();

            harness.Protocol.LogOff();

            var sent = harness.Host.TakeSent().Single();
            Assert.AreEqual(ServerPort.Primary, sent.Port);
            Assert.AreEqual(PacketHeaderFlags.Disconnect, sent.Flags);
            Assert.AreEqual(0u, sent.Sequence);
            Assert.AreEqual(TestServer.ClientNetId, sent.RecipientId);
            Assert.AreEqual(harness.Server.Iteration, sent.Iteration);
            Assert.AreEqual(WireFormat.HeaderSize, sent.Data.Length);
            harness.Server.Read(sent);

            Assert.AreEqual(ClientConnectionState.Closed, harness.Protocol.State);
            Assert.AreEqual(DisconnectReason.LoggedOff, harness.Host.Closed.Reason);
            Assert.IsTrue(double.IsPositiveInfinity(harness.Protocol.GetNextUpdateTime()));
        }

        [TestMethod]
        public void Silence_ClosesTheConnectionAfter140Seconds()
        {
            var harness = new Harness();
            harness.Connect();

            harness.AdvanceTo(140.2);
            Assert.AreEqual(ClientConnectionState.Connected, harness.Protocol.State);
            harness.Host.TakeSent();

            harness.AdvanceTo(140.3);
            Assert.AreEqual(ClientConnectionState.Closed, harness.Protocol.State);
            Assert.AreEqual(DisconnectReason.TimedOut, harness.Host.Closed.Reason);

            // The last thing sent is an empty NetError, sequenced.
            var last = harness.Host.TakeSent().Last();
            Assert.AreEqual(PacketHeaderFlags.NetErrorDisconnect | Encrypted, last.Flags);
            Assert.IsTrue(InboundPacket.TryParse(last.Data, out var packet));
            Assert.AreEqual(0u, packet.NetErrorStringId);
            Assert.AreEqual(0u, packet.NetErrorTableId);
        }

        [TestMethod]
        public void ServerDisconnect_IsAnswered_AndCloses()
        {
            var harness = new Harness();
            harness.Connect();

            harness.Now = 1.0;
            harness.Deliver(harness.Server.Send(new ServerPacketSpec { NetErrorDisconnect = new uint[] { 0x0CB97674, 8 } }));

            var reply = harness.Host.TakeSent().Single();
            Assert.AreEqual(PacketHeaderFlags.NetErrorDisconnect | Encrypted, reply.Flags);
            Assert.AreEqual(2u, reply.Sequence);
            Assert.AreEqual(ServerPort.Primary, reply.Port);

            // Its checksum uses the client's first key.
            Assert.IsTrue(InboundPacket.TryParse(reply.Data, out var packet));
            var clientKeys = new ISAAC(new byte[] { 0xAF, 0x5C, 0xA7, 0x34 });
            Assert.AreEqual(clientKeys.Next(), packet.ChecksumKey);

            Assert.AreEqual(ClientConnectionState.Closed, harness.Protocol.State);
            Assert.AreEqual(new ConnectionClosed(DisconnectReason.ServerDisconnected, 0x0CB97674, 8), harness.Host.Closed);
        }

        [TestMethod]
        public void ServerError_Closes()
        {
            var harness = new Harness();
            harness.Connect();

            harness.Deliver(harness.Server.SendPlain(new ServerPacketSpec { NetError = new uint[] { 123, 4 } }));

            Assert.AreEqual(ClientConnectionState.Closed, harness.Protocol.State);
            Assert.AreEqual(new ConnectionClosed(DisconnectReason.ServerError, 123, 4), harness.Host.Closed);
        }

        [TestMethod]
        public void DamagedPacket_IsDropped_WithoutLosingItsKey()
        {
            var harness = new Harness();
            harness.Connect();

            var good = harness.Server.Send(new ServerPacketSpec().AddFragment(80, 1, 0, GameMessageGroup.UIQueue, new byte[] { 9, 9, 9, 9 }));

            var damaged = (byte[])good.Clone();
            damaged[damaged.Length - 1] ^= 0xFF;
            harness.Deliver(damaged);

            Assert.AreEqual(1, harness.Protocol.DatagramsDropped);
            Assert.AreEqual(0, harness.Host.Messages.Count);

            harness.Deliver(good);
            Assert.AreEqual(1, harness.Host.Messages.Count);
        }

        [TestMethod]
        public void PacketFromAnotherConnection_IsDropped()
        {
            var harness = new Harness();
            harness.Connect();

            harness.Server.Iteration = 3;
            harness.Deliver(harness.Server.Send(new ServerPacketSpec().AddFragment(81, 1, 0, GameMessageGroup.UIQueue, new byte[] { 1, 2, 3, 4 })));

            Assert.AreEqual(1, harness.Protocol.DatagramsDropped);
            Assert.AreEqual(0, harness.Host.Messages.Count);
        }

        [TestMethod]
        public void EchoResponse_GivesTheRoundTripTime()
        {
            var harness = new Harness();
            harness.Connect();
            Assert.IsNull(harness.Protocol.RoundTripTime);

            // Asked at 1.0, held by the server for 0.25, answered at 2.0.
            harness.Now = 2.0;
            harness.Deliver(harness.Server.Send(new ServerPacketSpec { EchoResponse = new[] { 1.0f, 0.25f } }));

            Assert.AreEqual(0.75f, harness.Protocol.RoundTripTime.Value, 0.0001f);
        }

        [TestMethod]
        public void EchoRequest_IsAnsweredOnTheNextPacket_WithHowLongItWaited()
        {
            var harness = new Harness();
            harness.Connect();

            harness.Now = 1.0;
            harness.Deliver(harness.Server.Send(new ServerPacketSpec { EchoRequest = 123.5f }));

            // The answer doesn't go out on its own.
            Assert.AreEqual(0, harness.Host.Sent.Count);

            harness.AdvanceTo(2.3);
            var sent = harness.Host.TakeSent().Single();
            Assert.AreEqual(PacketHeaderFlags.AckSequence | PacketHeaderFlags.EchoResponse | Encrypted, sent.Flags);
            Assert.AreEqual(2u, sent.Sequence);

            Assert.IsTrue(InboundPacket.TryParse(sent.Data, out var packet));
            Assert.AreEqual(123.5f, packet.EchoResponseTime);
            Assert.AreEqual(sent.Time - 1.0, packet.EchoResponseHoldingTime, 0.001);

            var clientKeys = new ISAAC(new byte[] { 0xAF, 0x5C, 0xA7, 0x34 });
            var key = clientKeys.Next();
            Assert.AreEqual(key, packet.ChecksumKey);

            // A resend keeps the key, drops the ack, and says how long the answer has been held by then.
            harness.Now = 3.0;
            harness.Deliver(harness.Server.SendPlain(new ServerPacketSpec { RetransmitRequest = new uint[] { 2 } }));

            var resent = harness.Host.TakeSent().Single();
            Assert.AreEqual(PacketHeaderFlags.Retransmission | PacketHeaderFlags.EchoResponse | Encrypted, resent.Flags);
            Assert.IsTrue(InboundPacket.TryParse(resent.Data, out var again));
            Assert.AreEqual(key, again.ChecksumKey);
            Assert.AreEqual(123.5f, again.EchoResponseTime);
            Assert.AreEqual(2.0f, again.EchoResponseHoldingTime, 0.001f);
        }

        [TestMethod]
        public void Logs_StateChanges_AndWhyADatagramWasDropped()
        {
            var log = new ListLogger();
            var harness = new Harness(log);
            harness.Connect();

            var damaged = harness.Server.Send(new ServerPacketSpec().AddFragment(80, 1, 0, GameMessageGroup.UIQueue, new byte[] { 9, 9, 9, 9 }));
            damaged[damaged.Length - 1] ^= 0xFF;
            harness.Deliver(damaged);
            harness.Protocol.LogOff();

            // The messages don't name the account: the logger is the session's own.
            CollectionAssert.Contains(log.Entries, "Information: Connection state LoggingIn");
            CollectionAssert.Contains(log.Entries, "Information: Connection state Connected");
            CollectionAssert.Contains(log.Entries, "Debug: Dropped a datagram, BadChecksum (sequence 3, EncryptedChecksum, BlobFragments)");
            CollectionAssert.Contains(log.Entries, "Information: Connection closed, LoggedOff");
            Assert.AreEqual(1, harness.Protocol.ChecksumFailures);

            // Every datagram is traced, both ways.
            Assert.IsTrue(log.Entries.Any(e => e.StartsWith("Trace: Sent ")));
            Assert.IsTrue(log.Entries.Any(e => e.StartsWith("Trace: Received ")));
        }

        [TestMethod]
        public void Credentials_ThatCannotFit_AreRefused()
        {
            var host = new FakeHost();

            Assert.Throws<ArgumentException>(() => new ClientProtocol(host, new string('a', 256), "password"));
            Assert.Throws<ArgumentException>(() => new ClientProtocol(host, new string('a', 250), new string('p', 250)));
        }
    }
}
