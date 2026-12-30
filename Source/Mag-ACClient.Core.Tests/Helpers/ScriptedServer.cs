using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Common;
using ACE.Networking.Common.Connection;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Packets;
using ACE.Networking.Server;

namespace Mag_ACClient.Core.Tests.Helpers
{
    /// <summary>
    /// The server's end of one login, over real sockets.
    /// The library's own server connection speaks the protocol, and the test says what is sent and waits for what comes.
    /// What comes is given in the order it was sent in, which isn't always the order of its numbers.
    /// </summary>
    internal sealed class ScriptedServer : IServerConnectionHost, IServerConnectionTransport, IDisposable
    {
        public const string Account = "testaccount";
        public const string Password = "testpassword";

        private readonly LoopbackServer sockets = new LoopbackServer();
        private readonly ServerConnection connection;
        private readonly Queue<ReceivedMessage> received = new Queue<ReceivedMessage>();
        private readonly long startTimestamp = Stopwatch.GetTimestamp();

        private readonly FragmentAssembler assembler = new FragmentAssembler(maxMessageFragments: 64, maxHeldFragments: 256);

        private string account;
        private bool isConnected;

        public ScriptedServer()
        {
            var options = new ServerConnectionOptions { MinSendInterval = 0 };
            connection = new ServerConnection(this, this, options, serverId: 11, clientId: 7, cookie: 0x0123456789ABCDEF, serverSeed: 0x11223344, clientSeed: 0x55667788);
        }

        public int Port => sockets.Port;

        private double Now => Stopwatch.GetElapsedTime(startTimestamp).TotalSeconds;

        /// <summary>
        /// Takes the login request and the connect response, as far as the point where the server may send messages.
        /// </summary>
        public async Task AcceptAsync()
        {
            TakePacket(await sockets.ReceiveAsync(sockets.Primary));
            Assert.AreEqual(Account, account);

            TakePacket(await sockets.ReceiveAsync(sockets.Secondary));
            Assert.IsTrue(isConnected);

            connection.Update(Now);
        }

        public Task SendAsync(byte[] message, GameMessageGroup queue = GameMessageGroup.UIQueue)
        {
            connection.Send(queue, message);
            connection.Update(Now);

            return Task.CompletedTask;
        }

        /// <summary>
        /// Ends the connection from the server's side, as a server does when it drops a client.
        /// </summary>
        public Task DisconnectAsync()
        {
            var datagram = new byte[WireFormat.MaxDatagramSize];
            var writer = new PacketWriter(datagram);

            writer.WriteNetErrorDisconnect(0x0CB97674, 8);
            SendDatagram(datagram.AsSpan(0, writer.Finish(sequence: 0, id: 11, time: 0, iteration: 1)));

            return Task.CompletedTask;
        }

        /// <summary>
        /// Waits for the client's next message, skipping packets that only carry acks.
        /// The messages of one packet come in the order they are in it.
        /// </summary>
        public async Task<ReceivedMessage> ReceiveAsync()
        {
            while (received.Count == 0)
            {
                foreach (var message in await ReceivePacketAsync())
                    received.Enqueue(message);
            }

            return received.Dequeue();
        }

        /// <summary>
        /// Waits for the client's next packet that carries messages, and returns them all.
        /// </summary>
        public async Task<List<ReceivedMessage>> ReceivePacketAsync()
        {
            while (true)
            {
                var messages = TakePacket(await sockets.ReceiveAsync(sockets.Primary));

                if (messages.Count > 0)
                    return messages;
            }
        }

        /// <summary>
        /// Waits for a game action of one kind, skipping the client's other messages.
        /// </summary>
        public async Task<ReceivedMessage> ReceiveActionAsync(GameActionType action)
        {
            while (true)
            {
                var message = await ReceiveAsync();

                if (message.Data.Length >= 12 && BitConverter.ToUInt32(message.Data, 0) == (uint)GameMessageOpcode.GameAction && BitConverter.ToUInt32(message.Data, 8) == (uint)action)
                    return message;
            }
        }

        /// <summary>
        /// Waits for a message with one opcode, skipping the client's other messages.
        /// </summary>
        public async Task<ReceivedMessage> ReceiveOpcodeAsync(GameMessageOpcode opcode)
        {
            while (true)
            {
                var message = await ReceiveAsync();

                if (message.Data.Length >= 4 && BitConverter.ToUInt32(message.Data, 0) == (uint)opcode)
                    return message;
            }
        }

        public void Dispose()
        {
            sockets.Dispose();
        }

        /// <summary>
        /// Gives a datagram to the connection, and returns the messages that it completed.
        /// </summary>
        private List<ReceivedMessage> TakePacket(byte[] datagram)
        {
            Assert.IsTrue(InboundPacket.TryParse(datagram, out var packet), "The client sent a packet that doesn't parse.");

            var messages = new List<ReceivedMessage>();
            var duplicates = connection.DuplicatePackets;

            connection.OnPacket(packet, Now);
            Assert.AreEqual(0, connection.ChecksumFailures, "The client sent a packet with a bad checksum.");

            if (connection.DuplicatePackets != duplicates)
                return messages;

            foreach (var fragment in packet.GetFragments())
            {
                if (assembler.Add(fragment, Now, out var message) == FragmentResult.Complete)
                    messages.Add(new ReceivedMessage((GameMessageGroup)fragment.Queue, message.ToArray()));
            }

            return messages;
        }

        public void SendDatagram(ReadOnlySpan<byte> datagram)
        {
            sockets.Send(isConnected ? sockets.Secondary : sockets.Primary, datagram);
        }

        public double ServerTime => 100000 + Now;

        public void OnLoginRequest(ServerConnection connection, in LoginRequestHeader loginRequest)
        {
            account = Encoding.Latin1.GetString(loginRequest.Account);
            connection.AcceptLogin();
        }

        public void OnConnected(ServerConnection connection)
        {
            isConnected = true;
        }

        public void OnMessage(ServerConnection connection, ReadOnlySpan<byte> message)
        {
        }

        public void OnEchoRequest(ServerConnection connection, float clientTime)
        {
        }

        public void OnClosed(ServerConnection connection, ConnectionCloseReason reason)
        {
        }
    }
}
