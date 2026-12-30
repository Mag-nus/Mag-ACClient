using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// What a script does with the things in its character's packs: splitting and merging stacks, dropping some of one, putting on jewelry and a
    /// shield, and breaking things down into salvage. They go over real sockets to the network tests' scripted server.
    /// </summary>
    [TestClass]
    public class ItemsTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Bob = 0x50000021;
        private const uint Arrows = 0x80000010;
        private const uint MoreArrows = 0x80000011;
        private const uint NewArrows = 0x80000012;
        private const uint NewerArrows = 0x80000013;
        private const uint Bolts = 0x80000014;
        private const uint Sack = 0x80000020;
        private const uint Pouch = 0x80000021;
        private const uint Rock = 0x80000022;
        private const uint Ust = 0x80000030;
        private const uint Helm = 0x80000031;
        private const uint Shoes = 0x80000032;
        private const uint Chain = 0x80000033;
        private const uint Bag = 0x80000034;
        private const uint Robe = 0x80000035;
        private const uint ArrowKind = 300;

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
        public async Task AScript_SplitsAndMergesStacks()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterWithStacksAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, $@"
                    command_delay(0)
                    local arrows, more, bolts, sack = {Arrows}, {MoreArrows}, {Bolts}, inventory.find('Sack')

                    local new = inventory.split(arrows, 15)
                    print(new.id == {NewArrows}, new.name, new.stack, new.container == character.id(), world.get(arrows).stack)
                    local newer = inventory.split(arrows, 5, sack)
                    print(newer.id == {NewerArrows}, newer.stack, newer.container == sack.id, world.get(arrows).stack)

                    print(inventory.split(arrows, 20))
                    print(inventory.split('Rock', 1))
                    print(inventory.split(bolts, 1, 'Sack'))
                    print(inventory.split(bolts, 1, 'Pouch'))
                    print(inventory.split(bolts, 1, bolts))
                    print(pcall(inventory.split, arrows))
                    print(pcall(inventory.split, arrows, 1.5))
                    print(inventory.split(bolts, 1))

                    print(inventory.merge(new, more, {{ amount = 4 }}))
                    print(inventory.merge(new, more))
                    print(inventory.merge(newer, more))
                    print(inventory.merge(arrows, bolts))
                    print(inventory.merge(arrows, arrows))
                    print(inventory.merge('Rock', arrows))
                    print(inventory.merge(newer, arrows, {{ amount = 6 }}))
                    print(inventory.merge('Bolt', 'Bolt'))");

                // ACE's order: the new stack, its place, and then what is left of the old one.
                Assert.AreEqual("10000080" + "01000050" + "00000000" + "0F000000", await ReceiveAsync(server, GameActionType.StackableSplitToContainer));
                await server.SendAsync(Stack(NewArrows, "Arrow", 15, Character), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, NewArrows, Character));
                await server.SendAsync(TestMessages.StackSize(1, Arrows, 25, 25));

                // The retail server's: the thing itself comes last. Something else that comes before it isn't taken for it.
                Assert.AreEqual("10000080" + "20000080" + "00000000" + "05000000", await ReceiveAsync(server, GameActionType.StackableSplitToContainer));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, NewerArrows, Sack));
                await server.SendAsync(TestMessages.StackSize(2, Arrows, 20, 20));
                await server.SendAsync(Stack(MoreArrows, "Arrow", 93, Character), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(Stack(NewerArrows, "Arrow", 5, Sack), GameMessageGroup.SmartboxQueue);

                // One the server refuses.
                Assert.AreEqual("14000080" + "01000050" + "00000000" + "01000000", await ReceiveAsync(server, GameActionType.StackableSplitToContainer));
                await SendEventAsync(server, GameEventType.InventoryServerSaveFailed, writer =>
                {
                    writer.Write(Bolts);
                    writer.Write((uint)WeenieError.YoureTooBusy);
                });

                // Four go on the other stack, and then as many as it still has room for.
                Assert.AreEqual("12000080" + "11000080" + "04000000", await ReceiveAsync(server, GameActionType.StackableMerge));
                await server.SendAsync(TestMessages.StackSize(1, MoreArrows, 97, 97));
                await server.SendAsync(TestMessages.StackSize(1, NewArrows, 11, 11));

                Assert.AreEqual("12000080" + "11000080" + "03000000", await ReceiveAsync(server, GameActionType.StackableMerge));
                await server.SendAsync(TestMessages.StackSize(2, MoreArrows, 100, 100));
                await server.SendAsync(TestMessages.StackSize(2, NewArrows, 8, 8));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                StringAssert.Contains(printed[7], "how many to take, a whole number from 1 expected");
                StringAssert.Contains(printed[8], "how many to take, a whole number from 1 expected");
                printed[7] = printed[8] = "wrong";

                CollectionAssert.AreEqual(new[]
                {
                    "true\tArrow\t15\ttrue\t25",
                    "true\t5\ttrue\t20",
                    "false\tThe character can't split 20 from the Arrow: there are 20 in the stack.",
                    "false\tThe character can't split 1 from the Rock: there are 1 in the stack.",
                    "false\tThe Sack is completely full!",
                    "false\tThe Pouch is locked",
                    "false\tYou cannot place an object within itself!",
                    "wrong",
                    "wrong",
                    "false\tYoureTooBusy",
                    "true",
                    "true",
                    "false\tThe destination stack is already full.",
                    "false\tYou cannot merge different types of items.",
                    "false\tThe Arrow can't be put on the Arrow",
                    "false\tThe Rock can't be put on the Arrow",
                    "false\tThe character can't move 6 of the Arrow: there are 5 in the stack.",
                    "false\tnothing else carried is called 'Bolt'",
                }, printed, string.Join("\n", printed));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_DropsSomeOfAStack_AndNothingThatIsInATrade()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterWithStacksAsync(server, client);

                // A trade with Bob, in which the bolts and the sack are offered.
                await SendEventAsync(server, GameEventType.RegisterTrade, writer =>
                {
                    writer.Write(Character);
                    writer.Write(Bob);
                    writer.Write(1d);
                });

                foreach (var offered in new[] { Bolts, Sack })
                {
                    await SendEventAsync(server, GameEventType.AddToTrade, writer =>
                    {
                        writer.Write(offered);
                        writer.Write((uint)TradeSide.Self);
                        writer.Write(0u);
                    });
                }

                await WorldScript.WaitForAsync(() => client.Trade.GetOwnItems().Length == 2, "the things to be offered");

                var log = new NamedLog();
                var script = Start(client, log, $@"
                    command_delay(0)
                    print(inventory.drop({Arrows}, {{ amount = 10 }}))
                    print(inventory.drop({Arrows}, {{ amount = 30 }}))
                    print(inventory.drop({Arrows}, {{ amount = 31 }}))
                    print(inventory.drop('Bolt'))
                    print(inventory.move('Rock', 'Sack'))
                    print(inventory.merge('Bolt', {Arrows}))
                    print(inventory.move('Rock', 'Pouch'))
                    print(inventory.move('Rock', 'Rock'))
                    print(inventory.move('Rock', 12345))
                    print(inventory.move('Rock'))");

                Assert.AreEqual("10000080" + "0A000000", await ReceiveAsync(server, GameActionType.StackableSplitTo3D));
                await server.SendAsync(TestMessages.StackSize(1, Arrows, 30, 30));

                // As many as there are is all of it, which goes as one thing.
                Assert.AreEqual("10000080", await ReceiveAsync(server, GameActionType.DropItem));
                await SendEventAsync(server, GameEventType.InventoryServerSaveFailed, writer =>
                {
                    writer.Write(Arrows);
                    writer.Write((uint)WeenieError.YoureTooBusy);
                });

                // A thing can go where it is already, as in the retail client, where that gives it another slot.
                Assert.AreEqual("22000080" + "01000050" + "00000000", await ReceiveAsync(server, GameActionType.PutItemInContainer));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Rock, Character));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "true",
                    "false\tYoureTooBusy",
                    "false\tThe character can't drop 31 of the Arrow: there are 30 in the stack.",
                    "false\tYou are trading the Bolts, it cannot be dropped",
                    "false\tThe Sack is being traded",
                    "false\tYou cannot merge items while they are being traded.",
                    "false\tThe Pouch is locked",
                    "false\tYou cannot place an object within itself!",
                    "false\tThe destination container is not valid!",
                    "true",
                }, printed, string.Join("\n", printed));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task JewelryAndAShield_GoWhereTheRetailClientPutsThem()
        {
            const uint Rings = 0x80000040;
            const uint Bracelets = 0x80000044;
            const uint Necklaces = 0x80000048;
            const uint Shields = 0x80000050;
            const uint Bow = 0x80000052;
            const uint Torch = 0x80000053;
            const uint Dagger = 0x80000054;

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.GiveRoomAsync(server, client);

                for (var i = 0u; i < 3; i++)
                {
                    await CarryAsync(server, Rings + i, "Ring", new WeenieDescription { Type = ItemType.Jewelry, ValidLocations = EquipMask.FingerWear });
                    await CarryAsync(server, Bracelets + i, "Bracelet", new WeenieDescription { Type = ItemType.Jewelry, ValidLocations = EquipMask.WristWear });
                    await CarryAsync(server, Necklaces + i, "Necklace", new WeenieDescription { Type = ItemType.Jewelry, ValidLocations = EquipMask.NeckWear });
                }

                for (var i = 0u; i < 2; i++)
                    await CarryAsync(server, Shields + i, "Shield", new WeenieDescription { Type = ItemType.Armor, ValidLocations = EquipMask.Shield, CombatUse = CombatUse.Shield });

                await CarryAsync(server, Bow, "Yumi", new WeenieDescription { Type = ItemType.MissileWeapon, ValidLocations = EquipMask.MissileWeapon, CombatUse = CombatUse.Missile, AmmoType = AmmoType.Arrow });
                await CarryAsync(server, Torch, "Torch", new WeenieDescription { Type = ItemType.Misc, ValidLocations = EquipMask.Held, ObjectFlags = ObjectDescriptionFlag.WieldOnUse });
                await CarryAsync(server, Dagger, "Off-hand Dagger", new WeenieDescription { Type = ItemType.MeleeWeapon, ValidLocations = EquipMask.MeleeWeapon, CombatUse = CombatUse.Melee,
                    ObjectFlags = ObjectDescriptionFlag.WieldLeft });
                await CarryAsync(server, Rock, "Rock", new WeenieDescription { Type = ItemType.Misc });
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Rock), "the items");

                async Task PutOnAsync(uint id, EquipMask place)
                {
                    var putting = client.Inventory.EquipAsync(id);
                    Assert.AreEqual(Hex(id) + Hex((uint)place), await ReceiveAsync(server, GameActionType.GetAndWieldItem));
                    await server.SendAsync(TestMessages.ItemWielded(Character, stamp++, id, place));
                    Assert.AreEqual(InventoryOutcome.Moved, (await putting.WaitAsync(timeout)).Outcome);
                }

                async Task RefuseAsync(uint id, string why)
                {
                    Assert.AreEqual(EquipResult.Declined(why), await client.Inventory.EquipAsync(id).WaitAsync(timeout));
                }

                // The right side first, then the left, and nothing is taken off for a third.
                await PutOnAsync(Rings, EquipMask.FingerWearRight);
                await PutOnAsync(Rings + 1, EquipMask.FingerWearLeft);
                await RefuseAsync(Rings + 2, "You're already wearing jewelry on both hands.");
                await PutOnAsync(Bracelets, EquipMask.WristWearRight);
                await PutOnAsync(Bracelets + 1, EquipMask.WristWearLeft);
                await RefuseAsync(Bracelets + 2, "You're already wearing jewelry on both wrists.");
                await PutOnAsync(Necklaces, EquipMask.NeckWear);
                await RefuseAsync(Necklaces + 1, "You're already wearing jewelry on your neck.");
                await RefuseAsync(Rock, "The Rock isn't something to wear or wield.");

                // A second shield takes the place of the first, which goes to the pack.
                await PutOnAsync(Shields, EquipMask.Shield);
                var changing = client.Inventory.EquipAsync(Shields + 1);
                Assert.AreEqual(Hex(Shields) + "01000050" + "00000000", await ReceiveAsync(server, GameActionType.PutItemInContainer));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Shields, Character));
                Assert.AreEqual(Hex(Shields + 1) + Hex((uint)EquipMask.Shield), await ReceiveAsync(server, GameActionType.GetAndWieldItem));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Shields + 1, Character));
                await changing.WaitAsync(timeout);

                // A weapon for the left hand goes where a shield does.
                await PutOnAsync(Dagger, EquipMask.Shield);
                var takingOff = client.Inventory.UnequipAsync(Dagger);
                await ReceiveAsync(server, GameActionType.PutItemInContainer);
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Dagger, Character));
                await takingOff.WaitAsync(timeout);

                await PutOnAsync(Bow, EquipMask.MissileWeapon);
                await RefuseAsync(Shields, "A shield may not be worn with the Yumi");

                // A torch can be taken up in peace only.
                Assert.IsNull(client.Combat.SetMode(CombatMode.Missile));
                await RefuseAsync(Torch, "Cannot hold Torch while in combat");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_BreaksThingsDownIntoSalvage()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.GiveRoomAsync(server, client);

                await CarryAsync(server, Helm, "Helm", new WeenieDescription { Type = ItemType.Armor, Material = MaterialType.Iron, Workmanship = 5.5f });
                await CarryAsync(server, Shoes, "Shoes", new WeenieDescription { Type = ItemType.Armor, Material = MaterialType.Gold, Workmanship = 3 });
                await CarryAsync(server, Chain, "Chain", new WeenieDescription { Type = ItemType.Armor, Material = MaterialType.Iron, Workmanship = 7 });
                await CarryAsync(server, Bag, "Salvage (100)", new WeenieDescription { Type = ItemType.TinkeringMaterial, Material = MaterialType.Iron, Structure = 100, MaxStructure = 100 });
                await CarryAsync(server, Robe, "Robe", new WeenieDescription { Type = ItemType.Clothing, Material = MaterialType.Silk, ObjectFlags = ObjectDescriptionFlag.Retained });
                await CarryAsync(server, Rock, "Rock", new WeenieDescription { Type = ItemType.Misc });
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Rock), "the items");

                Assert.AreEqual("The character carries no salvaging tool", (await client.Salvaging.SalvageAsync(new[] { Helm }).WaitAsync(timeout)).Result.Message);
                await CarryAsync(server, Ust, "Ust", new WeenieDescription { Type = ItemType.TinkeringTool });
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Ust), "the tool");

                // A panel's list goes as it is, without a wait for the answer to the one before.
                client.Salvaging.SalvageListed(Ust, [Chain, Helm]);
                client.Salvaging.SalvageListed(Ust, [Shoes]);
                Assert.AreEqual(Hex(Ust) + "02000000" + Hex(Chain) + Hex(Helm), await ReceiveAsync(server, GameActionType.CreateTinkeringTool));
                Assert.AreEqual(Hex(Ust) + "01000000" + Hex(Shoes), await ReceiveAsync(server, GameActionType.CreateTinkeringTool));

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(inventory.salvage('Rock'))
                    print(inventory.salvage('Robe'))
                    print(inventory.salvage('Salvage*'))
                    print(inventory.salvage({}))
                    print(inventory.salvage(12345))

                    local things = {}
                    for _, item in ipairs(inventory.items()) do
                        if item.workmanship then table.insert(things, item) end
                    end
                    table.sort(things, function(a, b) return a.id < b.id end)
                    print(#things, things[1].material, things[1].workmanship)

                    local ok, made = inventory.salvage(things)
                    print(ok, #made)
                    for _, one in ipairs(made) do print(one.material, one.units, one.workmanship, one.skill) end

                    print(inventory.salvage('Helm'))
                    print(inventory.salvage('Helm'))
                    print(inventory.salvage('Helm'))
                    print(inventory.salvage('Helm', { timeout = 0.3 }))");

                // A material at a time while the option for more is off, and each list from its end.
                Assert.AreEqual(Hex(Ust) + "02000000" + Hex(Chain) + Hex(Helm), await ReceiveAsync(server, GameActionType.CreateTinkeringTool));
                await ReportAsync(server, Skill.Salvaging, Array.Empty<uint>(), new SalvageResult(MaterialType.Iron, 6.25, 12));
                Assert.AreEqual(Hex(Ust) + "01000000" + Hex(Shoes), await ReceiveAsync(server, GameActionType.CreateTinkeringTool));

                // There is one report for each skill.
                await ReportAsync(server, Skill.Salvaging, Array.Empty<uint>(), new SalvageResult(MaterialType.Gold, 3, 4));
                await ReportAsync(server, Skill.ArmorTinkering, Array.Empty<uint>(), new SalvageResult(MaterialType.Steel, 2, 1));

                await ReceiveAsync(server, GameActionType.CreateTinkeringTool);
                await ReportAsync(server, Skill.Salvaging, new[] { Helm });
                await ReceiveAsync(server, GameActionType.CreateTinkeringTool);
                await ReportAsync(server, Skill.Salvaging, Array.Empty<uint>());
                await ReceiveAsync(server, GameActionType.CreateTinkeringTool);
                await SendEventAsync(server, GameEventType.WeenieError, writer => writer.Write((uint)WeenieError.NotASalvageTool));

                // The one that this server, like ACE, says nothing about.
                await ReceiveAsync(server, GameActionType.CreateTinkeringTool);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "false\tThe Rock is not suitable for salvaging",
                    "false\tThe Silk Robe is not suitable for salvaging",
                    "false\tThe Iron Salvage (100) is not suitable for salvaging",
                    "false\tThere is nothing to salvage",
                    "false\tThe client doesn't know of that object.",
                    "3\tIron\t5.5",
                    "true\t3",
                    "Iron\t12\t6.25\tSalvaging",
                    "Gold\t4\t3\tSalvaging",
                    "Steel\t1\t2\tArmorTinkering",
                    "false\tThe following were not suitable for salvaging: Iron Helm.",
                    "false\tSalvaging Failed!",
                    "false\tNotASalvageTool",
                    "false\ttimed out",
                }, printed, string.Join("\n", printed));

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// Enters the world with 40 arrows, 90 more, some bolts, a rock, a sack with room for one thing and a pouch that is locked.
        /// </summary>
        private async Task EnterWithStacksAsync(ScriptedServer server, GameClient client)
        {
            await TestWorld.EnterAsync(server, client);
            await TestWorld.GiveRoomAsync(server, client);

            await server.SendAsync(Stack(Arrows, "Arrow", 40, Character), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(Stack(MoreArrows, "Arrow", 93, Character), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Bolts, "Bolt", Character, stackSize: 5, maxStackSize: 100, classId: 301), GameMessageGroup.SmartboxQueue);
            await CarryAsync(server, Sack, "Sack", new WeenieDescription { Type = ItemType.Container, ItemsCapacity = 1, ObjectFlags = ObjectDescriptionFlag.Openable | ObjectDescriptionFlag.RequiresPackSlot });
            await CarryAsync(server, Pouch, "Pouch", new WeenieDescription { Type = ItemType.Container, ItemsCapacity = 24, ObjectFlags = ObjectDescriptionFlag.RequiresPackSlot });
            await CarryAsync(server, Rock, "Rock", new WeenieDescription { Type = ItemType.Misc });
            await WorldScript.WaitForAsync(() => client.Objects.Contains(Rock), "the items");
        }

        private static byte[] Stack(uint id, string name, ushort size, uint container)
        {
            return TestMessages.ItemCreate(id, name, container, stackSize: size, maxStackSize: 100, classId: ArrowKind);
        }

        private static Task CarryAsync(ScriptedServer server, uint id, string name, WeenieDescription weenie)
        {
            return server.SendAsync(TestWorld.Carried(id, weenie with { Name = name, ClassId = id & 0xFFFF }), GameMessageGroup.SmartboxQueue);
        }

        private Task ReportAsync(ScriptedServer server, Skill skill, uint[] left, params SalvageResult[] results)
        {
            return server.SendAsync(RecordingSender.WriteEvent(Character, stamp++, new GameEventSalvageOperationsResult(skill, left, results, 0)));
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
            var path = Path.Combine(directory, "items.lua");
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
