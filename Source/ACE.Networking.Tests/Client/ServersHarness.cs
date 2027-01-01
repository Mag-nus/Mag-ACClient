using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Net;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Common.Cryptography;
using ACE.Networking.Client;
using ACE.Networking.Client.Protocol;
using ACE.Networking.Common;
using ACE.Networking.Common.Packets;
using ACE.Networking.Tests.Server;

namespace ACE.Networking.Tests.Client
{
    /// <summary>
    /// A client's connections on a test clock, against servers that the test plays. Each server has an id and an address of its own.
    /// </summary>
    internal sealed class ServersHarness : IClientServersHost
    {
        /// <summary>
        /// A server that the test plays, with where it is
        /// </summary>
        public sealed class Played
        {
            public readonly TestServer Server = new TestServer();
            public readonly IPEndPoint Address;

            public Played(ushort id, string address, int port)
            {
                Server.Id = id;
                Address = new IPEndPoint(IPAddress.Parse(address), port);
            }

            public ushort Id => Server.Id;

            public IPEndPoint SecondAddress => new IPEndPoint(Address.Address, Address.Port + 1);

            /// <summary>
            /// A referral to this server: the cookie, its address and its id
            /// </summary>
            public byte[] Referral(ulong cookie)
            {
                var bytes = new byte[WireFormat.ReferralSize];

                BinaryPrimitives.WriteUInt64LittleEndian(bytes, cookie);
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), 2);
                BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(10), (ushort)Address.Port);
                Address.Address.GetAddressBytes().CopyTo(bytes.AsSpan(12));
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(24), Server.Id);

                return bytes;
            }

            /// <summary>
            /// A packet from before any connection, which sends the login to another server
            /// </summary>
            public byte[] Redirect(Played to)
            {
                var datagram = new byte[WireFormat.HeaderSize + WireFormat.LogonServerAddrSize];
                var address = datagram.AsSpan(WireFormat.HeaderSize);

                to.Referral(0).AsSpan(8, WireFormat.LogonServerAddrSize).CopyTo(address);
                PacketWriter.WriteHeader(datagram, sequence: 0, PacketHeaderFlags.LogonServerAddr, Server.Id, time: 0, iteration: 0, Hash32.Calculate(address));

                return datagram;
            }
        }

        public sealed class Datagram
        {
            public byte[] Data;
            public IPEndPoint To;
            public double Time;

            public PacketHeaderFlags Flags => (PacketHeaderFlags)BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(4));

            public bool Has(PacketHeaderFlags flag) => (Flags & flag) != 0;
        }

        public readonly Played Login = new Played(0x0B, "10.0.0.1", 9000);
        public readonly Played Second = new Played(0x17, "10.0.0.2", 9002);
        public readonly Played Third = new Played(0x18, "10.0.0.3", 9004);

        public readonly List<Datagram> Sent = new List<Datagram>();
        public readonly List<(ushort Queue, byte[] Data)> Messages = new List<(ushort, byte[])>();
        public readonly List<ClientConnectionState> States = new List<ClientConnectionState>();

        public readonly ClientServers Servers;

        public ConnectionClosed Closed;
        public double Now;

        public ServersHarness()
        {
            Servers = new ClientServers(this, ClientHarness.Account, ClientHarness.Password);
        }

        public void SendDatagram(ReadOnlySpan<byte> datagram, SocketAddress address)
        {
            var to = (IPEndPoint)new IPEndPoint(IPAddress.Any, 0).Create(address);

            Sent.Add(new Datagram { Data = datagram.ToArray(), To = to, Time = Now });
        }

        public void OnMessage(GameMessageGroup queue, ReadOnlySpan<byte> message)
        {
            Messages.Add(((ushort)queue, message.ToArray()));
        }

        public void OnStateChanged(ClientConnectionState state, ConnectionClosed closed)
        {
            States.Add(state);

            if (state == ClientConnectionState.Closed)
                Closed = closed;
        }

        public void Deliver(byte[] datagram, IPEndPoint from)
        {
            Servers.OnDatagram(datagram, from.Serialize(), Now);
        }

        public void Deliver(byte[] datagram, Played from)
        {
            Deliver(datagram, from.Address);
        }

        /// <summary>
        /// Delivers a packet with the next sequence from a server.
        /// </summary>
        public void Say(Played from, BuildPacket build)
        {
            Deliver(from.Server.Send(build), from);
        }

        /// <summary>
        /// Logs in to the first server and connects, and forgets what was sent on the way.
        /// </summary>
        public void Connect()
        {
            Servers.Start(Now, ClientHarness.UnixTime, Login.Address.Serialize());
            Deliver(Login.Server.ConnectRequest(), Login);

            Now = 0.25;

            var time = TestServer.StartTime + Now;

            Say(Login, (ref PacketWriter writer) => writer.WriteTimeSync(time));

            Assert.AreEqual(ClientConnectionState.Connected, Servers.State);

            Sent.Clear();
        }

        /// <summary>
        /// The first server refers to another, which then connects.
        /// </summary>
        public void ConnectTo(Played other, ulong cookie = TestServer.Cookie)
        {
            var referral = other.Referral(cookie);

            Say(Login, (ref PacketWriter writer) => writer.WriteReferral(referral));
            Deliver(other.Server.ConnectRequest(), other);

            var time = TestServer.StartTime + Now;

            Say(other, (ref PacketWriter writer) => writer.WriteTimeSync(time));

            Sent.Clear();
        }

        /// <summary>
        /// A server takes over with a switch of a type: 0 for the world, 1 for the logon.
        /// </summary>
        public void Switch(Played to, uint sequence, uint type = 0)
        {
            Say(to, (ref PacketWriter writer) => writer.WriteServerSwitch(sequence, type));
        }

        /// <summary>
        /// Moves the clock to <paramref name="time"/>, and runs every update that falls due on the way.
        /// </summary>
        public void AdvanceTo(double time)
        {
            while (true)
            {
                var next = Servers.GetNextUpdateTime() + ClientHarness.Slack;

                if (next > time)
                    break;

                Now = Math.Max(Now, next);
                Servers.Update(Now);
            }

            Now = time;
        }

        /// <summary>
        /// Sends a message on a queue, and gives the address that it went to.
        /// </summary>
        public IPEndPoint SendOn(GameMessageGroup queue)
        {
            Sent.Clear();
            Servers.Send(queue, new byte[] { 1, 2, 3, 4 });
            Servers.Update(Now);

            return Sent.Single(datagram => datagram.Has(PacketHeaderFlags.BlobFragments)).To;
        }

        public Datagram[] SentTo(IPEndPoint address)
        {
            return Sent.Where(datagram => datagram.To.Equals(address)).ToArray();
        }

        public Datagram[] SentWith(PacketHeaderFlags flag)
        {
            return Sent.Where(datagram => datagram.Has(flag)).ToArray();
        }
    }
}
