using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ACE.Common.Cryptography;
using ACE.Networking.Common;

namespace ACE.Networking.Client.Protocol
{
    /// <summary>
    /// The client's side of the protocol, with no socket and no clock of its own.
    /// It covers login, the connect handshake, checksums, acks and resends, fragments, and the retail client's timing.<para />
    /// The caller passes in received datagrams and the current time.
    /// Datagrams to send and whole messages come back through <see cref="IClientProtocolHost"/>.
    /// Times are seconds on any clock that only moves forward.<para />
    /// Not thread-safe: calls must not overlap.
    /// </summary>
    internal sealed class ClientProtocol
    {
        /// <summary>
        /// The priority the retail client gives every message it sends.
        /// retail: Proto_UI::SendBlob
        /// </summary>
        private const uint MessagePriority = 5;

        private sealed class OutboundMessage
        {
            public byte[] Data;
            public ushort Queue;
            public uint Sequence;
            public uint Id;

            public int FragmentCount => (Data.Length + WireFormat.MaxFragmentDataSize - 1) / WireFormat.MaxFragmentDataSize;

            public ReadOnlySpan<byte> GetFragment(int index)
            {
                var start = index * WireFormat.MaxFragmentDataSize;
                return Data.AsSpan(start, Math.Min(WireFormat.MaxFragmentDataSize, Data.Length - start));
            }
        }

        private struct PlannedFragment
        {
            public OutboundMessage Message;
            public int Index;
        }

        /// <summary>
        /// One packet being put together: which waiting headers and fragments it will carry.
        /// </summary>
        private sealed class PacketPlan
        {
            public PacketHeaderFlags Headers;
            public int Size;
            public readonly List<PlannedFragment> Fragments = new List<PlannedFragment>();
        }

        private readonly IClientProtocolHost host;
        private readonly string account;
        private readonly string password;
        private readonly string clientVersion;
        private readonly ILogger logger;

        private readonly byte[] sendBuffer = new byte[WireFormat.MaxDatagramSize];

        // Login
        private uint loginTimestamp;
        private int loginRequestsSent;
        private double lastLoginRequestTime;

        // The connection, set up by the server's connect request.
        private ushort serverId;
        private ushort netId;
        private ushort iteration;
        private ulong cookie;
        private ISAAC outboundKeys;
        private InboundSequenceTracker inbound;
        private SentPacketStore sent = new SentPacketStore();
        private FragmentAssembler assembler = new FragmentAssembler();

        private double lastConnectResponseTime;
        private double lastReceiveTime;

        /// <summary>
        /// retail: FlowQueue::FlowQueue starts highestIDSent_ at 1, so the first sequenced packet is 2.
        /// </summary>
        private uint highestSequenceSent = 1;

        /// <summary>
        /// Added to local time to get the server's clock.
        /// Zero until the first TimeSync arrives.
        /// </summary>
        private double serverTimeOffset;

        /// <summary>
        /// When the last ack or retransmit request was queued, on the server's clock.
        /// retail: ReceiverData::timeStamp_
        /// </summary>
        private double ackTimestamp;

        private ushort localInterval = 1;
        private double nextIntervalTime;
        private ushort remoteInterval;
        private uint bytesReceived;

        // Waiting to be sent
        private bool pendingAck;
        private uint pendingAckSequence;
        private bool pendingTimeSync;
        private bool pendingEchoRequest;
        private readonly List<uint> pendingRetransmitRequest = new List<uint>();
        private readonly List<uint> pendingRetransmitReject = new List<uint>();
        private readonly List<uint> pendingResends = new List<uint>();
        private readonly Queue<EchoReply> pendingEchoResponses = new Queue<EchoReply>();
        private readonly Queue<FlowReport> pendingFlow = new Queue<FlowReport>();
        private readonly SendQueue<OutboundMessage> outbound = new SendQueue<OutboundMessage>();

        // retail: Proto_UI::SendBlob numbers every message from one counter and stamps it from another.
        // Both start at 1.
        private uint nextMessageSequence = 1;
        private ushort nextMessageStamp = 1;

        private readonly List<PacketPlan> plans = new List<PacketPlan>();
        private int planCount;

        private bool disconnecting;
        private ConnectionClosed closing;

        private struct FlowReport
        {
            public uint Bytes;
            public ushort Interval;
        }

        private struct EchoReply
        {
            public float RequestTime;
            public double ReceivedTime;
        }

