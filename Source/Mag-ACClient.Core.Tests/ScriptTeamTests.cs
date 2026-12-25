using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// What the scripts of one program share.
    /// </summary>
    [TestClass]
    public class ScriptTeamTests
    {
        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private readonly ScriptTeam team = new ScriptTeam();
        private readonly NamedLog log = new NamedLog();

        private string directory;

        [TestInitialize]
        public void MakeADirectory()
        {
            directory = Path.Combine(Path.GetTempPath(), "Mag-ACClient.Core.Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
        }

        [TestCleanup]
        public void RemoveTheDirectory()
        {
            Directory.Delete(directory, true);
        }

        [TestMethod]
        public async Task TwoScripts_ShareValues_AndSendEachOtherMessages()
        {
            using (var firstServer = new ScriptedServer())
            using (var secondServer = new ScriptedServer())
            {
                var first = await EnterAsync(firstServer, WorldScript.First);
                var second = await EnterAsync(secondServer, WorldScript.Second);

                var mule = Start(second, "mule", @"
                    on('team', function(note)
                        print(note.from, note.from_id, note.script, note.to_all, type(note.message) == 'table' and note.message.item or note.message)
                        if note.message == 'done' then
                            print(team.get('target').name, team.get('target').id, team.get('nothing', 'none'))
                            print(team.add('kills', 2), team.add('kills'))
                            team.tell(note.from, { item = 'Pyreal', amount = 100 })
                            logout()
                        end
                    end)
                    print('ready')");

                await PrintedAsync("mule", "ready");

                var hunter = Start(first, "hunter", @"
                    print(team.say('anyone?'))
                    print(team.tell('second', 'you?'))
                    print(team.tell('Third', 'you?'))
                    for i, member in ipairs(team.members()) do
                        print(i, member.name, member.id, member.script, member.me, member.level, member.health, member.max_health, member.position ~= nil)
                    end

                    local target = { id = 5, name = 'Drudge' }
                    team.set('target', target)
                    target.name = 'changed since'
                    team.set('nothing', 1)
                    team.set('nothing', nil)
                    team.tell('+Second', 'done')
                    local note = wait_for('team', 10)
                    print(note.from, note.message.amount, note.to_all, team.get('kills'))
                    print(pcall(team.add, 'target', 1))
                    print(pcall(team.say))");

                await Task.WhenAll(hunter.Completion, mule.Completion).WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, hunter.Status, hunter.Error);
                Assert.AreEqual(ScriptStatus.Finished, mule.Status, mule.Error);

                CollectionAssert.AreEqual(new[]
                {
                    "ready",
                    "First\t1342177281\thunter.lua\ttrue\tanyone?",
                    "First\t1342177281\thunter.lua\tfalse\tyou?",
                    "First\t1342177281\thunter.lua\tfalse\tdone",
                    "Drudge\t5\tnone",
                    "2\t3",
                }, Printed("mule"));

                var printed = Printed("hunter");
                CollectionAssert.AreEqual(new[]
                {
                    "1",
                    "true",
                    "false\tno script runs here for a character called 'Third'",
                    Member(1, "First", WorldScript.First, "hunter.lua", true, first),
                    Member(2, "Second", WorldScript.Second, "mule.lua", false, second),
                    "Second\t100\tfalse\t3",
                }, printed.Take(6).ToArray());
                StringAssert.EndsWith(printed[6], "'target' isn't a number that can be added to");
                StringAssert.EndsWith(printed[7], "(a message: text, a number, true, false or a table expected, got nothing)");

                await first.DisposeAsync();
                await second.DisposeAsync();
            }
        }

        /// <summary>
        /// A message that comes while the script does something else is there when it listens, in the order they came.
        /// </summary>
        [TestMethod]
        public async Task AMessage_WaitsUntilTheScriptListens()
        {
            using (var firstServer = new ScriptedServer())
            using (var secondServer = new ScriptedServer())
            {
                var first = await EnterAsync(firstServer, WorldScript.First);
                var second = await EnterAsync(secondServer, WorldScript.Second);

                var busy = Start(first, "busy", @"
                    print('busy')
                    while not team.get('all sent') do sleep(0.01) end
                    -- A timer has its turn after the messages that came before it, and by then those are waiting.
                    local in_order = false
                    local stop = every(0.01, function() in_order = true end)
                    while not in_order do sleep(0.01) end
                    stop()
                    print(wait_for('team', 5).message, wait_for('team', 5).message)
                    team.set('has room', true)
                    print('one at a time')
                    on('team', function(note)
                        print(note.message)
                        if note.message == 'last' then logout() end
                    end)");
                await PrintedAsync("busy", "busy");

                // The first are more than are kept.
                var hasty = Start(second, "hasty", @"
                    for i = 1, 50 do team.say('too many') end
                    for i = 1, 100 do team.say(i) end
                    team.set('all sent', true)
                    while not team.get('has room') do sleep(0.01) end
                    print(team.say('last'))");

                await Task.WhenAll(busy.Completion, hasty.Completion).WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, busy.Status, busy.Error);
                CollectionAssert.AreEqual(new[] { "1" }, Printed("hasty"));

                var expected = new[] { "busy", "1\t2", "one at a time" }.Concat(Enumerable.Range(3, 98).Select(number => number.ToString())).Append("last").ToArray();
                Assert.AreEqual(string.Join("\n", expected), string.Join("\n", Printed("busy")));

                // An answer that comes at once, a hundred times over.
                var echo = Start(first, "echo", "on('team', function(note) if note.message == 'end' then logout() end team.tell(note.from, note.message) end)\nprint('ready')");
                await PrintedAsync("echo", "ready");
                var asker = Start(second, "asker", @"
                    local answers = 0
                    for i = 1, 100 do
                        team.tell('First', i)
                        local note = wait_for('team', 5)
                        if note and note.message == i then answers = answers + 1 end
                    end
                    print(answers)
                    team.tell('First', 'end')");
                await Task.WhenAll(echo.Completion, asker.Completion).WaitAsync(timeout);
                CollectionAssert.AreEqual(new[] { "100" }, Printed("asker"));

                await first.DisposeAsync();
                await second.DisposeAsync();
            }
        }

        /// <summary>
        /// A claim is one script's until it gives it up or ends, whatever number of them ask at the same moment.
        /// </summary>
        [TestMethod]
        public async Task AClaim_IsOneScripts_UntilThatScriptIsOver()
        {
            using (var firstServer = new ScriptedServer())
            using (var secondServer = new ScriptedServer())
            {
                var first = await EnterAsync(firstServer, WorldScript.First);
                var second = await EnterAsync(secondServer, WorldScript.Second);

                var holder = Start(first, "holder", @"
                    print(team.claim('north'), team.claim('north'))
                    print(team.claim({ id = 1879048193, name = 'Drudge' }))
                    on('team', function() print(team.release('north'), team.release('north')) team.say('released') end)");
                await PrintedAsync("holder", "true");

                var other = Start(second, "other", @"
                    print(team.claim('north'))
                    print(team.claim(1879048193))
                    print(team.release('north'))
                    on('team', function() print(team.claim('north')) end)
                    team.say('please')");
                await PrintedAsync("other", "true");

                CollectionAssert.AreEqual(new[] { "true\ttrue", "true", "true\tfalse" }, Printed("holder"));
                CollectionAssert.AreEqual(new[] { "false\tFirst", "false\tFirst", "false", "true" }, Printed("other"));

                await holder.DisposeAsync();

                // Both ask for a hundred at once. Each goes to one of them.
                const string Race = @"
                    local got = 0
                    for i = 1, 100 do if team.claim('spot ' .. i) then got = got + 1 end end
                    team.add('got', got)
                    print('done')
                    on('chat', function() end)";

                await other.DisposeAsync();
                var one = Start(first, "one", "print(team.claim(1879048193))\n" + Race);
                var two = Start(second, "two", Race);
                await PrintedAsync("one", "done");
                await PrintedAsync("two", "done");
                Assert.AreEqual("true", Printed("one")[0], "The claim of a script that is over is free again.");
                Assert.AreEqual(100, team.Get(one, "got").Value.GetDouble());

                await one.DisposeAsync();
                await two.DisposeAsync();
                await first.DisposeAsync();
                await second.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ScriptsOnDifferentServers_ShareNothing()
        {
            using (var firstServer = new ScriptedServer())
            using (var secondServer = new ScriptedServer())
            {
                var first = await EnterAsync(firstServer, WorldScript.First);
                var second = await EnterAsync(secondServer, WorldScript.Second);
                await secondServer.SendAsync(TestMessages.ServerName("Elsewhere", 1, 100));
                await WorldScript.WaitForAsync(() => second.Session.Server?.Name == "Elsewhere", "the server's name");

                var here = Start(first, "here", "on('team', print)\nteam.set('x', 1)\nprint(team.claim('x'))");
                await PrintedAsync("here", "true");

                var there = Start(second, "there", "print(#team.members(), team.say('hello'), team.get('x'), team.claim('x'))");
                await there.Completion.WaitAsync(timeout);
                CollectionAssert.AreEqual(new[] { "1\t0\tnil\ttrue" }, Printed("there"));

                await here.DisposeAsync();
                await first.DisposeAsync();
                await second.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task TheSampleScript_FindsItsTeam()
        {
            using (var firstServer = new ScriptedServer())
            using (var secondServer = new ScriptedServer())
            {
                var first = await EnterAsync(firstServer, WorldScript.First);
                var second = await EnterAsync(secondServer, WorldScript.Second);
                var sample = File.ReadAllText(RepoScripts.Find("testing/team.lua"));

                var one = Start(first, "one", sample);
                await PrintedAsync("one", "Characters so far: 1");
                var two = Start(second, "two", sample);
                await PrintedAsync("one", "Second: I take the east spot");
                await PrintedAsync("two", "First: I am at ");

                CollectionAssert.IsSubsetOf(new[] { "My spot: north", "My spot: east", "Characters so far: 2" }, Printed("one").Concat(Printed("two")).ToArray());
                Assert.AreEqual(ScriptStatus.Running, one.Status, one.Error);
                Assert.AreEqual(ScriptStatus.Running, two.Status, two.Error);

                await one.DisposeAsync();
                await two.DisposeAsync();
                await first.DisposeAsync();
                await second.DisposeAsync();
            }
        }

        private static string Member(int index, string name, uint id, string script, bool isMe, GameClient client)
        {
            string OrNil(object value) => value?.ToString() ?? "nil";

            return string.Join("\t", index, name, id, script, isMe ? "true" : "false", OrNil(client.Character.GetInt(ACE.Entity.Enum.Properties.PropertyInt.Level)),
                OrNil(client.Character.Health?.Current), OrNil(client.MaximumVitals.Health), "true");
        }

        private static async Task<GameClient> EnterAsync(ScriptedServer server, uint characterId)
        {
            var client = TestWorld.NewClient(server);
            var entering = client.LogInAsync();
            await WorldScript.ServeLoginAsync(server);
            await entering.WaitAsync(timeout);

            var entered = client.EnterWorldAsync(characterId);
            await WorldScript.ServeWorldEntryAsync(server);
            await entered.WaitAsync(timeout);
            return client;
        }

        private Script Start(GameClient client, string name, string source)
        {
            var path = Path.Combine(directory, name + ".lua");
            File.WriteAllText(path, source);

            var script = new Script(client, path, log.Create(name), team: team, savedFolder: Path.Combine(directory, "saved"));
            script.Start();
            return script;
        }

        private string[] Printed(string name)
        {
            var before = $"[{name}] Information: ";

            return log.Entries.Where(entry => entry.StartsWith(before) && !entry.StartsWith(before + "Script ")).Select(entry => entry.Substring(before.Length)).ToArray();
        }

        private Task PrintedAsync(string name, string start)
        {
            return WorldScript.WaitForAsync(() => Printed(name).Any(line => line.StartsWith(start)), $"'{start}' from {name}");
        }
    }
}
