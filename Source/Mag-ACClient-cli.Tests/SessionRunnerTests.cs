using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Common.Messages;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Cli.Tests
{
    /// <summary>
    /// One session's life, over real sockets against the network tests' scripted server.
    /// </summary>
    [TestClass]
    public class SessionRunnerTests
    {
        private static readonly TimeSpan timeout = WorldScript.Timeout;
        private static readonly TimeSpan retryDelay = TimeSpan.FromMilliseconds(50);

        [TestMethod]
        public async Task ASession_EntersTheWorldAsTheCharacterAtAPlace_AndLeavesWhenAsked()
        {
            using (var server = new ScriptedServer())
            {
                var log = new NamedLog();
                var runner = new SessionRunner(new SessionSettings { Account = ScriptedServer.Account, CharacterIndex = 0 }, _ => ServerScript.Options(server), new LoginGate(retryDelay), log.Create("s"));
                Assert.AreEqual(SessionStatus.NotStarted, runner.Status);

                var running = runner.RunAsync();
                Assert.AreEqual(WorldScript.Second, await WorldScript.ServeEntryAsync(server));

                await WorldScript.WaitForAsync(() => runner.Status == SessionStatus.InWorld, "the session to be in the world");
                Assert.AreEqual("+Second", runner.CharacterName);
                Assert.IsTrue(log.Has("[s] Information: In the world as +Second (50000002)"));
                Assert.IsFalse(running.IsCompleted);

                // It leaves as the retail client does: it asks, and waits for the server to see the character out.
                runner.LogOut();
                Assert.AreEqual(WorldScript.Second, await WorldScript.ServeLogoutAsync(server));

                Assert.AreEqual(SessionStatus.LoggedOut, await running.WaitAsync(timeout));
                Assert.AreEqual(SessionStatus.LoggedOut, runner.Status);
                Assert.IsTrue(log.Has("[s] Information: Session ended: logged out"));
            }
        }

        [TestMethod]
        public async Task ASession_FindsItsCharacterByName()
        {
            using (var server = new ScriptedServer())
            {
                // Without regard to case, and without the plus sign of an admin's character.
                var runner = new SessionRunner(new SessionSettings { Account = ScriptedServer.Account, Character = "second" }, _ => ServerScript.Options(server), new LoginGate(retryDelay),
                    new NamedLog().Create("s"));

                var running = runner.RunAsync();
                Assert.AreEqual(WorldScript.Second, await WorldScript.ServeEntryAsync(server));
                await WorldScript.WaitForAsync(() => runner.Status == SessionStatus.InWorld, "the session to be in the world");

                runner.LogOut();
                await WorldScript.ServeLogoutAsync(server);
                Assert.AreEqual(SessionStatus.LoggedOut, await running.WaitAsync(timeout));
            }
        }

        [TestMethod]
        public async Task ASession_WithoutItsCharacter_Fails()
        {
            using (var byPlace = new ScriptedServer())
            using (var byName = new ScriptedServer())
            {
                var log = new NamedLog();

                var missingPlace = new SessionRunner(new SessionSettings { Account = ScriptedServer.Account, CharacterIndex = 2 }, _ => ServerScript.Options(byPlace), new LoginGate(retryDelay), log.Create("place"));
                var running = missingPlace.RunAsync();
                await WorldScript.ServeLoginAsync(byPlace);
                Assert.AreEqual(SessionStatus.Failed, await running.WaitAsync(timeout));
                Assert.IsTrue(log.Has("[place] Error: The account has 2 characters, so none is at place 2."));

                var missingName = new SessionRunner(new SessionSettings { Account = ScriptedServer.Account, Character = "Third" }, _ => ServerScript.Options(byName), new LoginGate(retryDelay), log.Create("name"));
                running = missingName.RunAsync();
                await WorldScript.ServeLoginAsync(byName);
                Assert.AreEqual(SessionStatus.Failed, await running.WaitAsync(timeout));
                Assert.IsTrue(log.Has("[name] Error: The account has no character named 'Third'."));
                Assert.IsTrue(log.Has("[name] Information: Session ended: failed"));
            }
        }

        [TestMethod]
        public async Task ASessionThatOnlyLogsIn_LeavesAtCharacterSelection()
        {
            using (var server = new ScriptedServer())
            {
                var log = new NamedLog();
                var runner = new SessionRunner(new SessionSettings { Account = ScriptedServer.Account, LoginOnly = true }, _ => ServerScript.Options(server),
                    new LoginGate(retryDelay), log.Create("only"));

                var running = runner.RunAsync();
                await WorldScript.ServeLoginAsync(server);

                // It logs off without asking to enter the world, and doesn't log in again.
                Assert.AreEqual(SessionStatus.LoggedOut, await running.WaitAsync(timeout));
                Assert.IsTrue(log.Has("[only] Information: Logged in, 2 characters: 0 +Second (50000002), 1 First (50000001)"), string.Join("\n", log.Entries));
                Assert.IsTrue(log.Has("[only] Information: At character selection, which is as far as this session goes"));
                Assert.IsTrue(log.Has("[only] Information: Connection closed, LoggedOff"));
                Assert.IsNull(runner.CharacterName);
            }
        }

        [TestMethod]
        public async Task ALoginTheServerRefusesOutright_EndsTheSession()
        {
            using (var server = new ScriptedServer())
            {
                var log = new NamedLog();
                var logins = 0;
                var runner = new SessionRunner(new SessionSettings { Account = ScriptedServer.Account, CharacterIndex = 1 }, _ =>
                {
                    Interlocked.Increment(ref logins);
                    return ServerScript.Options(server);
                }, new LoginGate(retryDelay), log.Create("s"));

                var running = runner.RunAsync();

                // As ACE refuses a wrong password.
                await server.AcceptAsync().WaitAsync(timeout);
                await server.SendAsync(TestMessages.Build(GameMessageOpcode.AccountBoot, writer => writer.WriteString16L(" because the password entered for this account was not correct")));

                Assert.AreEqual(SessionStatus.Failed, await running.WaitAsync(timeout));
                Assert.AreEqual(1, logins);
                Assert.IsTrue(log.Entries.Any(entry => entry.StartsWith("[s] Error: The server refused: ") && entry.Contains("the password entered")), string.Join(" | ", log.Entries));
            }
        }

        [TestMethod]
        public async Task ASessionThatLosesItsConnection_LogsInAgain()
        {
            using (var first = new ScriptedServer())
            using (var busy = new ScriptedServer())
            using (var last = new ScriptedServer())
            {
                // Each login goes to the next server.
                var servers = new[] { first, busy, last };
                var logins = 0;

                var log = new NamedLog();
                var runner = new SessionRunner(new SessionSettings { Account = ScriptedServer.Account, CharacterIndex = 1 },
                    _ => ServerScript.Options(servers[Interlocked.Increment(ref logins) - 1]), new LoginGate(retryDelay, firstRetryWait: TimeSpan.FromMilliseconds(100)),
                    log.Create("s"));

                var running = runner.RunAsync();
                await WorldScript.ServeEntryAsync(first);
                await WorldScript.WaitForAsync(() => runner.Status == SessionStatus.InWorld, "the session to be in the world");

                // The server drops the client.
                await first.DisconnectAsync();

                // The next login is refused for a reason that passes: the server still has the account's last session.
                await busy.AcceptAsync().WaitAsync(timeout);
                await busy.SendAsync(TestMessages.Build(GameMessageOpcode.CharacterError, writer => writer.Write(1u)));

                // The one after gets in, as the same character.
                Assert.AreEqual(WorldScript.First, await WorldScript.ServeEntryAsync(last));
                await WorldScript.WaitForAsync(() => Volatile.Read(ref logins) == 3 && runner.Status == SessionStatus.InWorld, "the session to be back in the world");

                Assert.IsTrue(log.Has("[s] Warning: Connection lost, ServerDisconnected, server error 0CB97674 in table 8"), string.Join(" | ", log.Entries));
                Assert.AreEqual(2, log.Entries.Count(entry => entry.StartsWith("[s] Information: Logging in again in ")), string.Join(" | ", log.Entries));

                // After the drop the first wait, and after the refusal that followed, twice as long.
                Assert.IsTrue(log.Has("[s] Information: Logging in again in 0.1 s"), string.Join(" | ", log.Entries));
                Assert.IsTrue(log.Has("[s] Information: Logging in again in 0.2 s"));
                Assert.IsTrue(log.Entries.Any(entry => entry.StartsWith("[s] Warning: Couldn't get into the world: ")));

                runner.LogOut();
                await WorldScript.ServeLogoutAsync(last);
                Assert.AreEqual(SessionStatus.LoggedOut, await running.WaitAsync(timeout));
            }
        }

        [TestMethod]
        public async Task ASession_AskedToEndWhileItWaits_LogsInNoMore()
        {
            using (var server = new ScriptedServer())
            {
                var logins = 0;
                var runner = new SessionRunner(new SessionSettings { Account = ScriptedServer.Account, CharacterIndex = 1 }, _ =>
                {
                    Interlocked.Increment(ref logins);
                    return ServerScript.Options(server);
                }, new LoginGate(TimeSpan.FromMinutes(5)), new NamedLog().Create("s"));

                var running = runner.RunAsync();
                await WorldScript.ServeEntryAsync(server);
                await WorldScript.WaitForAsync(() => runner.Status == SessionStatus.InWorld, "the session to be in the world");

                await server.DisconnectAsync();
                await WorldScript.WaitForAsync(() => runner.Status == SessionStatus.WaitingToLogIn, "the session to wait");

                runner.LogOut();
                Assert.AreEqual(SessionStatus.LoggedOut, await running.WaitAsync(timeout));
                Assert.AreEqual(1, logins);
            }
        }

        [TestMethod]
        public async Task ASession_AskedToEndBeforeItStarts_NeverLogsIn()
        {
            var logins = 0;
            var runner = new SessionRunner(new SessionSettings { Account = ScriptedServer.Account, CharacterIndex = 1 }, _ =>
            {
                Interlocked.Increment(ref logins);
                return null;
            }, new LoginGate(retryDelay), new NamedLog().Create("s"));

            runner.LogOut();

            Assert.AreEqual(SessionStatus.LoggedOut, await runner.RunAsync().WaitAsync(timeout));
            Assert.AreEqual(0, logins);
        }
    }
}
