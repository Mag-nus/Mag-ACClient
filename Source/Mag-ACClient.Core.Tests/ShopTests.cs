using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Buying from and selling to a vendor, against the network tests' scripted server.
    /// The server's answers, and their order, are the ones in the retail captures.
    /// </summary>
    [TestClass]
    public class ShopTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Shopkeeper = 0x70000060;
        private const uint Crier = 0x70000061;
        private const uint Corpse = 0x80000050;
        private const uint Sword = 0x80000060;
        private const uint Rock = 0x80000061;
        private const uint Notes = 0x80000062;
        private const uint Pack = 0x80000063;
        private const uint Taper = 0x80000090;
        private const uint Helmet = 0x80000091;
        private const uint Robe = 0x80000092;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private static readonly VendorProfile trade = new VendorProfile(ItemType.MeleeWeapon | ItemType.PromissoryNote | ItemType.Container, 0, 5000, DealsMagic: true,
            BuyPrice: 0.8f, SellPrice: 1.4f, 0, 0, string.Empty);

        private static readonly ItemProfile[] stock =
        {
            ForSale(Taper, "Taper", 10, stackSize: 1, maxStackSize: 1000),
            ForSale(Helmet, "Helmet", 33, amount: 3),
            ForSale(Robe, "Robe", 5000),
        };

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

        [TestMethod]
        public async Task AScript_BuysAndSells()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(vendor.current(), #vendor.items(), vendor.close())
                    print(vendor.buy('Taper'))
                    print(vendor.sell('Sword'))
                    print(vendor.price('Sword'))
                    print(vendor.open('Shop*'))
                    local shop = vendor.current()
                    print(shop.name, shop.money, shop.currency, shop.currency_wcid)
                    for _, item in ipairs(vendor.items()) do print(item.name, item.cost, item.amount, item.value) end
                    print(vendor.price('Sword'), vendor.price('Trade Note'))
                    print(vendor.price('Rock'))
                    print(vendor.price('Hat'))
                    print(vendor.buy('Taper', { amount = 10 }))
                    print(vendor.current().money)
                    print(vendor.buy('Robe'))
                    print(vendor.buy('Helmet', { amount = 4 }))
                    print(vendor.buy('Taper', { amount = 5001 }))
                    print(vendor.buy('Hat'))
                    print(vendor.sell({ inventory.find('Sword'), inventory.find('Trade Note') }))
                    print(vendor.sell('Rock'))
                    print(vendor.sell({}))
                    print(vendor.sell(vendor.items()[1]))
                    print(pcall(vendor.sell, { 'Rock' }))
                    print(pcall(vendor.buy, 'Taper', { amount = 0 }))
                    print(vendor.open('Town Crier'))
                    print(vendor.open(world.find('Town Crier')))
                    print(world.find('Shopkeeper').use_radius, world.find('Town Crier').use_radius)
                    print(vendor.close(), vendor.current())");

                Assert.AreEqual("60000070", await ReceiveAsync(server, GameActionType.Use));
                await ShowAsync(server, trade, stock);
                await AnswerUseAsync(server);

                // The vendor, how many things, of each how many and which, and what it is paid with in place of pyreals.
                Assert.AreEqual("60000070" + "01000000" + "0A000000" + "90000080" + "00000000", await ReceiveAsync(server, GameActionType.Buy));
                await HaveMoneyAsync(server, client, 860);
                await ShowAsync(server, trade, stock);
                await AnswerUseAsync(server);

                // All in one sale, and the stack whole.
                Assert.AreEqual("60000070" + "02000000" + "01000000" + "60000080" + "05000000" + "62000080", await ReceiveAsync(server, GameActionType.Sell));
                await server.SendAsync(TestMessages.ItemRemoved(Sword));
                await server.SendAsync(TestMessages.ItemRemoved(Notes));
                await ShowAsync(server, trade, stock);
                await AnswerUseAsync(server);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "nil\t0\ttrue",
                    "false\tNo shop is open",
                    "false\tNo shop is open",
                    "nil\tNo shop is open",
                    "true",
                    "Shopkeeper\t1000\tnil\tnil",
                    "Taper\t14\tnil\t10",
                    "Helmet\t47\t3\t33",
                    "Robe\t7000\tnil\t5000",
                    "80\t500",
                    "nil\tThat item cannot be sold here",
                    "nil\tnothing the character carries is called 'Hat'",
                    "true",
                    "860",
                    "false\tYou don't have enough money",
                    "false\tThe vendor has 3 of the Helmet",
                    "false\tI can't possibly sell you that much! Please be a little more reasonable.",
                    "false\tnothing in the shop is called 'Hat'",
                    "true",
                    "false\tRock: That item cannot be sold here",
                    "false\tThere is nothing to sell",
                    "false\tThe client doesn't know of that object.",
                    "false\tbad argument #1 to 'vendor.sell' (an item, or a list of items expected, got table)",
                    "false\tbad argument #2 to 'vendor.buy' (amount as a whole number from 1 expected, got table)",
                    "false\tno vendor nearby is called 'Town Crier'",
                    "false\tThe Town Crier isn't a vendor",
                    "2\t2",
                    "true\tnil",
                }, printed, string.Join("\n", printed));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ARefusal_IsTheServersOwnLine()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                await OpenAsync(server, client, trade);

                // Refused, the shop isn't shown anew. The failure names the vendor.
                var selling = client.Shop.SellAsync(new[] { Sword });
                await ReceiveAsync(server, GameActionType.Sell);
                await SayAsync(server, "This item cannot be sold.");
                await RefuseAsync(server);
                await AnswerUseAsync(server);
                Assert.AreEqual("This item cannot be sold.", (await selling.WaitAsync(timeout)).Message);
                Assert.AreEqual(Shopkeeper, client.Shop.VendorId);

                // The answer may also come before it.
                selling = client.Shop.SellAsync(new[] { Sword });
                await ReceiveAsync(server, GameActionType.Sell);
                await AnswerUseAsync(server);
                await RefuseAsync(server);
                Assert.AreEqual("The vendor refused, and gave no reason", (await selling.WaitAsync(timeout)).Message);

                // A part of a sale refused: the shop is shown anew, and the line says so.
                selling = client.Shop.SellAsync(new[] { Sword, Notes });
                await ReceiveAsync(server, GameActionType.Sell);
                await SayAsync(server, "The item is unsellable.");
                await ShowAsync(server, trade, stock);
                await AnswerUseAsync(server);
                Assert.AreEqual("The item is unsellable.", (await selling.WaitAsync(timeout)).Message);

                // What it said then isn't about the next.
                var buying = client.Shop.BuyAsync(new[] { new ItemProfile(1, Taper) });
                await ReceiveAsync(server, GameActionType.Buy);
                await AnswerUseAsync(server);
                await ShowAsync(server, trade, stock);
                Assert.IsTrue((await buying.WaitAsync(timeout)).Succeeded);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task PartOfAStack_IsSplitOff_AndSold()
        {
            const uint Bundle = 0x80000070;

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                await OpenAsync(server, client, trade);

                Assert.AreEqual(5u, client.Objects.TryGet(Notes, out var notes) ? notes.StackSize : 0);
                Assert.IsFalse((await client.Shop.SellPartAsync(Notes, 6).WaitAsync(timeout)).Sent);
                StringAssert.StartsWith((await client.Shop.SellPartAsync(Rock, 1).WaitAsync(timeout)).Message, "Rock: ");

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(vendor.sell('Trade Note', { amount = 4 }))
                    print(vendor.sell('Trade Note', { amount = 1 }))
                    print(vendor.sell('Trade Note', { amount = 1 }))
                    print(pcall(vendor.sell, { inventory.find('Sword'), inventory.find('Rock') }, { amount = 1 }))");

                // Four of the five go to a stack of their own, in the main pack, and that is sold.
                Assert.AreEqual("62000080" + "01000050" + "00000000" + "04000000", await ReceiveAsync(server, GameActionType.StackableSplitToContainer));
                await server.SendAsync(TestMessages.ItemCreate(Bundle, "Trade Note", Character, stackSize: 4, maxStackSize: 100, value: 400, type: ItemType.PromissoryNote,
                    classId: notes.Weenie.ClassId), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Bundle, Character));
                await server.SendAsync(TestMessages.StackSize(1, Notes, 1, 100));

                Assert.AreEqual("60000070" + "01000000" + "04000000" + "70000080", await ReceiveAsync(server, GameActionType.Sell));
                await server.SendAsync(TestMessages.ItemRemoved(Bundle));
                await ShowAsync(server, trade, stock);
                await AnswerUseAsync(server);

                // One of one is all of it, which is sold as it is.
                Assert.AreEqual("60000070" + "01000000" + "01000000" + "62000080", await ReceiveAsync(server, GameActionType.Sell));
                await server.SendAsync(TestMessages.ItemRemoved(Notes));
                await ShowAsync(server, trade, stock);
                await AnswerUseAsync(server);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[] { "true", "true", "false\tnothing the character carries is called 'Trade Note'" }, printed.Take(3).ToArray(), string.Join("\n", printed));
                StringAssert.Contains(printed[3], "one item, for an amount of it expected");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task OnlyOneRequest_IsMadeAtATime()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                await OpenAsync(server, client, trade);

                var buying = client.Shop.BuyAsync(new[] { new ItemProfile(1, Taper), new ItemProfile(1, Helmet), new ItemProfile(2, Taper) });

                // The same thing twice is one line of the purchase.
                Assert.AreEqual("60000070" + "02000000" + "03000000" + "90000080" + "01000000" + "91000080" + "00000000", await ReceiveAsync(server, GameActionType.Buy));

                Assert.IsFalse((await client.Shop.SellAsync(new[] { Sword }).WaitAsync(timeout)).Sent);
                Assert.IsFalse((await client.Inventory.DropAsync(Rock).WaitAsync(timeout)).Outcome == InventoryOutcome.Moved);

                await ShowAsync(server, trade, stock);
                Assert.IsFalse(buying.IsCompleted, "The server hasn't answered yet.");
                await AnswerUseAsync(server);
                Assert.IsTrue((await buying.WaitAsync(timeout)).Succeeded);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task WhatIsBought_NeedsRoomInTheMainPack()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client, items: 5);
                await OpenAsync(server, client, trade);

                // Three things and a pack are in the main pack, and the pack has a place of its own: two more fit.
                Assert.AreEqual("You must empty some slots in your backpack first", (await client.Shop.BuyAsync(new[] { new ItemProfile(3, Helmet) }).WaitAsync(timeout)).Message);

                // However many of what stacks there are, they take one place.
                var buying = client.Shop.BuyAsync(new[] { new ItemProfile(30, Taper), new ItemProfile(1, Helmet) });
                await ReceiveAsync(server, GameActionType.Buy);
                await ShowAsync(server, trade, stock);
                await AnswerUseAsync(server);
                Assert.IsTrue((await buying.WaitAsync(timeout)).Succeeded);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task APackWithThingsInIt_IsNotSold()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                await OpenAsync(server, client, trade);
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Rock, Pack));
                await WorldScript.WaitForAsync(() => client.Objects.GetContents(Pack).Count == 1, "the rock to be in the pack");

                Assert.AreEqual("Pack: Cannot sell container that isn't empty", (await client.Shop.SellAsync(new[] { Pack }).WaitAsync(timeout)).Message);

                // A player's shopping list goes as it is, even with nothing else on it: the server is the one to leave the pack out.
                var selling = client.Shop.SellListedAsync(new[] { Pack });
                await ReceiveAsync(server, GameActionType.Sell);
                await SayAsync(server, "You cannot sell that! The Pack must be empty.");
                await ShowAsync(server, trade, stock);
                await AnswerUseAsync(server);
                Assert.AreEqual("You cannot sell that! The Pack must be empty.", (await selling.WaitAsync(timeout)).Message);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AVendorsOwnCurrency_IsCountedWithoutTheLastPayment()
        {
            var tokens = trade with { SellPrice = 1, CurrencyClassId = 20630, CurrencyAmount = 50, CurrencyName = "Tokens" };

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                await OpenAsync(server, client, tokens);
                Assert.AreEqual(50, client.Shop.Money);

                var buying = client.Shop.BuyAsync(new[] { new ItemProfile(2, Taper) });
                Assert.AreEqual("60000070" + "01000000" + "02000000" + "90000080" + "96500000", await ReceiveAsync(server, GameActionType.Buy));

                // The number that the server sends with the answer still has the payment in it.
                await ShowAsync(server, tokens, stock);
                await AnswerUseAsync(server);
                Assert.IsTrue((await buying.WaitAsync(timeout)).Succeeded);
                Assert.AreEqual(30, client.Shop.Money);
                Assert.AreEqual("You don't have enough money", (await client.Shop.BuyAsync(new[] { new ItemProfile(1, Helmet) }).WaitAsync(timeout)).Message);

                // A sale that is answered after it has the number right.
                var selling = client.Shop.SellAsync(new[] { Sword });
                await ReceiveAsync(server, GameActionType.Sell);
                await ShowAsync(server, tokens with { CurrencyAmount = 30 }, stock);
                await AnswerUseAsync(server);
                Assert.IsTrue((await selling.WaitAsync(timeout)).Succeeded);
                Assert.AreEqual(30, client.Shop.Money);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task WhatIsForSale_MayBeShownAfterTheAnswer()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var opening = client.Shop.OpenAsync(Shopkeeper);
                await ReceiveAsync(server, GameActionType.Use);
                await AnswerUseAsync(server);
                await Task.Delay(300);
                Assert.IsFalse(opening.IsCompleted);

                await ShowAsync(server, trade, stock);
                Assert.IsTrue((await opening.WaitAsync(timeout)).Succeeded);
                Assert.AreEqual(3, client.Shop.Items.Count);

                // One that is open already isn't used again.
                Assert.IsTrue((await client.Shop.OpenAsync(Shopkeeper).WaitAsync(timeout)).Succeeded);

                client.Shop.Close();
                opening = client.Shop.OpenAsync(Shopkeeper);
                await ReceiveAsync(server, GameActionType.Use);
                await AnswerUseAsync(server);

                // It never shows it.
                Assert.AreEqual("The Shopkeeper didn't show what it sells", (await opening.WaitAsync(timeout)).Message);
                Assert.AreEqual(0u, client.Shop.VendorId);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AShop_ClosesWhenTheCharacterLeavesIt()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                // It opens a corpse, and the corpse is left when the shop opens.
                var opening = client.Container.OpenAsync(Corpse);
                await ReceiveAsync(server, GameActionType.Use);
                await server.SendAsync(TestMessages.ViewContents(Character, stamp++, Corpse));
                await AnswerUseAsync(server);
                Assert.IsTrue((await opening.WaitAsync(timeout)).Succeeded);

                await OpenAsync(server, client, trade);
                Assert.AreEqual("50000080", await ReceiveAsync(server, GameActionType.NoLongerViewingContents));
                Assert.AreEqual(0u, client.Container.OpenId);
                Assert.AreEqual(Shopkeeper, client.Shop.VendorId);

                // In reach it stays open.
                await Task.Delay(1500);
                Assert.AreEqual(Shopkeeper, client.Shop.VendorId);

                // Opening a corpse closes the shop.
                opening = client.Container.OpenAsync(Corpse);
                await ReceiveAsync(server, GameActionType.Use);
                await server.SendAsync(TestMessages.ViewContents(Character, stamp++, Corpse));
                await AnswerUseAsync(server);
                Assert.IsTrue((await opening.WaitAsync(timeout)).Succeeded);
                Assert.AreEqual(0u, client.Shop.VendorId);

                // The vendor is moved here, and not the character, which comes to the same.
                await OpenAsync(server, client, trade);
                await server.SendAsync(TestMessages.PositionUpdate(Shopkeeper, TestWorld.Here, new Vector3(9, 1, 1), instance: 1, position: 5, teleport: 1), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Shop.VendorId == 0, "the shop to close");
                Assert.IsNull(client.Shop.Profile);
                Assert.AreEqual(0, client.Shop.Items.Count);
                Assert.AreEqual(0, client.Shop.Money);

                // A vendor that goes out of the world takes its shop with it.
                await server.SendAsync(TestMessages.PositionUpdate(Shopkeeper, TestWorld.Here, new Vector3(2, 1, 1), instance: 1, position: 6, teleport: 1), GameMessageGroup.SmartboxQueue);
                await OpenAsync(server, client, trade);
                await server.SendAsync(TestMessages.ObjectDelete(Shopkeeper, 1), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Shop.VendorId == 0, "the shop to close");

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// Enters the world with 1000 pyreals, a sword, a rock, five trade notes and an empty pack, and a vendor, a crier and a corpse nearby.
        /// </summary>
        /// <param name="items">How many things the main pack has room for.</param>
        private async Task EnterAsync(ScriptedServer server, GameClient client, byte items = 102)
        {
            await TestWorld.EnterAsync(server, client);
            await TestWorld.GiveRoomAsync(server, client, items);
            await HaveMoneyAsync(server, client, 1000);

            await server.SendAsync(TestMessages.ItemCreate(Sword, "Sword", Character, value: 101, type: ItemType.MeleeWeapon), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Rock, "Rock", Character, value: 5), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Notes, "Trade Note", Character, stackSize: 5, maxStackSize: 100, value: 500, type: ItemType.PromissoryNote),
                GameMessageGroup.SmartboxQueue);

            var pack = TestWorld.Describe(Pack, "Pack", Vector3.Zero, ObjectDescriptionFlag.Openable, instance: 1);
            await server.SendAsync(RecordingSender.Write(pack with
            {
                Physics = pack.Physics with { Position = null },
                Weenie = pack.Weenie with { Type = ItemType.Container, ItemsCapacity = 24, ContainerId = Character, Value = 100 },
            }), GameMessageGroup.SmartboxQueue);

            await server.SendAsync(Around(Shopkeeper, "Shopkeeper", ItemType.Creature, ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Vendor), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(Around(Crier, "Town Crier", ItemType.Creature, ObjectDescriptionFlag.Stuck), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(Around(Corpse, "Corpse of Drudge", ItemType.Container, ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Openable | ObjectDescriptionFlag.Corpse),
                GameMessageGroup.SmartboxQueue);

            await WorldScript.WaitForAsync(() => client.Objects.Contains(Pack) && client.Objects.Contains(Corpse), "the things and what is around");
        }

        private async Task HaveMoneyAsync(ScriptedServer server, GameClient client, int pyreals)
        {
            await server.SendAsync(TestMessages.PrivateUpdate((uint)GameMessageOpcode.PrivateUpdatePropertyInt, (byte)stamp, (uint)PropertyInt.CoinValue, writer => writer.Write(pyreals)));
            await WorldScript.WaitForAsync(() => client.Character.GetInt(PropertyInt.CoinValue) == pyreals, "the character's money");
        }

        private async Task OpenAsync(ScriptedServer server, GameClient client, VendorProfile profile)
        {
            var opening = client.Shop.OpenAsync(Shopkeeper);
            Assert.AreEqual("60000070", await ReceiveAsync(server, GameActionType.Use));
            await ShowAsync(server, profile, stock);
            await AnswerUseAsync(server);
            Assert.IsTrue((await opening.WaitAsync(timeout)).Succeeded);
        }

        private static byte[] Around(uint id, string name, ItemType type, ObjectDescriptionFlag flags)
        {
            var around = TestWorld.Describe(id, name, new Vector3(2, 1, 1), flags, instance: 1);

            return RecordingSender.Write(around with { Weenie = around.Weenie with { Type = type, ItemsCapacity = 120, UseRadius = 2, Usable = Usable.Remote } });
        }

        private static ItemProfile ForSale(uint id, string name, uint value, int amount = -1, ushort? stackSize = null, ushort? maxStackSize = null)
        {
            return new ItemProfile(amount, id, new WeenieDescription
            {
                Name = name,
                ClassId = 1,
                IconId = 0x06000001,
                Type = ItemType.Misc,
                Value = value,
                StackSize = stackSize,
                MaxStackSize = maxStackSize,
            });
        }

        private static async Task<string> ReceiveAsync(ScriptedServer server, GameActionType action)
        {
            return TestWorld.Arguments(await server.ReceiveActionAsync(action).WaitAsync(timeout));
        }

        private Task ShowAsync(ScriptedServer server, VendorProfile profile, params ItemProfile[] items)
        {
            return server.SendAsync(RecordingSender.WriteEvent(Character, stamp++, new GameEventApproachVendor(Shopkeeper, profile, items)));
        }

        private Task RefuseAsync(ScriptedServer server)
        {
            return SendEventAsync(server, GameEventType.InventoryServerSaveFailed, writer =>
            {
                writer.Write(Shopkeeper);
                writer.Write((uint)WeenieError.None);
            });
        }

        private Task AnswerUseAsync(ScriptedServer server)
        {
            return SendEventAsync(server, GameEventType.UseDone, writer => writer.Write((uint)WeenieError.None));
        }

        private Task SayAsync(ScriptedServer server, string text)
        {
            return SendEventAsync(server, GameEventType.CommunicationTransientString, writer => writer.WriteString16L(text));
        }

        /// <summary>
        /// Sends one of the character's events, the next in order.
        /// </summary>
        private Task SendEventAsync(ScriptedServer server, GameEventType type, Action<BinaryWriter> write)
        {
            return server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, type, write));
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
    }
}
