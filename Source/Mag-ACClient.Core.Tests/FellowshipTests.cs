using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// The character's fellowship, against the network tests' scripted server.
    /// The server's answers, and their order, are the ones in the retail captures or in ACE.
    /// </summary>
    [TestClass]
    public class FellowshipTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Bob = 0x50000022;
        private const uint Carol = 0x50000033;
        private const uint Dave = 0x50000043;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private static readonly Fellow self = NewFellow(Character, "First");
        private static readonly Fellow bob = NewFellow(Bob, "Bob the Brave");
        private static readonly Fellow carol = NewFellow(Carol, "Carol");
        private static readonly Fellow dave = NewFellow(Dave, "Dave");

        private string directory;
        private uint stamp = 2;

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
        public async Task AScript_LeadsAFellowship()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(fellowship.current(), #fellowship.members())
                    print(fellowship.quit())
                    print(fellowship.disband())
                    print(fellowship.recruit('Bob*'))
                    print(fellowship.dismiss('Bob*'))
                    print(fellowship.set_open(true))
                    print(fellowship.create('12'))
                    print(fellowship.create('  the  good fellows2'))
                    print(fellowship.create('Another'))
                    local now = fellowship.current()
                    print(now.name, now.leader, now.leader_id == character.id(), now.open, now.locked, now.shares_xp, now.size)
                    print(fellowship.recruit('Crier'))
                    print(fellowship.recruit(world.find('Crier')))
                    print(fellowship.recruit(character.id()))
                    print(fellowship.recruit('Bob*'))
                    print(fellowship.recruit('Bob*'))
                    print(fellowship.recruit('Carol'))
                    print(fellowship.recruit('Carol'))
                    print(fellowship.recruit('Carol'))
                    print(fellowship.recruit('Carol', { timeout = 0.3 }))
                    print(fellowship.set_open(true))
                    print(fellowship.set_open(true))
                    print(fellowship.set_open(false))
                    print(fellowship.watch(true))
                    print(fellowship.watch(true))
                    for _, one in ipairs(fellowship.members()) do
                        print(one.id, one.name, one.level, one.health, one.max_health, one.stamina, one.max_stamina, one.mana, one.max_mana, one.leader, one.distance)
                    end
                    print(fellowship.watch(false))
                    print(fellowship.dismiss('Nobody'))
                    print(fellowship.dismiss(character.id()))
                    print(fellowship.dismiss(0x50000099))
                    print(fellowship.dismiss('bob*'))
                    print(fellowship.disband())
                    print(fellowship.current())
                    print(pcall(fellowship.set_open, 1))");

                // The name in the form of a character's, and experience shared, as the character's options have it.
                Assert.AreEqual("1000" + Convert.ToHexString("The good fellows"u8) + "0000" + "01000000", await ReceiveAsync(server, GameActionType.FellowshipCreate));
                await UpdateAsync(server, Character, false, self);
                await SendAsync(server, GameEventType.FellowshipFellowUpdateDone);

                Assert.AreEqual("22000050", await ReceiveAsync(server, GameActionType.FellowshipRecruit));
                await FellowAsync(server, bob, FellowUpdateType.Full);

                // Three ways to say no: only a line, a line that ends otherwise, and an error. Then no answer at all.
                Assert.AreEqual("33000050", await ReceiveAsync(server, GameActionType.FellowshipRecruit));
                await SayAsync(server, "Bob the Brave is busy.");
                await SayAsync(server, "Carol tells you nothing");
                await SayAsync(server, "Carol is already a member of a Fellowship.");
                await ReceiveAsync(server, GameActionType.FellowshipRecruit);
                await SayAsync(server, "Carol is busy.");
                await ReceiveAsync(server, GameActionType.FellowshipRecruit);
                await ErrorAsync(server, WeenieError.YoureTooBusy);
                await ErrorAsync(server, WeenieError.FellowshipDeclined);
                await ReceiveAsync(server, GameActionType.FellowshipRecruit);

                Assert.AreEqual("01000000", await ReceiveAsync(server, GameActionType.FellowshipChangeOpenness));
                await SendAsync(server, GameEventType.WeenieErrorWithString, writer =>
                {
                    writer.Write((uint)WeenieErrorWithString._IsNowOpenFellowship);
                    writer.WriteString16L("The good fellows");
                });
                await UpdateAsync(server, Character, true, self, bob);
                Assert.AreEqual("00000000", await ReceiveAsync(server, GameActionType.FellowshipChangeOpenness));
                await ErrorAsync(server, WeenieError.FellowshipIsLocked);

                Assert.AreEqual("01000000", await ReceiveAsync(server, GameActionType.FellowshipUpdateRequest));
                await UpdateAsync(server, Character, true, bob with { Health = 7 }, self);
                Assert.AreEqual("00000000", await ReceiveAsync(server, GameActionType.FellowshipUpdateRequest));

                Assert.AreEqual("22000050", await ReceiveAsync(server, GameActionType.FellowshipDismiss));
                await GoneAsync(server, GameEventType.FellowshipDismiss, Bob);

                Assert.AreEqual("01000000", await ReceiveAsync(server, GameActionType.FellowshipQuit));
                await SendAsync(server, GameEventType.FellowshipDisband);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "nil\t0",
                    "false\tYou are not in a fellowship",
                    "false\tYou are not in a fellowship",
                    "false\tYou are not in a fellowship",
                    "false\tnobody in the fellowship is called 'Bob*'",
                    "false\tYou are not in a fellowship",
                    "false\tA fellowship needs a name",
                    "true",
                    "false\tYou are already a member of the The good fellows Fellowship",
                    "The good fellows\tFirst\ttrue\tfalse\tfalse\ttrue\t1",
                    "false\tno player nearby is called 'Crier'",
                    "false\tCrier isn't a player",
                    "false\tYou can't recruit yourself",
                    "true",
                    "false\tBob the Brave is already in your fellowship",
                    "false\tCarol is already a member of a Fellowship.",
                    "false\tCarol is busy.",
                    "false\tFellowshipDeclined",
                    "false\ttimed out",
                    "true",
                    "true",
                    "false\tFellowshipIsLocked",
                    "true",
                    "true",
                    "1342177314\tBob the Brave\t30\t7\t100\t60\t70\t80\t90\tfalse\t1",
                    "1342177281\tFirst\t30\t50\t100\t60\t70\t80\t90\ttrue\t0",
                    "true",
                    "false\tnobody in the fellowship is called 'Nobody'",
                    "false\tYou can't dismiss yourself",
                    "false\tThat person is not in the fellowship.",
                    "true",
                    "true",
                    "nil",
                    "false\tbad argument #1 to 'fellowship.set_open' (true or false expected, got number)",
                }, printed, string.Join("\n", printed));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_HearsWhoComesAndGoes()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    on('confirmation', function(q) if q.kind == 'Fellowship' then return q.text == 'Bob the Brave' end end)
                    on('fellowship', function(e)
                        print(e.kind, e.fellowship, e.player, e.player_id)
                        if e.kind == 'disbanded' then logout() end
                    end)
                    print('ready')");
                await WorldScript.WaitForAsync(() => log.Has("[script] Information: ready"), "the script to be listening");

                await server.SendAsync(TestMessages.ConfirmationRequest(Character, stamp++, ConfirmationType.Fellowship, 5, "Bob the Brave"));
                Assert.AreEqual("04000000" + "05000000" + "01000000", await ReceiveAsync(server, GameActionType.ConfirmationResponse));

                // Vitals and a full update that changes nothing about who is in it aren't told.
                await UpdateAsync(server, Bob, false, bob, self);
                await FellowAsync(server, carol, FellowUpdateType.Full);
                await FellowAsync(server, carol with { Health = 1 }, FellowUpdateType.Vitals);
                await FellowAsync(server, dave, FellowUpdateType.Full);
                await UpdateAsync(server, Bob, false, bob, self, carol, dave);
                await GoneAsync(server, GameEventType.FellowshipDismiss, Dave);
                await UpdateAsync(server, Carol, false, bob, self, carol);
                await GoneAsync(server, GameEventType.FellowshipQuit, Bob);
                await GoneAsync(server, GameEventType.FellowshipQuit, Bob);
                await GoneAsync(server, GameEventType.FellowshipQuit, Character);
                await SendAsync(server, GameEventType.FellowshipDisband);

                await UpdateAsync(server, Carol, false, carol, self);
                await GoneAsync(server, GameEventType.FellowshipDismiss, Character);
                await UpdateAsync(server, Carol, false, carol, self);

                // Members who come and go without a word but the full update.
                await UpdateAsync(server, Carol, false, carol, self, dave);
                await FellowAsync(server, dave, FellowUpdateType.Full);
                await UpdateAsync(server, Carol, false, carol, self);
                await GoneAsync(server, GameEventType.FellowshipQuit, Dave);
                await SendAsync(server, GameEventType.FellowshipDisband);

                await script.Completion.WaitAsync(timeout);

                var printed = Printed(log).Where(line => line.Contains("The good fellows")).ToArray();
                CollectionAssert.AreEqual(new[]
                {
                    "joined\tThe good fellows\tBob the Brave\t1342177314",
                    "added\tThe good fellows\tCarol\t1342177331",
                    "added\tThe good fellows\tDave\t1342177347",
                    "dismissed\tThe good fellows\tDave\t1342177347",
                    "leader\tThe good fellows\tCarol\t1342177331",
                    "left\tThe good fellows\tBob the Brave\t1342177314",
                    "left\tThe good fellows\tFirst\t1342177281",
                    "joined\tThe good fellows\tCarol\t1342177331",
                    "dismissed\tThe good fellows\tFirst\t1342177281",
                    "joined\tThe good fellows\tCarol\t1342177331",
                    "added\tThe good fellows\tDave\t1342177347",
                    "left\tThe good fellows\tDave\t1342177347",
                    "disbanded\tThe good fellows\tCarol\t1342177331",
                }, printed, string.Join("\n", printed));
                Assert.IsNull(client.Fellowship.Current);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ALeaderWhoQuits_PassesTheLeadershipFirst()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                // By the last digit of their IDs: 1, 2, 3 and 3. Of two in one bucket it is the one named last.
                Assert.AreEqual(Bob, Fellowship.ChooseNextLeader(Update(Character, false, carol, self, bob, dave)));
                Assert.AreEqual(Dave, Fellowship.ChooseNextLeader(Update(Character, false, carol, dave, self)));
                Assert.AreEqual(Carol, Fellowship.ChooseNextLeader(Update(Character, false, dave, carol, self)));
                Assert.IsNull(Fellowship.ChooseNextLeader(Update(Character, false, self)));

                await UpdateAsync(server, Character, false, self, bob, carol);
                await WorldScript.WaitForAsync(() => client.Fellowship.Current != null, "the fellowship");

                var quitting = client.Fellowship.QuitAsync();
                Assert.AreEqual("22000050", await ReceiveAsync(server, GameActionType.FellowshipAssignNewLeader));
                Assert.AreEqual("00000000", await ReceiveAsync(server, GameActionType.FellowshipQuit));
                await UpdateAsync(server, Bob, false, self, bob, carol);
                await GoneAsync(server, GameEventType.FellowshipQuit, Character);
                Assert.IsTrue((await quitting.WaitAsync(timeout)).Succeeded);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task WhatOnlyALeaderDoes_IsntAskedForByAMember()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                await UpdateAsync(server, Bob, false, bob, self);
                await WorldScript.WaitForAsync(() => client.Fellowship.Current != null, "the fellowship");

                var notLeader = UseResult.Declined("Only the leader of the fellowship can do that");
                Assert.AreEqual(notLeader, await client.Fellowship.DismissAsync(Bob).WaitAsync(timeout));
                Assert.AreEqual(notLeader, await client.Fellowship.SetLeaderAsync(Bob).WaitAsync(timeout));
                Assert.AreEqual(notLeader, await client.Fellowship.SetOpenAsync(true).WaitAsync(timeout));
                Assert.AreEqual(notLeader, await client.Fellowship.DisbandAsync().WaitAsync(timeout));
                Assert.AreEqual(UseResult.Declined("Only the leader can recruit into a closed fellowship"), await client.Fellowship.RecruitAsync(Carol).WaitAsync(timeout));

                // Any member recruits into an open one, and the wait ends when the character is put out meanwhile.
                await UpdateAsync(server, Bob, true, bob, self);
                await WorldScript.WaitForAsync(() => client.Fellowship.Current?.IsOpen == true, "the fellowship to be open");
                var recruiting = client.Fellowship.RecruitAsync(Carol);
                await ReceiveAsync(server, GameActionType.FellowshipRecruit);
                await GoneAsync(server, GameEventType.FellowshipDismiss, Character);
                Assert.AreEqual(UseResult.Refused("You are no longer in a fellowship"), await recruiting.WaitAsync(timeout));

                // As the leader: the new one is known by the update that names them.
                await UpdateAsync(server, Character, false, bob, self);
                await WorldScript.WaitForAsync(() => client.Fellowship.Current != null, "the fellowship");
                Assert.AreEqual(UseResult.Declined("You already lead the fellowship"), await client.Fellowship.SetLeaderAsync(Character).WaitAsync(timeout));
                var passing = client.Fellowship.SetLeaderAsync(Bob);
                Assert.AreEqual("22000050", await ReceiveAsync(server, GameActionType.FellowshipAssignNewLeader));
                await UpdateAsync(server, Bob, false, bob, self);
                Assert.IsTrue((await passing.WaitAsync(timeout)).Succeeded);

                // Nine are the most.
                var nine = Enumerable.Range(0, 8).Select(i => NewFellow(0x50000100 + (uint)i, "Fellow " + i)).Append(self).ToArray();
                await UpdateAsync(server, Character, false, nine);
                await WorldScript.WaitForAsync(() => client.Fellowship.Current?.Fellows.Count == 9, "the nine");
                Assert.AreEqual(UseResult.Declined("The fellowship is full"), await client.Fellowship.RecruitAsync(Carol).WaitAsync(timeout));

                // A stay in the world that is over takes its fellowship with it.
                client.Fellowship.Reset();
                Assert.IsNull(client.Fellowship.Current);

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// Enters the world with three players and a crier nearby.
        /// </summary>
        private static async Task EnterAsync(ScriptedServer server, GameClient client)
        {
            await TestWorld.EnterAsync(server, client);

            await server.SendAsync(Around(Bob, "Bob the Brave", ObjectDescriptionFlag.Player | ObjectDescriptionFlag.Stuck), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(Around(Carol, "Carol", ObjectDescriptionFlag.Player | ObjectDescriptionFlag.Stuck), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(Around(0x70000061, "Crier", ObjectDescriptionFlag.Stuck), GameMessageGroup.SmartboxQueue);
            await WorldScript.WaitForAsync(() => client.Objects.Contains(0x70000061), "who is around");
        }

        private static byte[] Around(uint id, string name, ObjectDescriptionFlag flags)
        {
            return RecordingSender.Write(TestWorld.Describe(id, name, new Vector3(2, 1, 1), flags, instance: 1));
        }

        private static Fellow NewFellow(uint id, string name)
        {
            return new Fellow(id, 0, 0, Level: 30, MaxHealth: 100, MaxStamina: 70, MaxMana: 90, Health: 50, Stamina: 60, Mana: 80, ShareLoot: 0x10, name);
        }

        private static GameEventFellowshipFullUpdate Update(uint leader, bool isOpen, params Fellow[] fellows)
        {
            return new GameEventFellowshipFullUpdate(fellows, "The good fellows", leader, true, true, isOpen, false, [], []);
        }

        private Task UpdateAsync(ScriptedServer server, uint leader, bool isOpen, params Fellow[] fellows)
        {
            return server.SendAsync(RecordingSender.WriteEvent(Character, stamp++, Update(leader, isOpen, fellows)));
        }

        private Task FellowAsync(ScriptedServer server, Fellow fellow, FellowUpdateType type)
        {
            return server.SendAsync(RecordingSender.WriteEvent(Character, stamp++, new GameEventFellowshipUpdateFellow(fellow, type)));
        }

        private Task GoneAsync(ScriptedServer server, GameEventType type, uint player)
        {
            return SendAsync(server, type, writer => writer.Write(player));
        }

        private Task ErrorAsync(ScriptedServer server, WeenieError error)
        {
            return SendAsync(server, GameEventType.WeenieError, writer => writer.Write((uint)error));
        }

        private static Task SayAsync(ScriptedServer server, string text)
        {
            return server.SendAsync(RecordingSender.Write(new GameMessageServerMessage(text, ChatMessageType.Broadcast)));
        }

        /// <summary>
        /// Sends one of the character's events, the next in order.
        /// </summary>
        private Task SendAsync(ScriptedServer server, GameEventType type, Action<BinaryWriter> write = null)
        {
            return server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, type, write));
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
            var path = Path.Combine(directory, "fellowship.lua");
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
            return log.Entries.Where(entry => !entry.Contains(": Script ")).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToArray();
        }
    }
}