        /// <exception cref="ArgumentException">The account and password don't fit in a login request.</exception>
        public ClientProtocol(IClientProtocolHost host, string account, string password, ILogger logger = null, string clientVersion = LoginRequest.ClientVersion)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            this.account = account ?? throw new ArgumentNullException(nameof(account));
            this.password = password ?? throw new ArgumentNullException(nameof(password));
            this.clientVersion = string.IsNullOrEmpty(clientVersion) ? LoginRequest.ClientVersion : clientVersion;
            this.logger = logger ?? NullLogger.Instance;

            // Fails here, not on the first send, if the credentials can't fit.
            LoginRequest.Write(sendBuffer.AsSpan(WireFormat.HeaderSize), account, password, 0, this.clientVersion);
        }

        public ClientConnectionState State { get; private set; }

        /// <summary>
        /// The last round trip measured from an echo, in seconds.
        /// retail: ClientNet::ProcessOptionalHeader
        /// </summary>
        public float? RoundTripTime { get; private set; }

        public long DatagramsSent { get; private set; }

        public long DatagramsReceived { get; private set; }

        /// <summary>
        /// Datagrams that were malformed, failed their checksum, arrived twice or weren't for this connection.
        /// </summary>
        public long DatagramsDropped { get; private set; }

        /// <summary>
        /// Dropped datagrams whose checksum was wrong.
        /// On a sound connection there are none: a lost or repeated packet is not a damaged one.
        /// </summary>
        public long ChecksumFailures { get; private set; }

        /// <summary>
        /// Sequenced packets sent again because the server asked.
        /// </summary>
        public long PacketsResent { get; private set; }

        /// <summary>
        /// Sequenced packets the server hasn't acknowledged yet.
        /// </summary>
        public int UnacknowledgedPackets => sent.Count;

        /// <summary>
        /// Messages still waiting for some of their fragments.
        /// </summary>
        public int PartialMessages => assembler.PartialCount;

        /// <summary>
        /// Sends the first login request.
        /// </summary>
        /// <param name="unixTime">Seconds since 1970, which the login request carries.</param>
        public void Start(double now, uint unixTime)
        {
            if (State != ClientConnectionState.NotStarted)
                throw new InvalidOperationException("The connection has already been started.");

            loginTimestamp = unixTime;
            SetState(ClientConnectionState.LoggingIn);
            Update(now);
        }

        /// <summary>
        /// When <see cref="Update"/> next needs to run if nothing arrives and nothing is sent first.
        /// Infinity once the connection has closed.
        /// </summary>
        public double GetNextUpdateTime()
        {
            switch (State)
            {
                case ClientConnectionState.LoggingIn:
                    return lastLoginRequestTime + RetailTiming.LoginRequestInterval;

                case ClientConnectionState.Connecting:
                    return Math.Min(lastConnectResponseTime + RetailTiming.ConnectResponseInterval, lastReceiveTime + RetailTiming.ReceiveTimeout);

                case ClientConnectionState.Connected:
                    var ackDelay = inbound.MissingCount > 0 ? RetailTiming.RetransmitRequestInterval : RetailTiming.AckInterval;
                    var next = Math.Min(ackTimestamp - serverTimeOffset + ackDelay, lastReceiveTime + RetailTiming.ReceiveTimeout);

                    // Retail runs its send queue every frame while a header is held back, so its interval counter moves one step at a time.
                    // Counting several steps at once can skip a TimeSync, because of how retail tests for one being due.
                    if (pendingTimeSync || pendingEchoRequest || pendingEchoResponses.Count > 0 || pendingFlow.Count > 0)
                        next = Math.Min(next, nextIntervalTime);

                    return next;

                default:
                    return double.PositiveInfinity;
            }
        }

        /// <summary>
        /// Queues a message.
        /// It goes out on the next <see cref="Update"/> once connected.
        /// Messages queued between two updates share packets, and leave in the retail client's order (<see cref="SendQueue{T}"/>).
        /// </summary>
        public void Send(ReadOnlySpan<byte> message, GameMessageGroup queue)
        {
            if (State == ClientConnectionState.Closed)
                throw new InvalidOperationException("The connection is closed.");
            if (message.IsEmpty)
                throw new ArgumentException("A message can't be empty.", nameof(message));
            if (queue <= GameMessageGroup.InvalidQueue || queue >= GameMessageGroup.QueueMax)
                throw new ArgumentOutOfRangeException(nameof(queue));
            if (message.Length > ushort.MaxValue * WireFormat.MaxFragmentDataSize)
                throw new ArgumentException("The message is too long to fragment.", nameof(message));

            // retail: Proto_UI::SendBlob marks queues 4, 5 and 8 for the logon connection.
            var logon = queue == GameMessageGroup.LoginQueue || queue == GameMessageGroup.DatabaseQueue || queue == GameMessageGroup.SecureLoginQueue;

            outbound.Insert(MessagePriority, new OutboundMessage
            {
                Data = message.ToArray(),
                Queue = (ushort)queue,
                Sequence = nextMessageSequence++,
                Id = (logon ? 0x23000000u : 0x03000000u) | nextMessageStamp++,
            });
        }

