using System;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    [TestClass]
    public class UseTurnTests
    {
        [TestMethod]
        public async Task AUseWithinAFifthOfASecond_IsDropped()
        {
            var clock = new ManualTimeProvider();
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server, timeProvider: clock);

            Assert.IsTrue(client.ItemUse.TryTakeUse());
            Assert.IsFalse(client.ItemUse.TryTakeUse());

            // A use that is dropped doesn't count against the next.
            clock.Advance(0.19);
            Assert.IsFalse(client.ItemUse.TryTakeUse());
            clock.Advance(0.01);
            Assert.IsTrue(client.ItemUse.TryTakeUse());
            Assert.IsNull(client.ItemUse.WhyNotReady());

            await client.DisposeAsync();
        }
    }
}
