using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Cli.Tests
{
    /// <summary>
    /// The spacing of logins, first ones and those after a drop alike.
    /// </summary>
    [TestClass]
    public class LoginGateTests
    {
        private static readonly TimeSpan timeout = WorldScript.Timeout;

        // What may pass between two readings of the clock.
        private static readonly TimeSpan slack = TimeSpan.FromMilliseconds(50);

        [TestMethod]
        public void Turns_AreADelayApart()
        {
            var delay = TimeSpan.FromSeconds(2);
            var gate = new LoginGate(delay, firstRetryWait: delay);

            // The first is at once, and each one after it a delay later than the last.
            Assert.AreEqual(TimeSpan.Zero, gate.TakeTurn());
            AssertNear(delay, gate.TakeTurn());
            AssertNear(delay * 2, gate.TakeTurnAfterFailures(1));
            AssertNear(delay * 3, gate.TakeTurn());
        }

        [TestMethod]
        public void AfterAFailure_ASessionWaits_LongerEachTimeItFailsAgain()
        {
            // Five seconds, twice as long for each failure in a row after that, and no longer than a minute.
            var gate = new LoginGate(TimeSpan.FromSeconds(0.2));
            CollectionAssert.AreEqual(new[] { 0.0, 5, 10, 20, 40, 60, 60 }, Enumerable.Range(0, 7).Select(n => gate.GetRetryWait(n).TotalSeconds).ToArray());

            // Never less than the launch delay.
            var slow = new LoginGate(TimeSpan.FromSeconds(12));
            Assert.AreEqual(TimeSpan.FromSeconds(12), slow.GetRetryWait(1));
            Assert.AreEqual(TimeSpan.FromSeconds(20), slow.GetRetryWait(3));

            // With nobody ahead, a turn after a failure is that long from now, and a first login is at once.
            AssertNear(TimeSpan.FromSeconds(5), new LoginGate(TimeSpan.FromSeconds(0.2)).TakeTurnAfterFailures(1));
            AssertNear(TimeSpan.FromSeconds(10), new LoginGate(TimeSpan.FromSeconds(0.2)).TakeTurnAfterFailures(2));
            Assert.AreEqual(TimeSpan.Zero, new LoginGate(TimeSpan.Zero).TakeTurn());

            // A test can make the waits short, or none.
            Assert.AreEqual(TimeSpan.FromMilliseconds(400), new LoginGate(TimeSpan.Zero, firstRetryWait: TimeSpan.FromMilliseconds(100)).GetRetryWait(3));
            Assert.AreEqual(TimeSpan.Zero, new LoginGate(TimeSpan.Zero, firstRetryWait: TimeSpan.Zero).GetRetryWait(4));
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
                var one = new SessionSettings { Account = "one", CharacterIndex = 1 };
                var two = new SessionSettings { Account = "two", CharacterIndex = 1 };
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
                }, launchDelay, log.Create, firstRetryWait: launchDelay);

                var running = manager.RunAsync();
                await WorldScript.ServeEntryAsync(firstServer);
                await WorldScript.ServeEntryAsync(secondServer);
                await WorldScript.WaitForAsync(() => manager.Sessions.All(session => session.Status == SessionStatus.InWorld), "both sessions to be in the world");

                // The server drops both at the same moment.
                await Task.WhenAll(firstServer.DisconnectAsync(), secondServer.DisconnectAsync());

                var clock = Stopwatch.StartNew();
                var firstBack = TimeSpan.Zero;
                var secondBack = TimeSpan.Zero;

                await Task.WhenAll(
                    Task.Run(async () =>
                    {
                        await WorldScript.ServeLoginAsync(firstAgain);
                        firstBack = clock.Elapsed;
                    }),
                    Task.Run(async () =>
                    {
                        await WorldScript.ServeLoginAsync(secondAgain);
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
