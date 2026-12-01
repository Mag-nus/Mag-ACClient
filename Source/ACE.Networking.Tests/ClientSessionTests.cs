using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Common.Extensions;
using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Tests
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
        public async Task LogsIn_AndEntersTheWorld()
        {
            using (var server = new ScriptedServer())
            {
                var session = NewSession(server, loginCompleteDelay: TimeSpan.FromMilliseconds(300), positionReportDelay: TimeSpan.FromMilliseconds(60));
                var loggingIn = session.LogInAsync();

                await server.AcceptAsync();
                await server.SendAsync(TestMessages.ServerName("Test Server", 5, -1));
                await server.SendAsync(TestMessages.CharacterList("testaccount", 11, (FirstCharacter, "First"), (SecondCharacter, "Second")));
                await server.SendAsync(TestMessages.Interrogation(), GameMessageGroup.DatabaseQueue);

                // The dat check is answered on the dat queue, with the answer the retail client gives.
                var answer = await server.ReceiveAsync();
                Assert.AreEqual((ushort)GameMessageGroup.DatabaseQueue, answer.Header.Queue);
                var expected = new[] { 0xF7E6, 1, 3, 0, 1, 2072, -2072, 1, 1, 3, 994, -994, 1, 1, 2, 982, -982, 1, 0, 0 }.SelectMany(BitConverter.GetBytes).ToArray();
                CollectionAssert.AreEqual(expected, answer.Data);

                // The end of the check is repeated back.
                await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.DDD_EndDDD), GameMessageGroup.DatabaseQueue);
                var end = await server.ReceiveAsync();
                Assert.AreEqual((ushort)GameMessageGroup.DatabaseQueue, end.Header.Queue);
                CollectionAssert.AreEqual(TestMessages.Opcode(GameMessageOpcode.DDD_EndDDD), end.Data);

                var list = await loggingIn.WaitAsync(timeout);
                Assert.AreEqual(ClientSessionState.CharacterSelect, session.State);
                Assert.AreEqual(2, list.Characters.Count);
                Assert.AreEqual("Second", list.Characters[1].Name);
                Assert.AreEqual("Test Server", session.Server.Value.Name);

                var entering = session.EnterWorldAsync(SecondCharacter);

                var request = await server.ReceiveAsync();
                Assert.AreEqual((ushort)GameMessageGroup.LoginQueue, request.Header.Queue);
                CollectionAssert.AreEqual(TestMessages.Opcode(GameMessageOpcode.CharacterEnterWorldRequest), request.Data);
                Assert.AreEqual(ClientSessionState.EnteringWorld, session.State);

                await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterEnterWorldServerReady));

                // The character and the account, as ACE.Server reads them.
                var enter = await server.ReceiveAsync();
                Assert.AreEqual((ushort)GameMessageGroup.LoginQueue, enter.Header.Queue);
                using (var reader = new BinaryReader(new MemoryStream(enter.Data)))
                {
                    Assert.AreEqual((uint)GameMessageOpcode.CharacterEnterWorld, reader.ReadUInt32());
                    Assert.AreEqual(SecondCharacter, reader.ReadUInt32());
                    Assert.AreEqual("testaccount", reader.ReadString16L());
                }

                // The first action of the world session is the allegiance request the retail client's interface sends as it starts.
                var first = await server.ReceiveAsync();
                Assert.AreEqual((ushort)GameMessageGroup.WeenieQueue, first.Header.Queue);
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
                Assert.IsTrue(burst.All(message => message.Header.Queue == (ushort)GameMessageGroup.WeenieQueue));

                // The position report follows after its own delay: the same place and sequences, now standing on the ground.
                var report = await server.ReceiveAsync();
                var reported = state.ToArray().AsSpan(16, 44).ToArray();
                reported[40] = 1;
                Assert.AreEqual("B1F700000500000053F70000" + Convert.ToHexString(reported), Convert.ToHexString(report.Data));
                Assert.IsTrue(described.ElapsedMilliseconds >= 50, $"The position report came after {described.ElapsedMilliseconds} ms.");

                // Login complete follows after the set delay.
                var complete = await server.ReceiveAsync();
                Assert.IsTrue(described.ElapsedMilliseconds >= 290, $"Login complete came after {described.ElapsedMilliseconds} ms.");
                Assert.AreEqual((ushort)GameMessageGroup.WeenieQueue, complete.Header.Queue);
                Assert.AreEqual("B1F7000006000000A1000000", Convert.ToHexString(complete.Data));

                await entering.WaitAsync(timeout);
                Assert.AreEqual(ClientSessionState.InWorld, session.State);
                Assert.AreEqual(SecondCharacter, session.CharacterId);

                // The next action is numbered 7.
                session.SendGameAction(GameActionType.AllegianceUpdateRequest, BitConverter.GetBytes(1u));
                Assert.AreEqual("B1F70000070000001F00000001000000", Convert.ToHexString((await server.ReceiveAsync()).Data));

                // The messages the session acted on still reach the reader, in the order it took them.
                var opcodes = new uint[8];
                for (var i = 0; i < opcodes.Length; i++)
                    opcodes[i] = (await session.Messages.ReadAsync().AsTask().WaitAsync(timeout)).Opcode;

                CollectionAssert.AreEqual(new uint[] { 0xF7E1, 0xF658, 0xF7E5, 0xF7EA, 0xF7DF, 0xF746, 0xF745, 0xF7B0 }, opcodes);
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
        public async Task Messages_EndWhenTheSessionCloses_EvenIfItNeverConnected()
        {
            using (var server = new ScriptedServer())
            {
                // The server never answers the login request.
                var session = NewSession(server);
                var loggingIn = session.LogInAsync();

                await session.DisposeAsync();

                await Assert.ThrowsAsync<ClientConnectionException>(() => loggingIn.WaitAsync(timeout));
                Assert.IsFalse(await session.Messages.WaitToReadAsync().AsTask().WaitAsync(timeout));
                Assert.AreEqual(ClientSessionState.Closed, session.State);

                // One that was never started ends its messages too.
                var idle = NewSession(server);
                await idle.DisposeAsync();
                Assert.IsFalse(await idle.Messages.WaitToReadAsync().AsTask().WaitAsync(timeout));
            }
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
            TimeSpan? positionReportDelay = null)
        {
            return new ClientSession(new ClientSessionOptions
            {
                Connection = new ClientConnectionOptions
                {
                    Host = "127.0.0.1",
                    Port = server.Port,
                    Account = Harness.Account,
                    Password = Harness.Password,
                },
                LoginCompleteDelay = loginCompleteDelay ?? TimeSpan.Zero,
                PositionReportDelay = positionReportDelay ?? TimeSpan.FromSeconds(2),
                EnterWorldTimeout = enterWorldTimeout ?? TimeSpan.FromSeconds(110),
            });
        }
    }
}