        /// <summary>
        /// Tells the server this client is leaving, and closes.
        /// retail: ClientNet::LogOffServer
        /// </summary>
        public void LogOff()
        {
            if (State == ClientConnectionState.NotStarted || State == ClientConnectionState.Closed)
                return;

            if (HasConnection)
                SendDisconnect();

            Close(new ConnectionClosed(DisconnectReason.LoggedOff));
        }

        /// <summary>
        /// Closes without telling the server, for when the host can no longer send or receive.
        /// </summary>
        public void Abort(DisconnectReason reason)
        {
            Close(new ConnectionClosed(reason));
        }

        /// <summary>
        /// Does whatever is due: resends of the login or connect response, acks, retransmit requests, queued messages, and the receive timeout.
        /// </summary>
        public void Update(double now)
        {
            switch (State)
            {
                case ClientConnectionState.LoggingIn:
                    UpdateLogin(now);
                    break;

                case ClientConnectionState.Connecting:
                    // retail: ClientNet::ProcessConnection, state 4
                    if (now - lastConnectResponseTime > RetailTiming.ConnectResponseInterval)
                        SendConnectResponse(now);

                    if (now - lastReceiveTime > RetailTiming.ReceiveTimeout)
                    {
                        SendNetErrorDisconnect();
                        Close(new ConnectionClosed(DisconnectReason.TimedOut));
                    }
                    break;

                case ClientConnectionState.Connected:
                    UpdateConnected(now);
                    break;
            }
        }

        /// <summary>
        /// Takes one datagram from the server, then does whatever is due.
        /// </summary>
        public void OnDatagram(Span<byte> datagram, double now)
        {
            if (State == ClientConnectionState.NotStarted || State == ClientConnectionState.Closed)
                return;

            DatagramsReceived++;

            var reason = InboundPacket.TryParse(datagram, out var packet) ? Accept(ref packet, now) : DropReason.Malformed;

            if (reason != DropReason.None)
            {
                DatagramsDropped++;
                if (reason == DropReason.BadChecksum)
                    ChecksumFailures++;

                ProtocolLog.DatagramDropped(logger, reason, packet.Sequence, packet.Flags);
                return;
            }

            ProtocolLog.DatagramReceived(logger, datagram.Length, packet.Sequence, packet.Flags);
            Update(now);
        }

        private bool HasConnection => State == ClientConnectionState.Connecting || State == ClientConnectionState.Connected;

