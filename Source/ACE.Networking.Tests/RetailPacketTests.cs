using System;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Common.Cryptography;
using ACE.Networking.Client.Protocol;
using ACE.Networking.Common;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// Packets from the start of a real retail session, in the order they crossed the wire.
    /// None of them carries account or character data.
    /// Source: resources/Logs Unpacked/02-01-2017/Asherons-Call-1/pkt_2017-1-29_1485716588_log.pcap, packets 2, 3, 8, 9, 10, 11 and 13.
    /// </summary>
    [TestClass]
    public class RetailPacketTests
    {
        // Server to client
        private const string ConnectRequest = "0000000000000400b951a9d50b00000020000200f1c8d777c3f3bf416d3c8e580b54da4b50000000ba820d54af5ca734ccb3dc33";
        private const string ServerSequence3 = "0300000006000000089d7f4f0b000300140002000700000008000b030100140000000500eaf70000";
        private const string ServerSequence4 = "040000000240000896f870e00b0005000a00020003000000780000000100";
        private const string ServerSequence5 = "050000000240000c683b2c130b000900120002000400000070ed8f409217823f2e0000000400";

        // Client to server
        private const string ConnectResponse = "0000000000000800ad016c5f50000000080002006d3c8e580b54da4b";
        private const string ClientSequence3 = "0300000006000008edca082b500004001a000200d0010000020002000000020000230100140000000500eaf70000";
        private const string ClientSequence4 = "040000000240000bbf0e981d50000700160002000400000076bbb07ac3f3bf4170ed8f40280000000300";

        private const ulong Cookie = 0x4BDA540B588E3C6D;
        private const uint ServerSeed = 0x540D82BA;
        private const uint ClientSeed = 0x34A75CAF;
        private const ushort NetId = 80;
        private const ushort Iteration = 2;

        [TestMethod]
        public void ConnectRequest_Parses()
        {
            var datagram = Hex.ToBytes(ConnectRequest);

            Assert.IsTrue(InboundPacket.TryParse(datagram, out var packet));
            Assert.IsTrue(packet.IsPlainChecksumValid);
            Assert.AreEqual(PacketHeaderFlags.ConnectRequest, packet.Flags);
            Assert.AreEqual(0u, packet.Sequence);
            Assert.AreEqual((ushort)11, packet.SenderId);
            Assert.AreEqual(Iteration, packet.Iteration);

            var request = packet.ConnectRequest;
            Assert.AreEqual(32, request.Length);
            Assert.AreEqual(536068983.843, BitConverter.ToDouble(request.Slice(0, 8)), 0.001);
            Assert.AreEqual(Cookie, BitConverter.ToUInt64(request.Slice(8, 8)));
            Assert.AreEqual((uint)NetId, BitConverter.ToUInt32(request.Slice(16, 4)));
            Assert.AreEqual(ServerSeed, BitConverter.ToUInt32(request.Slice(20, 4)));
            Assert.AreEqual(ClientSeed, BitConverter.ToUInt32(request.Slice(24, 4)));
        }

        [TestMethod]
        public void ServerPackets_VerifyWithKeysFromTheServerSeed()
        {
            var tracker = new InboundSequenceTracker(ServerSeed);

            // Sequence 2 isn't among the vectors, so the tracker has to hold its key back and report it missing.
            Verify(tracker, ServerSequence3, 3);
            Assert.AreEqual(1, tracker.MissingCount);

            Verify(tracker, ServerSequence4, 4);
            Verify(tracker, ServerSequence5, 5);
            Assert.AreEqual(5u, tracker.Highest);
            Assert.AreEqual(1, tracker.MissingCount);
        }

        [TestMethod]
        public void ServerPacket_WithEchoResponse_Parses()
        {
            Assert.IsTrue(InboundPacket.TryParse(Hex.ToBytes(ServerSequence5), out var packet));

            Assert.IsTrue(packet.Has(PacketHeaderFlags.AckSequence));
            Assert.IsTrue(packet.Has(PacketHeaderFlags.EchoResponse));
            Assert.IsTrue(packet.Has(PacketHeaderFlags.Flow));
            Assert.AreEqual(4u, packet.AckSequence);
            Assert.AreEqual(4.498f, packet.EchoResponseTime, 0.001f);
            Assert.AreEqual(1.016f, packet.EchoResponseHoldingTime, 0.001f);
        }

        [TestMethod]
        public void ServerPacket_WithFragment_Parses()
        {
            Assert.IsTrue(InboundPacket.TryParse(Hex.ToBytes(ServerSequence3), out var packet));

            var count = 0;
            foreach (var fragment in packet.GetFragments())
            {
                count++;
                Assert.AreEqual(7u, fragment.Sequence);
                Assert.AreEqual(0x030B0008u, fragment.Id);
                Assert.AreEqual((ushort)1, fragment.Count);
                Assert.AreEqual((ushort)0, fragment.Index);
                Assert.AreEqual((ushort)GameMessageGroup.DatabaseQueue, fragment.Queue);
                CollectionAssert.AreEqual(new byte[] { 0xEA, 0xF7, 0x00, 0x00 }, fragment.Data.ToArray());
            }

            Assert.AreEqual(1, count);
        }

        [TestMethod]
        public void Writer_ReproducesTheConnectResponse()
        {
            var buffer = new byte[WireFormat.MaxDatagramSize];
            var writer = new PacketWriter(buffer);
            writer.WriteConnectResponse(Cookie);
            var length = writer.Finish(sequence: 0, NetId, interval: 0, Iteration);

            Assert.AreEqual(ConnectResponse, Convert.ToHexStringLower(buffer, 0, length));
        }

        [TestMethod]
        public void Writer_ReproducesTheClientsSequencedPackets()
        {
            // The client's keys come from the seed the connect request calls "incoming".
            // Sequence 2 takes the first key, 3 the second and 4 the third.
            var keys = new ISAAC(BitConverter.GetBytes(ClientSeed));
            keys.Next();

            var buffer = new byte[WireFormat.MaxDatagramSize];

            var writer = new PacketWriter(buffer);
            writer.WriteFlow(bytesReceived: 464, interval: 2);
            writer.WriteFragment(sequence: 2, id: 0x23000002, count: 1, index: 0, queue: (ushort)GameMessageGroup.DatabaseQueue, new byte[] { 0xEA, 0xF7, 0x00, 0x00 });
            var length = writer.Finish(sequence: 3, NetId, interval: 4, Iteration, keys.Next());

            Assert.AreEqual(ClientSequence3, Convert.ToHexStringLower(buffer, 0, length));

            writer = new PacketWriter(buffer);
            writer.WriteAck(4);
            writer.WriteTimeSync(BitConverter.ToDouble(Hex.ToBytes("76bbb07ac3f3bf41")));
            writer.WriteEchoRequest(BitConverter.ToSingle(Hex.ToBytes("70ed8f40")));
            writer.WriteFlow(bytesReceived: 40, interval: 3);
            length = writer.Finish(sequence: 4, NetId, interval: 7, Iteration, keys.Next());

            Assert.AreEqual(ClientSequence4, Convert.ToHexStringLower(buffer, 0, length));
        }

        [TestMethod]
        public void ClientPackets_VerifyWithKeysFromTheClientSeed()
        {
            // What the server does with the client's packets: the same bookkeeping, seeded the other way round.
            var tracker = new InboundSequenceTracker(ClientSeed);

            Verify(tracker, ClientSequence3, 3);
            Verify(tracker, ClientSequence4, 4);
        }

        [TestMethod]
        public void Parser_RejectsDamagedPackets()
        {
            var datagram = Hex.ToBytes(ServerSequence3);

            // One byte short, so the size in the header no longer matches.
            Assert.IsFalse(InboundPacket.TryParse(datagram.AsSpan(0, datagram.Length - 1), out _));

            // A flag nobody sends.
            var unknownFlag = (byte[])datagram.Clone();
            unknownFlag[4] |= 0x08;
            Assert.IsFalse(InboundPacket.TryParse(unknownFlag, out _));

            // A changed data byte parses, but no longer matches its key.
            var changed = (byte[])datagram.Clone();
            changed[changed.Length - 1] ^= 0x01;
            Assert.IsTrue(InboundPacket.TryParse(changed, out var packet));

            var tracker = new InboundSequenceTracker(ServerSeed);
            Assert.IsTrue(tracker.TryPeekKey(packet.Sequence, out var key));
            Assert.AreNotEqual(key, packet.ChecksumKey);
        }

        private static void Verify(InboundSequenceTracker tracker, string hex, uint sequence)
        {
            Assert.IsTrue(InboundPacket.TryParse(Hex.ToBytes(hex), out var packet));
            Assert.AreEqual(sequence, packet.Sequence);
            Assert.IsTrue(packet.Has(PacketHeaderFlags.EncryptedChecksum));

            Assert.IsTrue(tracker.TryPeekKey(packet.Sequence, out var key));
            Assert.AreEqual(key, packet.ChecksumKey, $"The checksum of sequence {sequence} doesn't match its key.");

            tracker.Accept(packet.Sequence, encrypted: true);
        }
    }
}
