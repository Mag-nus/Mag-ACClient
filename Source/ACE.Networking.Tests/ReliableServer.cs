using System;
using System.Buffers.Binary;
using System.Collections.Generic;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client.Protocol;
using ACE.Networking.Common;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// A server that recovers from loss the way the protocol expects of one.
    /// It asks again for what it is missing, resends what it is asked for, and acks only when nothing is missing.
    /// <see cref="TestServer"/> builds its packets.
    /// </summary>
    internal sealed class ReliableServer
    {
        private readonly TestServer packets;
        private readonly InboundSequenceTracker fromClient = new InboundSequenceTracker(TestServer.ClientSeed);
        private readonly FragmentAssembler assembler = new FragmentAssembler();
        private double lastAckTime;
        private uint nextMessageSequence = 100;

        public ReliableServer(TestServer packets, double now)
        {
            this.packets = packets;
            lastAckTime = now;
        }

        /// <summary>
        /// Whole messages from the client.
        /// </summary>
        public readonly List<byte[]> Received = new List<byte[]>();

        /// <summary>
        /// Datagrams waiting to go to the client.
        /// </summary>
        public readonly List<byte[]> Outbox = new List<byte[]>();

        /// <summary>
        /// Sequences the client said it could not send again.
        /// </summary>
        public int Rejections { get; private set; }

        public void SendMessage(byte[] message, GameMessageGroup queue = GameMessageGroup.UIQueue)
        {
            var count = (message.Length + WireFormat.MaxFragmentDataSize - 1) / WireFormat.MaxFragmentDataSize;
            var sequence = nextMessageSequence++;

            for (var i = 0; i < count; i++)
            {
                var start = i * WireFormat.MaxFragmentDataSize;
                var data = message.AsSpan(start, Math.Min(WireFormat.MaxFragmentDataSize, message.Length - start)).ToArray();
                Outbox.Add(packets.Send(new ServerPacketSpec().AddFragment(sequence, (ushort)count, (ushort)i, queue, data)));
            }
        }

        public void OnDatagram(byte[] datagram)
        {
            Assert.IsTrue(InboundPacket.TryParse(datagram, out var packet), "The client sent a packet that doesn't parse.");

            if (packet.Sequence == 0)
                return;

            var encrypted = packet.Has(PacketHeaderFlags.EncryptedChecksum);

            if (!encrypted)
                Assert.IsTrue(packet.IsPlainChecksumValid, "The client sent a bad plain checksum.");
            else if (fromClient.TryPeekKey(packet.Sequence, out var key))
                Assert.AreEqual(key, packet.ChecksumKey, $"The client's sequence {packet.Sequence} doesn't match its key.");
            else
                return;

            fromClient.Accept(packet.Sequence, encrypted);

            for (var ids = packet.RetransmitRequest; ids.Length >= 4; ids = ids.Slice(4))
            {
                var sequence = BinaryPrimitives.ReadUInt32LittleEndian(ids);
                if (packets.HasSent(sequence))
                    Outbox.Add(packets.Resend(sequence));
                else
                    Outbox.Add(packets.SendPlain(new ServerPacketSpec { RetransmitReject = new[] { sequence } }));
            }

            for (var ids = packet.RetransmitReject; ids.Length >= 4; ids = ids.Slice(4))
            {
                fromClient.Forget(BinaryPrimitives.ReadUInt32LittleEndian(ids));
                Rejections++;
            }

            foreach (var fragment in packet.GetFragments())
            {
                if (assembler.TryAdd(fragment, out var message))
                    Received.Add(message.ToArray());
            }
        }

        /// <summary>
        /// Sends a retransmit request every 0.6 s while anything is missing, and otherwise an ack every 2 s.
        /// Both repeat the last sequence sent, which is how the client learns that the newest packet was lost.
        /// </summary>
        public void Update(double now)
        {
            if (now - lastAckTime < (fromClient.MissingCount > 0 ? 0.6 : 2.0))
                return;

            lastAckTime = now;

            if (fromClient.MissingCount == 0)
            {
                Outbox.Add(packets.SendPlain(new ServerPacketSpec { Ack = fromClient.Highest }));
                return;
            }

            var missing = new uint[114];
            var count = fromClient.CopyMissing(missing);
            Outbox.Add(packets.SendPlain(new ServerPacketSpec { RetransmitRequest = missing.AsSpan(0, count).ToArray() }));
        }
    }
}