        private DropReason Accept(ref InboundPacket packet, double now)
        {
            if (packet.Has(PacketHeaderFlags.ConnectRequest))
                return HandleConnectRequest(ref packet, now);

            if (!HasConnection)
                return DropReason.NotConnected;

            // retail: SharedNet::ProcessPacket drops a packet from another server ID or connection iteration.
            if (packet.SenderId != serverId || packet.Iteration != iteration)
                return DropReason.OtherConnection;

            var encrypted = packet.Has(PacketHeaderFlags.EncryptedChecksum);

            if (packet.Sequence == 0)
            {
                if (encrypted || !packet.IsPlainChecksumValid)
                    return DropReason.BadChecksum;
            }
            else
            {
                // retail: SharedNet::SeqIDSanityCheck
                if (WireFormat.IsNewer(packet.Sequence, inbound.Highest) && packet.Sequence - inbound.Highest > RetailTiming.MaxSequenceGap)
                    return DropReason.SequenceOutOfRange;
                if (inbound.MissingCount > RetailTiming.MaxMissingSequences)
                    return DropReason.SequenceOutOfRange;

                // Retail takes the key before it checks the checksum, so one bad packet can put its keys out of step.
                // Checking first changes nothing on the wire.
                if (encrypted)
                {
                    if (!inbound.TryPeekKey(packet.Sequence, out var key))
                        return DropReason.Duplicate;
                    if (packet.ChecksumKey != key)
                        return DropReason.BadChecksum;
                }
                else if (!packet.IsPlainChecksumValid)
                    return DropReason.BadChecksum;

                inbound.Accept(packet.Sequence, encrypted);
            }

            // retail: SharedNet::ProcessPacket
            if (remoteInterval == 0 || WireFormat.IsNewer(packet.Interval, remoteInterval))
            {
                // retail: SharedNet::ProcessNewRemoteInterval reports what arrived during the interval that just ended.
                if (remoteInterval != 0)
                    pendingFlow.Enqueue(new FlowReport { Bytes = bytesReceived, Interval = remoteInterval });

                remoteInterval = packet.Interval;
                bytesReceived = 0;
            }

            bytesReceived += (uint)(packet.Size + WireFormat.HeaderSize);
            lastReceiveTime = now;

            ProcessOptionalHeaders(ref packet, now);

            if (State == ClientConnectionState.Closed)
                return DropReason.None;

            foreach (var fragment in packet.GetFragments())
            {
                // retail: PacketController::AddReceivedBlobToQueue rejects queue 0 and anything from 12 up.
                if (fragment.Queue == 0 || fragment.Queue >= (ushort)GameMessageGroup.QueueMax)
                    continue;

                if (!assembler.TryAdd(fragment, out var message))
                    continue;

                if (logger.IsEnabled(LogLevel.Trace))
                {
                    var opcode = message.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(message.Span) : 0;
                    ProtocolLog.MessageReceived(logger, opcode, (GameMessageGroup)fragment.Queue, message.Length);
                }

                host.OnMessage((GameMessageGroup)fragment.Queue, message);
            }

            // retail: ClientNet::ProcessPacket.
            // The first packet after the connect request means the server took the response.
            if (State == ClientConnectionState.Connecting)
                SetState(ClientConnectionState.Connected);

            return DropReason.None;
        }

        /// <summary>
        /// retail: ClientNet::HandleConnectionRequest
        /// </summary>
        private DropReason HandleConnectRequest(ref InboundPacket packet, double now)
        {
            if (packet.Sequence != 0 || packet.Has(PacketHeaderFlags.EncryptedChecksum) || !packet.IsPlainChecksumValid)
                return DropReason.BadChecksum;

            // A repeat of the request for the connection this already has changes nothing.
            // A newer iteration replaces the connection.
            if (HasConnection && !WireFormat.IsNewer(packet.Iteration, iteration))
                return DropReason.Duplicate;

            var request = packet.ConnectRequest;
            cookie = BinaryPrimitives.ReadUInt64LittleEndian(request.Slice(8));
            netId = (ushort)BinaryPrimitives.ReadUInt32LittleEndian(request.Slice(16));

            // The seeds are named from the server's side: it signs with "outgoing" and checks with "incoming".
            var serverSeed = BinaryPrimitives.ReadUInt32LittleEndian(request.Slice(20));
            var clientSeed = BinaryPrimitives.ReadUInt32LittleEndian(request.Slice(24));

            serverId = packet.SenderId;
            iteration = packet.Iteration;
            remoteInterval = packet.Interval;
            bytesReceived = 0;

            inbound = new InboundSequenceTracker(serverSeed);
            outboundKeys = new ISAAC(BitConverter.GetBytes(clientSeed));
            sent = new SentPacketStore();
            assembler = new FragmentAssembler();
            highestSequenceSent = 1;
            localInterval = 1;
            nextIntervalTime = now;
            ackTimestamp = now + serverTimeOffset;
            lastReceiveTime = now;

            pendingAck = false;
            pendingTimeSync = false;
            pendingEchoRequest = false;
            pendingRetransmitRequest.Clear();
            pendingRetransmitReject.Clear();
            pendingResends.Clear();
            pendingEchoResponses.Clear();
            pendingFlow.Clear();

            SetState(ClientConnectionState.Connecting);
            SendConnectResponse(now);
            return DropReason.None;
        }

