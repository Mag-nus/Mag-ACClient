using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Net;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client;
using ACE.Networking.Client.Protocol;
using ACE.Networking.Common;
using ACE.Networking.Common.Connection;
using ACE.Networking.Common.Packets;
using ACE.Networking.Tests.Packets;

namespace ACE.Networking.Tests.Client
{
    /// <summary>
    /// Replays retail sessions through the client's connections: the servers' packets go in, each message that the retail client sent is sent too,
    /// and it has to go where retail sent it. Every world login request and connect response has to match as well.<para />
    /// The captures aren't in the repository. They are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class ClientServersCaptureTests
    {
        /// <summary>
        /// A message that the retail client sent within this of a switch, or of leaving the world, may have gone either way
        /// </summary>
        private const double SameFrame = 0.3;

        private const uint EnterWorldRequest = 0xF7C8;
        private const uint EnterWorld = 0xF657;
        private const uint ServerReady = 0xF7DF;
        private const uint LogOff = 0xF653;

        private sealed class Host : IClientServersHost
        {
            public ClientServers Servers;
            public double Now;

            public readonly List<(PacketHeaderFlags Flags, byte[] Data, IPEndPoint To)> Sent = new List<(PacketHeaderFlags, byte[], IPEndPoint)>();

            /// <summary>
            /// When the world last left the client or moved it: messages around then may differ
            /// </summary>
            public double LastMove = double.NegativeInfinity;

            public void SendDatagram(ReadOnlySpan<byte> datagram, SocketAddress address)
            {
                var flags = (PacketHeaderFlags)BinaryPrimitives.ReadUInt32LittleEndian(datagram.Slice(4));
                var to = (IPEndPoint)new IPEndPoint(IPAddress.Any, 0).Create(address);

                Sent.Add((flags, datagram.ToArray(), to));
            }

            public void OnMessage(GameMessageGroup queue, ReadOnlySpan<byte> message)
            {
                var opcode = message.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(message) : 0;

                if (opcode == ServerReady || opcode == LogOff)
                {
                    Servers.LeaveWorld();
                    LastMove = Now;
                }
            }

            public void OnStateChanged(ClientConnectionState state, ConnectionClosed closed)
            {
            }
        }

        /// <summary>
        /// What one server's connection sent, put back into messages
        /// </summary>
        private sealed class ClientStream
        {
            public readonly HashSet<uint> Seen = new HashSet<uint>();
            public readonly FragmentAssembler Messages = new FragmentAssembler(ushort.MaxValue, int.MaxValue);
        }

        [TestMethod]
        [DataRow("02-01-2017/Asherons-Call-5/pkt_2017-1-31_1485861182_log.pcap")]
        [DataRow("02-03-2017/pcaps2-20170203071709")]
        public void TheRetailClientsTraffic_GoesWhereRetailSentIt(string capture)
        {
            var path = RetailCaptureTests.FindCapture(capture);

            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var datagrams = PcapReader.Read(path).ToList();
            var login = datagrams.FirstOrDefault(datagram => RetailCaptureTests.IsServerPort(datagram.DestinationPort) && Flags(datagram).HasFlag(PacketHeaderFlags.LoginRequest));

            Assert.IsNotNull(login, "The capture has no login.");

            var host = new Host();
            var servers = host.Servers = new ClientServers(host, ClientHarness.Account, ClientHarness.Password);
            var streams = new Dictionary<IPEndPoint, ClientStream>();

            var messages = 0;
            var sameFrame = new List<string>();
            var wrong = new List<string>();
            var logins = new HashSet<(ulong, IPEndPoint)>();
            var responses = new HashSet<(ulong, IPEndPoint)>();
            var ourLogins = new HashSet<(ulong, IPEndPoint)>();
            var ourResponses = new HashSet<(ulong, IPEndPoint)>();

            var start = login.Time;

            host.Now = 0;
            servers.Start(0, ClientHarness.UnixTime, new IPEndPoint(new IPAddress(login.DestinationAddress), login.DestinationPort).Serialize());

            foreach (var datagram in datagrams.Where(datagram => datagram.Time >= start))
            {
                var now = datagram.Time - start;

                AdvanceTo(servers, host, now);

                if (RetailCaptureTests.IsServerPort(datagram.SourcePort) && !RetailCaptureTests.IsServerPort(datagram.DestinationPort))
                {
                    if (Flags(datagram).HasFlag(PacketHeaderFlags.ServerSwitch))
                        host.LastMove = now;

                    servers.OnDatagram(datagram.Payload, new IPEndPoint(new IPAddress(datagram.SourceAddress), datagram.SourcePort).Serialize(), now);
                }
                else if (RetailCaptureTests.IsServerPort(datagram.DestinationPort) && InboundPacket.TryParse(datagram.Payload, out var packet))
                {
                    var to = new IPEndPoint(new IPAddress(datagram.DestinationAddress), datagram.DestinationPort);
                    var main = new IPEndPoint(to.Address, to.Port & ~1);

                    if (packet.Has(PacketHeaderFlags.WorldLoginRequest))
                        logins.Add((packet.WorldLoginRequest, to));

                    if (packet.Has(PacketHeaderFlags.ConnectResponse))
                    {
                        responses.Add((packet.ConnectResponse, to));
                        streams.Remove(main);
                    }

                    if (!packet.Has(PacketHeaderFlags.BlobFragments))
                        continue;

                    if (!streams.TryGetValue(main, out var stream))
                        streams.Add(main, stream = new ClientStream());

                    // A second copy of a packet counts once
                    if (!stream.Seen.Add(packet.Sequence))
                        continue;

                    foreach (var fragment in packet.GetFragments())
                    {
                        if (stream.Messages.Add(fragment, now, out var message) != FragmentResult.Complete || servers.State != ClientConnectionState.Connected)
                            continue;

                        var opcode = BinaryPrimitives.ReadUInt32LittleEndian(message);

                        if (opcode == EnterWorldRequest)
                        {
                            servers.LeaveWorld();
                            host.LastMove = now;
                        }

                        host.Sent.Clear();
                        servers.Send((GameMessageGroup)fragment.Queue, message);
                        servers.Update(now);

                        var ours = host.Sent.FirstOrDefault(sent => sent.Flags.HasFlag(PacketHeaderFlags.BlobFragments)).To;

                        if (opcode == EnterWorld)
                            servers.EnterWorld();

                        messages++;

                        if (ours == null || !ours.Address.Equals(main.Address) || (ours.Port & ~1) != main.Port)
                        {
                            var difference = $"{now:F3}: opcode {opcode:X}, queue {fragment.Queue}, retail {main}, ours {ours}";

                            (now - host.LastMove <= SameFrame ? sameFrame : wrong).Add(difference);
                        }
                    }
                }

                foreach (var sent in host.Sent)
                {
                    if (sent.Flags == PacketHeaderFlags.WorldLoginRequest)
                        ourLogins.Add((BinaryPrimitives.ReadUInt64LittleEndian(sent.Data.AsSpan(WireFormat.HeaderSize)), sent.To));
                    else if (sent.Flags == PacketHeaderFlags.ConnectResponse)
                        ourResponses.Add((BinaryPrimitives.ReadUInt64LittleEndian(sent.Data.AsSpan(WireFormat.HeaderSize)), sent.To));
                }

                host.Sent.Clear();
            }

            var statistics = servers.GetStatistics(host.Now);

            Console.WriteLine($"{messages} messages, {sameFrame.Count} differ in the same frame as a move, {wrong.Count} otherwise; " +
                $"{logins.Count} world logins, {responses.Count} connect responses; {statistics.DatagramsDropped} datagrams dropped.");

            Assert.IsGreaterThan(0, messages);
            Assert.IsGreaterThan(0, logins.Count);
            Assert.IsEmpty(wrong, string.Join(Environment.NewLine, wrong.Take(10)));

            var missingLogins = logins.Except(ourLogins).ToList();
            var missingResponses = responses.Except(ourResponses).ToList();

            Assert.IsEmpty(missingLogins, string.Join(", ", missingLogins.Take(5)));
            Assert.IsEmpty(missingResponses, string.Join(", ", missingResponses.Take(5)));
        }

        /// <summary>
        /// Runs every update that falls due before <paramref name="time"/>, as the client would between two datagrams.
        /// </summary>
        private static void AdvanceTo(ClientServers servers, Host host, double time)
        {
            while (true)
            {
                var next = servers.GetNextUpdateTime() + ClientHarness.Slack;

                if (next > time)
                    break;

                host.Now = next;
                servers.Update(next);
            }

            host.Now = time;
        }

        private static PacketHeaderFlags Flags(CapturedDatagram datagram)
        {
            return datagram.Payload.Length < WireFormat.HeaderSize ? PacketHeaderFlags.None : (PacketHeaderFlags)BinaryPrimitives.ReadUInt32LittleEndian(datagram.Payload.AsSpan(4));
        }
    }
}
