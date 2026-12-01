using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Common;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameMessages;
using ACE.Networking.Common.Packets;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// The server's end of one login.
    /// </summary>
    internal sealed class ScriptedServer : IDisposable
    {
        private readonly LoopbackServer sockets = new LoopbackServer();
        private readonly TestServer packets = new TestServer();
        private readonly Queue<ClientPacketFragment> received = new Queue<ClientPacketFragment>();
        private uint nextMessage = 1;

        public int Port => sockets.Port;

        /// <summary>
        /// Takes the login request and the connect response, as far as the point where the server may send messages.
        /// </summary>
        public async Task AcceptAsync()
        {
            var login = new PacketInboundLoginRequest(packets.Read(new SentDatagram { Data = await sockets.ReceiveAsync(sockets.Primary) }));
            Assert.AreEqual(Harness.Account, login.Account);
            await sockets.SendAsync(sockets.Primary, packets.ConnectRequest());

            packets.Read(new SentDatagram { Data = await sockets.ReceiveAsync(sockets.Secondary) });
            await sockets.SendAsync(sockets.Secondary, packets.Send(new ServerPacketSpec { TimeSync = TestServer.StartTime }));
        }

        public Task SendAsync(byte[] message, GameMessageGroup queue = GameMessageGroup.UIQueue)
        {
            return sockets.SendAsync(sockets.Secondary, packets.Send(new ServerPacketSpec().AddFragment(nextMessage++, 1, 0, queue, message)));
        }

        /// <summary>
        /// Ends the connection from the server's side, as a server does when it drops a client.
        /// </summary>
        public Task DisconnectAsync()
        {
            return sockets.SendAsync(sockets.Secondary, packets.Send(new ServerPacketSpec { NetErrorDisconnect = new uint[] { 0x0CB97674, 8 } }));
        }

        /// <summary>
        /// Waits for the client's next message, skipping packets that only carry acks.
        /// The messages of one packet come in the order they are in it.
        /// </summary>
        public async Task<ClientPacketFragment> ReceiveAsync()
        {
            while (received.Count == 0)
            {
                foreach (var fragment in await ReceivePacketAsync())
                    received.Enqueue(fragment);
            }

            return received.Dequeue();
        }

        /// <summary>
        /// Waits for the client's next packet that carries messages, and returns them all.
        /// </summary>
        public async Task<List<ClientPacketFragment>> ReceivePacketAsync()
        {
            while (true)
            {
                var packet = packets.Read(new SentDatagram { Data = await sockets.ReceiveAsync(sockets.Primary) });
                if (packet.Fragments.Count > 0)
                    return packet.Fragments.Cast<ClientPacketFragment>().ToList();
            }
        }

        /// <summary>
        /// Waits for a game action of one kind, skipping the client's other messages.
        /// </summary>
        public async Task<ClientPacketFragment> ReceiveActionAsync(GameActionType action)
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
        public async Task<ClientPacketFragment> ReceiveOpcodeAsync(GameMessageOpcode opcode)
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
    }
}