        /// <summary>
        /// retail: SharedNet::ProcessOptionalHeader, ClientNet::ProcessOptionalHeader
        /// </summary>
        private void ProcessOptionalHeaders(ref InboundPacket packet, double now)
        {
            // Referral, ServerSwitch and LogonServerAddr move a client between servers.
            // ACE runs as one server and never sends them, so for now they are parsed and ignored.

            if (packet.Has(PacketHeaderFlags.RequestRetransmit))
            {
                for (var ids = packet.RetransmitRequest; ids.Length >= 4; ids = ids.Slice(4))
                {
                    var sequence = BinaryPrimitives.ReadUInt32LittleEndian(ids);
                    if (!pendingResends.Contains(sequence))
                        pendingResends.Add(sequence);
                }
            }

            if (packet.Has(PacketHeaderFlags.RejectRetransmit))
            {
                for (var ids = packet.RetransmitReject; ids.Length >= 4; ids = ids.Slice(4))
                {
                    var sequence = BinaryPrimitives.ReadUInt32LittleEndian(ids);
                    inbound.Forget(sequence);
                    ProtocolLog.ServerCannotResend(logger, sequence);
                }
            }

            if (packet.Has(PacketHeaderFlags.AckSequence) && packet.AckSequence != 0)
                sent.Acknowledge(packet.AckSequence);

            if (packet.Has(PacketHeaderFlags.NetError))
            {
                // retail: ClientNet::ProcessOptionalHeader logs off and reports that the server died.
                if (State == ClientConnectionState.Connected)
                    SendDisconnect();

                Close(new ConnectionClosed(DisconnectReason.ServerError, packet.NetErrorStringId, packet.NetErrorTableId));
                return;
            }

            if (packet.Has(PacketHeaderFlags.NetErrorDisconnect) && !disconnecting)
            {
                // The reply goes out with the next flush.
                // retail: FlowQueue::Empty, connection state 6
                disconnecting = true;
                closing = new ConnectionClosed(DisconnectReason.ServerDisconnected, packet.NetErrorStringId, packet.NetErrorTableId);
            }

            // retail: ClientNet::HandleTimeSynch sets the client's clock to the server's.
            if (packet.Has(PacketHeaderFlags.TimeSync))
                serverTimeOffset = packet.TimeSync - now;

            // The answer waits for a packet to ride on, and says how long it waited.
            // Retail servers and ACE don't send echo requests, but the retail client answers one.
            // retail: SharedNet::ProcessOptionalHeader, CEchoResponseHeader::CreateFromData
            if (packet.Has(PacketHeaderFlags.EchoRequest))
                pendingEchoResponses.Enqueue(new EchoReply { RequestTime = packet.EchoRequestTime, ReceivedTime = now });

            if (packet.Has(PacketHeaderFlags.EchoResponse))
                RoundTripTime = (float)now - packet.EchoResponseTime - packet.EchoResponseHoldingTime;

            // Flow from the server is ignored, as in retail.
        }

        /// <summary>
        /// retail: ClientNet::LogonUseTime
        /// </summary>
        private void UpdateLogin(double now)
        {
            if (loginRequestsSent != 0 && now - lastLoginRequestTime < RetailTiming.LoginRequestInterval)
                return;

            if (loginRequestsSent >= RetailTiming.LoginRequestAttempts)
            {
                Close(new ConnectionClosed(DisconnectReason.LoginTimedOut));
                return;
            }

            loginRequestsSent++;
            lastLoginRequestTime = now;

            // retail: ClientNet::SendLoginRequest.
            // Every header field is zero.
            var writer = new PacketWriter(sendBuffer);
            writer.WriteLoginRequest(account, password, loginTimestamp, clientVersion);
            Transmit(writer.Finish(sequence: 0, recipientId: 0, interval: 0, iteration: 0), ServerPort.Primary);
        }

        /// <summary>
        /// retail: ClientNet::ProcessConnection state 5, then FlowQueue::Empty
        /// </summary>
        private void UpdateConnected(double now)
        {
            if (!disconnecting)
            {
                var serverTime = now + serverTimeOffset;

                if (inbound.MissingCount > 0)
                {
                    // retail: SharedNet::EnqueueNaks
                    if (serverTime - ackTimestamp > RetailTiming.RetransmitRequestInterval)
                    {
                        Span<uint> missing = stackalloc uint[RetailTiming.MaxRetransmitRequestIds];
                        var count = inbound.CopyMissing(missing);

                        pendingRetransmitRequest.Clear();
                        for (var i = 0; i < count; i++)
                            pendingRetransmitRequest.Add(missing[i]);

                        ackTimestamp = serverTime;
                        ProtocolLog.RetransmitRequested(logger, count, missing[0]);
                    }
                }
                else if (serverTime - ackTimestamp >= RetailTiming.AckInterval)
                {
                    // retail: SharedNet::EnqueuePak
                    pendingAck = true;
                    pendingAckSequence = inbound.Highest;
                    ackTimestamp = serverTime;
                }

                if (now - lastReceiveTime > RetailTiming.ReceiveTimeout)
                {
                    disconnecting = true;
                    closing = new ConnectionClosed(DisconnectReason.TimedOut);
                }
            }

            SendResends(now);
            SendNewPackets(now);

            if (disconnecting)
            {
                SendNetErrorDisconnect();
                Close(closing);
                return;
            }

            AdvanceLocalInterval(now);
        }

