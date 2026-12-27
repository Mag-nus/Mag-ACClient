using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum.Properties;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Scripts that begin at the character list, and have one character after another enter the world, against the scripted server.
    /// </summary>
    [TestClass]
    public class AccountScriptTests
    {
        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private string directory;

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
        public async Task AScript_GoesThroughTheAccountsCharacters()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await LogInAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    print(account.name(), server.name(), server.players(), server.max_players())
                    print(account.character(), character.name(), world.nearest('npc'))
                    on('login', function(who) print('in', who.name, who.id) end)
                    on('logout', function(who) print('out', who.name, who.id) end)
                    for _, one in ipairs(account.characters()) do
                        print(one.place, one.name, account.log_in(one))
                        print(account.character().name, character.name(), account.log_in(one.name))
                        chat.say('I am ' .. one.name)
                        saved.set('last', one.name)
                        print(account.log_out())
                        print(account.character(), account.log_out())
                    end
                    logout()");

                // The retail client lists the characters by name: +Second, then First. In the world the scripted server calls each of them Tester.
                foreach (var expected in new[] { WorldScript.Second, WorldScript.First })
                {
                    Assert.AreEqual(expected, await WorldScript.ServeWorldEntryAsync(server));
                    await server.ReceiveActionAsync(GameActionType.Talk).WaitAsync(timeout);
                    await WorldScript.WaitForAsync(() => Printed(log).Any(line => line.StartsWith("in\t", StringComparison.Ordinal) && line.EndsWith($"\t{expected}", StringComparison.Ordinal)),
                        "the script to hear of the login");
                    Assert.AreEqual(expected, await WorldScript.ServeLogoutAsync(server));
                }

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                Assert.IsTrue(script.IsForAccount && script.HasLoggedOut);

                var printed = Printed(log);

                CollectionAssert.AreEqual(new[]
                {
                    "testaccount\tTesting\t3\t100",
                    "nil\tnil\tnil\tno character is in the world",
                    "0\tSecond\ttrue",
                    "Second\tTester\ttrue",
                    "true",
                    "nil\ttrue",
                    "1\tFirst\ttrue",
                    "First\tTester\ttrue",
                    "true",
                    "nil\ttrue",
                }, printed.Where(line => !line.StartsWith("in\t", StringComparison.Ordinal) && !line.StartsWith("out\t", StringComparison.Ordinal)).ToArray(), string.Join("\n", log.Entries));

                // The last to leave may be too late to be told: the script ends there.
                CollectionAssert.AreEqual(new[] { $"in\tSecond\t{WorldScript.Second}", $"out\tSecond\t{WorldScript.Second}", $"in\tFirst\t{WorldScript.First}" },
                    printed.Where(line => line.StartsWith("in\t", StringComparison.Ordinal) || line.StartsWith("out\t", StringComparison.Ordinal)).Take(3).ToArray());

                // What it saved is the account's.
                StringAssert.Contains(File.ReadAllText(Directory.GetFiles(Path.Combine(directory, "saved"), "account testaccount.json", SearchOption.AllDirectories).Single()), "First");

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// What the script waits for in the world ends when its character leaves, and the script goes on.
        /// </summary>
        [TestMethod]
        public async Task ANewCharacter_TakesTheOthersPlace_AndWhatThatOneDidIsOver()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await LogInAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    local stop = on('login', function(who)
                        if who.name == 'First' then print('asked', appraise(character.id())) end
                    end)
                    account.log_in('first')
                    sleep(0.2)
                    print(account.log_in('+Second'))
                    stop()
                    print(account.character().name)
                    print(account.log_in('Third'))
                    print(account.log_in(12345))
                    print(account.character().name)");

                Assert.AreEqual(WorldScript.First, await WorldScript.ServeWorldEntryAsync(server));
                Assert.AreEqual(WorldScript.First, await WorldScript.ServeLogoutAsync(server));
                Assert.AreEqual(WorldScript.Second, await WorldScript.ServeWorldEntryAsync(server));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                Assert.IsFalse(script.HasLoggedOut);

                CollectionAssert.AreEqual(new[]
                {
                    "asked\tnil\tno character is in the world",
                    "true",
                    "Second",
                    "false\tthe account has no character named 'Third'",
                    "false\tthe account has no such character",
                    "Second",
                }, Printed(log), string.Join("\n", log.Entries));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ACharacterThatIsStillInTheWorld_IsAskedForAgain()
        {
            const uint CharacterInWorld = 0x0D;
            const uint NotOwned = 0x0F;

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await LogInAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    print(account.log_in('First', { timeout = 2 }) == false)
                    print(account.log_in('First') == false)
                    print(account.log_in('First'))");

                // Once with no time for another try, once for a reason that doesn't pass, and then once that does.
                foreach (var error in new[] { CharacterInWorld, NotOwned, CharacterInWorld })
                {
                    await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterEnterWorldRequest).WaitAsync(timeout);
                    await server.SendAsync(TestMessages.CharacterError(error));
                }

                Assert.AreEqual(WorldScript.First, await WorldScript.ServeWorldEntryAsync(server));
                await script.Completion.WaitAsync(timeout);

                CollectionAssert.AreEqual(new[] { "true", "true", "true" }, Printed(log).Where(line => line == "true").ToArray(), string.Join("\n", log.Entries));
                Assert.AreEqual(1, log.Entries.Count(entry => entry.Contains("First can't enter the world yet: ")), string.Join("\n", log.Entries));

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// The server may see a character out by itself, as when an admin boots it.
        /// </summary>
        [TestMethod]
        public async Task ACharacterThatTheServerTakesOut_IsHeardOf()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await LogInAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    account.log_in('First')
                    local stop
                    stop = on('logout', function(who)
                        print(who.name, account.character(), chat.say('hello'))
                        stop()
                    end)
                    print('ready')");

                await WorldScript.ServeWorldEntryAsync(server);
                await WorldScript.WaitForAsync(() => log.Has("[script] Information: ready"), "the script to wait");
                await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterLogOff));
                await server.SendAsync(TestMessages.CharacterList(ScriptedServer.Account, 11, WorldScript.Characters));

                await script.Completion.WaitAsync(timeout);
                CollectionAssert.AreEqual(new[] { "ready", "First\tnil\tnil\tno character is in the world" }, Printed(log), string.Join("\n", log.Entries));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ACharactersScript_CantChangeTheCharacter()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    print(account.log_in('First'))
                    print(account.log_out())
                    print(account.character().name, #account.characters())");

                await script.Completion.WaitAsync(timeout);
                Assert.IsFalse(script.IsForAccount);

                const string Why = "false\tthe script was started for the character that is in the world, not at the character list";
                CollectionAssert.AreEqual(new[] { Why, Why, "First\t1" }, Printed(log), string.Join("\n", log.Entries));

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// The repo's sample, over the account's two characters. The first can't enter the world.
        /// </summary>
        [TestMethod]
        public async Task ListCharacters_WritesDownWhatEachCarries()
        {
            const uint NotOwned = 0x0F;

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await LogInAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, File.ReadAllText(RepoScripts.Find("testing/list-characters.lua")).Replace("local SETTLE = 3", "local SETTLE = 0.3"));

                await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterEnterWorldRequest).WaitAsync(timeout);
                await server.SendAsync(TestMessages.CharacterError(NotOwned));

                await WorldScript.ServeWorldEntryAsync(server);
                await server.SendAsync(RecordingSender.Write(new GameMessagePrivateUpdatePropertyInt(1, PropertyInt.Level, 12)));
                await server.SendAsync(TestMessages.ItemCreate(0x80000060, "Sword", WorldScript.First), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(0x80000061, "Arrow", WorldScript.First, stackSize: 40, maxStackSize: 250), GameMessageGroup.SmartboxQueue);
                await WorldScript.ServeLogoutAsync(server);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                Assert.IsTrue(log.Entries.Any(entry => entry.StartsWith("[script] Warning: Second can't be logged in: ", StringComparison.Ordinal)), string.Join("\n", log.Entries));
                CollectionAssert.AreEqual(new[] { "First: 2 things, in files/characters/First.txt", "Wrote down 1 characters" }, Printed(log), string.Join("\n", log.Entries));

                Assert.AreEqual("First, level 12\nArrow x40\nSword\n", File.ReadAllText(Path.Combine(directory, "files", "characters", "First.txt")));

                await client.DisposeAsync();
            }
        }

        private static async Task LogInAsync(ScriptedServer server, GameClient client)
        {
            var loggingIn = client.LogInAsync();
            await WorldScript.ServeLoginAsync(server);
            await server.SendAsync(TestMessages.ServerName("Testing", 3, 100));
            await loggingIn.WaitAsync(timeout);
        }

        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "account.lua");
            File.WriteAllText(path, source);

            var script = new Script(client, path, log.Create("script"), savedFolder: Path.Combine(directory, "saved"), filesFolder: Path.Combine(directory, "files"));
            script.Start();
            return script;
        }

        private static string[] Printed(NamedLog log)
        {
            const string Prefix = "[script] Information: ";

            return log.Entries.Where(entry => entry.StartsWith(Prefix, StringComparison.Ordinal) && !entry.Contains("Script account.lua") && !entry.Contains("can't enter the world yet"))
                .Select(entry => entry.Substring(Prefix.Length)).ToArray();
        }
    }
}
