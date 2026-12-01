using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Tests;

namespace Mag_ACClient.Cli.Tests
{
    /// <summary>
    /// Many sessions and the commands typed at the command input, over real sockets against the network tests' scripted server.
    /// Each session has a server of its own, since a scripted server takes one login.
    /// </summary>
    [TestClass]
    public class SessionManagerTests
    {
        private static readonly TimeSpan timeout = WorldScript.Timeout;

        [TestMethod]
        public async Task Sessions_StartOneAfterAnother_AndEndWhenTheyAreAskedTo()
        {
            using (var firstServer = new ScriptedServer())
            using (var secondServer = new ScriptedServer())
            {
                var servers = new Dictionary<SessionSettings, ScriptedServer>
                {
                    { new SessionSettings { Account = "one", CharacterIndex = 0 }, firstServer },
                    { new SessionSettings { Account = "two", CharacterIndex = 1 }, secondServer },
                };

                var log = new NamedLog();
                var launchDelay = TimeSpan.FromMilliseconds(400);
                var manager = new SessionManager(servers.Keys.ToList(), session => ServerScript.Options(servers[session]), launchDelay, log.Create);

                var clock = Stopwatch.StartNew();
                var running = manager.RunAsync();

                await WorldScript.ServeEntryAsync(firstServer);
                await WorldScript.ServeEntryAsync(secondServer);

                // The second didn't start until the launch delay had passed, give or take what two clocks differ by.
                Assert.IsTrue(clock.Elapsed >= launchDelay - TimeSpan.FromMilliseconds(50), $"The second session was in after {clock.Elapsed.TotalMilliseconds:F0} ms.");

                await WorldScript.WaitForAsync(() => manager.Sessions.All(session => session.Status == SessionStatus.InWorld), "both sessions to be in the world");
                Assert.IsTrue(log.Has("[cli] Information: Starting 2 sessions, 0.4 s apart"), string.Join(" | ", log.Entries));
                Assert.IsTrue(log.Has("[cli] Information: Starting session 2 of 2: two"));
                Assert.IsTrue(log.Has("[one] Information: In the world as First"));
                Assert.IsTrue(log.Has("[two] Information: In the world as +Second"));

                manager.Execute("/scripts");
                Assert.IsTrue(log.Has("[cli] Information: > /scripts"));
                Assert.IsTrue(log.Has("[cli] Information: one: First, no script, in the world"));
                Assert.IsTrue(log.Has("[cli] Information: two: +Second, no script, in the world"));

                // One session by its character, and the other goes on.
                manager.Execute("/logout -character \"+second\"");
                Assert.AreEqual(WorldScript.Second, await WorldScript.ServeLogoutAsync(secondServer));
                await WorldScript.WaitForAsync(() => manager.Sessions[1].Status == SessionStatus.LoggedOut, "the second session to end");
                Assert.AreEqual(SessionStatus.InWorld, manager.Sessions[0].Status);
                Assert.IsFalse(running.IsCompleted);

                // A session that isn't there, and something that isn't a command.
                manager.Execute("/logout -account three");
                Assert.IsTrue(log.Has("[cli] Warning: No session has the account 'three'."));
                manager.Execute("/say hello");
                Assert.IsTrue(log.Has("[cli] Warning: '/say' isn't a command here. The commands are /scripts, /script, /logout and /quit."));
                manager.Execute("/script nosuch.lua");
                Assert.IsTrue(log.Has("[cli] Warning: There is no file 'nosuch.lua'."));

                manager.Execute("/quit");
                Assert.AreEqual(WorldScript.First, await WorldScript.ServeLogoutAsync(firstServer));

                Assert.AreEqual(0, await running.WaitAsync(timeout));
                Assert.IsTrue(log.Has("[cli] Information: Every session has ended"));
            }
        }

        [TestMethod]
        public async Task ASessionByItsAccount_IsLoggedOut()
        {
            using (var server = new ScriptedServer())
            {
                var session = new SessionSettings { Account = "One", CharacterIndex = 0 };
                var manager = new SessionManager(new[] { session }, _ => ServerScript.Options(server), TimeSpan.Zero, new NamedLog().Create);

                var running = manager.RunAsync();
                await WorldScript.ServeEntryAsync(server);
                await WorldScript.WaitForAsync(() => manager.Sessions[0].Status == SessionStatus.InWorld, "the session to be in the world");

                manager.Execute("/logout -account one");
                await WorldScript.ServeLogoutAsync(server);

                // The process ends with its last session.
                Assert.AreEqual(0, await running.WaitAsync(timeout));
            }
        }

        [TestMethod]
        public async Task Quit_StartsNoMoreSessions()
        {
            using (var server = new ScriptedServer())
            {
                var logins = new List<string>();
                var sessions = new[]
                {
                    new SessionSettings { Account = "one", CharacterIndex = 0 },
                    new SessionSettings { Account = "two", CharacterIndex = 0 },
                    new SessionSettings { Account = "three", CharacterIndex = 0 },
                };

                var manager = new SessionManager(sessions, session =>
                {
                    lock (logins)
                        logins.Add(session.Account);

                    return ServerScript.Options(server);
                }, TimeSpan.FromMinutes(5), new NamedLog().Create);

                var running = manager.RunAsync();
                await WorldScript.ServeEntryAsync(server);
                await WorldScript.WaitForAsync(() => manager.Sessions[0].Status == SessionStatus.InWorld, "the first session to be in the world");

                // Plain /logout is for every session, so the ones that are waiting their turn never get it.
                manager.Execute("/logout");
                await WorldScript.ServeLogoutAsync(server);

                Assert.AreEqual(0, await running.WaitAsync(timeout));
                CollectionAssert.AreEqual(new[] { "one" }, logins);
                Assert.AreEqual(SessionStatus.NotStarted, manager.Sessions[2].Status);
            }
        }

        [TestMethod]
        public async Task ASessionThatFails_MakesTheExitCodeNonZero()
        {
            using (var goodServer = new ScriptedServer())
            using (var badServer = new ScriptedServer())
            {
                var good = new SessionSettings { Account = "good", CharacterIndex = 0 };
                var bad = new SessionSettings { Account = "bad", Character = "Nobody" };

                var log = new NamedLog();
                var manager = new SessionManager(new[] { good, bad }, session => ServerScript.Options(session == good ? goodServer : badServer), TimeSpan.Zero, log.Create);

                var running = manager.RunAsync();
                await Task.WhenAll(WorldScript.ServeEntryAsync(goodServer), WorldScript.ServeLoginAsync(badServer));
                await WorldScript.WaitForAsync(() => manager.Sessions[0].Status == SessionStatus.InWorld && manager.Sessions[1].Status == SessionStatus.Failed, "one in and one failed");

                manager.Quit();
                await WorldScript.ServeLogoutAsync(goodServer);

                Assert.AreEqual(1, await running.WaitAsync(timeout));
                Assert.IsTrue(log.Has("[cli] Error: 1 of 2 sessions failed"), string.Join(" | ", log.Entries));
            }
        }
    }
}