        /// <summary>
        /// Counts the half-second intervals that have passed.
        /// Retail does this only when its send queue runs, so the counter in its packets catches up in steps too.
        /// retail: FlowQueue::Empty, ClientFlowQueue::IncrementLocalInterval
        /// </summary>
        private void AdvanceLocalInterval(double now)
        {
            if (now <= nextIntervalTime)
                return;

            var count = 0;
            do
            {
                nextIntervalTime += RetailTiming.LocalInterval;
                count++;
            }
            while (now > nextIntervalTime);

            if (Reaches(localInterval, count, RetailTiming.TimeSyncIntervals))
            {
                pendingTimeSync = true;
                pendingEchoRequest = true;
            }

            if (Reaches(localInterval, count, RetailTiming.KeepAliveIntervals))
                SendKeepAlive();

            localInterval = (ushort)(localInterval + count);
        }

        /// <summary>
        /// True when adding <paramref name="count"/> to <paramref name="interval"/> lands on, or passes, a value one more than a multiple of
        /// <paramref name="period"/>.
        /// The test is retail's, quirks included.
        /// </summary>
        private static bool Reaches(int interval, int count, int period)
        {
            var after = (interval + count) % period;
            return after == 1 || count >= period || (after > 0 && after < interval % period);
        }

        /// <summary>
        /// Sends again what the server asked for.
        /// A sequence that is no longer held is rejected instead.
        /// retail: RecipientData::ProcessNaks, FlowQueue::TransmitAcks
        /// </summary>
        private void SendResends(double now)
        {
            foreach (var sequence in pendingResends)
            {
                if (!sent.TryGet(sequence, out var packet))
                {
                    if (!pendingRetransmitReject.Contains(sequence))
                        pendingRetransmitReject.Add(sequence);

                    ProtocolLog.CannotResend(logger, sequence);
                    continue;
                }

                ProtocolLog.Resending(logger, sequence);

                // Same sequence and key.
                // Acks are left out, and the time-sensitive headers get fresh values.
                // retail: FlowQueue::DequeueAck, SentPacketStore::AddSentPacket
                var writer = new PacketWriter(sendBuffer);

                if ((packet.Headers & PacketHeaderFlags.NetErrorDisconnect) != 0)
                    writer.WriteNetErrorDisconnect(0, 0);
                if ((packet.Headers & PacketHeaderFlags.TimeSync) != 0)
                    writer.WriteTimeSync(now + serverTimeOffset);
                if ((packet.Headers & PacketHeaderFlags.EchoRequest) != 0)
                    writer.WriteEchoRequest((float)now);
                if ((packet.Headers & PacketHeaderFlags.EchoResponse) != 0)
                    writer.WriteEchoResponse(packet.EchoRequestTime, (float)(now - packet.EchoRequestReceivedTime));
                if ((packet.Headers & PacketHeaderFlags.Flow) != 0)
                    writer.WriteFlow(packet.FlowBytes, packet.FlowInterval);
                if (packet.Fragments != null)
                    writer.WriteFragments(packet.Fragments);

                Transmit(writer.Finish(packet.Sequence, netId, localInterval, iteration, packet.ChecksumKey, retransmission: true), ServerPort.Primary);
                PacketsResent++;
            }

            pendingResends.Clear();
        }

