using System;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests.Networking
{
    /// <summary>
    /// What a session does once it is in the world, and on the way out of it: teleports, leaving for character selection and coming back, and
    /// creating and deleting characters.
    /// It runs over real sockets against the scripted server.
    /// </summary>
    [TestClass]
    public class ClientSessionWorldTests
    {
        private const uint First = 0x50000001;
        private const uint Second = 0x50000002;
        private const uint Here = 0xA9B40019;
        private const uint There = 0x00070143;

        private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);
        private static readonly Vector3 start = new Vector3(84.5f, 7.25f, 94.005f);

        [TestMethod]
        public async Task ATeleport_IsAnsweredAsTheRetailClientAnswersIt()
        {
            using (var server = new ScriptedServer())
            {
                var session = NewSession(server);
                await LogInAsync(server, session);
                await EnterAsync(server, session, First, firstSequence: 0x100);
                Assert.IsFalse(session.IsTeleporting);

                // The server says a teleport is coming, and then where the character now is.
                var began = DateTime.UtcNow;
                await server.SendAsync(TestMessages.PlayerTeleport(0x105), GameMessageGroup.SmartboxQueue);
                await WaitUntilAsync(() => session.IsTeleporting);

                var destination = new Vector3(70f, -60f, 0.01f);
                await server.SendAsync(TestMessages.PositionUpdate(First, There, destination, instance: 0x108, position: 0x101, teleport: 0x105), GameMessageGroup.SmartboxQueue);

                // The movement state and the position leave together: the new place, the new teleport number, and standing on the ground.
                var burst = await server.ReceivePacketAsync();
                Assert.AreEqual(2, burst.Count);

                var place = new MemoryStream();
                using (var writer = new BinaryWriter(place))
                {
                    writer.Write(There);
                    writer.Write(destination.X);
                    writer.Write(destination.Y);
                    writer.Write(destination.Z);
                    writer.Write(1.0f);
                    writer.Write(0.0f);
                    writer.Write(0.0f);
                    writer.Write(0.0f);

                    // The instance, server-control, teleport and force-position sequences.
                    // The update's force-position number is older than the character's, so the character's stays.
                    writer.Write((ushort)0x108);
                    writer.Write((ushort)0x105);
                    writer.Write((ushort)0x105);
                    writer.Write((ushort)0x106);
                    writer.Write(1u);
                }

                var tail = Convert.ToHexString(place.ToArray());
                Assert.AreEqual("B1F7" + "0000" + "07000000" + "1CF60000" + "00000000" + tail, Convert.ToHexString(burst[0].Data));
                Assert.AreEqual("B1F7" + "0000" + "08000000" + "53F70000" + tail, Convert.ToHexString(burst[1].Data));

                // Login complete follows when the portal animation would have ended.
                var complete = await server.ReceiveAsync();
                Assert.AreEqual("B1F7000009000000A1000000", Convert.ToHexString(complete.Data));
                Assert.IsTrue((DateTime.UtcNow - began).TotalMilliseconds >= 190, "Login complete came before the delay was up.");

                await WaitUntilAsync(() => !session.IsTeleporting);

                // A server that moves the character without saying so first gets the same answers.
                // The position is the same, so only the movement state goes out again.
                await server.SendAsync(TestMessages.PositionUpdate(First, There, destination, instance: 0x108, position: 0x102, teleport: 0x106), GameMessageGroup.SmartboxQueue);

                var again = await server.ReceivePacketAsync();
                Assert.AreEqual(1, again.Count);
                Assert.AreEqual((uint)GameActionType.MoveToState, BitConverter.ToUInt32(again[0].Data, 8));
                Assert.AreEqual((ushort)0x106, BitConverter.ToUInt16(again[0].Data, 52));

                Assert.AreEqual((uint)GameActionType.LoginComplete, BitConverter.ToUInt32((await server.ReceiveAsync()).Data, 8));

                // An ordinary move sets nothing off: the next thing the server hears is what the caller sends.
                await server.SendAsync(TestMessages.PositionUpdate(First, There, start, instance: 0x108, position: 0x103, teleport: 0x106), GameMessageGroup.SmartboxQueue);
                await Task.Delay(100);
                Assert.IsFalse(session.IsTeleporting);

                session.SendAction(new GameActionQueryAge(0));
                Assert.AreEqual((uint)GameActionType.QueryAge, BitConverter.ToUInt32((await server.ReceiveAsync()).Data, 8));

                await session.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task LeavingTheWorld_ReturnsToCharacterSelection_AndTheSessionCanEnterAgain()
        {
            using (var server = new ScriptedServer())
            {
                var session = NewSession(server);
                await LogInAsync(server, session);
                await EnterAsync(server, session, First, firstSequence: 0x100);

                var leaving = session.LeaveWorldAsync();

                // The request names the character, on the login queue.
                var request = await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterLogOff);
                Assert.AreEqual("53F60000" + "01000050", Convert.ToHexString(request.Data));
                Assert.AreEqual(GameMessageGroup.LoginQueue, request.Queue);
                Assert.AreEqual(ClientSessionState.LeavingWorld, session.State);
                Assert.IsFalse(leaving.IsCompleted);

                // The server says the character is out, and sends the list again.
                await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterLogOff));
                await server.SendAsync(TestMessages.CharacterList("testaccount", 11, (First, "First"), (Second, "Second")));

                var list = await leaving.WaitAsync(timeout);
                Assert.AreEqual(2, list.Characters.Count);
                Assert.AreEqual(ClientSessionState.CharacterSelect, session.State);
                Assert.AreEqual(0u, session.CharacterId);

                // Entering again starts a new world session: the allegiance request is action 1 once more.
                var entering = session.EnterWorldAsync(Second);
                await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterEnterWorldRequest);
                await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterEnterWorldServerReady));

                var enter = await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterEnterWorld);
                Assert.AreEqual(Second, BitConverter.ToUInt32(enter.Data, 4));
                Assert.AreEqual("B1F70000010000001F00000001000000", Convert.ToHexString((await server.ReceiveAsync()).Data));

                await server.SendAsync(TestMessages.PlayerCreate(Second), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ObjectCreate(Second, Here, start, Quaternion.Identity, firstSequence: 0x200), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.PlayerDescription(Second));
                await server.ReceiveActionAsync(GameActionType.LoginComplete);
                await entering.WaitAsync(timeout);

                Assert.AreEqual(ClientSessionState.InWorld, session.State);
                Assert.AreEqual(Second, session.CharacterId);

                // A server that puts the character out without being asked leaves the session at character selection too.
                await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterLogOff));
                await WaitUntilAsync(() => session.State == ClientSessionState.CharacterSelect);

                await session.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task LeavingTheWorld_GivesUpAfterTheTimeout_AndStaysInTheWorld()
        {
            using (var server = new ScriptedServer())
            {
                var session = NewSession(server, leaveWorldTimeout: TimeSpan.FromMilliseconds(150));
                await LogInAsync(server, session);
                await EnterAsync(server, session, First, firstSequence: 0x100);

                await Assert.ThrowsExactlyAsync<TimeoutException>(() => session.LeaveWorldAsync());
                Assert.AreEqual(ClientSessionState.InWorld, session.State);

                await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => session.EnterWorldAsync(Second));
                await session.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ARefusedEnterWorld_CanBeTriedAgain()
        {
            using (var server = new ScriptedServer())
            {
                var session = NewSession(server);
                await LogInAsync(server, session);

                // The character is still in the world from an earlier session.
                var entering = session.EnterWorldAsync(First);
                await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterEnterWorldRequest);
                await server.SendAsync(TestMessages.CharacterError(0x0D));

                var refused = await Assert.ThrowsExactlyAsync<LoginRejectedException>(() => entering.WaitAsync(timeout));
                Assert.AreEqual(0x0Du, refused.ErrorCode);
                Assert.AreEqual(ClientSessionState.CharacterSelect, session.State);

                await EnterAsync(server, session, First, firstSequence: 0x100);
                Assert.AreEqual(ClientSessionState.InWorld, session.State);

                await session.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ACharacter_IsCreated_AndJoinsTheList()
        {
            using (var server = new ScriptedServer())
            {
                var session = NewSession(server);
                await LogInAsync(server, session);

                var creating = session.CreateCharacterAsync(new CharacterGenerationResult { Name = "Newcomer", Strength = 100, Self = 10, Skills = new SkillAdvancementClass[55] });

                var request = await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterCreate);
                Assert.AreEqual(GameMessageGroup.LoginQueue, request.Queue);
                Assert.IsTrue(WholeMessage.TryRead(request.Data, out GameMessageCharacterCreate asked));
                Assert.AreEqual("testaccount", asked.Account);
                Assert.AreEqual("Newcomer", asked.Character.Name);
                Assert.AreEqual(100u, asked.Character.Strength);
                Assert.HasCount(55, asked.Character.Skills);

                // The request ends with the sum of the choices and the attributes (docs/ACE-ISSUES.md #18).
                // retail: ACCharGenResult::CG_Pack
                Assert.AreEqual(110u, BitConverter.ToUInt32(request.Data, request.Data.Length - sizeof(uint)));

                await server.SendAsync(TestMessages.CharacterCreateResponse(1, 0x50000003, "Newcomer"));

                var created = await creating.WaitAsync(timeout);
                Assert.AreEqual(new CharacterIdentity(0x50000003, "Newcomer", 0), created);
                Assert.AreEqual(3, session.Characters.Value.Characters.Count);
                Assert.AreEqual(created, session.Characters.Value.Characters[2]);
                Assert.AreEqual("testaccount", session.Characters.Value.AccountName);

                // A name that is taken, and then a character error: each ends the request, and the session can ask again.
                creating = session.CreateCharacterAsync(new CharacterGenerationResult { Name = "First" });
                await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterCreate);
                await server.SendAsync(TestMessages.CharacterCreateResponse((uint)CharacterGenerationVerificationResponse.NameInUse));

                var refused = await Assert.ThrowsExactlyAsync<LoginRejectedException>(() => creating.WaitAsync(timeout));
                Assert.AreEqual((uint)CharacterGenerationVerificationResponse.NameInUse, refused.ErrorCode);
                Assert.AreEqual(3, session.Characters.Value.Characters.Count);

                creating = session.CreateCharacterAsync(new CharacterGenerationResult { Name = "Other" });
                await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterCreate);
                await server.SendAsync(TestMessages.CharacterError(0x15));
                await Assert.ThrowsExactlyAsync<LoginRejectedException>(() => creating.WaitAsync(timeout));

                // The new character can be entered as.
                await EnterAsync(server, session, 0x50000003, firstSequence: 0x100);
                await session.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ACharacter_IsDeletedByItsPlaceInTheList()
        {
            using (var server = new ScriptedServer())
            {
                var session = NewSession(server);
                await LogInAsync(server, session);

                await Assert.ThrowsExactlyAsync<ArgumentException>(() => session.DeleteCharacterAsync(0x50000099));

                var deleting = session.DeleteCharacterAsync(Second);

                var request = await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterDelete);
                Assert.AreEqual("55F60000" + "0B00746573746163636F756E74000000" + "01000000", Convert.ToHexString(request.Data));
                Assert.AreEqual(GameMessageGroup.LoginQueue, request.Queue);

                await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterDelete));
                Assert.IsFalse(deleting.IsCompleted);

                await server.SendAsync(TestMessages.CharacterList("testaccount", 11, (First, "First")));
                var list = await deleting.WaitAsync(timeout);

                Assert.AreEqual(1, list.Characters.Count);
                Assert.AreEqual(1, session.Characters.Value.Characters.Count);
                Assert.AreEqual(ClientSessionState.CharacterSelect, session.State);

                await session.DisposeAsync();
            }
        }

        private static async Task LogInAsync(ScriptedServer server, ClientSession session)
        {
            var loggingIn = session.LogInAsync();
            await server.AcceptAsync();
            await server.SendAsync(TestMessages.CharacterList("testaccount", 11, (First, "First"), (Second, "Second")));
            await loggingIn.WaitAsync(timeout);
        }

        /// <summary>
        /// Takes a character into the world, through to login complete.
        /// The position report goes out first, so the client has said the character stands on the ground.
        /// </summary>
        private static async Task EnterAsync(ScriptedServer server, ClientSession session, uint characterId, ushort firstSequence)
        {
            var entering = session.EnterWorldAsync(characterId);
            await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterEnterWorldRequest);
            await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterEnterWorldServerReady));
            await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterEnterWorld);

            await server.SendAsync(TestMessages.PlayerCreate(characterId), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ObjectCreate(characterId, Here, start, Quaternion.Identity, firstSequence), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.PlayerDescription(characterId));

            await server.ReceiveActionAsync(GameActionType.AutonomousPosition);
            await server.ReceiveActionAsync(GameActionType.LoginComplete);
            await entering.WaitAsync(timeout);
        }

        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            for (var i = 0; i < 500 && !condition(); i++)
                await Task.Delay(10);

            Assert.IsTrue(condition(), "The session didn't get there in time.");
        }

        private static ClientSession NewSession(ScriptedServer server, TimeSpan? leaveWorldTimeout = null)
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
                LoginCompleteDelay = TimeSpan.FromMilliseconds(120),
                PositionReportDelay = TimeSpan.FromMilliseconds(20),
                TeleportCompleteDelay = TimeSpan.FromMilliseconds(200),
                LeaveWorldTimeout = leaveWorldTimeout ?? TimeSpan.FromSeconds(60),
                CharacterRequestTimeout = TimeSpan.FromSeconds(10),
            });
        }
    }
}
