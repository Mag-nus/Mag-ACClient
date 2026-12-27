using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// The character's house, against the network tests' scripted server: its rent, its guests, and its chests and hooks.
    /// The order of the answers to a payment is the retail captures', and the lines about guests are ACE's.
    /// </summary>
    [TestClass]
    public class HousingTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Other = 0x50000099;
        private const uint Sign = 0x7A000001;
        private const uint Hook = 0x7A000002;

        private const uint Pyreals = 0x80000040;
        private const uint BigNotes = 0x80000041;
        private const uint SmallNotes = 0x80000042;
        private const uint Writs = 0x80000043;
        private const uint BigNote = 0x80000044;
        private const uint SmallNote = 0x80000045;
        private const uint Coins = 0x80000048;
        private const uint Bow = 0x80000046;
        private const uint Rug = 0x80000047;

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

        [TestMethod]
        public async Task AScript_PaysTheRent()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.GiveRoomAsync(server, client);
                await BuildAsync(server, Sign, new WeenieDescription { Name = "Tester's Villa", Type = ItemType.None, ObjectFlags = ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Attackable, Usable = Usable.Remote, UseRadius = 3, HouseOwnerId = Character });
                await CarryAsync(server, Pyreals, "Pyreal", 273, ItemType.Money, 12000, 12000);
                await CarryAsync(server, BigNotes, "Trade Note (50,000)", 2626, ItemType.PromissoryNote, 3, 150000);
                await CarryAsync(server, SmallNotes, "Trade Note (10,000)", 2625, ItemType.PromissoryNote, 5, 50000);
                await CarryAsync(server, Writs, "Writ of Refuge", 11710, ItemType.Misc, 1, 0);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Writs), "what it carries");

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(house.info())
                    local sign = house.sign()
                    print(sign.id, sign.type, sign.owner, sign.rent_paid, #sign.price, sign.rent[1].name, sign.rent[1].paid, sign.rent[1].amount)
                    print(house.pay_rent())
                    print(house.pay_rent())
                    print(house.info().type, house.info().rent_paid, house.info().rent[1].paid, math.floor(house.info().rent_due_in / 86400 + 0.5))
                    print(house.pay_rent())
                    print(house.pay_rent())
                    print(house.pay_rent(sign, { others = true }))
                    print(house.sign('Barn'))");

                // One writ too few, and nothing is sent.
                await AnswerSignAsync(server, Villa(Character, 28000, 0));
                await AnswerSignAsync(server, Villa(Character, 28000, 0));

                // 72,000 are owed. With too few coins the notes come first, as many as are worth no more than that.
                // Each stack that isn't needed whole is split, as the server chooses which of them it takes.
                await server.ReceiveActionAsync(GameActionType.Use).WaitAsync(timeout);
                await CarryAsync(server, Writs, "Writ of Refuge", 11710, ItemType.Misc, 2, 0);
                await SendAsync(server, new GameEventHouseProfile(Sign, Villa(Character, 28000, 0)));
                await SendAsync(server, new GameEventUseDone(WeenieError.None));

                await SplitAsync(server, BigNotes, BigNote, "Trade Note (50,000)", 2626, ItemType.PromissoryNote, 1, 50000, 2, 100000);
                await SplitAsync(server, SmallNotes, SmallNote, "Trade Note (10,000)", 2625, ItemType.PromissoryNote, 2, 20000, 3, 30000);
                await SplitAsync(server, Pyreals, Coins, "Pyreal", 273, ItemType.Money, 2000, 2000, 10000, 10000);
                Assert.AreEqual(Hex(Sign) + Hex(4) + Hex(BigNote) + Hex(SmallNote) + Hex(Coins) + Hex(Writs), await ReceiveAsync(server, GameActionType.RentHouse));

                var began = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                await SayAsync(server, "Maintenance paid.");

                foreach (var spent in new[] { BigNote, SmallNote, Coins, Writs })
                    await server.SendAsync(TestMessages.ItemRemoved(spent));

                await SendAsync(server, new GameEventHouseData(new HouseData(began, began, HouseType.Villa, false, Array.Empty<HousePayment>(), Villa(Character, 28000, 0).Rent, new WorldPosition(TestWorld.Here, Vector3.One, Quaternion.Identity))));
                await SendAsync(server, new GameEventUpdateRentPayment(Villa(Character, 100000, 2).Rent));
                await SendAsync(server, new GameEventHouseProfile(Sign, Villa(Character, 100000, 2)));

                await AnswerSignAsync(server, Villa(Character, 100000, 2));

                // Somebody else's is only paid for when asked. One stack is sent as it is, and the server takes what it needs of it.
                await AnswerSignAsync(server, Villa(Other, 95000, 2));
                await AnswerSignAsync(server, Villa(Other, 95000, 2));
                Assert.AreEqual(Hex(Sign) + Hex(1) + Hex(Pyreals), await ReceiveAsync(server, GameActionType.RentHouse));
                await SendAsync(server, new GameEventHouseProfile(Sign, Villa(Other, 97000, 2)));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                Assert.AreEqual(string.Join("\n",
                    "nil",
                    $"{Sign}\tvilla\tFirst\tfalse\t0\tPyreal\t28000\t100000",
                    "false\tThe character is short of 1 Writ of Refuge",
                    "true",
                    "villa\ttrue\t100000\t60",
                    "false\tThe rent for this period is paid already",
                    "false\tThat house is Bob's",
                    "false\tThe server took only a part of the payment",
                    "nil\tnothing nearby is called 'Barn'"), string.Join("\n", Printed(log)));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_ChoosesItsGuests()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(house.guests())
                    print(house.add_guest('Bob'))
                    print(house.add_guest('Nobody'))
                    print(house.add_guest('bob', { storage = true }))
                    local list = house.guests()
                    print(#list, list[1].name, list[1].storage, list.open, list.allegiance, list.allegiance_storage)
                    print(house.set_open(true))
                    print(house.add_allegiance({ storage = true }))
                    print(house.show_hooks(false))
                    print(house.remove_guest(list[1]))
                    print(house.remove_allegiance({ timeout = 0.2 }))
                    print(pcall(house.set_open, 'yes'))");

                await server.ReceiveActionAsync(GameActionType.RequestFullGuestList).WaitAsync(timeout);
                await SendAsync(server, new GameEventWeenieError(WeenieError.YouMustOwnHouseToUseCommand));

                var bob = new HouseAccessGuest(Other, false, "+Bob");

                Assert.AreEqual("0300426F62000000", await ReceiveAsync(server, GameActionType.AddPermanentGuest));
                await SayAsync(server, "Bob has been added to your guest list.");
                await ListAsync(server, HARBitfield.Undef, bob);

                await ReceiveAsync(server, GameActionType.AddPermanentGuest);
                await SayAsync(server, "Nobody not found");
                await ListAsync(server, HARBitfield.Undef, bob);

                await ReceiveAsync(server, GameActionType.AddPermanentGuest);
                await SayAsync(server, "Bob is already on your guest list.");
                await ListAsync(server, HARBitfield.Undef, bob);
                Assert.AreEqual("0300626F62000000" + "01000000", await ReceiveAsync(server, GameActionType.ChangeStoragePermission));
                bob = bob with { HasStorageAccess = true };
                await ListAsync(server, HARBitfield.Undef, bob);
                await ListAsync(server, HARBitfield.Undef, bob);

                Assert.AreEqual("01000000", await ReceiveAsync(server, GameActionType.SetOpenHouseStatus));
                await ListAsync(server, HARBitfield.OpenHouse, bob);

                Assert.AreEqual("01000000", await ReceiveAsync(server, GameActionType.ModifyAllegianceGuestPermission));
                await ListAsync(server, HARBitfield.OpenHouse | HARBitfield.AllegianceGuests, bob);
                Assert.AreEqual("01000000", await ReceiveAsync(server, GameActionType.ModifyAllegianceStoragePermission));
                await SendAsync(server, new GameEventWeenieError(WeenieError.YouAreNotInAllegiance));
                await ListAsync(server, HARBitfield.OpenHouse | HARBitfield.AllegianceGuests, bob);

                Assert.AreEqual("00000000", await ReceiveAsync(server, GameActionType.SetHooksVisibility));
                await ListAsync(server, HARBitfield.OpenHouse, bob);

                await ReceiveAsync(server, GameActionType.RemovePermanentGuest);
                await ListAsync(server, HARBitfield.OpenHouse);

                Assert.AreEqual("00000000", await ReceiveAsync(server, GameActionType.ModifyAllegianceGuestPermission));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                StringAssert.StartsWith(printed[0], "nil\t");
                Assert.AreEqual(string.Join("\n",
                    "true",
                    "false\tNobody not found",
                    "true",
                    "1\t+Bob\ttrue\tfalse\tfalse\tfalse",
                    "true",
                    "false\tYouAreNotInAllegiance",
                    "true",
                    "true",
                    "false\ttimed out"), string.Join("\n", printed.Skip(1).Take(9)));
                StringAssert.Contains(printed[10], "true or false");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_PutsThingsOnAHook()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.GiveRoomAsync(server, client);

                // As a hook of a house that is for sale is described, in the retail captures.
                await BuildAsync(server, Hook, new WeenieDescription
                {
                    Name = "Wall Hook",
                    Type = ItemType.Container,
                    ObjectFlags = ObjectDescriptionFlag.Openable | ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Attackable,
                    Usable = Usable.ViewedRemote,
                    ItemsCapacity = 1,
                    HookType = HookType.Wall,
                    HookItemTypes = (ItemType)0xFFFFFFFF,
                });

                await server.SendAsync(TestWorld.Carried(Bow, new WeenieDescription { Name = "Bow", Type = ItemType.MissileWeapon, HookType = HookType.Wall }), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestWorld.Carried(Rug, new WeenieDescription { Name = "Rug", Type = ItemType.Misc, HookType = HookType.Floor }), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Rug), "the bow and the rug");

                var log = new NamedLog();
                var script = Start(client, log, $@"
                    command_delay(0)
                    print(inventory.move('Bow', {Hook}))
                    print(inventory.move('Bow', 'Wall Hook'))
                    print(container.open('Wall Hook'))
                    print(inventory.move('Rug', 'Wall Hook'))
                    print(inventory.move('Bow', 'Wall Hook'))
                    print(#container.items(), container.items()[1].name)
                    print(container.take('Bow'))
                    local own = house.containers()
                    print(#own, own[1].name, own[1].hook, own[1].house_owner == character.id(), inventory.find('Rug').hook)");

                // Bought just now: its parts are told of their owner, and aren't described again.
                await server.ReceiveActionAsync(GameActionType.Use).WaitAsync(timeout);
                await server.SendAsync(TestMessages.PublicUpdate((uint)GameMessageOpcode.PublicUpdateInstanceId, 1, Hook, (uint)PropertyInstanceId.HouseOwner, writer => writer.Write(Character)));
                await server.SendAsync(TestMessages.ViewContents(Character, stamp++, Hook));
                await SendAsync(server, new GameEventUseDone(WeenieError.None));

                Assert.AreEqual(Hex(Bow) + Hex(Hook) + "00000000", await ReceiveAsync(server, GameActionType.PutItemInContainer));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Bow, Hook));

                Assert.AreEqual(Hex(Bow) + Hex(Character) + "00000000", await ReceiveAsync(server, GameActionType.PutItemInContainer));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Bow, Character));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                Assert.AreEqual(string.Join("\n",
                    "false\tThat item cannot be placed on the hook. You must own the house to manipulate the hook.",
                    "false\tneither a pack nor the open container is called 'Wall Hook'",
                    "true",
                    "false\tThat item cannot be placed on the hook.",
                    "true",
                    "1\tBow",
                    "true",
                    "1\tWall Hook\twall\ttrue\tfloor"), string.Join("\n", Printed(log)));

                await client.DisposeAsync();
            }
        }

        private static HouseProfile Villa(uint ownerId, int pyreals, int writs)
        {
            var rent = new[] { new HousePayment(100000, pyreals, 273, "Pyreal", ""), new HousePayment(2, writs, 11710, "Writ of Refuge", "Writs of Refuge") };

            return new HouseProfile(1, ownerId, HouseBitfield.Active, -1, -1, -1, -1, false, HouseType.Villa, ownerId == Character ? "First" : "Bob", Array.Empty<HousePayment>(), rent);
        }

        private static string Hex(uint value)
        {
            return Convert.ToHexString(BitConverter.GetBytes(value));
        }

        private static async Task<string> ReceiveAsync(ScriptedServer server, GameActionType action)
        {
            return TestWorld.Arguments(await server.ReceiveActionAsync(action).WaitAsync(timeout));
        }

        /// <summary>
        /// Answers the use of the sign: what it says, and then that it was used, as in most of the retail captures.
        /// </summary>
        private async Task AnswerSignAsync(ScriptedServer server, HouseProfile profile)
        {
            await server.ReceiveActionAsync(GameActionType.Use).WaitAsync(timeout);
            await SendAsync(server, new GameEventHouseProfile(Sign, profile));
            await SendAsync(server, new GameEventUseDone(WeenieError.None));
        }

        private async Task ListAsync(ScriptedServer server, HARBitfield flags, params HouseAccessGuest[] guests)
        {
            await server.ReceiveActionAsync(GameActionType.RequestFullGuestList).WaitAsync(timeout);
            await SendAsync(server, new GameEventUpdateHAR(new HouseAccess(flags, 0, guests, Array.Empty<uint>())));
        }

        private async Task SplitAsync(ScriptedServer server, uint from, uint id, string name, uint classId, ItemType type, ushort amount, uint value, ushort left, uint leftValue)
        {
            Assert.AreEqual(Hex(from) + Hex(Character) + "00000000" + Hex(amount), await ReceiveAsync(server, GameActionType.StackableSplitToContainer));
            await CarryAsync(server, id, name, classId, type, amount, value);
            await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, id, Character));
            await server.SendAsync(TestMessages.StackSize(1, from, left, leftValue));
        }

        private static Task CarryAsync(ScriptedServer server, uint id, string name, uint classId, ItemType type, ushort amount, uint value)
        {
            return server.SendAsync(TestMessages.ItemCreate(id, name, Character, stackSize: amount, maxStackSize: 25000, value: value, type: type, classId: classId), GameMessageGroup.SmartboxQueue);
        }

        private static Task BuildAsync(ScriptedServer server, uint id, WeenieDescription weenie)
        {
            var part = TestWorld.Describe(id, weenie.Name, new Vector3(2, 1, 1), weenie.ObjectFlags, instance: 1);
            return server.SendAsync(RecordingSender.Write(part with { Weenie = weenie }), GameMessageGroup.SmartboxQueue);
        }

        private static Task SayAsync(ScriptedServer server, string text)
        {
            return server.SendAsync(RecordingSender.Write(new GameMessageServerMessage(text, ChatMessageType.Broadcast)));
        }

        private Task SendAsync<T>(ScriptedServer server, T gameEvent) where T : IGameEvent<T>
        {
            return server.SendAsync(RecordingSender.WriteEvent(Character, stamp++, gameEvent));
        }

        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "house.lua");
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

        private static string[] Printed(NamedLog log)
        {
            return log.Entries.Where(entry => !entry.Contains(": Script ")).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToArray();
        }
    }
}
