using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;

using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Examining an object: the request, and the server's answer given to whoever asked.
    /// It goes over real sockets to the network tests' scripted server.
    /// </summary>
    [TestClass]
    public class AppraisalTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Drudge = 0x80000040;
        private const uint Chest = 0x80000050;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        [TestMethod]
        public async Task AnAppraisal_GoesToWhoeverAsked()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                // Two ask about one object, and one request goes out for them: the next is the chest's.
                var first = client.AppraiseAsync(Drudge);
                var second = client.AppraiseAsync(Drudge);
                var chest = client.AppraiseAsync(Chest);
                Assert.AreEqual("40000080", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.IdentifyObject)));
                Assert.AreEqual("50000080", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.IdentifyObject)));

                // An answer nobody asked for, then the two that were.
                await server.SendAsync(Answer(2, 0x80000099, level: 1, health: 5));
                await server.SendAsync(Answer(3, Chest, level: 0, health: 0));
                await server.SendAsync(Answer(4, Drudge, level: 12, health: 55));

                var appraisal = await first.WaitAsync(timeout);
                Assert.AreEqual(appraisal, await second.WaitAsync(timeout));
                Assert.AreEqual(Drudge, appraisal.ObjectId);
                Assert.IsTrue(appraisal.Success);
                Assert.AreEqual(12, LevelOf(appraisal));
                Assert.AreEqual(55u, appraisal.Creature.Value.Health);
                Assert.AreEqual(Chest, (await chest.WaitAsync(timeout)).ObjectId);

                // Asked again, it is requested again.
                var again = client.AppraiseAsync(Drudge);
                Assert.AreEqual("40000080", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.IdentifyObject)));
                await server.SendAsync(Answer(5, Drudge, level: 13, health: 60));
                Assert.AreEqual(13, LevelOf(await again.WaitAsync(timeout)));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AnAppraisal_CanBeGivenUp_AndEndsWithTheSession()
        {
            using (var server = new ScriptedServer())
            using (var givingUp = new CancellationTokenSource())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var abandoned = client.AppraiseAsync(Drudge, givingUp.Token);
                await server.ReceiveActionAsync(GameActionType.IdentifyObject);
                givingUp.Cancel();
                await ExpectCanceledAsync(abandoned);

                // The next to ask about it sends a request of its own.
                var pending = client.AppraiseAsync(Drudge);
                Assert.AreEqual("40000080", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.IdentifyObject)));

                await client.DisposeAsync();
                await ExpectCanceledAsync(pending);
            }
        }

        private static async Task ExpectCanceledAsync(Task task)
        {
            try
            {
                await task.WaitAsync(timeout);
                Assert.Fail("The request should have been canceled.");
            }
            catch (OperationCanceledException)
            {
            }
        }

        private static int LevelOf(GameEventIdentifyObjectResponse appraisal)
        {
            return appraisal.Ints.Single(one => one.Property == PropertyInt.Level).Value;
        }

        /// <summary>
        /// An appraisal that succeeded: the object's level, and its health.
        /// </summary>
        private static byte[] Answer(uint stamp, uint objectId, int level, uint health)
        {
            return TestMessages.CharacterEvent(Character, stamp, GameEventType.IdentifyObjectResponse, writer =>
            {
                writer.Write(objectId);
                writer.Write((uint)(IdentifyResponseFlags.IntStatsTable | IdentifyResponseFlags.CreatureProfile));
                writer.Write(1u);

                // A table is its count, a size the client ignores, and its entries.
                writer.Write((ushort)1);
                writer.Write((ushort)16);
                writer.Write((uint)PropertyInt.Level);
                writer.Write(level);

                // No more than health: which parts follow, health, and the most it can be.
                writer.Write(0u);
                writer.Write(health);
                writer.Write(health);
            });
        }
    }
}
