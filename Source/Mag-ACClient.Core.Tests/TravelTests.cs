using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Routes;
using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Portals and recalls, against the network tests' scripted server.
    /// The server's answers, and their order, are the ones in the retail captures or in ACE.
    /// </summary>
    [TestClass]
    public class TravelTests
    {
        private const uint Character = TestWorld.Character;
        private const uint There = 0x00070143;
        private const uint Portal = 0x70000080;
        private const uint Gate = 0x70000081;

        private static readonly TimeSpan timeout = TestWorld.Timeout;
        private static readonly TimeSpan inPortalSpace = TimeSpan.FromMilliseconds(150);

        private string directory;
        private uint stamp = 2;
        private ushort teleports = 0x100;

        [TestInitialize]
        public void MakeADirectory()
        {
            directory = Directory.CreateTempSubdirectory("mag-acclient-").FullName;
        }

        [TestCleanup]
        public void RemoveTheDirectory()
        {
            Directory.Delete(directory, true);
        }

        [TestMethod]
        public async Task AScript_RecallsTheCharacter()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, teleportDelay: inPortalSpace);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    on('teleport', function(e) log.warn('arrived in ' .. string.format('%08X', e.position.cell)) end)
                    print(travel.recall('lifestone'))
                    print(character.in_portal_space())
                    print(travel.recall('house'))
                    print(travel.recall('Marketplace'))
                    print(travel.recall('lifestone'))
                    print(travel.recall('hometown', { timeout = 0.3 }))
                    print(travel.recall('mansion'))
                    print(travel.recall('pk_arena'))
                    print(travel.recall('pkl_arena'))
                    print(pcall(travel.recall, 'home'))
                    sleep(0.1)
                    logout()");

                // A server that takes its time. The errors in between are about something else.
                Assert.AreEqual(string.Empty, await ReceiveAsync(server, GameActionType.TeleToLifestone));
                await ErrorAsync(server, WeenieError.YouDontKnowThatSpell);
                await SayAsync(server, "First is recalling to the lifestone.", ChatMessageType.Recall);
                await TeleportAsync(server);

                Assert.AreEqual(string.Empty, await ReceiveAsync(server, GameActionType.TeleToHouse));
                await ErrorAsync(server, WeenieError.YouMustOwnHouseToUseCommand);

                await ReceiveAsync(server, GameActionType.TeleToMarketPlace);
                await SayAsync(server, "First is going to the Marketplace.", ChatMessageType.Recall);
                await ErrorAsync(server, WeenieError.YouHaveMovedTooFar);

                await ReceiveAsync(server, GameActionType.TeleToLifestone);
                await SayAsync(server, "Your spirit has not been attuned to a sanctuary location.", ChatMessageType.Broadcast);

                await ReceiveAsync(server, GameActionType.RecallAllegianceHometown);
                await ReceiveAsync(server, GameActionType.TeleToMansion);
                await ErrorAsync(server, WeenieError.YouAreNotInAllegiance);
                await ReceiveAsync(server, GameActionType.TeleToPkArena);
                await ErrorAsync(server, WeenieError.OnlyPKsMayUseCommand);
                await ReceiveAsync(server, GameActionType.TeleToPklArena);
                await ErrorAsync(server, WeenieError.OnlyPKLiteMayUseCommand);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "true",
                    "false",
                    "false\tYouMustOwnHouseToUseCommand",
                    "false\tYouHaveMovedTooFar",
                    "false\tYour spirit has not been attuned to a sanctuary location.",
                    "false\ttimed out",
                    "false\tYouAreNotInAllegiance",
                    "false\tOnlyPKsMayUseCommand",
                    "false\tOnlyPKLiteMayUseCommand",
                    "false\tbad argument #1 to 'travel.recall' (one of lifestone, marketplace, house, mansion, hometown, pk_arena, pkl_arena expected, got string)",
                }, printed, string.Join("\n", printed));
                Assert.AreEqual(1, log.Entries.Count(entry => entry == "[script] Warning: arrived in 00070143"), string.Join("\n", log.Entries));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_GoesThroughPortals()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, teleportDelay: inPortalSpace);
                await TestWorld.EnterAsync(server, client);
                await PutPortalsAsync(server, client, 2);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(travel.portal('Nowhere'))
                    print(travel.portal(character.id()))
                    print(travel.portal('Holt*'))
                    print(use('Gate'))
                    print(travel.portal(world.nearest('portal')))
                    print(travel.portal('Holtburg Portal'))
                    print(travel.portal('Holtburg Portal'))
                    print(travel.portal('Holtburg Portal'))
                    print(travel.portal('Holtburg Portal', { timeout = 0.3 }))
                    print(#world.objects(), travel.portal('Holtburg Portal'))
                    print(#world.objects(), travel.portal('Holtburg Portal'))");

                // As in most of the retail captures, the teleport comes first and then the answer to the use, here only once the character has
                // arrived. The next use still gets its own.
                Assert.AreEqual("80000070", await ReceiveAsync(server, GameActionType.Use));
                await TeleportAsync(server, TestWorld.Here);
                Assert.AreEqual("81000070", await ReceiveAsync(server, GameActionType.Use));
                await UseDoneAsync(server);
                await ErrorAsync(server, WeenieError.ITeleported);
                await UseDoneAsync(server, WeenieError.YoureTooBusy);

                // As on ACE: the answer first.
                await ReceiveAsync(server, GameActionType.Use);
                await UseDoneAsync(server);
                await TeleportAsync(server, TestWorld.Here);

                // Why not, before an answer that says nothing is wrong.
                await ReceiveAsync(server, GameActionType.Use);
                await ErrorAsync(server, WeenieError.YouMustCompleteQuestToUsePortal);
                await UseDoneAsync(server);

                // An answer and nothing else. The character waits a while for the teleport.
                await ReceiveAsync(server, GameActionType.Use);
                await UseDoneAsync(server);

                await ReceiveAsync(server, GameActionType.Use);
                await UseDoneAsync(server);
                await ErrorAsync(server, WeenieError.YouHaveBeenTeleportedTooRecently);
                await ReceiveAsync(server, GameActionType.Use);

                // Far away, where the portal isn't around the character any more, though the client still knows of it.
                await ReceiveAsync(server, GameActionType.Use);
                await TeleportAsync(server, There);

                await script.Completion.WaitAsync(TimeSpan.FromSeconds(20));
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "false\tno portal nearby is called 'Nowhere'",
                    "false\tThe Tester isn't a portal",
                    "true",
                    "false\tYoureTooBusy",
                    "true",
                    "false\tYouMustCompleteQuestToUsePortal",
                    "false\tThe portal didn't take the character anywhere",
                    "false\tYouHaveBeenTeleportedTooRecently",
                    "false\ttimed out",
                    "2\ttrue",
                    "0\tfalse\tno portal nearby is called 'Holtburg Portal'",
                }, printed, string.Join("\n", printed));
                Assert.IsTrue(client.Objects.Contains(Portal));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task TheCharacter_WalksToAPortal()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics, inPortalSpace);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.StandOnTheLandAsync(server, client);
                await PutPortalsAsync(server, client, 12);
                var arrivals = 0;
                client.Travel.Arrived += () => arrivals++;

                // It uses the portal once it is near.
                var going = client.Travel.GoThroughAsync(Portal, timeout);
                Assert.AreEqual(UseResult.Declined("The character is on its way already"), await client.Travel.RecallAsync(RecallPlace.Lifestone).WaitAsync(timeout));

                Assert.AreEqual("80000070", await ReceiveAsync(server, GameActionType.Use));
                Assert.IsTrue(DistanceToThePortal(client) < 3.5f, $"It used the portal from {DistanceToThePortal(client)} m.");
                await UseDoneAsync(server);

                // It is back where it was, on the land.
                await TeleportAsync(server, TestWorld.Here, TestWorld.OnTheLand, instance: 100);
                Assert.IsTrue((await going.WaitAsync(timeout)).Succeeded);
                Assert.AreEqual(1, arrivals);

                // A portal that takes the character before it has used it.
                going = client.Travel.GoThroughAsync(Portal, timeout);
                await WorldScript.WaitForAsync(() => client.Motion.IsMoving && DistanceToThePortal(client) < 8, "the character to be on its way");
                await TeleportAsync(server, TestWorld.Here, TestWorld.OnTheLand, instance: 100);
                Assert.IsTrue((await going.WaitAsync(timeout)).Succeeded);
                Assert.AreEqual(2, arrivals);

                // One that can't be reached in time isn't used, and a stay in the world that is over ends the way.
                Assert.AreEqual(UseResult.Declined("The character didn't get to the Holtburg Portal: timed out"),
                    await client.Travel.GoThroughAsync(Portal, TimeSpan.FromMilliseconds(300)).WaitAsync(timeout));

                var recalling = client.Travel.RecallAsync(RecallPlace.Lifestone);
                await ReceiveAsync(server, GameActionType.TeleToLifestone);
                client.Travel.Reset();
                await Assert.ThrowsExactlyAsync<TaskCanceledException>(() => recalling.WaitAsync(timeout));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_TravelsThroughTheWorld()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics, inPortalSpace);
                await TestWorld.EnterAsync(server, client);

                // Holtburg's portal to the Town Network, and the character 7 m from it.
                var network = PortalList.Portals.Single(portal => portal.Name == "Portal to Town Network" && portal.Position.Landblock == TestWorld.Here >> 16);
                var beside = network.Position.Frame.Origin + new Vector3(0, -7, 0);
                var character = TestWorld.Describe(Character, "First", beside, ObjectDescriptionFlag.Player, instance: 100, cell: network.Position.Cell);
                await server.SendAsync(RecordingSender.Write(character), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Motion.Position?.Frame.Origin.X > 2 && client.Motion.IsOnGround, "the character to stand");

                var described = TestWorld.Describe(Portal, network.Name, network.Position.Frame.Origin, ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Portal, instance: 1,
                    cell: network.Position.Cell);
                described = described with
                {
                    Physics = described.Physics with { State = PhysicsState.Ethereal | PhysicsState.ReportCollisions, SetupId = 0x020001B3, MotionTableId = 0 },
                    Weenie = described.Weenie with { Type = ItemType.Portal, Usable = Usable.Remote },
                };
                await server.SendAsync(RecordingSender.Write(described), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Portal), "the portal");

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(travel.to('Nowhere at all'))
                    print(pcall(travel.to, 'Shoushi', { recalls = 1 }))
                    print(#travel.places() > 40)
                    local route = travel.route('shoushi')
                    for _, step in ipairs(route) do print(step.kind, step.name, step.meters ~= nil) end
                    print(route.seconds > 20, travel.route('Hotel Swank'))
                    print(travel.route('Banished Assembly'))
                    print(travel.to('town network', { timeout = 30, recalls = false }))
                    print(string.format('%08X', character.position().cell), travel.to('Town Network'))
                    print(travel.to('Hotel Swank'))
                    print(travel.to('Hotel Swank', { recalls = false }))");

                // ACE wants a moment between two portals, which is waited for.
                Assert.AreEqual("80000070", await ReceiveAsync(server, GameActionType.Use));
                await ErrorAsync(server, WeenieError.YouHaveBeenTeleportedTooRecently);
                await UseDoneAsync(server);
                await ReceiveAsync(server, GameActionType.Use);
                await UseDoneAsync(server);
                await TeleportAsync(server, There, new Vector3(70, -60, 0.005f), instance: 100);

                // No way is known from here. The lifestone, wherever it is, may lead on. It doesn't, and then the client knows that.
                await ReceiveAsync(server, GameActionType.TeleToLifestone);
                await TeleportAsync(server, TestWorld.Here, TestWorld.OnTheLand, instance: 100);

                await script.Completion.WaitAsync(TimeSpan.FromSeconds(40));
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "false\tno place called 'Nowhere at all'",
                    "false\tbad argument #2 to 'travel.to' (recalls as true or false expected, got table)",
                    "true",
                    "walk\tPortal to Town Network\ttrue",
                    "portal\tPortal to Town Network\tfalse",
                    "walk\tPortal to Shoushi\ttrue",
                    "portal\tPortal to Shoushi\tfalse",
                    "true\tnil\tNo way there is known",
                    "nil\tThe only way there that is known has a portal that asks for a quest or another level",
                    "true",
                    "00070143\ttrue",
                    "false\tNo way there is known",
                    "false\tNo way there is known",
                }, printed, string.Join("\n", printed));
                Assert.AreEqual(TestWorld.Here >> 16, client.Travel.Lifestone?.Landblock);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task WhereTheLifestoneIs_IsLearned()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, teleportDelay: inPortalSpace);
                await TestWorld.EnterAsync(server, client);
                Assert.IsNull(client.Travel.Lifestone);

                // By using it, and by dying.
                await SayAsync(server, "You have attuned your spirit to this Lifestone. You will resurrect here after you die.", ChatMessageType.Magic);
                await WorldScript.WaitForAsync(() => client.Travel.Lifestone != null, "the lifestone");
                Assert.AreEqual(TestWorld.Here, client.Travel.Lifestone.Value.Cell);

                await server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.VictimNotification, writer => writer.WriteString16L("A Drudge kills you!")));
                await TeleportAsync(server);
                await WorldScript.WaitForAsync(() => client.Travel.Lifestone.Value.Cell == There, "the other lifestone");

                await client.DisposeAsync();
            }
        }

        private static float DistanceToThePortal(GameClient client)
        {
            Assert.IsTrue(client.Objects.TryGet(Portal, out var portal));
            return Vector3.Distance(client.Motion.Position.Value.Frame.Origin, portal.Position.Frame.Origin);
        }

        /// <summary>
        /// Puts a portal so many meters to the east of the character, and a gate that isn't one behind it.
        /// </summary>
        private static async Task PutPortalsAsync(ScriptedServer server, GameClient client, float distance)
        {
            var from = client.Objects.Player.Position.Frame.Origin;
            var portal = TestWorld.Describe(Portal, "Holtburg Portal", from + Vector3.UnitX * distance, ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Portal, instance: 1);
            var gate = TestWorld.Describe(Gate, "Gate", from + Vector3.UnitX * (distance + 9), ObjectDescriptionFlag.Stuck, instance: 1);

            await server.SendAsync(RecordingSender.Write(portal with { Weenie = portal.Weenie with { Type = ItemType.Portal, Usable = Usable.Remote } }), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(RecordingSender.Write(gate with { Weenie = gate.Weenie with { Type = ItemType.Misc, Usable = Usable.Remote } }), GameMessageGroup.SmartboxQueue);
            await WorldScript.WaitForAsync(() => client.Objects.Contains(Gate), "the portal");
        }

        /// <summary>
        /// Teleports the character, and waits until the client has said that it is there.
        /// </summary>
        private async Task TeleportAsync(ScriptedServer server, uint cell = There, Vector3? place = null, ushort instance = 9)
        {
            teleports++;
            await server.SendAsync(TestMessages.PlayerTeleport(teleports), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.PositionUpdate(Character, cell, place ?? new Vector3(70, 60, 0.01f), instance, teleports, teleports), GameMessageGroup.SmartboxQueue);
            await ReceiveAsync(server, GameActionType.LoginComplete);
        }

        private Task UseDoneAsync(ScriptedServer server, WeenieError error = WeenieError.None)
        {
            return SendAsync(server, GameEventType.UseDone, error);
        }

        private Task ErrorAsync(ScriptedServer server, WeenieError error)
        {
            return SendAsync(server, GameEventType.WeenieError, error);
        }

        private Task SendAsync(ScriptedServer server, GameEventType type, WeenieError error)
        {
            return server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, type, writer => writer.Write((uint)error)));
        }

        private static Task SayAsync(ScriptedServer server, string text, ChatMessageType type)
        {
            return server.SendAsync(RecordingSender.Write(new GameMessageServerMessage(text, type)));
        }

        private static async Task<string> ReceiveAsync(ScriptedServer server, GameActionType action)
        {
            return TestWorld.Arguments(await server.ReceiveActionAsync(action).WaitAsync(timeout));
        }

        /// <summary>
        /// Starts a script, and gives it the server's messages as whoever runs a script does.
        /// </summary>
        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "travel.lua");
            File.WriteAllText(path, source);

            var script = new Script(client, path, log.Create("script"));

            _ = Task.Run(async () =>
            {
                await foreach (var message in client.Messages.ReadAllAsync())
                    script.OnMessage(message);
            });

            script.Start();
            return script;
        }

        /// <summary>
        /// What a script printed, without what the engine logs when it starts and ends.
        /// </summary>
        private static string[] Printed(NamedLog log)
        {
            return log.Entries.Where(entry => entry.StartsWith("[script] Information: ") && !entry.Contains(": Script ")).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToArray();
        }
    }
}
