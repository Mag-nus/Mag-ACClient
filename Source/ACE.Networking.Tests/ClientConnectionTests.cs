using System;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Packets;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// Runs <see cref="ClientConnection"/> over real sockets and real time, against a stand-in server on the loopback address.
    /// </summary>
    [TestClass]
    public class ClientConnectionTests
    {
        private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);

        [TestMethod]
        public async Task LogsIn_ExchangesMessages_AndLogsOff()
        {
            var packets = new TestServer();

            using (var server = new LoopbackServer())
            {
                var connection = new ClientConnection(new ClientConnectionOptions
                {
                    Host = "127.0.0.1",
                    Port = server.Port,
                    Account = Harness.Account,
                    Password = Harness.Password,
                });

                var connecting = connection.ConnectAsync();

                // The login request arrives on the main port, and the connect request answers it from there.
                var login = new PacketInboundLoginRequest(packets.Read(new SentDatagram { Data = await server.ReceiveAsync(server.Primary) }));
                Assert.AreEqual(Harness.Account, login.Account);
                Assert.AreEqual(Harness.Password, login.Password);
                await server.SendAsync(server.Primary, packets.ConnectRequest());

                // The connect response goes to the second port, and from then on the server sends from it.
                var response = new PacketInboundConnectResponse(packets.Read(new SentDatagram { Data = await server.ReceiveAsync(server.Secondary) }));
                Assert.AreEqual(TestServer.Cookie, response.Check);

                var greeting = new byte[] { 0x58, 0xF6, 0x00, 0x00, 1, 2, 3, 4 };
                var first = new ServerPacketSpec { TimeSync = TestServer.StartTime }.AddFragment(1, 1, 0, GameMessageGroup.UIQueue, greeting);
                await server.SendAsync(server.Secondary, packets.Send(first));

                await connecting.WaitAsync(timeout);
                Assert.AreEqual(ClientConnectionState.Connected, connection.State);

                var received = await connection.Messages.ReadAsync().AsTask().WaitAsync(timeout);
                Assert.AreEqual(GameMessageGroup.UIQueue, received.Queue);
                Assert.AreEqual(0xF658u, received.Opcode);
                CollectionAssert.AreEqual(greeting, received.Data.ToArray());

                // Client to server.
                // An ack may come first.
                var request = new byte[] { 0xC8, 0xF7, 0x00, 0x00 };
                connection.Send(request, GameMessageGroup.LoginQueue);

                ClientPacket packet;
                do
                {
                    packet = packets.Read(new SentDatagram { Data = await server.ReceiveAsync(server.Primary) });
                }
                while (packet.Fragments.Count == 0);

                CollectionAssert.AreEqual(request, packet.Fragments.Single().Data);
                Assert.IsTrue(connection.GetStatistics().DatagramsSent >= 3);

                await connection.DisposeAsync();

                do
                {
                    packet = packets.Read(new SentDatagram { Data = await server.ReceiveAsync(server.Primary) });
                }
                while (!packet.Header.HasFlag(PacketHeaderFlags.Disconnect));

                Assert.AreEqual(ClientConnectionState.Closed, connection.State);
                Assert.AreEqual(DisconnectReason.LoggedOff, (await connection.Completion.WaitAsync(timeout)).Reason);
                Assert.IsFalse(await connection.Messages.WaitToReadAsync().AsTask().WaitAsync(timeout));
            }
        }

        [TestMethod]
        public async Task Connect_CanBeCancelled()
        {
            // A server that never answers.
            using (var server = new LoopbackServer())
            using (var cancellation = new CancellationTokenSource())
            {
                var connection = new ClientConnection(new ClientConnectionOptions
                {
                    Host = "127.0.0.1",
                    Port = server.Port,
                    Account = Harness.Account,
                    Password = Harness.Password,
                });

                var connecting = connection.ConnectAsync(cancellation.Token);
                await server.ReceiveAsync(server.Primary);
                cancellation.Cancel();

                await Assert.ThrowsAsync<OperationCanceledException>(() => connecting.WaitAsync(timeout));
                Assert.AreEqual(ClientConnectionState.Closed, connection.State);

                await connection.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task SimulatedLoss_OfEverything_LetsNothingOut()
        {
            using (var server = new LoopbackServer())
            using (var cancellation = new CancellationTokenSource())
            {
                var connection = new ClientConnection(new ClientConnectionOptions
                {
                    Host = "127.0.0.1",
                    Port = server.Port,
                    Account = Harness.Account,
                    Password = Harness.Password,
                    SimulatedPacketLoss = 1,
                });

                var connecting = connection.ConnectAsync(cancellation.Token);
                await Task.Delay(300);

                Assert.AreEqual(0, server.Primary.Available);
                Assert.IsTrue(connection.GetStatistics().SimulatedLosses >= 1);
                Assert.AreEqual(ClientConnectionState.LoggingIn, connection.State);

                cancellation.Cancel();
                await Assert.ThrowsAsync<OperationCanceledException>(() => connecting.WaitAsync(timeout));
                await connection.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task Send_BeforeConnecting_IsRefused()
        {
            var connection = new ClientConnection(new ClientConnectionOptions { Host = "127.0.0.1", Account = Harness.Account, Password = Harness.Password });

            Assert.Throws<InvalidOperationException>(() => connection.Send(new byte[] { 1, 2, 3, 4 }, GameMessageGroup.UIQueue));

            // Disposing a connection that was never started is fine.
            await connection.DisposeAsync();
            Assert.AreEqual(DisconnectReason.LoggedOff, (await connection.Completion.WaitAsync(timeout)).Reason);
        }
    }
}
