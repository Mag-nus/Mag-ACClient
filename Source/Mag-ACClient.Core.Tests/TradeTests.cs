using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// The character's trade, against the network tests' scripted server: kept from its events, and what is asked of it.
    /// The server's answers, and their order, are the ones in the retail captures or in ACE.
    /// </summary>
    [TestClass]
    public class TradeTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Partner = 0x500B9C6D;
        private const uint Carol = 0x50000002;
        private const uint Sword = 0x80000060;
        private const uint Notes = 0x80000061;
        private const uint Letter = 0x80000062;
        private const uint Pack = 0x80000063;
        private const uint Rock = 0x80000064;
        private const uint Gem = 0x80000065;
        private const uint NotMine = 0x80000066;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private string directory;
        private uint stamp = 2;

        [TestInitialize]
        public void MakeADirectory()
        {
            directory = Directory.CreateTempSubdirectory("mag-acclient-").FullName;
        }

        [TestCleanup]
        public void RemoveTheDirectory()
        {
            Directory.Delete(directory, true);
        }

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
                Assert.AreEqual("no trade is open", client.Trade.Accept());

                // The character asked for the trade, and offers five items, each added at the top of its list.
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

                Assert.IsNull(client.Trade.Accept());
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

                Assert.IsNull(client.Trade.Accept());
                Assert.AreEqual("6D9C0B50" + "5349DEB60202C041" + "02000000" + "01000000" + "01000000" + "00000000" + "01000000" + "9ABE80BE00000000" + "00000000",
                    TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.AcceptTrade).WaitAsync(timeout)));

                // The trade is over.
                await SendAsync(server, stamp++, GameEventType.CloseTrade, writer => writer.Write((uint)WeenieError.TradeClosed));
                await TestWorld.ReadUntilEventAsync(client, stamp - 1);
                Assert.IsFalse(client.Trade.IsOpen);
                Assert.AreEqual(0, client.Trade.GetOwnItems().Length);
                Assert.AreEqual("no trade is open", client.Trade.Accept());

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
                await SendAsync(server, stamp++, GameEventType.RegisterTrade, writer =>
                {
                    writer.Write(Partner);
                    writer.Write(Partner);
                    writer.Write(1.5);
                });

                // An item goes where the server says, or at the end when that is past it, and is in a list once.
                // The retail client's window doesn't look whether the other side offers it too.
                await AddAsync(server, stamp++, A, TradeSide.Self, 0);
                await AddAsync(server, stamp++, B, TradeSide.Self, 5);
                await AddAsync(server, stamp++, C, TradeSide.Self, 1);
                await AddAsync(server, stamp++, A, TradeSide.Self, 0);
                await AddAsync(server, stamp++, X, TradeSide.Partner, 0);
                await AddAsync(server, stamp++, A, TradeSide.Partner, 0);
                await AddAsync(server, stamp++, X, TradeSide.Self, 0);
                await TestWorld.ReadUntilEventAsync(client, stamp - 1);
                CollectionAssert.AreEqual(new[] { X, A, C, B }, client.Trade.GetOwnItems());
                CollectionAssert.AreEqual(new[] { A, X }, client.Trade.GetPartnerItems());

                // An item leaves the list it is named in.
                await RemoveAsync(server, stamp++, C, TradeSide.Self);
                await RemoveAsync(server, stamp++, A, TradeSide.Partner);
                await TestWorld.ReadUntilEventAsync(client, stamp - 1);
                CollectionAssert.AreEqual(new[] { X, A, B }, client.Trade.GetOwnItems());
                CollectionAssert.AreEqual(new[] { X }, client.Trade.GetPartnerItems());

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

                // A change to what is offered takes back the acceptance.
                await SendAsync(server, stamp++, GameEventType.AcceptTrade, writer => writer.Write(Partner));
                await AddAsync(server, stamp++, C, TradeSide.Partner, 0);
                await TestWorld.ReadUntilEventAsync(client, stamp - 1);
                Assert.IsFalse(client.Trade.PartnerHasAccepted);

                // When a trade both have accepted doesn't go through, nothing is offered any more, and there is nothing to accept.
                await SendAsync(server, stamp++, GameEventType.AcceptTrade, writer => writer.Write(Partner));
                await SendAsync(server, stamp++, GameEventType.ClearTradeAcceptance);
                await TestWorld.ReadUntilEventAsync(client, stamp - 1);
                Assert.IsFalse(client.Trade.PartnerHasAccepted);
                Assert.AreEqual(0, client.Trade.GetOwnItems().Length + client.Trade.GetPartnerItems().Length);
                Assert.AreEqual("nothing is offered", client.Trade.Accept());

                // The retail client only empties its window then. The trade it sends back still has all of it, so with one item offered again the
                // two don't have as many, and what goes out says so in place of the trade.
                await AddAsync(server, stamp++, A, TradeSide.Self, 0);
                await TestWorld.ReadUntilEventAsync(client, stamp - 1);
                Assert.IsNull(client.Trade.Accept());
                Assert.AreEqual("00000000" + "000000000000F0BF" + "00000000" + "00000000" + "00000000" + "00000000" + "00000000" + "00000000",
                    TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.AcceptTrade).WaitAsync(timeout)));
                Assert.AreEqual("the character has accepted already", client.Trade.Accept());

                // With all offered again they have. What goes out says that the character didn't ask for the trade, and that its partner has
                // accepted, which it had before.
                await AddAsync(server, stamp++, X, TradeSide.Partner, 0);
                await AddAsync(server, stamp++, C, TradeSide.Partner, 0);
                await TestWorld.ReadUntilEventAsync(client, stamp - 1);
                Assert.IsNull(client.Trade.Accept());
                Assert.AreEqual("6D9C0B50" + "000000000000F83F" + "02000000" + "00000000" + "01000000" + "01000000" +
                    "01000000" + "000A008000000000" + "02000000" + "000C008000000000" + "000F008000000000",
                    TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.AcceptTrade).WaitAsync(timeout)));

                // A stay in the world that is over takes its trade with it.
                client.Trade.Reset();
                Assert.IsFalse(client.Trade.IsOpen);
                Assert.IsFalse(client.Trade.HasAccepted || client.Trade.PartnerHasAccepted);
                Assert.AreEqual(0, client.Trade.GetOwnItems().Length + client.Trade.GetPartnerItems().Length);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_TradesFromStartToEnd()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(trade.current(), trade.close())
                    print(trade.add('Sword'))
                    print(trade.decline())
                    print(trade.reset())
                    print(trade.open('Crier'))
                    print(trade.open(character.id()))
                    print(trade.open('Carol'))
                    print(trade.open('Bob*'))
                    print(trade.open('Bob*'))
                    print(trade.open(world.find('Carol')))
                    print(trade.accept())
                    print(trade.add('Sword'))
                    print(trade.add('Sword'))
                    print(trade.add('Notes'))
                    print(trade.add('Letter'))
                    print(trade.add('Hat'))
                    print(trade.add(0x80000066))
                    print(trade.add('Pack'))
                    print(trade.add('Pack'))
                    print(use('Gem'))
                    local now = trade.current()
                    print(now.player, now.player_id, #now.own_items, now.own_items[1].name, now.partner_items[1].id, now.partner_items[1].name, now.accepted, now.partner_accepted)
                    print(trade.accept())
                    print(trade.accept())
                    print(trade.current().accepted, trade.decline(), trade.current().accepted)
                    print(trade.reset())
                    print(#trade.current().own_items, trade.current().partner_items[1])
                    print(trade.close())
                    print(trade.current())");

                // Carol doesn't trade, which the server says with an error.
                Assert.AreEqual("02000050", await ReceiveAsync(server, GameActionType.OpenTradeNegotiations));
                await SendAsync(server, stamp++, GameEventType.WeenieError, writer => writer.Write((uint)WeenieError.TradeIgnoringRequests));

                // An error about the last trade doesn't end the wait for the next.
                Assert.AreEqual("6D9C0B50", await ReceiveAsync(server, GameActionType.OpenTradeNegotiations));
                await SendAsync(server, stamp++, GameEventType.WeenieError, writer => writer.Write((uint)WeenieError.TradeClosed));
                await OpenedAsync(server);
                await AddAsync(server, stamp++, 0x80000F00, TradeSide.Partner, 0);

                Assert.AreEqual("60000080" + "00000000", await ReceiveAsync(server, GameActionType.AddToTrade));
                await AddAsync(server, stamp++, Sword, TradeSide.Self, 0);

                // What the server won't have, with a line and without one.
                Assert.AreEqual("61000080" + "00000000", await ReceiveAsync(server, GameActionType.AddToTrade));
                await SendAsync(server, stamp++, GameEventType.CommunicationTransientString, writer => writer.WriteString16L("You cannot trade that!"));
                await FailAsync(server, Notes, WeenieError.AttunedItem);
                Assert.AreEqual("62000080" + "00000000", await ReceiveAsync(server, GameActionType.AddToTrade));
                await FailAsync(server, Letter, WeenieError.None);

                // What is in a pack is offered, and not the pack.
                Assert.AreEqual("64000080" + "00000000", await ReceiveAsync(server, GameActionType.AddToTrade));
                Assert.AreEqual("65000080" + "00000000", await ReceiveAsync(server, GameActionType.AddToTrade));
                await AddAsync(server, stamp++, Rock, TradeSide.Self, 0);
                await AddAsync(server, stamp++, Gem, TradeSide.Self, 0);

                await ReceiveAsync(server, GameActionType.AcceptTrade);
                Assert.AreEqual(string.Empty, await ReceiveAsync(server, GameActionType.DeclineTrade));
                await SendAsync(server, stamp++, GameEventType.DeclineTrade, writer => writer.Write(Character));
                Assert.AreEqual(string.Empty, await ReceiveAsync(server, GameActionType.ResetTrade));
                await SendAsync(server, stamp++, GameEventType.ResetTrade, writer => writer.Write(Character));
                Assert.AreEqual(string.Empty, await ReceiveAsync(server, GameActionType.CloseTradeNegotiations));
                await SendAsync(server, stamp++, GameEventType.CloseTrade, writer => writer.Write((uint)WeenieError.TradeClosed));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "nil\ttrue",
                    "false\tno trade is open",
                    "false\tno trade is open",
                    "false\tno trade is open",
                    "false\tno player nearby is called 'Crier'",
                    "false\tFirst isn't another player",
                    "false\tTradeIgnoringRequests",
                    "true",
                    "true",
                    "false\tYou are already trading with someone else.",
                    "true",
                    "true",
                    "false\tnothing the character carries, and doesn't offer yet, is called 'Sword'",
                    "false\tYou cannot trade that!",
                    "false\tThe server refused, and gave no reason",
                    "false\tnothing the character carries, and doesn't offer yet, is called 'Hat'",
                    "false\tYou can only trade items you are carrying",
                    "true",
                    "false\tThere is nothing in the Pack to offer",
                    "false\tYou cannot use the Gem because you are trading it",
                    "Bob the Trader\t1342938221\t3\tGem\t2147487488\tnil\tfalse\tfalse",
                    "true",
                    "false\tthe character has accepted already",
                    "true\ttrue\tfalse",
                    "true",
                    "0\tnil",
                    "true",
                    "nil",
                }, printed, string.Join("\n", printed));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ATradeThatGoesThrough_IsToldToTheScript()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                // The error that says so is chat too, and reaches both.
                var log = new NamedLog();
                var script = Start(client, log, @"
                    on('chat', function(e) print('chat', e.kind, e.error) end)
                    on('trade', function(e)
                        print('trade', e.kind)
                        if e.kind == 'reset' then logout() end
                    end)
                    print('ready')");

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: ready"), "the script to be listening");
                await OpenedAsync(server);
                await SendAsync(server, stamp++, GameEventType.WeenieError, writer => writer.Write((uint)WeenieError.TradeComplete));
                await SendAsync(server, stamp++, GameEventType.ResetTrade, writer => writer.Write(0u));
                await script.Completion.WaitAsync(timeout);

                CollectionAssert.AreEquivalent(new[] { "ready", "trade\topened", "trade\tcompleted", "chat\terror\tTradeComplete", "trade\treset" }, Printed(log));
                Assert.IsTrue(client.Trade.IsOpen);

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// The example in site/scripting/players.md.
        /// </summary>
        [TestMethod]
        public async Task AScript_WaitsUntilTheOtherPlayerHasAccepted()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    if trade.open('Bob the Trader') and trade.add('Not*') and trade.accept() then
                        local event
                        repeat event = wait_for('trade', 60) until not event or event.kind == 'completed'
                        print(event and 'traded' or ""Bob didn't accept"")
                        trade.close()
                    end");

                await ReceiveAsync(server, GameActionType.OpenTradeNegotiations);
                await OpenedAsync(server);
                Assert.AreEqual("61000080" + "00000000", await ReceiveAsync(server, GameActionType.AddToTrade));
                await AddAsync(server, stamp++, Notes, TradeSide.Self, 0);
                await ReceiveAsync(server, GameActionType.AcceptTrade);
                await SendAsync(server, stamp++, GameEventType.AcceptTrade, writer => writer.Write(Character));
                await SendAsync(server, stamp++, GameEventType.AcceptTrade, writer => writer.Write(Partner));

                // ACE takes half a second to carry it out.
                await Task.Delay(500);
                await SendAsync(server, stamp++, GameEventType.WeenieError, writer => writer.Write((uint)WeenieError.TradeComplete));
                await SendAsync(server, stamp++, GameEventType.ResetTrade, writer => writer.Write(0u));
                await ReceiveAsync(server, GameActionType.CloseTradeNegotiations);
                await SendAsync(server, stamp++, GameEventType.CloseTrade, writer => writer.Write((uint)WeenieError.TradeClosed));

                await script.Completion.WaitAsync(timeout);
                CollectionAssert.AreEqual(new[] { "traded" }, Printed(log));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ATradeTakesPeace_AndEndsWhatWaitsForIt()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                Assert.IsNull(client.Combat.SetMode(CombatMode.Melee));
                Assert.AreEqual(UseResult.Declined("You need to be in peace mode to trade."), await client.ItemUse.OpenTradeAsync(Partner).WaitAsync(timeout));
                Assert.IsNull(client.Combat.SetMode(CombatMode.NonCombat));

                // Using a player that can't be used otherwise is the same.
                var opening = client.ItemUse.UseAsync(Partner);
                Assert.AreEqual("6D9C0B50", await ReceiveAsync(server, GameActionType.OpenTradeNegotiations));
                await OpenedAsync(server);
                Assert.IsTrue((await opening.WaitAsync(timeout)).Succeeded);

                // The other player closes the trade before the server has answered about the sword.
                var offering = client.Trade.OfferAsync(Sword);
                await ReceiveAsync(server, GameActionType.AddToTrade);
                CollectionAssert.AreEqual(new[] { Sword }, client.Trade.GetOwnItems());
                await SendAsync(server, stamp++, GameEventType.CloseTrade, writer => writer.Write((uint)WeenieError.TradeClosed));
                Assert.AreEqual(UseResult.Refused("the trade was closed"), await offering.WaitAsync(timeout));
                Assert.AreEqual(0, client.Trade.GetOwnItems().Length);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ATradeCloses_WhenThePartnerIsTooFarOff()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                await OpenedAsync(server);
                await WorldScript.WaitForAsync(() => client.Trade.IsOpen, "the trade to open");

                // 6 m is within the 5 m that the retail client allows, once the thickness of the two is taken off.
                await server.SendAsync(TestMessages.PositionUpdate(Partner, TestWorld.Here, new Vector3(7, 1, 1), instance: 1, position: 5, teleport: 1), GameMessageGroup.SmartboxQueue);
                await Task.Delay(1500);
                Assert.IsTrue(client.Trade.IsOpen);

                await server.SendAsync(TestMessages.PositionUpdate(Partner, TestWorld.Here, new Vector3(9, 1, 1), instance: 1, position: 6, teleport: 1), GameMessageGroup.SmartboxQueue);
                await ReceiveAsync(server, GameActionType.CloseTradeNegotiations);
                await SendAsync(server, stamp++, GameEventType.CloseTrade, writer => writer.Write((uint)WeenieError.TradeClosed));
                await WorldScript.WaitForAsync(() => !client.Trade.IsOpen, "the trade to close");

                // A partner that goes out of the world is out of reach too.
                await OpenedAsync(server);
                await WorldScript.WaitForAsync(() => client.Trade.IsOpen, "the trade to open");
                await server.SendAsync(TestMessages.ObjectDelete(Partner, 1), GameMessageGroup.SmartboxQueue);
                await ReceiveAsync(server, GameActionType.CloseTradeNegotiations);

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// Enters the world with a sword, notes, a letter, and a pack with a rock and a gem in it, and two players and a crier nearby.
        /// </summary>
        private static async Task EnterAsync(ScriptedServer server, GameClient client)
        {
            await TestWorld.EnterAsync(server, client);
            await TestWorld.GiveRoomAsync(server, client);

            await server.SendAsync(TestMessages.ItemCreate(Sword, "Sword", Character), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Notes, "Notes", Character, stackSize: 5, maxStackSize: 100), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Letter, "Letter", Character), GameMessageGroup.SmartboxQueue);

            var pack = TestWorld.Describe(Pack, "Pack", Vector3.Zero, ObjectDescriptionFlag.Openable, instance: 1);
            await server.SendAsync(RecordingSender.Write(pack with
            {
                Physics = pack.Physics with { Position = null },
                Weenie = pack.Weenie with { Type = ItemType.Container, ItemsCapacity = 24, ContainerId = Character },
            }), GameMessageGroup.SmartboxQueue);

            await server.SendAsync(TestMessages.ItemCreate(Rock, "Rock", Pack), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Gem, "Gem", Pack, usable: Usable.Contained), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(NotMine, "Rock", 0x70000001), GameMessageGroup.SmartboxQueue);

            await server.SendAsync(Around(Partner, "Bob the Trader", ObjectDescriptionFlag.Player | ObjectDescriptionFlag.Stuck), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(Around(Carol, "Carol", ObjectDescriptionFlag.Player | ObjectDescriptionFlag.Stuck), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(Around(0x70000061, "Crier", ObjectDescriptionFlag.Stuck), GameMessageGroup.SmartboxQueue);
            await WorldScript.WaitForAsync(() => client.Objects.Contains(NotMine) && client.Objects.Contains(0x70000061), "the things and who is around");
        }

        private static byte[] Around(uint id, string name, ObjectDescriptionFlag flags)
        {
            var around = TestWorld.Describe(id, name, new Vector3(2, 1, 1), flags, instance: 1);
            return RecordingSender.Write(around with { Weenie = around.Weenie with { Usable = Usable.No } });
        }

        private Task OpenedAsync(ScriptedServer server)
        {
            return SendAsync(server, stamp++, GameEventType.RegisterTrade, writer =>
            {
                writer.Write(Character);
                writer.Write(Partner);
                writer.Write(1.5);
            });
        }

        private Task FailAsync(ScriptedServer server, uint item, WeenieError reason)
        {
            return SendAsync(server, stamp++, GameEventType.TradeFailure, writer =>
            {
                writer.Write(item);
                writer.Write((uint)reason);
            });
        }

        private static async Task<string> ReceiveAsync(ScriptedServer server, GameActionType action)
        {
            return TestWorld.Arguments(await server.ReceiveActionAsync(action).WaitAsync(timeout));
        }

        /// <summary>
        /// Starts a script, and gives it the server's messages as whoever runs a script does.
        /// </summary>
        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "trade.lua");
            File.WriteAllText(path, source);

            var script = new Script(client, path, log.Create("script"));

            _ = Task.Run(async () =>
            {
                await foreach (var message in client.Messages.ReadAllAsync())
                    script.OnMessage(message);
            });

            script.Start();
            return script;
        }

        /// <summary>
        /// What a script printed, without what the engine logs when it starts and ends.
        /// </summary>
        private static string[] Printed(NamedLog log)
        {
            return log.Entries.Where(entry => !entry.Contains(": Script ")).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToArray();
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
