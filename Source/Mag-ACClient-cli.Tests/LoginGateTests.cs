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
    /// The spacing of logins, first ones and those after a drop alike.
    /// </summary>
    [TestClass]
    public class LoginGateTests
    {
        private static readonly TimeSpan timeout = ServerScript.Timeout;

        // What may pass between two readings of the clock.
        private static readonly TimeSpan slack = TimeSpan.FromMilliseconds(50);

        [TestMethod]
        public void Turns_AreADelayApart()
        {
            var delay = TimeSpan.FromSeconds(2);
            var gate = new LoginGate(delay);

            // The first is at once, and each one after it a delay later than the last.
            Assert.AreEqual(TimeSpan.Zero, gate.TakeTurn(afterAFailure: false));
            AssertNear(delay, gate.TakeTurn(afterAFailure: false));
            AssertNear(delay * 2, gate.TakeTurn(afterAFailure: true));
            AssertNear(delay * 3, gate.TakeTurn(afterAFailure: false));
        }

        [TestMethod]
        public void ATurnAfterAFailure_IsNeverAtOnce()
        {
            var delay = TimeSpan.FromSeconds(2);

            // With nobody ahead, a first login goes at once, and one after a failure waits the delay.
            AssertNear(delay, new LoginGate(delay).TakeTurn(afterAFailure: true));

            // With no delay there is no waiting at all.
            var open = new LoginGate(TimeSpan.Zero);
            Assert.AreEqual(TimeSpan.Zero, open.TakeTurn(afterAFailure: true));
            Assert.AreEqual(TimeSpan.Zero, open.TakeTurn(afterAFailure: false));
        }

        [TestMethod]
        public async Task SessionsDroppedTogether_ComeBackOneAtATime()
        {
            using (var firstServer = new ScriptedServer())
            using (var secondServer = new ScriptedServer())
            using (var firstAgain = new ScriptedServer())
            using (var secondAgain = new ScriptedServer())
            {
                // Each session's first login goes to one server, and its next to another.
                var one = new SessionSettings { Account = "one", CharacterIndex = 0 };
                var two = new SessionSettings { Account = "two", CharacterIndex = 0 };
                var servers = new Dictionary<SessionSettings, Queue<ScriptedServer>>
                {
                    { one, new Queue<ScriptedServer>(new[] { firstServer, firstAgain }) },
                    { two, new Queue<ScriptedServer>(new[] { secondServer, secondAgain }) },
                };

                var launchDelay = TimeSpan.FromMilliseconds(500);
                var log = new NamedLog();
                var manager = new SessionManager(new[] { one, two }, session =>
                {
                    lock (servers)
                        return ServerScript.Options(servers[session].Dequeue());
                }, launchDelay, log.Create);

                var running = manager.RunAsync();
                await ServerScript.ServeEntryAsync(firstServer);
                await ServerScript.ServeEntryAsync(secondServer);
                await ServerScript.WaitForAsync(() => manager.Sessions.All(session => session.Status == SessionStatus.InWorld), "both sessions to be in the world");

                // The server drops both at the same moment.
                await Task.WhenAll(firstServer.DisconnectAsync(), secondServer.DisconnectAsync());

                var clock = Stopwatch.StartNew();
                var firstBack = TimeSpan.Zero;
                var secondBack = TimeSpan.Zero;

                await Task.WhenAll(
                    Task.Run(async () =>
                    {
                        await ServerScript.ServeLoginAsync(firstAgain);
                        firstBack = clock.Elapsed;
                    }),
                    Task.Run(async () =>
                    {
                        await ServerScript.ServeLoginAsync(secondAgain);
                        secondBack = clock.Elapsed;
                    })).WaitAsync(timeout);

                // Neither at once, and not together.
                var earlier = firstBack < secondBack ? firstBack : secondBack;
                var later = firstBack < secondBack ? secondBack : firstBack;
                Assert.IsTrue(earlier >= launchDelay - slack, $"The first login back came after {earlier.TotalMilliseconds:F0} ms.");
                Assert.IsTrue(later - earlier >= launchDelay - slack, $"The logins back were {(later - earlier).TotalMilliseconds:F0} ms apart.");

                manager.Quit();
                Assert.AreEqual(0, await running.WaitAsync(timeout));
            }
        }

        private static void AssertNear(TimeSpan expected, TimeSpan actual)
        {
            Assert.IsTrue(actual <= expected && actual >= expected - slack, $"Expected about {expected.TotalMilliseconds:F0} ms, and it was {actual.TotalMilliseconds:F0} ms.");
        }
    }
}
