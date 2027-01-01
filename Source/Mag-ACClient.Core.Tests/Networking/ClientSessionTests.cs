using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Common.Extensions;
using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests.Networking
{
    /// <summary>
    /// Runs <see cref="ClientSession"/> over real sockets against a server that plays its part step by step.
    /// </summary>
    [TestClass]
    public class ClientSessionTests
    {
        private const uint FirstCharacter = 0x50000001;
        private const uint SecondCharacter = 0x50000002;

        private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);

        [TestMethod]
        public async Task TheDatCheck_IsAnsweredWithTheClientsLanguage()
        {
            using (var server = new ScriptedServer())
            {
                var session = NewSession(server, language: 3);
                _ = session.LogInAsync();

                await server.AcceptAsync();
                await server.SendAsync(TestMessages.Interrogation(), GameMessageGroup.DatabaseQueue);

                var answer = await server.ReceiveAsync();
                Assert.AreEqual(3u, BitConverter.ToUInt32(answer.Data, 4));
                await session.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task LogsIn_AndEntersTheWorld()
        {
            using (var server = new ScriptedServer())
            {
                var handed = new ConcurrentQueue<uint>();
                var session = NewSession(server, loginCompleteDelay: TimeSpan.FromMilliseconds(300), positionReportDelay: TimeSpan.FromMilliseconds(60),
                    handler: message => handed.Enqueue(message.Opcode));
                var loggingIn = session.LogInAsync();

                await server.AcceptAsync();
                await server.SendAsync(TestMessages.ServerName("Test Server", 5, -1));
                await server.SendAsync(TestMessages.CharacterList("testaccount", 11, (FirstCharacter, "First"), (SecondCharacter, "Second")));
                await server.SendAsync(TestMessages.Interrogation(), GameMessageGroup.DatabaseQueue);

                // The dat check is answered on the dat queue, with the answer the retail client gives.
                var answer = await server.ReceiveAsync();
                Assert.AreEqual(GameMessageGroup.DatabaseQueue, answer.Queue);
                var expected = new[] { 0xF7E6, 1, 3, 0, 1, 2072, -2072, 1, 1, 3, 994, -994, 1, 1, 2, 982, -982, 1, 0, 0 }.SelectMany(BitConverter.GetBytes).ToArray();
                CollectionAssert.AreEqual(expected, answer.Data);

                // The end of the check is repeated back.
                await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.DDD_EndDDD), GameMessageGroup.DatabaseQueue);
                var end = await server.ReceiveAsync();
                Assert.AreEqual(GameMessageGroup.DatabaseQueue, end.Queue);
                CollectionAssert.AreEqual(TestMessages.Opcode(GameMessageOpcode.DDD_EndDDD), end.Data);

                var list = await loggingIn.WaitAsync(timeout);
                Assert.AreEqual(ClientSessionState.CharacterSelect, session.State);
                Assert.AreEqual(2, list.Characters.Count);
                Assert.AreEqual("Second", list.Characters[1].Name);
                Assert.AreEqual("Test Server", session.Server.Value.Name);

                var entering = session.EnterWorldAsync(SecondCharacter);

                var request = await server.ReceiveAsync();
                Assert.AreEqual(GameMessageGroup.LoginQueue, request.Queue);
                CollectionAssert.AreEqual(TestMessages.Opcode(GameMessageOpcode.CharacterEnterWorldRequest), request.Data);
                Assert.AreEqual(ClientSessionState.EnteringWorld, session.State);

                await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterEnterWorldServerReady));

                // The character and the account, as ACE.Server reads them.
                var enter = await server.ReceiveAsync();
                Assert.AreEqual(GameMessageGroup.LoginQueue, enter.Queue);
                using (var reader = new BinaryReader(new MemoryStream(enter.Data)))
                {
                    Assert.AreEqual((uint)GameMessageOpcode.CharacterEnterWorld, reader.ReadUInt32());
                    Assert.AreEqual(SecondCharacter, reader.ReadUInt32());
                    Assert.AreEqual("testaccount", reader.ReadString16L());
                }

                // The first action of the world session is the allegiance request the retail client's interface sends as it starts.
                var first = await server.ReceiveAsync();
                Assert.AreEqual(GameMessageGroup.WeenieQueue, first.Queue);
                Assert.AreEqual("B1F70000010000001F00000001000000", Convert.ToHexString(first.Data));

                // The description is the character's first event, and it waits for the character's object, as it does in retail.
                await server.SendAsync(TestMessages.PlayerDescription(SecondCharacter));
                for (var i = 0; i < 100 && session.HeldGameEvents == 0; i++)
                    await Task.Delay(20);

                Assert.AreEqual(1, session.HeldGameEvents);
                Assert.IsFalse(entering.IsCompleted);

                // The character's object waits in turn for the message that says which object is the player's.
                var cell = 0xA9B40019u;
                var origin = new Vector3(84.5f, 7.25f, 94.005f);
                var facing = new Quaternion(0, 0, 0.6f, 0.8f);
                await server.SendAsync(TestMessages.ObjectCreate(SecondCharacter, cell, origin, facing, firstSequence: 0x100), GameMessageGroup.SmartboxQueue);
                for (var i = 0; i < 100 && session.HeldPhysicsMessages == 0; i++)
                    await Task.Delay(20);

                Assert.AreEqual(1, session.HeldPhysicsMessages);
                Assert.AreEqual(1, session.HeldGameEvents);

                var described = Stopwatch.StartNew();
                await server.SendAsync(TestMessages.PlayerCreate(SecondCharacter), GameMessageGroup.SmartboxQueue);

                // Now the object and the description are handled together, and what they set off leaves in one packet, in the retail client's order:
                // the movement state (action 2), the allegiance request (4), then the house query (3).
                var burst = await server.ReceivePacketAsync();
                Assert.AreEqual(3, burst.Count);

                var state = new MemoryStream();
                using (var writer = new BinaryWriter(state))
                {
                    writer.Write(0xF7B1u);
                    writer.Write(2u);
                    writer.Write(0xF61Cu);
                    writer.Write(0u);
                    writer.Write(cell);
                    writer.Write(origin.X);
                    writer.Write(origin.Y);
                    writer.Write(origin.Z);
                    writer.Write(facing.W);
                    writer.Write(facing.X);
                    writer.Write(facing.Y);
                    writer.Write(facing.Z);

                    // The instance, server-control, teleport and force-position sequences, out of the nine in the object create.
                    writer.Write((ushort)0x108);
                    writer.Write((ushort)0x105);
                    writer.Write((ushort)0x104);
                    writer.Write((ushort)0x106);
                    writer.Write(0u);
                }

                CollectionAssert.AreEqual(state.ToArray(), burst[0].Data);
                Assert.AreEqual("B1F70000040000001F00000001000000", Convert.ToHexString(burst[1].Data));
                Assert.AreEqual("B1F70000030000001E020000", Convert.ToHexString(burst[2].Data));
                Assert.IsTrue(burst.All(message => message.Queue == GameMessageGroup.WeenieQueue));

                // The position report follows after its own delay: the same place and sequences, now standing on the ground.
                var report = await server.ReceiveAsync();
                var reported = state.ToArray().AsSpan(16, 44).ToArray();
                reported[40] = 1;
                Assert.AreEqual("B1F700000500000053F70000" + Convert.ToHexString(reported), Convert.ToHexString(report.Data));
                Assert.IsTrue(described.ElapsedMilliseconds >= 50, $"The position report came after {described.ElapsedMilliseconds} ms.");

                // Login complete follows after the set delay.
                var complete = await server.ReceiveAsync();
                Assert.IsTrue(described.ElapsedMilliseconds >= 290, $"Login complete came after {described.ElapsedMilliseconds} ms.");
                Assert.AreEqual(GameMessageGroup.WeenieQueue, complete.Queue);
                Assert.AreEqual("B1F7000006000000A1000000", Convert.ToHexString(complete.Data));

                await entering.WaitAsync(timeout);
                Assert.AreEqual(ClientSessionState.InWorld, session.State);
                Assert.AreEqual(SecondCharacter, session.CharacterId);

                // The next action is numbered 7.
                session.SendAction(new GameActionAllegianceUpdateRequest(PanelOpen: true));
                Assert.AreEqual("B1F70000070000001F00000001000000", Convert.ToHexString((await server.ReceiveAsync()).Data));

                // The messages the session acted on were handed on too, in the order it took them.
                CollectionAssert.AreEqual(new uint[] { 0xF7E1, 0xF658, 0xF7E5, 0xF7EA, 0xF7DF, 0xF746, 0xF745, 0xF7B0 }, handed.ToArray());
                Assert.AreEqual(0, session.HeldGameEvents);
                Assert.AreEqual(0, session.HeldPhysicsMessages);

                await session.DisposeAsync();
                Assert.AreEqual(ClientSessionState.Closed, session.State);
            }
        }

        [TestMethod]
        public async Task LoginComplete_WaitsForEverythingTheCharacterCarries()
        {
            const uint Sword = 0x80000010;
            const uint Pack = 0x80000020;
            const uint Gem = 0x80000021;

            using (var server = new ScriptedServer())
            {
                var session = NewSession(server);
                var entering = await EnterAsFarAsTheDescriptionAsync(server, session, (Sword, ContainerType.NonContainer), (Pack, ContainerType.Container));

                // The pack's own list, then the character, the sword and the pack: everything but the gem in the pack.
                await server.SendAsync(TestMessages.ViewContents(FirstCharacter, 2, Pack, Gem));
                await server.SendAsync(TestMessages.ObjectCreate(FirstCharacter), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ObjectCreate(Sword), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ObjectCreate(Pack), GameMessageGroup.SmartboxQueue);

                // The set delay is zero, so only the missing gem holds login complete back.
                var complete = server.ReceiveActionAsync(GameActionType.LoginComplete);
                await Task.Delay(300);
                Assert.IsFalse(complete.IsCompleted, "Login complete was sent before everything the character carries had arrived.");
                Assert.IsFalse(entering.IsCompleted);
                Assert.AreEqual(ClientSessionState.EnteringWorld, session.State);

                await server.SendAsync(TestMessages.ObjectCreate(Gem), GameMessageGroup.SmartboxQueue);

                // It is the fourth action: an allegiance request, a house query and another allegiance request went before it.
                Assert.AreEqual("B1F7000004000000A1000000", Convert.ToHexString((await complete.WaitAsync(timeout)).Data));
                await entering.WaitAsync(timeout);
                Assert.AreEqual(ClientSessionState.InWorld, session.State);

                await session.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task EnterWorld_SaysWhatNeverArrived_WhenItGivesUp()
        {
            using (var server = new ScriptedServer())
            {
                var session = NewSession(server, enterWorldTimeout: TimeSpan.FromMilliseconds(1500));
                var entering = await EnterAsFarAsTheDescriptionAsync(server, session, (0x80000010, ContainerType.NonContainer), (0x80000011, ContainerType.NonContainer));

                await server.SendAsync(TestMessages.ObjectCreate(FirstCharacter), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ObjectCreate(0x80000010), GameMessageGroup.SmartboxQueue);

                var gaveUp = await Assert.ThrowsAsync<TimeoutException>(() => entering.WaitAsync(timeout));
                StringAssert.Contains(gaveUp.Message, "1 of the objects the character carries never arrived");

                await session.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task LogIn_FailsWhenTheServerRefuses()
        {
            using (var server = new ScriptedServer())
            {
                var session = NewSession(server);
                var loggingIn = session.LogInAsync();

                await server.AcceptAsync();
                await server.SendAsync(TestMessages.CharacterError(9));

                var refused = await Assert.ThrowsAsync<LoginRejectedException>(() => loggingIn.WaitAsync(timeout));
                Assert.AreEqual(9u, refused.ErrorCode);

                await session.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task Completes_WhenItCloses_EvenIfItNeverConnected()
        {
            using (var server = new ScriptedServer())
            {
                // The server never answers the login request.
                var session = NewSession(server);
                var loggingIn = session.LogInAsync();

                await session.DisposeAsync();

                await Assert.ThrowsAsync<ClientConnectionException>(() => loggingIn.WaitAsync(timeout));
                await session.Completion.WaitAsync(timeout);
                Assert.AreEqual(ClientSessionState.Closed, session.State);

                // One that was never started completes too.
                var idle = NewSession(server);
                Assert.IsFalse(idle.Completion.IsCompleted);
                await idle.DisposeAsync();
                await idle.Completion.WaitAsync(timeout);
            }
        }

        /// <summary>
        /// The connection is locked while a message is handled, and the handling takes locks of the client's.
        /// Here other threads send with such a lock held, queue with it held, and send without it, all while messages are handled.
        /// </summary>
        [TestMethod]
        public async Task OtherThreadsCanSend_WhileMessagesAreHandled()
        {
            // Together few enough for the buffer of the server's socket: this server doesn't ask again for what is lost.
            const int Messages = 150;
            const int ActionsOfEach = 50;

            using (var server = new ScriptedServer())
            {
                var gate = new Lock();
                var handled = 0;

                ClientSession session = null;
                session = NewSession(server, handler: message =>
                {
                    if (message.Opcode != (uint)GameMessageOpcode.ServerName)
                        return;

                    lock (gate)
                        handled++;

                    // The handling itself sends as well.
                    if (handled % 10 == 0)
                        session.SendAction(new GameActionQueryHealth(1));
                });

                var loggingIn = session.LogInAsync();
                await server.AcceptAsync();
                await server.SendAsync(TestMessages.CharacterList("testaccount", 11, (FirstCharacter, "First")));
                await loggingIn.WaitAsync(timeout);

                var senders = new[]
                {
                    Task.Run(() => Repeat(() =>
                    {
                        lock (gate)
                            session.QueueAction(new GameActionQueryHealth(2));

                        session.FlushQueued();
                    })),
                    Task.Run(() => Repeat(() =>
                    {
                        lock (gate)
                            session.QueueAction(new GameActionQueryHealth(3));
                    })),
                    Task.Run(() => Repeat(() => session.SendAction(new GameActionQueryHealth(4)))),
                    Task.Run(() => Repeat(() => session.SendAction(new GameActionQueryHealth(5)))),
                };

                var numbers = new List<uint>();

                for (var i = 0; i < Messages; i++)
                {
                    await server.SendAsync(TestMessages.ServerName("Test Server", i, -1));
                    numbers.Add(BitConverter.ToUInt32((await server.ReceiveAsync()).Data, 4));
                }

                await Task.WhenAll(senders).WaitAsync(timeout);

                // Whatever was only queued goes out with the next flush.
                session.FlushQueued();

                while (numbers.Count < 4 * ActionsOfEach + Messages / 10)
                    numbers.Add(BitConverter.ToUInt32((await server.ReceiveAsync()).Data, 4));

                // Every action arrived once, and they were numbered without a gap.
                CollectionAssert.AreEqual(Enumerable.Range(1, numbers.Count).Select(number => (uint)number).ToArray(), numbers.Order().ToArray());
                Assert.AreEqual(Messages, handled);

                await session.DisposeAsync();
            }

            static void Repeat(Action send)
            {
                for (var i = 0; i < ActionsOfEach; i++)
                    send();
            }
        }

        /// <summary>
        /// The session gives the connection options of its own, with its handler.
        /// This fails when the library gets an option that the session doesn't carry over.
        /// </summary>
        [TestMethod]
        public void TheConnection_GetsEveryOptionOfTheCallers()
        {
            var options = new ClientConnectionOptions
            {
                Host = "server",
                Port = 9010,
                Account = "someone",
                Password = "secret",
                ClientVersion = "1801",
                LocalPort = 5000,
                LocalAddress = IPAddress.Loopback,
                SimulatedPacketLoss = 0.25,
                StepLocalPort = true,
            };

            var untouched = new ClientConnectionOptions { Host = "", Account = "", Password = "" };
            ClientMessageHandler handler = (_, _) => { };
            var carried = ClientSession.WithHandler(options, handler);

            foreach (var property in typeof(ClientConnectionOptions).GetProperties())
            {
                if (property.Name == nameof(ClientConnectionOptions.MessageHandler))
                    continue;

                Assert.AreNotEqual(property.GetValue(untouched), property.GetValue(options), $"Give {property.Name} a value here that isn't its default.");
                Assert.AreEqual(property.GetValue(options), property.GetValue(carried), property.Name);
            }

            Assert.AreSame(handler, carried.MessageHandler);
            Assert.ThrowsExactly<ArgumentException>(() => ClientSession.WithHandler(carried, handler));
        }

        [TestMethod]
        public async Task EnterWorld_GivesUpAfterTheTimeout()
        {
            using (var server = new ScriptedServer())
            {
                var session = NewSession(server, enterWorldTimeout: TimeSpan.FromMilliseconds(200));
                var loggingIn = session.LogInAsync();

                await server.AcceptAsync();
                await server.SendAsync(TestMessages.CharacterList("testaccount", 11, (FirstCharacter, "First")));
                await loggingIn.WaitAsync(timeout);

                // The server never gives its go-ahead.
                await Assert.ThrowsAsync<TimeoutException>(() => session.EnterWorldAsync(FirstCharacter).WaitAsync(timeout));

                await session.DisposeAsync();
            }
        }

        /// <summary>
        /// Logs in and enters the world as the first character, up to the server sending the character's description.
        /// </summary>
        private static async Task<Task> EnterAsFarAsTheDescriptionAsync(ScriptedServer server, ClientSession session, params (uint Id, ContainerType Kind)[] carried)
        {
            var loggingIn = session.LogInAsync();
            await server.AcceptAsync();
            await server.SendAsync(TestMessages.CharacterList("testaccount", 11, (FirstCharacter, "First")));
            await loggingIn.WaitAsync(timeout);

            var entering = session.EnterWorldAsync(FirstCharacter);
            await server.ReceiveAsync();
            await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterEnterWorldServerReady));
            await server.ReceiveAsync();

            // The server names the player before it sends any object, as retail servers and ACE do.
            await server.SendAsync(TestMessages.PlayerCreate(FirstCharacter), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.PlayerDescription(FirstCharacter, carried));
            return entering;
        }

        private static ClientSession NewSession(ScriptedServer server, TimeSpan? loginCompleteDelay = null, TimeSpan? enterWorldTimeout = null,
            TimeSpan? positionReportDelay = null, ArrivedMessageHandler handler = null, uint language = 1)
        {
            return new ClientSession(new ClientSessionOptions
            {
                Connection = new ClientConnectionOptions
                {
                    Host = "127.0.0.1",
                    Port = server.Port,
                    Account = ScriptedServer.Account,
                    Password = ScriptedServer.Password,
                },
                LoginCompleteDelay = loginCompleteDelay ?? TimeSpan.Zero,
                PositionReportDelay = positionReportDelay ?? TimeSpan.FromSeconds(2),
                EnterWorldTimeout = enterWorldTimeout ?? TimeSpan.FromSeconds(110),
                Language = language,
            }, handler ?? (_ => { }));
        }
    }
}
