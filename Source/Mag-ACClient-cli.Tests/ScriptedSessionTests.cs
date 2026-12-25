using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Cli.Tests
{
    /// <summary>
    /// Sessions that run a script, over real sockets against the network tests' scripted server.
    /// </summary>
    [TestClass]
    public class ScriptedSessionTests
    {
        private static readonly TimeSpan timeout = WorldScript.Timeout;

        private string directory;

        [TestInitialize]
        public void MakeADirectory()
        {
            directory = Path.Combine(Path.GetTempPath(), "Mag-ACClient-cli.Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
        }

        [TestCleanup]
        public void RemoveTheDirectory()
        {
            Directory.Delete(directory, true);
        }

        [TestMethod]
        public async Task ASessionsScript_StartsInTheWorld_AndAgainAfterADrop()
        {
            using (var first = new ScriptedServer())
            using (var again = new ScriptedServer())
            {
                var servers = new Queue<ScriptedServer>(new[] { first, again });
                var settings = new SessionSettings { Account = "one", CharacterIndex = 1, Script = Write("hello.lua", "chat.say('hi')\nprint('said it')\nwhile true do sleep(60) end") };

                var log = new NamedLog();
                var runner = new SessionRunner(settings, _ => ServerScript.Options(servers.Dequeue()), new LoginGate(TimeSpan.Zero, firstRetryWait: TimeSpan.Zero), log.Create("one"),
                    scriptLogger: log.Create("one/script"));

                var running = runner.RunAsync();

                await WorldScript.ServeEntryAsync(first);
                await first.ReceiveActionAsync(GameActionType.Talk).WaitAsync(timeout);
                await WorldScript.WaitForAsync(() => log.Has("[one/script] Information: said it"), "the script to print");
                Assert.AreEqual(ScriptStatus.Running, runner.Script.Status);

                // The server drops it: the script stops with the connection, and starts from its top once the character is back.
                await first.DisconnectAsync();

                await WorldScript.ServeEntryAsync(again);
                await again.ReceiveActionAsync(GameActionType.Talk).WaitAsync(timeout);
                await WorldScript.WaitForAsync(() => log.Entries.Count(entry => entry == "[one/script] Information: Script hello.lua started") == 2, "the script to start again");
                Assert.IsTrue(log.Has("[one/script] Information: Script hello.lua stopped"));

                runner.LogOut();
                await WorldScript.ServeLogoutAsync(again);
                Assert.AreEqual(SessionStatus.LoggedOut, await running.WaitAsync(timeout));
                Assert.AreEqual(ScriptStatus.Stopped, runner.Script.Status);
            }
        }

        [TestMethod]
        public async Task AScriptThatLogsOut_EndsItsSession()
        {
            using (var server = new ScriptedServer())
            {
                var settings = new SessionSettings { Account = "one", CharacterIndex = 1, Script = Write("leave.lua", "sleep(0.05)\nlogout()") };

                var log = new NamedLog();
                var runner = new SessionRunner(settings, _ => ServerScript.Options(server), new LoginGate(TimeSpan.Zero), log.Create("one"));
                var running = runner.RunAsync();

                await WorldScript.ServeEntryAsync(server);
                await WorldScript.ServeLogoutAsync(server);

                // It isn't a drop: the session doesn't log in again.
                Assert.AreEqual(SessionStatus.LoggedOut, await running.WaitAsync(timeout));
                Assert.IsTrue(log.Has("[one] Information: Its script logged the character out"), string.Join("\n", log.Entries));
                Assert.IsTrue(log.Has("[one] Information: Back at character selection, 2 characters: 0 +Second (50000002), 1 First (50000001)"),
                    string.Join("\n", log.Entries));
                Assert.AreEqual(ScriptStatus.Finished, runner.Script.Status);
            }
        }

        /// <summary>
        /// A session without a character: its script begins at the character list, and the session is over with it.
        /// </summary>
        [TestMethod]
        [DataRow("logout()", ScriptStatus.Finished, "Its script logged the character out")]
        [DataRow("print('done')", ScriptStatus.Finished, "Its script is over, and no character is in the world")]
        [DataRow("error('no arrows left')", ScriptStatus.Failed, "Its script is over, and no character is in the world")]
        public async Task AScriptAtTheCharacterList_GoesThroughTheCharacters_AndEndsItsSession(string end, ScriptStatus expected, string line)
        {
            using (var server = new ScriptedServer())
            {
                var settings = new SessionSettings
                {
                    Account = "one",
                    Script = Write("all.lua", $@"
                        for _, one in ipairs(account.characters()) do
                            account.log_in(one)
                            chat.say('hi')
                            on('chat', function() end)()
                            wait_for('chat', 10)
                            account.log_out()
                        end
                        {end}"),
                };

                var log = new NamedLog();
                var manager = new SessionManager(new[] { settings }, _ => ServerScript.Options(server), TimeSpan.Zero, log.Create);
                var running = manager.RunAsync();
                var session = manager.Sessions[0];

                await WorldScript.ServeLoginAsync(server);
                await server.SendAsync(TestMessages.ServerName("Testing", 1, 100));

                foreach (var (id, name) in new[] { (WorldScript.Second, "+Second"), (WorldScript.First, "First") })
                {
                    Assert.AreEqual(id, await WorldScript.ServeWorldEntryAsync(server));
                    await server.ReceiveActionAsync(GameActionType.Talk).WaitAsync(timeout);

                    Assert.AreEqual(SessionStatus.InWorld, session.Status);
                    Assert.AreEqual(name, session.CharacterName);

                    // The script waits to hear something, and then leaves.
                    await Task.Delay(100);
                    await server.SendAsync(TestMessages.Speech("hi", name, id));
                    Assert.AreEqual(id, await WorldScript.ServeLogoutAsync(server));
                }

                Assert.AreEqual(expected == ScriptStatus.Failed ? 1 : 0, await running.WaitAsync(timeout), string.Join("\n", log.Entries));
                Assert.AreEqual(expected, session.Script.Status);
                Assert.AreEqual(SessionStatus.LoggedOut, session.Status);
                Assert.IsTrue(log.Has("[one] Information: " + line), string.Join("\n", log.Entries));
            }
        }

        [TestMethod]
        public async Task AScriptAtTheCharacterList_StartsFromTheTop_AfterADrop()
        {
            using (var first = new ScriptedServer())
            using (var again = new ScriptedServer())
            {
                var servers = new Queue<ScriptedServer>(new[] { first, again });
                var settings = new SessionSettings { Account = "one", Script = Write("one.lua", "print(account.log_in('First'))\non('chat', function() end)") };

                var log = new NamedLog();
                var runner = new SessionRunner(settings, _ => ServerScript.Options(servers.Dequeue()), new LoginGate(TimeSpan.Zero, firstRetryWait: TimeSpan.Zero), log.Create("one"),
                    scriptLogger: log.Create("one/script"));

                var running = runner.RunAsync();

                foreach (var server in new[] { first, again })
                {
                    await WorldScript.ServeLoginAsync(server);
                    await server.SendAsync(TestMessages.ServerName("Testing", 1, 100));
                    await WorldScript.ServeWorldEntryAsync(server);
                    await WorldScript.WaitForAsync(() => log.Entries.Count(entry => entry == "[one/script] Information: true") == (server == first ? 1 : 2), "the script to log in");

                    if (server == first)
                        await server.DisconnectAsync();
                }

                // The player takes the character out: the script ends with it.
                runner.LogOut();
                Assert.AreEqual(WorldScript.First, await WorldScript.ServeLogoutAsync(again));
                Assert.AreEqual(SessionStatus.LoggedOut, await running.WaitAsync(timeout));
                Assert.AreEqual(ScriptStatus.Stopped, runner.Script.Status);
            }
        }

        [TestMethod]
        public async Task TheConsole_StopsAndStartsAScriptAtTheCharacterList()
        {
            using (var server = new ScriptedServer())
            {
                var wait = Write("wait.lua", "print(account.name())\nwhile true do sleep(60) end");
                var settings = new SessionSettings { Account = "one", Script = wait };

                var log = new NamedLog();
                var manager = new SessionManager(new[] { settings }, _ => ServerScript.Options(server), TimeSpan.Zero, log.Create);
                var running = manager.RunAsync();

                await WorldScript.ServeLoginAsync(server);
                await server.SendAsync(TestMessages.ServerName("Testing", 1, 100));
                await WorldScript.WaitForAsync(() => log.Has("[one/script] Information: testaccount"), "the script to start");

                manager.Execute("/scripts");
                Assert.IsTrue(log.Has($"[cli] Information: one: no character yet, {wait} running, at the character list"), string.Join("\n", log.Entries));

                // Stopped, the session stays for another script.
                manager.Execute("/script -stop");
                await WorldScript.WaitForAsync(() => manager.Sessions[0].Script == null, "the script to be let go");
                Assert.AreEqual(SessionStatus.AtCharacterList, manager.Sessions[0].Status);

                manager.Execute($"/script \"{Write("in.lua", "print(account.log_in('First'))")}\"");
                await WorldScript.ServeWorldEntryAsync(server);
                await WorldScript.WaitForAsync(() => log.Has("[one/script] Information: Script in.lua finished"), "the script to end");

                // Its character stays in the world, as any script's does.
                Assert.AreEqual(SessionStatus.InWorld, manager.Sessions[0].Status);

                manager.Execute("/quit");
                await WorldScript.ServeLogoutAsync(server);
                Assert.AreEqual(0, await running.WaitAsync(timeout));
            }
        }

        [TestMethod]
        public async Task TheServersQuestions_AreAnsweredByTheScript_OrNo()
        {
            using (var server = new ScriptedServer())
            {
                var settings = new SessionSettings { Account = "one", CharacterIndex = 1 };

                var log = new NamedLog();
                var runner = new SessionRunner(settings, _ => ServerScript.Options(server), new LoginGate(TimeSpan.Zero), log.Create("one"),
                    scriptLogger: log.Create("one/script"));
                var running = runner.RunAsync();

                var character = await WorldScript.ServeEntryAsync(server);
                await WorldScript.WaitForAsync(() => runner.Status == SessionStatus.InWorld, "the session to be in the world");

                // With no script, nobody is there to ask.
                await server.SendAsync(TestMessages.ConfirmationRequest(character, 2, ConfirmationType.Fellowship, 7, "Asheron"));
                var declined = await server.ReceiveActionAsync(GameActionType.ConfirmationResponse).WaitAsync(timeout);
                Assert.AreEqual("04000000" + "07000000" + "00000000", Convert.ToHexString(declined.Data.AsSpan(12)));
                await WorldScript.WaitForAsync(() => log.Has("[one] Information: Answered no to the server's question (Fellowship): Asheron"), "the answer to be logged");

                // A script that wants to be asked answers for itself.
                runner.SetScript(Write("join.lua", "on('confirmation', function(q) if q.kind == 'Fellowship' then return true end end)\nprint('ready')"));
                await WorldScript.WaitForAsync(() => log.Has("[one/script] Information: ready"), "the script to be listening");

                await server.SendAsync(TestMessages.ConfirmationRequest(character, 3, ConfirmationType.Fellowship, 8, "Asheron"));
                var accepted = await server.ReceiveActionAsync(GameActionType.ConfirmationResponse).WaitAsync(timeout);
                Assert.AreEqual("04000000" + "08000000" + "01000000", Convert.ToHexString(accepted.Data.AsSpan(12)));

                // A question the script's handler returns nothing for is left to the session, which has nobody to ask.
                await server.SendAsync(TestMessages.ConfirmationRequest(character, 4, ConfirmationType.Yes_No, 9, "Really?"));
                var left = await server.ReceiveActionAsync(GameActionType.ConfirmationResponse).WaitAsync(timeout);
                Assert.AreEqual("07000000" + "09000000" + "00000000", Convert.ToHexString(left.Data.AsSpan(12)));
                await WorldScript.WaitForAsync(() => log.Has("[one] Information: Answered no to the server's question (Yes_No): Really?"), "the answer to be logged");

                // The session logged in with no script, and says what that means for one given to it later.
                Assert.IsTrue(log.Entries.Any(entry => entry.StartsWith("[one] Warning: The session logged in with no script")));

                runner.LogOut();
                await WorldScript.ServeLogoutAsync(server);
                Assert.AreEqual(SessionStatus.LoggedOut, await running.WaitAsync(timeout));
            }
        }

        [TestMethod]
        public async Task TheScriptsOfAllSessions_AreOneTeam()
        {
            using (var firstServer = new ScriptedServer())
            using (var secondServer = new ScriptedServer())
            {
                var listen = Write("listen.lua", "on('team', function(note) print(note.from, note.message) end)\nprint('ready')");
                var speak = Write("speak.lua", "print(#team.members(), team.say('hello'))");
                var one = new SessionSettings { Account = "one", Character = "First", Script = listen };
                var two = new SessionSettings { Account = "two", Character = "Second" };

                var log = new NamedLog();
                var manager = new SessionManager(new[] { one, two }, session => ServerScript.Options(session == one ? firstServer : secondServer), TimeSpan.Zero, log.Create);
                var running = manager.RunAsync();
                await WorldScript.ServeEntryAsync(firstServer);
                await WorldScript.ServeEntryAsync(secondServer);
                await WorldScript.WaitForAsync(() => log.Has("[one/script] Information: ready") && manager.Sessions[1].Status == SessionStatus.InWorld, "both to be in the world");

                manager.Sessions[1].SetScript(speak);
                await WorldScript.WaitForAsync(() => log.Has("[one/script] Information: Second\thello"), "the message");
                await WorldScript.WaitForAsync(() => log.Has("[two/script] Information: 2\t1"), "how many listened");

                manager.Execute("/quit");
                await Task.WhenAll(WorldScript.ServeLogoutAsync(firstServer), WorldScript.ServeLogoutAsync(secondServer));
                await running.WaitAsync(timeout);
            }
        }

        [TestMethod]
        public async Task TheConsole_ChangesAndListsScripts()
        {
            using (var server = new ScriptedServer())
            {
                var settings = new SessionSettings { Account = "one", CharacterIndex = 1 };
                var hello = Write("hello.lua", "chat.say('hi')\non('chat', function() end)");
                var broken = Write("broken.lua", "print('once')\nerror('no arrows left')");

                var log = new NamedLog();
                var manager = new SessionManager(new[] { settings }, _ => ServerScript.Options(server), TimeSpan.Zero, log.Create);
                var running = manager.RunAsync();

                await WorldScript.ServeEntryAsync(server);
                await WorldScript.WaitForAsync(() => manager.Sessions[0].Status == SessionStatus.InWorld, "the session to be in the world");

                // Every session, which here is the one.
                manager.Execute($"/script \"{hello}\"");
                await server.ReceiveActionAsync(GameActionType.Talk).WaitAsync(timeout);
                Assert.IsTrue(log.Has($"[cli] Information: Every session runs {hello}"));

                manager.Execute("/scripts");
                Assert.IsTrue(log.Has($"[cli] Information: one: First, {hello} running, in the world"), string.Join("\n", log.Entries));

                // One session by its character, with a script that stops on an error.
                manager.Execute($"/script -character first \"{broken}\"");
                await WorldScript.WaitForAsync(() => manager.Sessions[0].Script?.Status == ScriptStatus.Failed, "the script to fail");
                Assert.IsTrue(log.Has("[one/script] Information: Script hello.lua stopped"));
                Assert.IsTrue(log.Has("[one/script] Information: once"));
                Assert.IsTrue(log.Has("[one/script] Error: Script broken.lua failed: broken.lua:2: no arrows left"));

                manager.Execute("/scripts");
                Assert.IsTrue(log.Has($"[cli] Information: one: First, {broken} failed: broken.lua:2: no arrows left, in the world"));

                // The same file again starts it afresh.
                manager.Execute($"/script -account one \"{broken}\"");
                await WorldScript.WaitForAsync(() => log.Entries.Count(entry => entry == "[one/script] Information: once") == 2, "the script to run again");
                await WorldScript.WaitForAsync(() => manager.Sessions[0].Script?.Status == ScriptStatus.Failed, "the script to fail again");

                manager.Execute("/script -account nobody -stop");
                Assert.IsTrue(log.Has("[cli] Warning: No session has the account 'nobody'."));

                // A session that ends with a failed script is a failure of the run.
                manager.Execute("/quit");
                await WorldScript.ServeLogoutAsync(server);
                Assert.AreEqual(1, await running.WaitAsync(timeout));
                Assert.IsTrue(log.Has("[cli] Error: 1 of 1 sessions ended with a script that had failed"));
            }
        }

        [TestMethod]
        public async Task AScriptThatWasStopped_IsNoFailure()
        {
            using (var server = new ScriptedServer())
            {
                var settings = new SessionSettings { Account = "one", CharacterIndex = 1, Script = Write("broken.lua", "error('no arrows left')") };

                var log = new NamedLog();
                var manager = new SessionManager(new[] { settings }, _ => ServerScript.Options(server), TimeSpan.Zero, log.Create);
                var running = manager.RunAsync();

                await WorldScript.ServeEntryAsync(server);
                await WorldScript.WaitForAsync(() => manager.Sessions[0].Script?.Status == ScriptStatus.Failed, "the script to fail");

                manager.Execute("/script -stop");
                await WorldScript.WaitForAsync(() => manager.Sessions[0].Script == null, "the script to be let go");
                Assert.IsTrue(log.Has("[cli] Information: Stopping every session's script"));

                manager.Execute("/scripts");
                Assert.IsTrue(log.Has("[cli] Information: one: First, no script, in the world"));

                manager.Execute("/quit");
                await WorldScript.ServeLogoutAsync(server);
                Assert.AreEqual(0, await running.WaitAsync(timeout));
            }
        }

        private string Write(string name, string source)
        {
            var path = Path.Combine(directory, name);
            File.WriteAllText(path, source);
            return path;
        }
    }
}
