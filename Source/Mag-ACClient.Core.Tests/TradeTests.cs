using System;
using System.IO;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Tests;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// The character's trade, kept from the events of the network tests' scripted server.
    /// </summary>
    [TestClass]
    public class TradeTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Partner = 0x500B9C6D;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        /// <summary>
        /// The trade of 02-02-2017/CatDevnull-01-30-2107-Aerbax-Citadel/pkt_2017-1-30_1485844148_log.pcap: the server's events as that capture has
        /// them, and what the retail client sent each time its player accepted.
        /// </summary>
        [TestMethod]
        public async Task AcceptingATrade_SendsWhatTheRetailClientSent()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                // With no trade open there is nothing to accept, and nothing is sent.
                Assert.IsFalse(client.Trade.IsOpen);
                Assert.IsFalse(client.Trade.Accept());

                // The character asked for the trade, and offers five items, each added at the top of its list.
                uint stamp = 2;
                await SendAsync(server, stamp++, GameEventType.RegisterTrade, writer =>
                {
                    writer.Write(Character);
                    writer.Write(Partner);
                    writer.Write(0x41C00202B6DE4953);
                });

                foreach (var item in new uint[] { 0xC84A53CE, 0xC84A4470, 0xBE842274, 0xBE79A3A1, 0xBE842266 })
                    await AddAsync(server, stamp++, item, TradeSide.Self, 0);

                await TestWorld.ReadUntilEventAsync(client, stamp - 1);
                Assert.IsTrue(client.Trade.IsOpen);
                Assert.AreEqual(Partner, client.Trade.PartnerId);
                CollectionAssert.AreEqual(new uint[] { 0xBE842266, 0xBE79A3A1, 0xBE842274, 0xC84A4470, 0xC84A53CE }, client.Trade.GetOwnItems());

                Assert.IsTrue(client.Trade.Accept());
                Assert.IsTrue(client.Trade.HasAccepted);
                Assert.AreEqual("6D9C0B50" + "5349DEB60202C041" + "02000000" + "01000000" + "01000000" + "00000000" +
                    "05000000" + "662284BE00000000" + "A1A379BE00000000" + "742284BE00000000" + "70444AC800000000" + "CE534AC800000000" + "00000000",
                    TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.AcceptTrade).WaitAsync(timeout)));

                // Both accept, the trade goes through, and the server clears it for another.
                await SendAsync(server, stamp++, GameEventType.AcceptTrade, writer => writer.Write(Character));
                await SendAsync(server, stamp++, GameEventType.AcceptTrade, writer => writer.Write(Partner));
                await TestWorld.ReadUntilEventAsync(client, stamp - 1);
                Assert.IsTrue(client.Trade.HasAccepted);
                Assert.IsTrue(client.Trade.PartnerHasAccepted);

                await SendAsync(server, stamp++, GameEventType.ResetTrade, writer => writer.Write(0u));
                await AddAsync(server, stamp++, 0xBE80BE9A, TradeSide.Self, 0);
                await TestWorld.ReadUntilEventAsync(client, stamp - 1);
                Assert.IsFalse(client.Trade.HasAccepted);
                Assert.IsFalse(client.Trade.PartnerHasAccepted);

                Assert.IsTrue(client.Trade.Accept());
                Assert.AreEqual("6D9C0B50" + "5349DEB60202C041" + "02000000" + "01000000" + "01000000" + "00000000" + "01000000" + "9ABE80BE00000000" + "00000000",
                    TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.AcceptTrade).WaitAsync(timeout)));

                // The trade is over.
                await SendAsync(server, stamp++, GameEventType.CloseTrade, writer => writer.Write((uint)WeenieError.TradeClosed));
                await TestWorld.ReadUntilEventAsync(client, stamp - 1);
                Assert.IsFalse(client.Trade.IsOpen);
                Assert.AreEqual(0, client.Trade.GetOwnItems().Length);
                Assert.IsFalse(client.Trade.Accept());

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ATrade_FollowsTheServersEvents()
        {
            const uint A = 0x80000A00;
            const uint B = 0x80000B00;
            const uint C = 0x80000C00;
            const uint X = 0x80000F00;

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                // The other player asked for this one.
                uint stamp = 2;
                await SendAsync(server, stamp++, GameEventType.RegisterTrade, writer =>
                {
                    writer.Write(Partner);
                    writer.Write(Partner);
                    writer.Write(1.5);
                });

                // An item goes where the server says, or at the end when that is past it, and is in one list once.
                await AddAsync(server, stamp++, A, TradeSide.Self, 0);
                await AddAsync(server, stamp++, B, TradeSide.Self, 5);
                await AddAsync(server, stamp++, C, TradeSide.Self, 1);
                await AddAsync(server, stamp++, A, TradeSide.Self, 0);
                await AddAsync(server, stamp++, X, TradeSide.Partner, 0);
                await AddAsync(server, stamp++, A, TradeSide.Partner, 0);
                await AddAsync(server, stamp++, X, TradeSide.Self, 0);
                await TestWorld.ReadUntilEventAsync(client, stamp - 1);
                CollectionAssert.AreEqual(new[] { A, C, B }, client.Trade.GetOwnItems());
                CollectionAssert.AreEqual(new[] { X }, client.Trade.GetPartnerItems());

                // An item leaves the list it is named in.
                await RemoveAsync(server, stamp++, C, TradeSide.Self);
                await RemoveAsync(server, stamp++, A, TradeSide.Partner);
                await TestWorld.ReadUntilEventAsync(client, stamp - 1);
                CollectionAssert.AreEqual(new[] { A, B }, client.Trade.GetOwnItems());

                // Each side accepts and takes it back, and an acceptance from nobody takes back the character's own.
                await SendAsync(server, stamp++, GameEventType.AcceptTrade, writer => writer.Write(Partner));
                await SendAsync(server, stamp++, GameEventType.AcceptTrade, writer => writer.Write(Character));
                await TestWorld.ReadUntilEventAsync(client, stamp - 1);
                Assert.IsTrue(client.Trade.HasAccepted && client.Trade.PartnerHasAccepted);

                await SendAsync(server, stamp++, GameEventType.DeclineTrade, writer => writer.Write(Partner));
                await SendAsync(server, stamp++, GameEventType.AcceptTrade, writer => writer.Write(0u));
                await TestWorld.ReadUntilEventAsync(client, stamp - 1);
                Assert.IsFalse(client.Trade.HasAccepted || client.Trade.PartnerHasAccepted);

                // An item the server won't take leaves the character's list.
                await SendAsync(server, stamp++, GameEventType.TradeFailure, writer =>
                {
                    writer.Write(B);
                    writer.Write((uint)WeenieError.TradeItemBeingTraded);
                });

                // As in the retail client, the trade keeps what it holds when the server clears the acceptances: only the trade window empties.
                await SendAsync(server, stamp++, GameEventType.AcceptTrade, writer => writer.Write(Partner));
                await SendAsync(server, stamp++, GameEventType.ClearTradeAcceptance);
                await TestWorld.ReadUntilEventAsync(client, stamp - 1);
                Assert.IsTrue(client.Trade.PartnerHasAccepted);
                CollectionAssert.AreEqual(new[] { A }, client.Trade.GetOwnItems());

                // What goes out says that the character didn't ask for the trade, and that its partner has accepted.
                Assert.IsTrue(client.Trade.Accept());
                Assert.AreEqual("6D9C0B50" + "000000000000F83F" + "02000000" + "00000000" + "01000000" + "01000000" +
                    "01000000" + "000A008000000000" + "01000000" + "000F008000000000",
                    TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.AcceptTrade).WaitAsync(timeout)));

                // A stay in the world that is over takes its trade with it.
                client.Trade.Reset();
                Assert.IsFalse(client.Trade.IsOpen);
                Assert.IsFalse(client.Trade.HasAccepted || client.Trade.PartnerHasAccepted);
                Assert.AreEqual(0, client.Trade.GetOwnItems().Length + client.Trade.GetPartnerItems().Length);

                await client.DisposeAsync();
            }
        }

        private static Task SendAsync(ScriptedServer server, uint stamp, GameEventType type, Action<BinaryWriter> write = null)
        {
            return server.SendAsync(TestMessages.CharacterEvent(Character, stamp, type, write));
        }

        private static Task AddAsync(ScriptedServer server, uint stamp, uint item, TradeSide side, uint position)
        {
            return SendAsync(server, stamp, GameEventType.AddToTrade, writer =>
            {
                writer.Write(item);
                writer.Write((uint)side);
                writer.Write(position);
            });
        }

        private static Task RemoveAsync(ScriptedServer server, uint stamp, uint item, TradeSide side)
        {
            return SendAsync(server, stamp, GameEventType.RemoveFromTrade, writer =>
            {
                writer.Write(item);
                writer.Write((uint)side);
            });
        }
    }
}
