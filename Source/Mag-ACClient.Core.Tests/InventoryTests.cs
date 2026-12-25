using System;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Requests to move an item: what is sent, that one is made at a time, and what ends one.
    /// They go over real sockets to the network tests' scripted server.
    /// </summary>
    [TestClass]
    public class InventoryTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Sword = 0x80000010;
        private const uint Pack = 0x80000020;
        private const uint Arrows = 0x80000030;
        private const uint LooseArrows = 0x80000031;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        [TestMethod]
        public async Task ARequest_EndsWhenTheServerMovesTheItem()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.GiveRoomAsync(server, client);
                await server.SendAsync(TestMessages.ItemCreate(Sword, "Sword", Character), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Sword), "the sword");
                Assert.IsFalse(client.Inventory.IsRequestPending);
                await server.SendAsync(TestMessages.ItemCreate(Sword, "Sword", Character), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Sword), "the sword");

                // Into a side pack, at its third slot.
                var moving = client.Inventory.PutInContainerAsync(Sword, Pack, 2);
                Assert.AreEqual("10000080" + "20000080" + "02000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.PutItemInContainer)));
                Assert.IsTrue(client.Inventory.IsRequestPending);

                // While it is out, another isn't sent.
                Assert.AreEqual(new EquipResult(InventoryOutcome.Busy, WeenieError.None, null), await client.Inventory.DropAsync(Sword).WaitAsync(timeout));

                // The move of another item isn't the answer.
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, 2, Arrows, Pack));
                await TestWorld.ReadUntilEventAsync(client, 2);
                Assert.IsFalse(moving.IsCompleted);

                await server.SendAsync(TestMessages.ItemPutInContainer(Character, 3, Sword, Pack));
                Assert.AreEqual(new InventoryResult(InventoryOutcome.Moved, WeenieError.None), await moving.WaitAsync(timeout));
                Assert.IsFalse(client.Inventory.IsRequestPending);

                // Onto the character.
                var wielding = client.Inventory.WieldAsync(Sword, EquipMask.MeleeWeapon);
                Assert.AreEqual("10000080" + "00001000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.GetAndWieldItem)));
                await server.SendAsync(TestMessages.ItemWielded(Character, 4, Sword, EquipMask.MeleeWeapon));
                Assert.AreEqual(InventoryOutcome.Moved, (await wielding.WaitAsync(timeout)).Outcome);

                // Onto the ground.
                var dropping = client.Inventory.DropAsync(Sword);
                Assert.AreEqual("10000080", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.DropItem)));
                await server.SendAsync(TestMessages.ItemPutInWorld(Character, 5, Sword));
                Assert.AreEqual(InventoryOutcome.Moved, (await dropping.WaitAsync(timeout)).Outcome);

                // And back up, into the main pack.
                var picking = client.Inventory.PickUpAsync(Sword);
                Assert.AreEqual("10000080" + "01000050" + "00000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.PutItemInContainer)));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, 6, Sword, Character));
                Assert.AreEqual(InventoryOutcome.Moved, (await picking.WaitAsync(timeout)).Outcome);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ARequest_EndsWhenTheServerRefusesIt()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await server.SendAsync(TestMessages.ItemCreate(Sword, "Sword", Character), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Sword), "the sword");

                // A refusal with nothing asked changes nothing.
                await server.SendAsync(Refusal(2, Arrows, 0x4CD));
                await TestWorld.ReadUntilEventAsync(client, 2);

                // The refusal is about the request in hand, whichever item it names.
                var wielding = client.Inventory.WieldAsync(Sword, EquipMask.MeleeWeapon);
                await server.ReceiveActionAsync(GameActionType.GetAndWieldItem);
                await server.SendAsync(Refusal(3, Arrows, 0x4CD));
                Assert.AreEqual(new InventoryResult(InventoryOutcome.Refused, (WeenieError)0x4CD, "The Sword can't be wielded"), await wielding.WaitAsync(timeout));
                Assert.IsFalse(client.Inventory.IsRequestPending);

                // The next one goes out.
                var dropping = client.Inventory.DropAsync(Sword);
                await server.ReceiveActionAsync(GameActionType.DropItem);
                await server.SendAsync(Refusal(4, Sword, 0x29));
                Assert.AreEqual((WeenieError)0x29, (await dropping.WaitAsync(timeout)).Error);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task APurchase_KeepsTheCharacterBusyUntilTheServerAnswers()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                client.BuyFromVendor(0x70001234u, new[] { new ItemProfile(1, Arrows) });
                await server.ReceiveActionAsync(GameActionType.Buy);
                Assert.IsTrue(client.ItemUse.IsBusy);
                Assert.IsTrue(client.Inventory.IsRequestPending);

                await server.SendAsync(Refusal(2, Arrows, 0));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 3, GameEventType.UseDone, writer => writer.Write(0u)));
                await TestWorld.ReadUntilEventAsync(client, 3);
                Assert.IsFalse(client.ItemUse.IsBusy);
                Assert.IsFalse(client.Inventory.IsRequestPending);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ARequest_EndsWhenTheItemIsTakenAwayOrStacked()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await server.SendAsync(TestMessages.ItemCreate(Sword, "Sword", Character), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Sword), "the sword");

                // Given away or used up: the server takes the item out of the character's packs.
                var first = client.Inventory.PutInContainerAsync(Arrows, Pack);
                await server.ReceiveActionAsync(GameActionType.PutItemInContainer);
                await server.SendAsync(TestMessages.ItemRemoved(Arrows));
                Assert.AreEqual(InventoryOutcome.Moved, (await first.WaitAsync(timeout)).Outcome);

                // Put on a stack of its kind: the server changes how many are in it.
                var second = client.Inventory.PutInContainerAsync(Arrows, Pack);
                await server.ReceiveActionAsync(GameActionType.PutItemInContainer);
                await server.SendAsync(TestMessages.StackSize(1, Arrows, 80, 160));
                Assert.AreEqual(InventoryOutcome.Moved, (await second.WaitAsync(timeout)).Outcome);

                // One the server never answers ends with the session.
                var third = client.Inventory.DropAsync(Sword);
                await server.ReceiveActionAsync(GameActionType.DropItem);
                await client.DisposeAsync();

                try
                {
                    await third.WaitAsync(timeout);
                    Assert.Fail("The request should have been canceled.");
                }
                catch (OperationCanceledException)
                {
                }
            }
        }

        [TestMethod]
        public async Task APickUp_JoinsACarriedStack_AndARefusalNamesTheItem()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await server.SendAsync(TestMessages.ItemCreate(Arrows, "Arrow", Character, stackSize: 40, maxStackSize: 100, classId: 300),
                    GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(LooseArrows, "Arrow", 0, stackSize: 30, maxStackSize: 100, classId: 300),
                    GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Sword, "Sword", 0), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Sword), "the items");

                var merged = 0u;
                client.Inventory.Merging += (_, into) => merged = into;

                // All thirty fit on the forty, so they are stacked and not put in a slot of their own.
                var stacking = client.Inventory.PickUpAsync(LooseArrows);
                Assert.AreEqual("31000080" + "30000080" + "1E000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.StackableMerge)));
                Assert.AreEqual(Arrows, merged);
                await server.SendAsync(TestMessages.StackSize(1, LooseArrows, 0, 0));
                Assert.AreEqual(InventoryOutcome.Moved, (await stacking.WaitAsync(timeout)).Outcome);

                var refused = client.Inventory.PickUpAsync(Sword);
                await server.ReceiveActionAsync(GameActionType.PutItemInContainer);
                await server.SendAsync(TestMessages.CharacterEvent(Character, 2, GameEventType.InventoryServerSaveFailed, writer =>
                {
                    writer.Write(Sword);
                    writer.Write((uint)WeenieError.YouAreTooEncumbered);
                }));
                Assert.AreEqual("The Sword can't be picked up - you are too encumbered", (await refused.WaitAsync(timeout)).Message);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task LeavingTheWorld_WaitsForTheServersAnswer()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await server.SendAsync(TestMessages.ItemCreate(Sword, "Sword", Character), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Sword), "the sword");

                var dropping = client.Inventory.DropAsync(Sword);
                await server.ReceiveActionAsync(GameActionType.DropItem);

                // Nothing is asked of the server while the request is out.
                var leaving = client.LeaveWorldAsync();
                await Task.Delay(300);
                Assert.IsFalse(leaving.IsCompleted);
                Assert.AreEqual(ClientSessionState.InWorld, client.Session.State);

                await server.SendAsync(TestMessages.ItemPutInWorld(Character, 2, Sword));
                Assert.AreEqual(InventoryOutcome.Moved, (await dropping.WaitAsync(timeout)).Outcome);

                var request = await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterLogOff);
                Assert.AreEqual(Character, BitConverter.ToUInt32(request.Data, 4));

                await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterLogOff));
                await server.SendAsync(TestMessages.CharacterList("testaccount", 11, (Character, "First")));
                Assert.AreEqual(1, (await leaving.WaitAsync(timeout)).Characters.Count);

                await client.DisposeAsync();
            }
        }

        private static byte[] Refusal(uint stamp, uint itemId, uint error)
        {
            return TestMessages.CharacterEvent(Character, stamp, GameEventType.InventoryServerSaveFailed, writer =>
            {
                writer.Write(itemId);
                writer.Write(error);
            });
        }
    }
}
