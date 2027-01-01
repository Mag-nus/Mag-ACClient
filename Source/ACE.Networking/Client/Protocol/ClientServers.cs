using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Packets;
using ACE.Networking.Server;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// A client's connections to its servers, a <see cref="ClientProtocol"/> each, with no socket and no clock of its own.<para />
    /// A client logs in to one server.
    /// That server, and those after it, can refer it to others and hand the game over to them.
    /// The logon server takes the login's messages and the current server all the others.
    /// The session ends with either of the two, and any other server comes and goes without a word.<para />
    /// The owner passes in received datagrams with their sender, and the time, in seconds on any clock that only moves forward.<para />
    /// retail: ClientNet<para />
    /// Not thread-safe: calls must not overlap.
    /// The host may call back in from inside a call.
    /// </summary>
    public sealed class ClientServers : IMessageSender
    {
        /// <summary>
        /// retail: ClientNet::VerifyHeader, ClientNet::HandleReferral
        /// </summary>
        private const int MaxServers = 256;

        private const uint WorldSwitch = 0;
        private const uint LogonSwitch = 1;

        /// <summary>
        /// One server's connection. It is the protocol's host, and knows the server's address.
        /// </summary>
        private sealed class Server : IClientProtocolHost
        {
            private readonly ClientServers owner;
            private SocketAddress secondAddress;

            public ClientProtocol Protocol;

            /// <summary>
            /// Where the server's connect request came from
            /// </summary>
            public SocketAddress Address;

            /// <summary>
            /// The connection is gone: nothing more goes out for it.
            /// </summary>
            public bool Removed;

            public Server(ClientServers owner, string account, string password, string clientVersion)
            {
                this.owner = owner;

                Protocol = new ClientProtocol(this, account, password, clientVersion, owner.shared);
            }

            public void SetAddress(SocketAddress address)
            {
                Address = NetworkServer.Copy(address);
                secondAddress = NextPort(address);
            }

            void IClientProtocolHost.SendDatagram(ReadOnlySpan<byte> datagram, ServerPort port)
            {
                if (Removed)
                    return;

                var second = port == ServerPort.Secondary;

                // Before the connect request, there is only the address to log in to
                if (Protocol.State == ClientConnectionState.LoggingIn)
                    owner.host.SendDatagram(datagram, second ? NextPort(owner.loginAddress) : owner.loginAddress);
                else
                    owner.host.SendDatagram(datagram, second ? secondAddress : Address);
            }

            void IClientProtocolHost.OnMessage(GameMessageGroup queue, ReadOnlySpan<byte> message)
            {
                // A message that was complete when its server was dropped is still delivered, as retail's queue would, but none once the session is over
                if (!owner.ended)
                    owner.host.OnMessage(queue, message);
            }

            void IClientProtocolHost.OnStateChanged(ClientConnectionState state, ConnectionClosed closed)
            {
                owner.OnStateChanged(this, state, closed);
            }

            void IClientProtocolHost.OnReferral(ReadOnlySpan<byte> referral)
            {
                owner.OnReferral(referral);
            }

            void IClientProtocolHost.OnServerSwitch(uint sequence, uint type)
            {
                owner.OnServerSwitch(this, sequence, type);
            }

            // retail: ClientNet::LogonUseTime reads the address for every login request that is still to go
            void IClientProtocolHost.OnLogonServerAddr(ReadOnlySpan<byte> address)
            {
                owner.loginAddress = ReadAddress(address);
            }
        }

        /// <summary>
        /// A server that the client was told to log in to, and hasn't heard from
        /// </summary>
        private sealed class Referral
        {
            public ushort Id;
            public SocketAddress Address;
            public ulong Cookie;
            public int Sent;
            public double NextSend = double.NegativeInfinity;
        }

        private struct Counts
        {
            public long Sent;
            public long Received;
            public long Dropped;
            public long ChecksumFailures;
            public long Resent;
            public long Requested;

            public void Add(ClientProtocol protocol)
            {
                Sent += protocol.DatagramsSent;
                Received += protocol.DatagramsReceived;
                Dropped += protocol.DatagramsDropped;
                ChecksumFailures += protocol.ChecksumFailures;
                Resent += protocol.PacketsResent;
                Requested += protocol.PacketsRequested;
            }
        }

        private readonly IClientServersHost host;
        private readonly string account;
        private readonly string password;
        private readonly string clientVersion;
        private readonly ClientSharedState shared = new ClientSharedState();

        private readonly List<Server> servers = new List<Server>();
        private readonly List<Referral> referrals = new List<Referral>();
        private readonly byte[] sendBuffer = new byte[WireFormat.MaxDatagramSize];

        private Server logon;
        private Server current;
        private bool inWorld;
        private bool ended;

        // The number of the last switch of each type
        private uint? lastWorldSwitch;
        private uint? lastLogonSwitch;

        private SocketAddress loginAddress;

        /// <summary>
        /// The time of the call that is running, for what the host calls back with
        /// </summary>
        private double time;

        // The datagrams that reached no connection or were sent for none, and the counts of the connections that are gone
        private Counts retired;

        /// <exception cref="ArgumentException">The version, the account and the password don't fit in a login request.</exception>
        public ClientServers(IClientServersHost host, string account, string password, string clientVersion = ClientProtocol.RetailClientVersion)
        {
            ArgumentNullException.ThrowIfNull(host);

            this.host = host;
            this.account = account;
            this.password = password;
            this.clientVersion = clientVersion;

            logon = new Server(this, account, password, clientVersion);
            current = logon;

            servers.Add(logon);
        }

        public ClientConnectionState State { get; private set; }

        /// <summary>
        /// The last round trip to the current server, in seconds
        /// </summary>
        public float? RoundTripTime => current.Protocol.RoundTripTime;

        /// <summary>
        /// The server's clock at a local time, in seconds: the time of the last TimeSync from any server, counted on from there.
        /// Null until the first one arrives.
        /// </summary>
        public double? GetServerTime(double now)
        {
            return current.Protocol.GetServerTime(now);
        }

        /// <summary>
        /// The counts are summed over every connection that there has been.
        /// The round trip and the time since data are the current server's.
        /// </summary>
        public ClientConnectionStatistics GetStatistics(double now)
        {
            var counts = retired;
            var unacknowledged = 0;
            var partial = 0;

            foreach (var server in servers)
            {
                counts.Add(server.Protocol);
                unacknowledged += server.Protocol.UnacknowledgedPackets;
                partial += server.Protocol.PartialMessages;
            }

            // retail: ClientNet::ProcessConnection, TimeSinceLastGotData
            double? sinceData = current.Protocol.HasConnection ? now - current.Protocol.LastReceiveTime : null;

            return new ClientConnectionStatistics(counts.Sent, counts.Received, counts.Dropped, counts.ChecksumFailures, SimulatedLosses: 0, counts.Resent,
                counts.Requested, unacknowledged, partial, RoundTripTime, sinceData);
        }

        /// <summary>
        /// Sends the first login request.
        /// </summary>
        /// <param name="unixTime">Seconds since 1970, which the login request carries</param>
        /// <param name="address">The server's login port. Its second port is the next one.</param>
        public void Start(double now, uint unixTime, SocketAddress address)
        {
            ArgumentNullException.ThrowIfNull(address);

            time = now;
            loginAddress = NetworkServer.Copy(address);

            logon.Protocol.Start(now, unixTime);
        }

        /// <summary>
        /// Takes one datagram, then does whatever is due for the server that it came from.
        /// </summary>
        public void OnDatagram(ReadOnlySpan<byte> datagram, SocketAddress from, double now)
        {
            if (State == ClientConnectionState.NotStarted || ended)
                return;

            time = now;

            if (datagram.Length < WireFormat.HeaderSize)
            {
                Drop();

                return;
            }

            var sequence = BinaryPrimitives.ReadUInt32LittleEndian(datagram);
            var flags = (PacketHeaderFlags)BinaryPrimitives.ReadUInt32LittleEndian(datagram.Slice(4));
            var id = BinaryPrimitives.ReadUInt16LittleEndian(datagram.Slice(12));
            var iteration = BinaryPrimitives.ReadUInt16LittleEndian(datagram.Slice(18));

            // retail: ClientNet::VerifyHeader
            if (id >= MaxServers)
            {
                Drop();

                return;
            }

            // Until the logon server's connect request, only it is heard
            if (logon.Protocol.State == ClientConnectionState.LoggingIn)
            {
                if (!IsSameEndPoint(from, loginAddress) && !IsSameEndPoint(from, NextPort(loginAddress)))
                    return;

                if ((flags & PacketHeaderFlags.ConnectRequest) != 0)
                    logon.SetAddress(from);

                logon.Protocol.OnDatagram(datagram, now);

                return;
            }

            var server = Find(id);

            if (server != null)
            {
                if (!IsSameAddress(from, server.Address))
                {
                    Drop();

                    return;
                }

                // A newer iteration is a new connection: the old one is removed first.
                // retail: ClientNet::HandleConnectionRequest
                if ((flags & PacketHeaderFlags.ConnectRequest) == 0 || !ClientProtocol.IsNewer(iteration, server.Protocol.Iteration) ||
                    !InboundPacket.TryParse(datagram, out var replacement) || !IsValidUnsequenced(replacement))
                {
                    server.Protocol.OnDatagram(datagram, now);

                    return;
                }

                Remove(server, new ConnectionClosed(DisconnectReason.ServerDisconnected));

                if (!ended)
                    Accept(datagram, from, now);

                return;
            }

            // Retail takes a connect request from any address. We take one only from the logon server or an address that the client was referred to.
            if (sequence != 0 || !IsKnownAddress(from))
            {
                Drop();

                return;
            }

            if ((flags & PacketHeaderFlags.ConnectRequest) != 0)
            {
                Accept(datagram, from, now);

                return;
            }

            // retail: ClientNet::ProcessOptionalHeader ends the session on an error from any server
            if ((flags & PacketHeaderFlags.NetError) != 0 && InboundPacket.TryParse(datagram, out var packet) && IsValidUnsequenced(packet))
            {
                retired.Received++;
                End(new ConnectionClosed(DisconnectReason.ServerError, packet.NetErrorStringId, packet.NetErrorTableId), tellServers: true);

                return;
            }

            Drop();
        }

        /// <summary>
        /// Does whatever is due for every server, and for every referral.
        /// </summary>
        public void Update(double now)
        {
            if (State == ClientConnectionState.NotStarted || ended)
                return;

            time = now;

            // An update can remove servers, so the list is walked backwards and without a copy
            for (var i = servers.Count - 1; i >= 0 && !ended; i--)
            {
                if (i < servers.Count)
                    servers[i].Protocol.Update(now);
            }

            if (!ended)
                ProcessReferrals();
        }

        /// <summary>
        /// When <see cref="Update"/> next needs to run, if nothing arrives and nothing is sent before. Infinity once the session has ended.
        /// </summary>
        public double GetNextUpdateTime()
        {
            var next = double.PositiveInfinity;

            if (ended)
                return next;

            foreach (var server in servers)
                next = Math.Min(next, server.Protocol.GetNextUpdateTime());

            foreach (var referral in referrals)
                next = Math.Min(next, referral.NextSend);

            return next;
        }

        /// <summary>
        /// Queues a copy of a message for the logon server or the current one, whichever takes its queue. It goes out with the next <see cref="Update"/>.
        /// </summary>
        public void Send(GameMessageGroup queue, ReadOnlySpan<byte> message)
        {
            if (ended)
                throw new InvalidOperationException("The connection is closed.");

            (ClientProtocol.IsLogonQueue(queue) ? logon : current).Protocol.Send(queue, message);
        }

        /// <summary>
        /// The character is in the world from now on.<para />
        /// retail: ClientNet::EnterWorld
        /// </summary>
        public void EnterWorld()
        {
            inWorld = true;
        }

        /// <summary>
        /// Drops every server but the logon server, without telling them, and goes back to it.<para />
        /// retail: ClientNet::ExitWorldDisconnect
        /// </summary>
        public void LeaveWorld()
        {
            inWorld = false;
            current = logon;
            lastWorldSwitch = null;

            foreach (var server in servers.ToArray())
            {
                if (server != logon)
                    Retire(server);
            }
        }

        /// <summary>
        /// Tells every server that this client is leaving, and ends the session.<para />
        /// retail: ClientNet::LogOffServer
        /// </summary>
        public void LogOff()
        {
            if (State != ClientConnectionState.NotStarted)
                End(new ConnectionClosed(DisconnectReason.LoggedOff), tellServers: true);
        }

        /// <summary>
        /// Ends the session without telling the servers, for when the owner can no longer send or receive.
        /// </summary>
        public void Abort(DisconnectReason reason)
        {
            End(new ConnectionClosed(reason), tellServers: false);
        }

        private void Accept(ReadOnlySpan<byte> datagram, SocketAddress from, double now)
        {
            var server = new Server(this, account, password, clientVersion);

            server.SetAddress(from);

            if (server.Protocol.Connect(datagram, now) != DropReason.None)
            {
                Retire(server);

                return;
            }

            servers.Add(server);

            referrals.RemoveAll(referral => referral.Id == server.Protocol.ServerId);
        }

        private void OnStateChanged(Server server, ClientConnectionState state, ConnectionClosed closed)
        {
            if (ended || server.Removed)
                return;

            if (state == ClientConnectionState.Closed)
            {
                Remove(server, closed);

                return;
            }

            // The session connects once, with the server that was logged in to. The others connect in silence.
            if (server == logon && State != ClientConnectionState.Connected)
            {
                State = state;

                host.OnStateChanged(state, default);
            }
        }

        /// <summary>
        /// retail: ClientNet::RemoveConnection
        /// </summary>
        private void Remove(Server server, ConnectionClosed closed)
        {
            // An error from any server ends the session, and so does the end of the logon server or of the current one
            if (server == logon || server == current || closed.Reason == DisconnectReason.ServerError)
            {
                // Nothing more goes to the server that is gone. Its connection is closed already, unless a newer one replaces it.
                server.Removed = true;

                End(closed, tellServers: true);

                return;
            }

            var cookie = server.Protocol.ReferralCookie;

            Retire(server);

            // retail: ClientNet::ProcessConnection. Silent, with a cookie: log in to it again.
            if (closed.Reason == DisconnectReason.TimedOut && cookie != 0)
                Refer(server.Protocol.ServerId, server.Address, cookie);
        }

        /// <summary>
        /// Takes a server out, and keeps its counts.
        /// </summary>
        private void Retire(Server server)
        {
            server.Removed = true;
            servers.Remove(server);

            retired.Add(server.Protocol);
        }

        private void End(ConnectionClosed closed, bool tellServers)
        {
            if (ended)
                return;

            ended = true;
            referrals.Clear();

            foreach (var server in servers)
            {
                if (tellServers && !server.Removed)
                    server.Protocol.LogOff();
                else
                    server.Protocol.Abort(closed.Reason);
            }

            State = ClientConnectionState.Closed;

            host.OnStateChanged(State, closed);
        }

        /// <summary>
        /// retail: ClientNet::HandleReferral
        /// </summary>
        private void OnReferral(ReadOnlySpan<byte> referral)
        {
            var cookie = BinaryPrimitives.ReadUInt64LittleEndian(referral);
            var address = ReadAddress(referral.Slice(8));
            var id = BinaryPrimitives.ReadUInt16LittleEndian(referral.Slice(24));

            if (id >= MaxServers)
                return;

            var server = Find(id);

            // A connection that the server has ended is no longer one
            if (server != null && server.Protocol.IsDisconnecting)
            {
                Remove(server, new ConnectionClosed(DisconnectReason.ServerDisconnected));

                if (ended)
                    return;

                server = null;
            }

            if (server != null)
                server.Protocol.ReferralCookie = cookie;
            else
                Refer(id, address, cookie);
        }

        private void Refer(ushort id, SocketAddress address, ulong cookie)
        {
            foreach (var referral in referrals)
            {
                if (referral.Id == id)
                    return;
            }

            referrals.Add(new Referral { Id = id, Address = address, Cookie = cookie });

            ProcessReferrals();
        }

        /// <summary>
        /// retail: ClientNet::ProcessReferralQueue
        /// </summary>
        private void ProcessReferrals()
        {
            for (var i = referrals.Count - 1; i >= 0; i--)
            {
                var referral = referrals[i];

                if (!(referral.NextSend < time))
                    continue;

                if (RetailTiming.ReferralLifetime / RetailTiming.WorldLoginRequestInterval <= referral.Sent)
                {
                    referrals.RemoveAt(i);

                    continue;
                }

                referral.Sent++;
                referral.NextSend = time + RetailTiming.WorldLoginRequestInterval;

                // Every field of the header is zero
                var writer = new PacketWriter(sendBuffer);

                writer.WriteWorldLoginRequest(referral.Cookie);

                var length = writer.Finish(sequence: 0, id: 0, time: 0, iteration: 0);

                retired.Sent++;
                host.SendDatagram(sendBuffer.AsSpan(0, length), referral.Address);

                // A host may end the session from inside the send
                if (ended)
                    return;
            }
        }

        /// <summary>
        /// retail: ClientNet::HandleServerSwitch
        /// </summary>
        private void OnServerSwitch(Server server, uint sequence, uint type)
        {
            if (server.Removed)
                return;

            if (type == WorldSwitch)
            {
                if (IsNewerSwitch(ref lastWorldSwitch, sequence))
                    current = server;
            }
            else if (type == LogonSwitch && IsNewerSwitch(ref lastLogonSwitch, sequence))
            {
                if (!inWorld)
                    current = server;

                logon = server;
            }
        }

        /// <summary>
        /// Takes a switch's number if it is the first of its type or newer than the last.<para />
        /// retail: ClientNet::HandleServerSwitch
        /// </summary>
        private static bool IsNewerSwitch(ref uint? last, uint sequence)
        {
            if (last.HasValue && !WireFormat.IsNewer(sequence, last.Value))
                return false;

            last = sequence;

            return true;
        }

        /// <summary>
        /// The connection to the server with an id, if there is one
        /// </summary>
        private Server Find(ushort id)
        {
            foreach (var server in servers)
            {
                if (server.Protocol.HasConnection && server.Protocol.ServerId == id)
                    return server;
            }

            return null;
        }

        private bool IsKnownAddress(SocketAddress from)
        {
            if (IsSameAddress(from, logon.Address))
                return true;

            foreach (var referral in referrals)
            {
                if (IsSameAddress(from, referral.Address))
                    return true;
            }

            return false;
        }

        private void Drop()
        {
            retired.Received++;
            retired.Dropped++;
        }

        /// <summary>
        /// A whole packet with no sequence and a plain checksum that holds
        /// </summary>
        private static bool IsValidUnsequenced(in InboundPacket packet)
        {
            return packet.Sequence == 0 && !packet.Has(PacketHeaderFlags.EncryptedChecksum) && packet.IsPlainChecksumValid;
        }

        /// <param name="bytes">A sockaddr_in: the family, the port in network order, and the address</param>
        private static SocketAddress ReadAddress(ReadOnlySpan<byte> bytes)
        {
            var port = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(2));

            return new IPEndPoint(new IPAddress(bytes.Slice(4, 4)), port).Serialize();
        }

        private static SocketAddress NextPort(SocketAddress address)
        {
            var next = NetworkServer.Copy(address);
            var port = next.Buffer.Span.Slice(2, 2);

            BinaryPrimitives.WriteUInt16BigEndian(port, (ushort)(BinaryPrimitives.ReadUInt16BigEndian(port) + 1));

            return next;
        }

        // The offsets of the port and the IP address in a socket address are the same on every system, which the layout of the family before them is not

        private static bool IsSameAddress(SocketAddress a, SocketAddress b)
        {
            if (a.Family != b.Family || a.Size != b.Size)
                return false;

            var start = a.Family == AddressFamily.InterNetworkV6 ? 8 : 4;
            var length = a.Family == AddressFamily.InterNetworkV6 ? 16 : 4;

            return a.Buffer.Span.Slice(start, length).SequenceEqual(b.Buffer.Span.Slice(start, length));
        }

        private static bool IsSameEndPoint(SocketAddress a, SocketAddress b)
        {
            return IsSameAddress(a, b) && a.Buffer.Span.Slice(2, 2).SequenceEqual(b.Buffer.Span.Slice(2, 2));
        }
    }
}
