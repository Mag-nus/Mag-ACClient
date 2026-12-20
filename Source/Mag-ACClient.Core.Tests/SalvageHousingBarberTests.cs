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
    public class SalvageHousingBarberTests
    {
        private const uint Character = TestWorld.Character;
        private static readonly TimeSpan Timeout = TestWorld.Timeout;

        [TestMethod]
        public async Task SalvageHousingAndBarberEvents_UpdateCharacterStateAndSendActions()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            uint stamp = 2;

            // Salvage action & result event.
            client.CreateTinkeringTool(0x50000010u, new[] { 0x50000011u, 0x50000012u });
            var salvageAct = await server.ReceiveActionAsync(GameActionType.CreateTinkeringTool).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(salvageAct, out GameActionCreateTinkeringTool salvageMsg));
            Assert.AreEqual(0x50000010u, salvageMsg.ToolId);
            Assert.AreEqual(2, salvageMsg.Items.Count);
            Assert.AreEqual(0x50000011u, salvageMsg.Items[0]);

            var salvageEvent = new GameEventSalvageOperationsResult(
                Skill.Salvaging,
                new[] { 0x50000012u },
                new[] { new SalvageResult(MaterialType.Steel, 7.5, 100u) },
                15);
            await SendEventAsync(server, stamp++, salvageEvent);
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);

            Assert.AreEqual(1L, client.Character.SalvageResultVersion);
            Assert.IsTrue(client.Character.LastSalvageResult.HasValue);
            Assert.AreEqual(Skill.Salvaging, client.Character.LastSalvageResult.Value.SkillUsed);
            Assert.AreEqual(1, client.Character.LastSalvageResult.Value.Results.Count);
            Assert.AreEqual(MaterialType.Steel, client.Character.LastSalvageResult.Value.Results[0].Material);
            Assert.AreEqual(15, client.Character.LastSalvageResult.Value.AugmentationBonus);

            // House data + rent time/payment updates.
            var housePos = new WorldPosition(0xA9B40019u, new Vector3(10f, 20f, 30f), Quaternion.Identity);
            var initialRent = new[] { new HousePayment(100000, 25000, 273u, "Pyreal", "Pyreals") };
            var house = new HouseData(1000u, 2000u, HouseType.Cottage, false, Array.Empty<HousePayment>(), initialRent, housePos);
            await SendEventAsync(server, stamp++, new GameEventHouseData(house));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);
            Assert.AreEqual(2000u, client.Character.House.Value.RentTime);
            Assert.AreEqual(25000, client.Character.House.Value.Rent[0].Paid);

            await SendEventAsync(server, stamp++, new GameEventUpdateRentTime(5000u));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);
            Assert.AreEqual(5000u, client.Character.House.Value.RentTime);
            Assert.AreEqual(0, client.Character.House.Value.Rent[0].Paid);

            await SendEventAsync(server, stamp++, new GameEventUpdateRentPayment(new[] { new HousePayment(100000, 50000, 273u, "Pyreal", "Pyreals") }));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);
            Assert.AreEqual(50000, client.Character.House.Value.Rent[0].Paid);

            // Slumlord profile & transaction events.
            var profile = new HouseProfile(
                101u,
                0u,
                HouseBitfield.Active,
                20,
                -1,
                -1,
                -1,
                false,
                HouseType.Cottage,
                string.Empty,
                new[] { new HousePayment(300000, 0, 273u, "Pyreal", "Pyreals") },
                initialRent);
            await SendEventAsync(server, stamp++, new GameEventHouseProfile(0x70001234u, profile));
            await SendEventAsync(server, stamp++, new GameEventHouseTransaction(2u));
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);

            Assert.AreEqual(1L, client.Character.HouseProfileVersion);
            Assert.IsTrue(client.Character.ActiveHouseProfile.HasValue);
            Assert.AreEqual(0x70001234u, client.Character.ActiveHouseProfile.Value.SlumlordId);
            Assert.AreEqual(HouseType.Cottage, client.Character.ActiveHouseProfile.Value.Profile.Type);
            Assert.AreEqual(1L, client.Character.HouseTransactionVersion);
            Assert.AreEqual(2u, client.Character.LastHouseTransaction);

            // Housing actions.
            client.QueryHouse();
            await server.ReceiveActionAsync(GameActionType.HouseQuery).WaitAsync(Timeout);
            client.QuerySlumlord(0x70001234u);
            var lordAct = await server.ReceiveActionAsync(GameActionType.QueryLord).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(lordAct, out GameActionQueryLord lordMsg));
            Assert.AreEqual(0x70001234u, lordMsg.LordId);

            client.BuyHouse(0x70001234u, new[] { 0x50000020u });
            var buyAct = await server.ReceiveActionAsync(GameActionType.BuyHouse).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(buyAct, out GameActionBuyHouse buyMsg));
            Assert.AreEqual(0x70001234u, buyMsg.SlumlordId);
            Assert.AreEqual(1, buyMsg.Items.Count);

            client.RentHouse(0x70001234u, new[] { 0x50000021u });
            var rentAct = await server.ReceiveActionAsync(GameActionType.RentHouse).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(rentAct, out GameActionRentHouse rentMsg));
            Assert.AreEqual(0x70001234u, rentMsg.SlumlordId);
            Assert.AreEqual(1, rentMsg.Items.Count);

            client.SetOpenHouseStatus(true);
            var openAct = await server.ReceiveActionAsync(GameActionType.SetOpenHouseStatus).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(openAct, out GameActionSetOpenHouseStatus openMsg));
            Assert.IsTrue(openMsg.Open);

            client.TeleToHouse();
            await server.ReceiveActionAsync(GameActionType.TeleToHouse).WaitAsync(Timeout);
            client.TeleToMansion();
            await server.ReceiveActionAsync(GameActionType.TeleToMansion).WaitAsync(Timeout);
            client.AbandonHouse();
            await server.ReceiveActionAsync(GameActionType.AbandonHouse).WaitAsync(Timeout);

            // Barber start event & finish action.
            var startBarber = new GameEventStartBarber(
                0x04000001u, 0x01000002u, 0x05000003u, 0x05000004u,
                0x05000005u, 0x05000006u, 0x05000007u, 0x05000008u,
                0x05000009u, 0x0500000Au, 0x0400000Bu, 0x0400000Cu,
                0x0400000Du, 0x02000001u, 1, 0);
            await SendEventAsync(server, stamp++, startBarber);
            await TestWorld.ReadUntilEventAsync(client, stamp - 1);

            Assert.AreEqual(1L, client.Character.BarberVersion);
            Assert.IsTrue(client.Character.ActiveBarber.HasValue);
            Assert.AreEqual(0x01000002u, client.Character.ActiveBarber.Value.HeadObject);
            Assert.AreEqual(1, client.Character.ActiveBarber.Value.Option1);

            var finish = new GameActionFinishBarber(
                0x04000001u, 0x01000012u, 0x05000013u, 0x05000004u,
                0x05000005u, 0x05000006u, 0x05000007u, 0x05000008u,
                0x05000009u, 0x0500000Au, 0x0400000Bu, 0x0400000Cu,
                0x0400000Du, 0x02000001u, 0u, 0u);
            client.FinishBarber(finish);
            var finishAct = await server.ReceiveActionAsync(GameActionType.FinishBarber).WaitAsync(Timeout);
            Assert.IsTrue(TryReadAction(finishAct, out GameActionFinishBarber finishMsg));
            Assert.AreEqual(0x01000012u, finishMsg.HeadObjectId);
            Assert.AreEqual(0u, finishMsg.Option1);
            Assert.AreEqual(0u, finishMsg.Option2);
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
