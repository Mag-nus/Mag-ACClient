using System;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Runs <see cref="GameClient"/> over real sockets against the network tests' scripted server.
    /// </summary>
    [TestClass]
    public class GameClientTests
    {
        private const uint Character = 0x50000001;
        private const uint Drudge = 0x80000010;
        private const uint Here = 0xA9B40019;

        private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);

        [TestMethod]
        public async Task TheClient_KnowsTheObjectsTheServerSends()
        {
            using (var server = new ScriptedServer())
            {
                var client = NewClient(server, ObjectTracking.All);
                var entering = await EnterWorldAsync(server, client);

                var origin = new Vector3(84.5f, 7.25f, 94.005f);
                await server.SendAsync(TestMessages.PlayerCreate(Character), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ObjectCreate(Character, Here, origin, Quaternion.Identity, firstSequence: 0x100), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ObjectCreate(Drudge, Here, new Vector3(87.5f, 11.25f, 94.005f), Quaternion.Identity, firstSequence: 1), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.PlayerDescription(Character));

                await server.ReceiveActionAsync(GameActionType.LoginComplete);
                await entering.WaitAsync(timeout);

                // Every message reaches the reader after the client's state has taken it in.
                await ReadUntilAsync(client, GameMessageOpcode.GameEvent);

                Assert.AreEqual(2, client.Objects.Count);
                Assert.AreEqual(Character, client.Objects.PlayerId);
                Assert.AreEqual(origin, client.Objects.Player.Position.Frame.Origin);
                Assert.IsTrue(client.Objects.TryGet(Drudge, out var drudge));
                Assert.AreEqual(5.0f, drudge.Position.Distance(client.Objects.Player.Position), 0.001f);

                // The object moves, and then goes.
                // Its sequences were numbered from 1: position 1, teleport 5, instance 9.
                await server.SendAsync(TestMessages.PositionUpdate(Drudge, Here, origin, instance: 9, position: 2, teleport: 5), GameMessageGroup.SmartboxQueue);
                await ReadUntilAsync(client, GameMessageOpcode.UpdatePosition);
                Assert.IsTrue(client.Objects.TryGet(Drudge, out var moved));
                Assert.AreEqual(origin, moved.Position.Frame.Origin);
                Assert.AreNotEqual(origin, drudge.Position.Frame.Origin, "What was read before the move changed.");

                await server.SendAsync(TestMessages.ObjectDelete(Drudge, 9), GameMessageGroup.SmartboxQueue);
                await ReadUntilAsync(client, GameMessageOpcode.ObjectDelete);
                Assert.IsFalse(client.Objects.Contains(Drudge));
                Assert.AreEqual(1, client.Objects.Count);

                await client.DisposeAsync();
                Assert.AreEqual(ClientSessionState.Closed, client.Session.State);

                // The reader ends with the connection.
                while (await client.Messages.WaitToReadAsync().AsTask().WaitAsync(timeout))
                    client.Messages.TryRead(out _);
            }
        }

        [TestMethod]
        public async Task AClientThatTracksItsOwnCharacter_KeepsNothingElse()
        {
            using (var server = new ScriptedServer())
            {
                var client = NewClient(server, ObjectTracking.OwnCharacter);
                var entering = await EnterWorldAsync(server, client);

                await server.SendAsync(TestMessages.PlayerCreate(Character), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ObjectCreate(Drudge, Here, Vector3.Zero, Quaternion.Identity, firstSequence: 1), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ObjectCreate(Character, Here, Vector3.Zero, Quaternion.Identity, firstSequence: 0x100), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.PlayerDescription(Character));

                await server.ReceiveActionAsync(GameActionType.LoginComplete);
                await entering.WaitAsync(timeout);
                await ReadUntilAsync(client, GameMessageOpcode.GameEvent);

                Assert.AreEqual(1, client.Objects.Count);
                Assert.IsNotNull(client.Objects.Player);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task LogIn_CanOnlyBeStartedOnce()
        {
            using (var server = new ScriptedServer())
            {
                var client = NewClient(server, ObjectTracking.None);
                var loggingIn = client.LogInAsync();

                await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => client.LogInAsync());

                await client.DisposeAsync();
                await Assert.ThrowsAsync<ClientConnectionException>(() => loggingIn.WaitAsync(timeout));
            }
        }

        /// <summary>
        /// Logs in and enters the world, up to the point where the server sends the world's messages.
        /// </summary>
        private static async Task<Task> EnterWorldAsync(ScriptedServer server, GameClient client)
        {
            var loggingIn = client.LogInAsync();
            await server.AcceptAsync();
            await server.SendAsync(TestMessages.CharacterList("testaccount", 11, (Character, "First")));
            await loggingIn.WaitAsync(timeout);

            var entering = client.EnterWorldAsync(Character);
            await server.ReceiveAsync();
            await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterEnterWorldServerReady));
            await server.ReceiveAsync();
            return entering;
        }

        private static async Task ReadUntilAsync(GameClient client, GameMessageOpcode opcode)
        {
            while (true)
            {
                var message = await client.Messages.ReadAsync().AsTask().WaitAsync(timeout);
                if (message.Opcode == (uint)opcode)
                    return;
            }
        }

        private static GameClient NewClient(ScriptedServer server, ObjectTracking tracking)
        {
            return new GameClient(new GameClientOptions
            {
                Session = new ClientSessionOptions
                {
                    Connection = new ClientConnectionOptions
                    {
                        Host = "127.0.0.1",
                        Port = server.Port,
                        Account = ScriptedServer.Account,
                        Password = ScriptedServer.Password,
                    },
                    LoginCompleteDelay = TimeSpan.Zero,
                },
                ObjectTracking = tracking,
            });
        }
    }
}
