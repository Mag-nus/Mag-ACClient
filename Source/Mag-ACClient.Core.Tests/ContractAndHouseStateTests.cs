using System;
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

            Assert.AreEqual(2, client.Character.GetContracts().Length);

            var t3 = new ContractTracker(0, 303u, (ContractStage)9, 0.0, 0.0);
            await SendEventAsync(server, stamp++, new GameEventSendClientContractTracker(t3, DeleteContract: false, SetAsDisplayContract: true));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);

            Assert.AreEqual(3, client.Character.GetContracts().Length);
            Assert.AreEqual(303u, client.Character.DisplayContractId);

            await SendEventAsync(server, stamp++, new GameEventSendClientContractTracker(t3, DeleteContract: true, SetAsDisplayContract: false));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);

            Assert.AreEqual(2, client.Character.GetContracts().Length);
            Assert.AreEqual(0u, client.Character.DisplayContractId);

            client.AbandonContract(101u);
            var abandonAct = await server.ReceiveActionAsync(GameActionType.AbandonContract).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(abandonAct, out GameActionAbandonContract abandonMsg));
            Assert.AreEqual(101u, abandonMsg.ContractId);

            var housePos = new WorldPosition(0xA9B40019u, new Vector3(50f, 60f, 70f), Quaternion.Identity);
            var house = new HouseData(1000u, 2000u, HouseType.Cottage, false, Array.Empty<HousePayment>(), Array.Empty<HousePayment>(), housePos);
            await SendEventAsync(server, stamp++, new GameEventHouseData(house));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);

            Assert.IsTrue(client.Character.House.HasValue);
            Assert.AreEqual(0xA9B40019u, client.Character.House.Value.Position.Cell);

            await SendEventAsync(server, stamp++, new GameEventHouseStatus(WeenieError.HouseAbandoned));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);
            Assert.IsFalse(client.Character.House.HasValue);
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
