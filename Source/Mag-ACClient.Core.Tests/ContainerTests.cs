using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Opening a corpse or a chest and taking things out of it, against the network tests' scripted server.
    /// The server's answers, and their order, are the ones in the retail captures.
    /// </summary>
    [TestClass]
    public class ContainerTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Corpse = 0x80000050;
        private const uint Chest = 0x70000053;
        private const uint Crier = 0x70000050;
        private const uint Coins = 0x80000060;
        private const uint Sword = 0x80000061;
        private const uint Sack = 0x80000062;
        private const uint OwnCoins = 0x80000070;
        private const uint OwnPack = 0x80000071;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        // Within reach of the character, and out of it.
        private static readonly Vector3 near = new Vector3(2, 1, 1);
        private static readonly Vector3 far = new Vector3(9, 1, 1);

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
        public async Task AScript_LootsACorpse()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(container.current(), #container.items(), container.close())
                    print(container.take('Pyreal'))
                    print(container.open('Corpse of Drudge'))
                    print(container.current().name)
                    for _, item in ipairs(container.items()) do print(item.name, item.stack) end
                    print(container.open('Corpse of Drudge'))
                    print(container.take('Pyreal'))
                    print(container.take(container.items()[1]))
                    print(container.take('Sword'))
                    print(container.take(world.find('Corpse of Drudge')))
                    print(container.close())
                    print(container.current())
                    print(container.open('Town Crier'))
                    print(container.open(world.find('Town Crier')))");

                Assert.AreEqual("50000080", await ReceiveAsync(server, GameActionType.Use));

                // The list comes before what is in it is described, and the answer to the use after both.
                await server.SendAsync(TestMessages.ViewContents(Character, stamp++, Corpse, Coins, Sword));
                await server.SendAsync(TestMessages.ItemCreate(Coins, "Pyreal", Corpse, stackSize: 50, maxStackSize: 25000, classId: 273), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Sword, "Sword", Corpse), GameMessageGroup.SmartboxQueue);
                await AnswerUseAsync(server);

                // The coins go on the coins in the side pack. The server says so by taking them away.
                Assert.AreEqual("60000080" + "70000080" + "32000000", await ReceiveAsync(server, GameActionType.StackableMerge));
                await server.SendAsync(TestMessages.StackSize(1, OwnCoins, 150, 150));
                await server.SendAsync(TestMessages.ItemRemoved(Coins));

                // Nothing is called that any more, and the sword is first: it goes in the main pack.
                Assert.AreEqual("61000080" + "01000050" + "00000000", await ReceiveAsync(server, GameActionType.PutItemInContainer));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Sword, Character));

                // It is closed by using it again.
                Assert.AreEqual("50000080", await ReceiveAsync(server, GameActionType.Use));
                await CloseAsync(server, Corpse);
                await AnswerUseAsync(server);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "nil\t0\ttrue",
                    "false\tno container is open",
                    "true",
                    "Corpse of Drudge",
                    "Pyreal\t50",
                    "Sword\t0",
                    "true",
                    "true",
                    "true",
                    "false\tnothing in the open container is called 'Sword'",
                    "false\tthat isn't in the open container",
                    "true",
                    "nil",
                    "false\tno container nearby is called 'Town Crier'",
                    "false\tThe Town Crier isn't a container in the world",
                }, printed, string.Join("\n", printed));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AContainerTheServerWontOpen_SaysWhy()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                // The server refuses with a line of text, and an answer to the use that has no error.
                var opening = client.Container.OpenAsync(Corpse);
                await ReceiveAsync(server, GameActionType.Use);
                await SayAsync(server, "You do not yet have the right to loot the Corpse of Drudge.");
                await AnswerUseAsync(server);
                Assert.AreEqual(new UseResult(true, WeenieError.None, "You do not yet have the right to loot the Corpse of Drudge."), await opening.WaitAsync(timeout));
                Assert.IsFalse((await opening).Succeeded);
                Assert.AreEqual(0u, client.Container.OpenId);

                // One that is locked, by its flags. The client says so when the server doesn't.
                opening = client.Container.OpenAsync(Chest);
                await ReceiveAsync(server, GameActionType.Use);
                await AnswerUseAsync(server);
                Assert.AreEqual("The Chest is locked", (await opening.WaitAsync(timeout)).Message);

                // One the character can't get to, and then the client tells the server that it views it no longer.
                foreach (var error in new[] { WeenieError.CantGetThere, WeenieError.MotionFailure, WeenieError.ObjectGone, WeenieError.NoObject })
                {
                    opening = client.Container.OpenAsync(Corpse);
                    await ReceiveAsync(server, GameActionType.Use);
                    await AnswerUseAsync(server, error);
                    Assert.AreEqual(error, (await opening.WaitAsync(timeout)).Error);
                    Assert.AreEqual("50000080", await ReceiveAsync(server, GameActionType.NoLongerViewingContents));
                }

                // One the server says nothing about. It has a second more, for the list can come after the answer.
                opening = client.Container.OpenAsync(Corpse);
                await ReceiveAsync(server, GameActionType.Use);
                await AnswerUseAsync(server);
                Assert.AreEqual("The server didn't show what is in the Corpse of Drudge", (await opening.WaitAsync(timeout)).Message);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task TheList_MayComeAfterTheAnswer()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var opening = client.Container.OpenAsync(Corpse);
                await ReceiveAsync(server, GameActionType.Use);
                await AnswerUseAsync(server);
                await server.SendAsync(TestMessages.ViewContents(Character, stamp++, Corpse));

                Assert.IsTrue((await opening.WaitAsync(timeout)).Succeeded);
                Assert.AreEqual(Corpse, client.Container.OpenId);
                Assert.AreEqual(0, client.Container.GetItems().Count);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ItIsOpen_OnceWhatIsInItIsDescribed()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var opening = client.Container.OpenAsync(Corpse);
                await ReceiveAsync(server, GameActionType.Use);
                await server.SendAsync(TestMessages.ViewContents(Character, stamp++, Corpse, Sword));
                await AnswerUseAsync(server);
                await Task.Delay(200);
                Assert.IsFalse(opening.IsCompleted);

                await server.SendAsync(TestMessages.ItemCreate(Sword, "Sword", Corpse), GameMessageGroup.SmartboxQueue);
                Assert.IsTrue((await opening.WaitAsync(timeout)).Succeeded);
                Assert.AreEqual(Sword, client.Container.GetItems().Single().Id);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task OpeningAnother_LeavesTheFirst()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                await OpenAsync(server, client, Corpse);

                // Somebody unlocks the chest.
                await server.SendAsync(TestMessages.PublicUpdate((uint)GameMessageOpcode.PublicUpdatePropertyBool, 1, Chest, (uint)PropertyBool.Locked, writer => writer.Write(0u)));

                // Used by itself, as a player would, it opens all the same. The client says it leaves the first once it has asked for the second.
                var using_ = client.ItemUse.UseAsync(Chest);
                Assert.AreEqual((uint)GameActionType.Use, ActionOf(await server.ReceiveAsync().WaitAsync(timeout)));
                var leaving = await server.ReceiveAsync().WaitAsync(timeout);
                Assert.AreEqual((uint)GameActionType.NoLongerViewingContents, ActionOf(leaving));
                Assert.AreEqual("50000080", TestWorld.Arguments(leaving));
                Assert.AreEqual(0u, client.Container.OpenId);

                await server.SendAsync(TestMessages.ViewContents(Character, stamp++, Chest, Sack));
                await server.SendAsync(Holder(Sack, "Sack", Vector3.Zero, ItemType.Container, ObjectDescriptionFlag.Openable, containerId: Chest), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Sword, "Sword", Sack), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ViewContents(Character, stamp++, Sack, Sword));
                await AnswerUseAsync(server);
                Assert.IsTrue((await using_.WaitAsync(timeout)).Succeeded);

                // What is in a sack in it counts too.
                Assert.AreEqual(Chest, client.Container.OpenId);
                CollectionAssert.AreEqual(new[] { Sack, Sword }, client.Container.GetItems().Select(item => item.Id).ToArray());

                // The retail client takes an item in it when its player uses that, and doesn't ask the server to use it.
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Sword, Chest));
                await WorldScript.WaitForAsync(() => client.Objects.GetContents(Chest).Count == 2, "the sword to move");
                Assert.IsFalse((await client.ItemUse.UseAsync(Sword).WaitAsync(timeout)).Sent);

                // The chest closes by itself.
                await CloseAsync(server, Chest);
                await WorldScript.WaitForAsync(() => client.Container.OpenId == 0, "the chest to close");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ACorpseThatIsGone_IsLeft()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                await OpenAsync(server, client, Corpse);

                await server.SendAsync(TestMessages.ObjectDelete(Corpse, 1), GameMessageGroup.SmartboxQueue);
                Assert.AreEqual("50000080", await ReceiveAsync(server, GameActionType.NoLongerViewingContents));
                Assert.AreEqual(0u, client.Container.OpenId);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task WalkingAway_ClosesIt()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                await OpenAsync(server, client, Corpse, Sword);

                // In reach it stays open.
                await Task.Delay(1500);
                Assert.AreEqual(Corpse, client.Container.OpenId);

                // The corpse is moved here, and not the character, which comes to the same.
                await server.SendAsync(TestMessages.PositionUpdate(Corpse, TestWorld.Here, far, instance: 1, position: 5, teleport: 1), GameMessageGroup.SmartboxQueue);
                Assert.AreEqual("50000080", await ReceiveAsync(server, GameActionType.Use));
                await CloseAsync(server, Corpse);
                await AnswerUseAsync(server);
                await WorldScript.WaitForAsync(() => client.Container.OpenId == 0, "the corpse to close");

                // What was in it is forgotten a while later, and the corpse isn't.
                client.Objects.ForgetWhatIsOutOfView(1000000);
                client.Objects.ForgetWhatIsOutOfView(1000026);
                Assert.IsFalse(client.Objects.Contains(Sword));
                Assert.IsTrue(client.Objects.Contains(Corpse));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task LeavingTheWorld_LeavesIt()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                await OpenAsync(server, client, Corpse);

                // The retail client says so once it is back at character selection.
                var leaving = client.LeaveWorldAsync();
                await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterLogOff).WaitAsync(timeout);
                await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterLogOff));
                await server.SendAsync(TestMessages.CharacterList("testaccount", 11, (Character, "First")));
                Assert.AreEqual("50000080", await ReceiveAsync(server, GameActionType.NoLongerViewingContents));
                await leaving.WaitAsync(timeout);
                Assert.AreEqual(0u, client.Container.OpenId);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task WhatIsPickedUp_GoesWhereThereIsRoom()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                await OpenAsync(server, client, Corpse, Coins, Sword);

                // Room in the main pack for one thing. Its side pack is counted apart.
                await TestWorld.GiveRoomAsync(server, client, items: 1, packs: 1);

                // More coins than the stack has room for: they go in the main pack.
                await server.SendAsync(TestMessages.ItemCreate(Coins, "Pyreal", Corpse, stackSize: 24950, maxStackSize: 25000, instance: 2, classId: 273), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.TryGet(Coins, out var coins) && coins.StackSize == 24950, "the coins");
                var taking = client.Inventory.PickUpAsync(Coins);
                Assert.AreEqual("60000080" + "01000050" + "00000000", await ReceiveAsync(server, GameActionType.PutItemInContainer));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Coins, Character));
                Assert.AreEqual(InventoryOutcome.Moved, (await taking.WaitAsync(timeout)).Outcome);

                // The main pack is full now. The next goes in the side pack.
                taking = client.Inventory.PickUpAsync(Sword);
                Assert.AreEqual("61000080" + "71000080" + "00000000", await ReceiveAsync(server, GameActionType.PutItemInContainer));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Sword, OwnPack));
                Assert.AreEqual(InventoryOutcome.Moved, (await taking.WaitAsync(timeout)).Outcome);

                // The side pack is full too, with the coins and the sword in it, and there is no room for another pack.
                await server.SendAsync(TestMessages.ItemCreate(Coins + 0x1000, "Shield", Corpse), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(Holder(Sack, "Sack", Vector3.Zero, ItemType.Container, ObjectDescriptionFlag.Openable, containerId: Corpse), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Sack), "the sack");
                Assert.AreEqual(EquipResult.Declined("Backpack is completely full!"), await client.Inventory.PickUpAsync(Coins + 0x1000).WaitAsync(timeout));
                Assert.AreEqual(EquipResult.Declined("First can carry no more containers!"), await client.Inventory.PickUpAsync(Sack).WaitAsync(timeout));

                // Nor for what is in the way of a wield: why there is no room comes first, then one line about the move.
                await server.SendAsync(TestMessages.ItemCreate(Coins + 0x2000, "Axe", 0, Character, EquipMask.MeleeWeapon, validLocations: EquipMask.MeleeWeapon, combatUse: CombatUse.Melee), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Coins + 0x3000, "Mace", Character, validLocations: EquipMask.MeleeWeapon, combatUse: CombatUse.Melee), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Coins + 0x3000), "the mace");
                var notices = new List<string>();
                client.Inventory.Moving += notices.Add;
                Assert.AreEqual(EquipResult.Declined("Moving Axe to your backpack - cannot unwield the Axe"), await client.Inventory.EquipAsync(Coins + 0x3000).WaitAsync(timeout));
                CollectionAssert.AreEqual(new[] { "Backpack is completely full!" }, notices);

                // What can't be picked up at all.
                Assert.AreEqual(EquipResult.Declined("You cannot pick up creatures!"), await client.Inventory.PickUpAsync(Crier).WaitAsync(timeout));
                Assert.AreEqual(EquipResult.Declined("The Corpse of Drudge cannot be picked up!"), await client.Inventory.PickUpAsync(Corpse).WaitAsync(timeout));
                Assert.AreEqual(EquipResult.Declined("The Sword is in the character's packs already."), await client.Inventory.PickUpAsync(Sword).WaitAsync(timeout));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AStack_TakesWhatItHasRoomFor_UnlessItIsInATrade()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                await OpenAsync(server, client, Corpse, Coins);

                // The coins fill the stack to the last. The server refuses, so that they can be tried again.
                await server.SendAsync(TestMessages.ItemCreate(Coins, "Pyreal", Corpse, stackSize: 24900, maxStackSize: 25000, instance: 2, classId: 273), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.TryGet(Coins, out var coins) && coins.StackSize == 24900, "the coins");
                var taking = client.Inventory.PickUpAsync(Coins);
                Assert.AreEqual("60000080" + "70000080" + "44610000", await ReceiveAsync(server, GameActionType.StackableMerge));
                await SendEventAsync(server, GameEventType.InventoryServerSaveFailed, writer =>
                {
                    writer.Write(Coins);
                    writer.Write((uint)WeenieError.YoureTooBusy);
                });
                Assert.AreEqual(WeenieError.YoureTooBusy, (await taking.WaitAsync(timeout)).Error);

                // Nothing is added to a stack that the character offers in a trade.
                await SendEventAsync(server, GameEventType.RegisterTrade, writer =>
                {
                    writer.Write(Character);
                    writer.Write(Crier);
                    writer.Write(1d);
                });
                await SendEventAsync(server, GameEventType.AddToTrade, writer =>
                {
                    writer.Write(OwnCoins);
                    writer.Write((uint)TradeSide.Self);
                    writer.Write(0u);
                });
                await WorldScript.WaitForAsync(() => client.Trade.GetOwnItems().Length == 1, "the coins to be offered");
                taking = client.Inventory.PickUpAsync(Coins);
                Assert.AreEqual("60000080" + "01000050" + "00000000", await ReceiveAsync(server, GameActionType.PutItemInContainer));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Coins, Character));
                Assert.AreEqual(InventoryOutcome.Moved, (await taking.WaitAsync(timeout)).Outcome);

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// Enters the world with a side pack that has 100 coins in it and room for two things, and a corpse, a locked chest and a crier nearby.
        /// </summary>
        private static async Task EnterAsync(ScriptedServer server, GameClient client)
        {
            await TestWorld.EnterAsync(server, client);
            await TestWorld.GiveRoomAsync(server, client);

            await server.SendAsync(Holder(OwnPack, "Pack", Vector3.Zero, ItemType.Container, ObjectDescriptionFlag.Openable, items: 2, containerId: Character), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(OwnCoins, "Pyreal", OwnPack, stackSize: 100, maxStackSize: 25000, classId: 273), GameMessageGroup.SmartboxQueue);

            await server.SendAsync(Holder(Corpse, "Corpse of Drudge", near, ItemType.Container, ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Openable | ObjectDescriptionFlag.Corpse),
                GameMessageGroup.SmartboxQueue);
            await server.SendAsync(Holder(Chest, "Chest", near, ItemType.Container, ObjectDescriptionFlag.Stuck), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(Holder(Crier, "Town Crier", near, ItemType.Creature, ObjectDescriptionFlag.Stuck, items: 255), GameMessageGroup.SmartboxQueue);

            await WorldScript.WaitForAsync(() => client.Objects.Contains(OwnCoins) && client.Objects.Contains(Crier), "the packs and what is around");
        }

        /// <summary>
        /// Opens a container as the retail server does, with nothing in it described yet but what it lists.
        /// </summary>
        private async Task OpenAsync(ScriptedServer server, GameClient client, uint containerId, params uint[] items)
        {
            var opening = client.Container.OpenAsync(containerId);
            await ReceiveAsync(server, GameActionType.Use);

            foreach (var item in items)
                await server.SendAsync(TestMessages.ItemCreate(item, item == Coins ? "Pyreal" : "Sword", containerId, classId: item == Coins ? 273u : 1u), GameMessageGroup.SmartboxQueue);

            await server.SendAsync(TestMessages.ViewContents(Character, stamp++, containerId, items));
            await AnswerUseAsync(server);
            Assert.IsTrue((await opening.WaitAsync(timeout)).Succeeded);
        }

        private static byte[] Holder(uint id, string name, Vector3 place, ItemType type, ObjectDescriptionFlag flags, byte items = 120, uint containerId = 0)
        {
            var holder = TestWorld.Describe(id, name, place, flags, instance: 1);

            return RecordingSender.Write(holder with
            {
                Physics = containerId == 0 ? holder.Physics : holder.Physics with { Position = null },
                Weenie = holder.Weenie with
                {
                    Type = type,
                    ItemsCapacity = items,
                    UseRadius = 2,
                    Usable = Usable.Remote,
                    ContainerId = containerId == 0 ? null : containerId,
                },
            });
        }

        private static async Task<string> ReceiveAsync(ScriptedServer server, GameActionType action)
        {
            return TestWorld.Arguments(await server.ReceiveActionAsync(action).WaitAsync(timeout));
        }

        private static uint ActionOf(ReceivedMessage message)
        {
            return BitConverter.ToUInt32(message.Data, 8);
        }

        private Task AnswerUseAsync(ScriptedServer server, WeenieError error = WeenieError.None)
        {
            return SendEventAsync(server, GameEventType.UseDone, writer => writer.Write((uint)error));
        }

        private Task CloseAsync(ScriptedServer server, uint containerId)
        {
            return SendEventAsync(server, GameEventType.CloseGroundContainer, writer => writer.Write(containerId));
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
            var path = Path.Combine(directory, "loot.lua");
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
