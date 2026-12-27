using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    [TestClass]
    public class ContractAndHouseStateTests
    {
        private const uint Character = TestWorld.Character;
        private static readonly TimeSpan Timeout = TestWorld.Timeout;

        [TestMethod]
        public async Task ContractsAndHouseData_TrackUpdatesDeletionsAndAbandonAction()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            uint stamp = 2;
            var t1 = new ContractTracker(0, 101u, ContractStage.InProgress, 600.0, 0.0);
            var t2 = new ContractTracker(0, 202u, ContractStage.DoneOrPendingRepeat, 0.0, 3600.0);
            await SendEventAsync(server, stamp++, new GameEventSendClientContractTrackerTable(new[]
            {
                new ContractTrackerEntry(101u, t1),
                new ContractTrackerEntry(202u, t2)
            }));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);

            Assert.AreEqual(2, client.Contracts.GetTracked().Length);

            var t3 = new ContractTracker(0, 303u, (ContractStage)9, 0.0, 0.0);
            await SendEventAsync(server, stamp++, new GameEventSendClientContractTracker(t3, DeleteContract: false, SetAsDisplayContract: true));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);

            Assert.AreEqual(3, client.Contracts.GetTracked().Length);

            await SendEventAsync(server, stamp++, new GameEventSendClientContractTracker(t3, DeleteContract: true, SetAsDisplayContract: false));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);

            Assert.AreEqual(2, client.Contracts.GetTracked().Length);

            _ = client.Contracts.AbandonAsync(101u);
            var abandonAct = await server.ReceiveActionAsync(GameActionType.AbandonContract).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(abandonAct, out GameActionAbandonContract abandonMsg));
            Assert.AreEqual(101u, abandonMsg.ContractId);

            var housePos = new WorldPosition(0xA9B40019u, new Vector3(50f, 60f, 70f), Quaternion.Identity);
            var house = new HouseData(1000u, 2000u, HouseType.Cottage, false, Array.Empty<HousePayment>(), Array.Empty<HousePayment>(), housePos);
            await SendEventAsync(server, stamp++, new GameEventHouseData(house));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);

            Assert.IsTrue(client.Housing.Own.HasValue);
            Assert.AreEqual(0xA9B40019u, client.Housing.Own.Value.Position.Cell);

            await SendEventAsync(server, stamp++, new GameEventHouseStatus(WeenieError.HouseAbandoned));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);
            Assert.IsFalse(client.Housing.Own.HasValue);
        }

        [TestMethod]
        public async Task ContractsToldOfTogether_AreOfOneAge()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            var entries = Enumerable.Range(1, 50).Select(id => new ContractTrackerEntry((uint)id, new ContractTracker(0, (uint)id, ContractStage.DoneOrPendingRepeat, 0.0, 0.0)));
            await SendEventAsync(server, 2, new GameEventSendClientContractTrackerTable(entries.ToArray()));
            await TestWorld.ReadUntilEventAsync(client, 2);

            var tracked = client.Contracts.GetTracked();
            Assert.AreEqual(50, tracked.Length);
            Assert.AreEqual(1, tracked.Select(contract => contract.Age).Distinct().Count());
        }

        private static Task SendEventAsync<T>(ScriptedServer server, uint stamp, T ev) where T : struct, IGameEvent<T> =>
            server.SendAsync(TestMessages.CharacterEvent(Character, stamp, T.EventType, w =>
            {
                var buf = new byte[4096];
                var mw = new MessageWriter(buf);
                ev.Write(ref mw);
                w.Write(buf, 0, mw.Length);
            }));

        private static bool TryReadAction<T>(ReceivedMessage message, out T action) where T : struct, IGameAction<T>
        {
            var reader = new MessageReader(message.Data.AsSpan(12));
            return T.TryRead(ref reader, out action);
        }
    }
}
