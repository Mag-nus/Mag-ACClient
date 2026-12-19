using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Core.Tests.Helpers;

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
                    { new SessionSettings { Account = "one", CharacterIndex = 1 }, firstServer },
                    { new SessionSettings { Account = "two", CharacterIndex = 0 }, secondServer },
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
                Assert.IsTrue(log.Has("[one] Information: Logged in, 2 characters: 0 +Second (50000002), 1 First (50000001)"), string.Join("\n", log.Entries));
                Assert.IsTrue(log.Has("[one] Information: Entering the world as First (50000001)"));
                Assert.IsTrue(log.Has("[one] Information: In the world as First (50000001)"));
                Assert.IsTrue(log.Has("[two] Information: In the world as +Second (50000002)"));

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
                var session = new SessionSettings { Account = "One", CharacterIndex = 1 };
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
                    new SessionSettings { Account = "one", CharacterIndex = 1 },
                    new SessionSettings { Account = "two", CharacterIndex = 1 },
                    new SessionSettings { Account = "three", CharacterIndex = 1 },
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
        public async Task Quit_LogsTheSessionsOutOneAtATime_HalfTheLaunchDelayApart()
        {
            using (var firstServer = new ScriptedServer())
            using (var secondServer = new ScriptedServer())
            {
                var servers = new Dictionary<SessionSettings, ScriptedServer>
                {
                    { new SessionSettings { Account = "one", CharacterIndex = 1 }, firstServer },
                    { new SessionSettings { Account = "two", CharacterIndex = 0 }, secondServer },
                };

                var log = new NamedLog();
                var launchDelay = TimeSpan.FromMilliseconds(300);
                var manager = new SessionManager(servers.Keys.ToList(), session => ServerScript.Options(servers[session]), launchDelay, log.Create);

                var running = manager.RunAsync();
                await Task.WhenAll(WorldScript.ServeEntryAsync(firstServer), WorldScript.ServeEntryAsync(secondServer));
                await WorldScript.WaitForAsync(() => manager.Sessions.All(session => session.Status == SessionStatus.InWorld), "both sessions to be in the world");

                manager.Execute("/quit");
                Assert.AreEqual(WorldScript.First, await WorldScript.ServeLogoutAsync(firstServer));
                var clock = Stopwatch.StartNew();
                Assert.AreEqual(WorldScript.Second, await WorldScript.ServeLogoutAsync(secondServer));

                // Give or take what two clocks differ by.
                Assert.IsTrue(clock.Elapsed >= launchDelay / 2 - TimeSpan.FromMilliseconds(50), $"The second logged out {clock.Elapsed.TotalMilliseconds:F0} ms after the first.");
                Assert.AreEqual(0, await running.WaitAsync(timeout));
                Assert.IsTrue(log.Has("[cli] Information: Logging out 2 sessions, 0.15 s apart"), string.Join(" | ", log.Entries));
            }
        }

        [TestMethod]
        public async Task QuitTypedAgain_ChangesTheTimeBetweenLogouts()
        {
            using (var firstServer = new ScriptedServer())
            using (var secondServer = new ScriptedServer())
            using (var thirdServer = new ScriptedServer())
            {
                var servers = new Dictionary<SessionSettings, ScriptedServer>
                {
                    { new SessionSettings { Account = "one", CharacterIndex = 1 }, firstServer },
                    { new SessionSettings { Account = "two", CharacterIndex = 1 }, secondServer },
                    { new SessionSettings { Account = "three", CharacterIndex = 1 }, thirdServer },
                };

                var log = new NamedLog();
                var manager = new SessionManager(servers.Keys.ToList(), session => ServerScript.Options(servers[session]), TimeSpan.Zero, log.Create);

                var running = manager.RunAsync();
                await Task.WhenAll(servers.Values.Select(WorldScript.ServeEntryAsync));
                await WorldScript.WaitForAsync(() => manager.Sessions.All(session => session.Status == SessionStatus.InWorld), "the sessions to be in the world");

                manager.Execute("/quit 60");
                await WorldScript.ServeLogoutAsync(firstServer);

                var second = WorldScript.ServeLogoutAsync(secondServer);
                await Task.Delay(300);
                Assert.IsFalse(second.IsCompleted, "The second session logged out before its turn.");

                manager.Execute("/quit 0.2");
                await second;
                var clock = Stopwatch.StartNew();
                await WorldScript.ServeLogoutAsync(thirdServer);

                Assert.IsTrue(clock.Elapsed >= TimeSpan.FromMilliseconds(150), $"The third logged out {clock.Elapsed.TotalMilliseconds:F0} ms after the second.");
                Assert.AreEqual(0, await running.WaitAsync(timeout));
                Assert.IsTrue(log.Has("[cli] Information: Logging out 3 sessions, 60 s apart"), string.Join(" | ", log.Entries));
                Assert.IsTrue(log.Has("[cli] Information: Logging out the rest 0.2 s apart"));
            }
        }

        [TestMethod]
        public async Task ASessionDroppedWhileItWaitsToLogOut_DoesntLogInAgain()
        {
            using (var firstServer = new ScriptedServer())
            using (var secondServer = new ScriptedServer())
            {
                var one = new SessionSettings { Account = "one", CharacterIndex = 1 };
                var two = new SessionSettings { Account = "two", CharacterIndex = 1 };
                var logins = 0;

                var manager = new SessionManager(new[] { one, two }, session =>
                {
                    Interlocked.Increment(ref logins);
                    return ServerScript.Options(session == one ? firstServer : secondServer);
                }, TimeSpan.Zero, new NamedLog().Create, firstRetryWait: TimeSpan.Zero);

                var running = manager.RunAsync();
                await Task.WhenAll(WorldScript.ServeEntryAsync(firstServer), WorldScript.ServeEntryAsync(secondServer));
                await WorldScript.WaitForAsync(() => manager.Sessions.All(session => session.Status == SessionStatus.InWorld), "both sessions to be in the world");

                manager.Execute("/quit 60");
                await WorldScript.ServeLogoutAsync(firstServer);
                await secondServer.DisconnectAsync();

                // It ends with its connection, without waiting its turn to log out.
                Assert.AreEqual(0, await running.WaitAsync(timeout));
                Assert.AreEqual(2, Volatile.Read(ref logins));
            }
        }

        [TestMethod]
        public async Task ASessionThatFails_MakesTheExitCodeNonZero()
        {
            using (var goodServer = new ScriptedServer())
            using (var badServer = new ScriptedServer())
            {
                var good = new SessionSettings { Account = "good", CharacterIndex = 1 };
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