        /// <summary>
        /// Packs the waiting headers and fragments into as few packets as they fit in, and sends them.
        /// retail: FlowQueue::CoalesceData, FlowQueue::TransmitNewPackets
        /// </summary>
        private void SendNewPackets(double now)
        {
            planCount = 0;

            // Headers first, in ascending flag order.
            // Each goes in the first packet with room that doesn't have one of its kind already.
            if (pendingRetransmitRequest.Count > 0)
                PlanHeader(PacketHeaderFlags.RequestRetransmit, 4 + pendingRetransmitRequest.Count * 4);

            var rejects = Math.Min(pendingRetransmitReject.Count, RetailTiming.MaxRetransmitRequestIds);
            if (rejects > 0)
                PlanHeader(PacketHeaderFlags.RejectRetransmit, 4 + rejects * 4);

            if (pendingAck)
                PlanHeader(PacketHeaderFlags.AckSequence, 4);
            if (pendingTimeSync)
                PlanHeader(PacketHeaderFlags.TimeSync, 8);
            if (pendingEchoRequest)
                PlanHeader(PacketHeaderFlags.EchoRequest, 4);
            for (var i = 0; i < pendingEchoResponses.Count; i++)
                PlanHeader(PacketHeaderFlags.EchoResponse, 8);
            for (var i = 0; i < pendingFlow.Count; i++)
                PlanHeader(PacketHeaderFlags.Flow, 6);

            // A packet with fragments is never held back, so every queued message goes out.
            while (outbound.TryRemoveMin(out var message))
            {
                for (var i = 0; i < message.FragmentCount; i++)
                    PlanFragment(message, i);
            }

            var sentHeaders = PacketHeaderFlags.None;

            for (var i = 0; i < planCount; i++)
            {
                var plan = plans[i];

                // A last packet with nothing but TimeSync, EchoRequest, EchoResponse or Flow waits for something to ride with.
                // retail: FlowQueue::TransmitNewPackets
                if (i == planCount - 1 && plan.Fragments.Count == 0 && (plan.Headers & ~WireFormat.PiggybackOnly) == 0)
                    break;

                SendPlanned(plan, rejects, now);
                sentHeaders |= plan.Headers;
            }

            if ((sentHeaders & PacketHeaderFlags.RequestRetransmit) != 0)
                pendingRetransmitRequest.Clear();
            if ((sentHeaders & PacketHeaderFlags.RejectRetransmit) != 0)
                pendingRetransmitReject.RemoveRange(0, rejects);
            if ((sentHeaders & PacketHeaderFlags.AckSequence) != 0)
                pendingAck = false;
            if ((sentHeaders & PacketHeaderFlags.TimeSync) != 0)
                pendingTimeSync = false;
            if ((sentHeaders & PacketHeaderFlags.EchoRequest) != 0)
                pendingEchoRequest = false;
        }

        private void SendPlanned(PacketPlan plan, int rejects, double now)
        {
            var writer = new PacketWriter(sendBuffer);
            var packet = new SentPacket { Headers = plan.Headers & WireFormat.Sequenced };

            if ((plan.Headers & PacketHeaderFlags.RequestRetransmit) != 0)
                writer.WriteRetransmitRequest(CollectionsMarshal.AsSpan(pendingRetransmitRequest));
            if ((plan.Headers & PacketHeaderFlags.RejectRetransmit) != 0)
                writer.WriteRetransmitReject(CollectionsMarshal.AsSpan(pendingRetransmitReject).Slice(0, rejects));
            if ((plan.Headers & PacketHeaderFlags.AckSequence) != 0)
                writer.WriteAck(pendingAckSequence);
            if ((plan.Headers & PacketHeaderFlags.TimeSync) != 0)
                writer.WriteTimeSync(now + serverTimeOffset);
            if ((plan.Headers & PacketHeaderFlags.EchoRequest) != 0)
                writer.WriteEchoRequest((float)now);

            if ((plan.Headers & PacketHeaderFlags.EchoResponse) != 0)
            {
                var reply = pendingEchoResponses.Dequeue();
                packet.EchoRequestTime = reply.RequestTime;
                packet.EchoRequestReceivedTime = reply.ReceivedTime;
                writer.WriteEchoResponse(reply.RequestTime, (float)(now - reply.ReceivedTime));
            }

            if ((plan.Headers & PacketHeaderFlags.Flow) != 0)
            {
                var flow = pendingFlow.Dequeue();
                packet.FlowBytes = flow.Bytes;
                packet.FlowInterval = flow.Interval;
                writer.WriteFlow(flow.Bytes, flow.Interval);
            }

            foreach (var planned in plan.Fragments)
            {
                var message = planned.Message;
                writer.WriteFragment(message.Sequence, message.Id, (ushort)message.FragmentCount, (ushort)planned.Index, message.Queue, message.GetFragment(planned.Index));
            }

            // Fragments, or a header that isn't disposable, give the packet its own sequence number and an encrypted checksum.
            // Anything else repeats the last sequence sent, in the clear.
            // retail: NetPacket::AddOptionalHeader, FlowQueue::TransmitNewPackets
            if (plan.Fragments.Count == 0 && packet.Headers == 0)
            {
                Transmit(writer.Finish(highestSequenceSent, netId, localInterval, iteration), ServerPort.Primary);
                return;
            }

            packet.Sequence = ++highestSequenceSent;
            packet.ChecksumKey = outboundKeys.Next();
            if (plan.Fragments.Count > 0)
                packet.Fragments = writer.Fragments.ToArray();
            sent.Add(packet);

            Transmit(writer.Finish(packet.Sequence, netId, localInterval, iteration, packet.ChecksumKey), ServerPort.Primary);
        }

