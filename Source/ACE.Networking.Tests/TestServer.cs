using System;
using System.Collections.Generic;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Common.Cryptography;
using ACE.Networking.Common;
using ACE.Networking.Common.Packets;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// Plays the server with ACE's own packet classes.
    /// It builds packets with <see cref="ServerPacket"/> and checks the client's with <see cref="ClientPacket"/>, as ACE.Server does.
    /// </summary>
    internal sealed class TestServer
    {
        public const ushort ServerId = 11;
        public const ushort ClientNetId = 80;
        public const ulong Cookie = 0x4BDA540B588E3C6D;
        public const double StartTime = 536068983.843;

        public const uint ServerSeed = 0x540D82BA;
        public const uint ClientSeed = 0x34A75CAF;

        private static readonly byte[] serverSeed = BitConverter.GetBytes(ServerSeed);
        private static readonly byte[] clientSeed = BitConverter.GetBytes(ClientSeed);

        private readonly ISAAC serverKeys = new ISAAC(serverSeed);
        private readonly Dictionary<uint, ServerPacketSpec> sentSpecs = new Dictionary<uint, ServerPacketSpec>();
        private readonly Dictionary<uint, uint> sentKeys = new Dictionary<uint, uint>();

        /// <summary>
        /// Verifies the client's encrypted checksums the way ACE.Server does.
        /// </summary>
        public readonly CryptoSystem ClientKeys = new CryptoSystem(clientSeed);

        public ushort Iteration = 2;
        public ushort Interval;
        public uint Sequence = 1;

        public byte[] ConnectRequest()
        {
            var packet = new PacketOutboundConnectRequest(StartTime, Cookie, ClientNetId, serverSeed, clientSeed);
            packet.Header.Id = ServerId;
            packet.Header.Iteration = Iteration;
            return Pack(packet);
        }

        /// <summary>
        /// Builds a sequenced packet with an encrypted checksum.
        /// </summary>
        public byte[] Send(ServerPacketSpec spec)
        {
            var sequence = ++Sequence;
            sentSpecs[sequence] = spec;
            sentKeys[sequence] = serverKeys.Next();
            return Build(spec, sequence, sentKeys[sequence], retransmission: false);
        }

        public bool HasSent(uint sequence)
        {
            return sentSpecs.ContainsKey(sequence);
        }

        public byte[] Resend(uint sequence)
        {
            return Build(sentSpecs[sequence], sequence, sentKeys[sequence], retransmission: true);
        }

        /// <summary>
        /// Builds a packet with a plain checksum that repeats the last sequence number used.
        /// </summary>
        public byte[] SendPlain(ServerPacketSpec spec)
        {
            return Build(spec, Sequence, null, retransmission: false);
        }

        /// <summary>
        /// Parses a datagram from the client and checks its checksum, both with ACE's code.
        /// </summary>
        public ClientPacket Read(SentDatagram datagram)
        {
            var packet = new ClientPacket();
            Assert.IsTrue(packet.Unpack(datagram.Data, datagram.Data.Length), "ACE could not parse the client's packet.");
            Assert.IsTrue(packet.VerifyCRC(ClientKeys), "ACE rejected the client's checksum.");
            return packet;
        }

        private byte[] Build(ServerPacketSpec spec, uint sequence, uint? key, bool retransmission)
        {
            var packet = new ServerPacket();
            var flags = PacketHeaderFlags.None;

            packet.InitializeDataWriter();
            var writer = packet.DataWriter;

            if (spec.RetransmitRequest != null)
            {
                flags |= PacketHeaderFlags.RequestRetransmit;
                writer.Write(spec.RetransmitRequest.Length);
                foreach (var id in spec.RetransmitRequest)
                    writer.Write(id);
            }

            if (spec.RetransmitReject != null)
            {
                flags |= PacketHeaderFlags.RejectRetransmit;
                writer.Write(spec.RetransmitReject.Length);
                foreach (var id in spec.RetransmitReject)
                    writer.Write(id);
            }

            if (spec.Ack.HasValue)
            {
                flags |= PacketHeaderFlags.AckSequence;
                writer.Write(spec.Ack.Value);
            }

            if (spec.NetError != null)
            {
                flags |= PacketHeaderFlags.NetError;
                writer.Write(spec.NetError[0]);
                writer.Write(spec.NetError[1]);
            }

            if (spec.NetErrorDisconnect != null)
            {
                flags |= PacketHeaderFlags.NetErrorDisconnect;
                writer.Write(spec.NetErrorDisconnect[0]);
                writer.Write(spec.NetErrorDisconnect[1]);
            }

            if (spec.TimeSync.HasValue)
            {
                flags |= PacketHeaderFlags.TimeSync;
                writer.Write(spec.TimeSync.Value);
            }

            if (spec.EchoRequest.HasValue)
            {
                flags |= PacketHeaderFlags.EchoRequest;
                writer.Write(spec.EchoRequest.Value);
            }

            if (spec.EchoResponse != null)
            {
                flags |= PacketHeaderFlags.EchoResponse;
                writer.Write(spec.EchoResponse[0]);
                writer.Write(spec.EchoResponse[1]);
            }

            foreach (var fragment in spec.Fragments)
            {
                flags |= PacketHeaderFlags.BlobFragments;
                packet.Fragments.Add(fragment);
            }

            if (key.HasValue)
            {
                flags |= PacketHeaderFlags.EncryptedChecksum;
                packet.IssacXor = key.Value;
            }

            if (retransmission)
                flags |= PacketHeaderFlags.Retransmission;

            packet.Header.Flags = flags;
            packet.Header.Sequence = sequence;
            packet.Header.Id = ServerId;
            packet.Header.Iteration = Iteration;
            packet.Header.Time = Interval;
            return Pack(packet);
        }

        private static byte[] Pack(ServerPacket packet)
        {
            var buffer = new byte[1024];
            packet.CreateReadyToSendPacket(buffer, out var size);
            return buffer.AsSpan(0, size).ToArray();
        }
    }
}