        private void PlanHeader(PacketHeaderFlags flag, int size)
        {
            for (var i = 0; i < planCount; i++)
            {
                var plan = plans[i];
                if ((plan.Headers & flag) == 0 && plan.Size + size <= WireFormat.MaxPayloadSize)
                {
                    plan.Headers |= flag;
                    plan.Size += size;
                    return;
                }
            }

            var added = AddPlan();
            added.Headers = flag;
            added.Size = size;
        }

        private void PlanFragment(OutboundMessage message, int index)
        {
            var size = WireFormat.FragmentHeaderSize + message.GetFragment(index).Length;

            PacketPlan target = null;
            for (var i = 0; i < planCount && target == null; i++)
            {
                if (plans[i].Size + size <= WireFormat.MaxPayloadSize)
                    target = plans[i];
            }

            if (target == null)
                target = AddPlan();

            target.Size += size;
            target.Fragments.Add(new PlannedFragment { Message = message, Index = index });
        }

        private PacketPlan AddPlan()
        {
            if (planCount == plans.Count)
                plans.Add(new PacketPlan());

            var plan = plans[planCount++];
            plan.Headers = PacketHeaderFlags.None;
            plan.Size = 0;
            plan.Fragments.Clear();
            return plan;
        }

        /// <summary>
        /// retail: ClientNet::SendConnectAck.
        /// It goes to the server's second port.
        /// </summary>
        private void SendConnectResponse(double now)
        {
            lastConnectResponseTime = now;

            var writer = new PacketWriter(sendBuffer);
            writer.WriteConnectResponse(cookie);
            Transmit(writer.Finish(sequence: 0, netId, interval: 0, iteration), ServerPort.Secondary);
        }

        /// <summary>
        /// retail: ClientFlowQueue::IncrementLocalInterval.
        /// It goes to the second port with every header field zero.
        /// </summary>
        private void SendKeepAlive()
        {
            var writer = new PacketWriter(sendBuffer);
            writer.WriteCommand(command: 1, parameter: 0);
            Transmit(writer.Finish(sequence: 0, recipientId: 0, interval: 0, iteration: 0), ServerPort.Secondary);
        }

        /// <summary>
        /// retail: ClientNet::LogOffServer
        /// </summary>
        private void SendDisconnect()
        {
            var writer = new PacketWriter(sendBuffer);
            writer.WriteDisconnect();
            Transmit(writer.Finish(sequence: 0, netId, interval: 0, iteration), ServerPort.Primary);
        }

        /// <summary>
        /// The last packet of a connection the server ended or that timed out: an empty NetError, sequenced.
        /// retail: FlowQueue::Empty, connection state 6
        /// </summary>
        private void SendNetErrorDisconnect()
        {
            var writer = new PacketWriter(sendBuffer);
            writer.WriteNetErrorDisconnect(0, 0);

            var key = outboundKeys.Next();
            Transmit(writer.Finish(++highestSequenceSent, netId, localInterval, iteration, key), ServerPort.Primary);
        }

        private void Transmit(int length, ServerPort port)
        {
            DatagramsSent++;

            if (logger.IsEnabled(LogLevel.Trace))
            {
                var sequence = BinaryPrimitives.ReadUInt32LittleEndian(sendBuffer);
                var flags = (PacketHeaderFlags)BinaryPrimitives.ReadUInt32LittleEndian(sendBuffer.AsSpan(4));
                ProtocolLog.DatagramSent(logger, length, port, sequence, flags);
            }

            host.SendDatagram(sendBuffer.AsSpan(0, length), port);
        }

        private void SetState(ClientConnectionState state)
        {
            State = state;
            ProtocolLog.StateChanged(logger, state);
            host.OnStateChanged(state, default);
        }

        private void Close(ConnectionClosed closed)
        {
            if (State == ClientConnectionState.Closed)
                return;

            State = ClientConnectionState.Closed;

            if (closed.Reason == DisconnectReason.LoggedOff)
                ProtocolLog.Closed(logger, closed.Reason);
            else if (closed.ErrorStringId == 0 && closed.ErrorTableId == 0)
                ProtocolLog.ClosedUnexpectedly(logger, closed.Reason);
            else
                ProtocolLog.ClosedAbnormally(logger, closed.Reason, closed.ErrorStringId, closed.ErrorTableId);

            host.OnStateChanged(ClientConnectionState.Closed, closed);
        }
    }
}
