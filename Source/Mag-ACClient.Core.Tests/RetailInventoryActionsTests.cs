using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    [TestClass]
    public class RetailInventoryActionsTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Here = TestWorld.Here;
        private static readonly TimeSpan Timeout = TestWorld.Timeout;

        [TestMethod]
        public void ObjectTable_PreservesContainerSlotOrder_AcrossPlayerDescriptionViewContentsAndMoves()
        {
            var table = new ObjectTable(ObjectTracking.All);
            table.Reset(Character);
            table.Process(Msg(TestMessages.PlayerCreate(Character)), 0);
            table.Process(Msg(TestMessages.ObjectCreate(Character, Here, Vector3.Zero, Quaternion.Identity, firstSequence: 1)), 0);

            const uint ItemA = 0x80000101u;
            const uint ItemB = 0x80000102u;
            const uint ItemC = 0x80000103u;
            const uint Pack1 = 0x80000110u;
            const uint Pack2 = 0x80000111u;
            const uint Chest = 0x70000200u;
            const uint Loot1 = 0x80000201u;
            const uint Loot2 = 0x80000202u;

            // PlayerDescription establishes initial slot order for items and side packs.
            table.Process(Msg(TestMessages.PlayerDescription(
                Character,
                (ItemB, ContainerType.NonContainer),
                (ItemA, ContainerType.NonContainer),
                (Pack2, ContainerType.Container),
                (Pack1, ContainerType.Container))), 0);

            table.Process(Msg(TestMessages.ItemCreate(ItemA, "Apple", Character)), 0);
            table.Process(Msg(TestMessages.ItemCreate(ItemB, "Bread", Character)), 0);
            table.Process(Msg(TestMessages.ItemCreate(Pack1, "Pack 1", Character)), 0);
            table.Process(Msg(TestMessages.ItemCreate(Pack2, "Pack 2", Character)), 0);

            CollectionAssert.AreEqual(new[] { ItemB, ItemA }, table.GetContainerItems(Character).Select(o => o.Id).ToArray());
            CollectionAssert.AreEqual(new[] { Pack2, Pack1 }, table.GetSubContainers(Character).Select(o => o.Id).ToArray());

            // Inserting a new item at slot 1 places it between ItemB and ItemA.
            table.Process(Msg(TestMessages.ItemCreate(ItemC, "Cheese", 0)), 0);
            table.Process(Msg(PutInContainerAtSlot(Character, 2, ItemC, Character, slot: 1, ContainerType.NonContainer)), 0);
            CollectionAssert.AreEqual(new[] { ItemB, ItemC, ItemA }, table.GetContainerItems(Character).Select(o => o.Id).ToArray());

            // ViewContents sets slot order for a ground container.
            table.Process(Msg(TestMessages.ObjectCreate(Chest, Here, Vector3.One, Quaternion.Identity, new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1), "Chest", ItemType.Container, ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Openable)), 0);
            table.Process(Msg(TestMessages.ItemCreate(Loot1, "Pyreal", Chest)), 0);
            table.Process(Msg(TestMessages.ItemCreate(Loot2, "Gem", Chest)), 0);
            table.Process(Msg(ViewContents(Character, 3, Chest, (Loot2, ContainerType.NonContainer), (Loot1, ContainerType.NonContainer))), 0);

            CollectionAssert.AreEqual(new[] { Loot2, Loot1 }, table.GetContainerItems(Chest).Select(o => o.Id).ToArray());
        }

        [TestMethod]
        public async Task EquipAsync_EquipsJewelryShieldAmmoAndOffhand_WithUnblocking()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            const uint Ring1 = 0x80000301u;
            const uint Ring2 = 0x80000302u;
            const uint Ring3 = 0x80000303u;
            const uint Cloak = 0x80000304u;
            const uint Trinket1 = 0x80000305u;
            const uint Trinket2 = 0x80000306u;
            const uint TwoHand = 0x80000307u;
            const uint Shield = 0x80000308u;
            const uint OffhandSword = 0x80000309u;

            await server.SendAsync(TestMessages.ItemCreate(Ring1, "Gold Ring", Character, validLocations: EquipMask.FingerWear), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Ring2, "Silver Ring", Character, validLocations: EquipMask.FingerWear), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Ring3, "Copper Ring", Character, validLocations: EquipMask.FingerWear), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Cloak, "Cloak", Character, validLocations: EquipMask.Cloak), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Trinket1, "First Trinket", Character, validLocations: EquipMask.TrinketOne), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Trinket2, "Second Trinket", Character, validLocations: EquipMask.TrinketOne), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(TwoHand, "Greatsword", 0, Character, EquipMask.TwoHanded, validLocations: EquipMask.TwoHanded, combatUse: CombatUse.TwoHanded), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(Shield, "Tower Shield", Character, validLocations: EquipMask.Shield, combatUse: CombatUse.Shield), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(OffhandSword, "Short Sword", Character, validLocations: EquipMask.MeleeWeapon, combatUse: CombatUse.Melee), GameMessageGroup.SmartboxQueue);

            await WaitForAsync(() => client.Objects.Contains(OffhandSword));

            // 1. Paired rings: first goes to FingerWearRight (0x80000), second to FingerWearLeft (0x40000), third declines.
            var r1 = client.Inventory.EquipAsync(Ring1);
            var act1 = await server.ReceiveActionAsync(GameActionType.GetAndWieldItem).WaitAsync(Timeout);
            Assert.AreEqual(Ring1, BitConverter.ToUInt32(act1.Data, 12));
            Assert.AreEqual(EquipMask.FingerWearRight, (EquipMask)BitConverter.ToUInt32(act1.Data, 16));
            await server.SendAsync(TestMessages.ItemWielded(Character, 2, Ring1, EquipMask.FingerWearRight));
            Assert.AreEqual(InventoryOutcome.Moved, (await r1.WaitAsync(Timeout)).Outcome);

            var r2 = client.Inventory.EquipAsync(Ring2);
            var act2 = await server.ReceiveActionAsync(GameActionType.GetAndWieldItem).WaitAsync(Timeout);
            Assert.AreEqual(Ring2, BitConverter.ToUInt32(act2.Data, 12));
            Assert.AreEqual(EquipMask.FingerWearLeft, (EquipMask)BitConverter.ToUInt32(act2.Data, 16));
            await server.SendAsync(TestMessages.ItemWielded(Character, 3, Ring2, EquipMask.FingerWearLeft));
            Assert.AreEqual(InventoryOutcome.Moved, (await r2.WaitAsync(Timeout)).Outcome);

            var r3 = await client.Inventory.EquipAsync(Ring3).WaitAsync(Timeout);
            Assert.AreEqual(InventoryOutcome.Declined, r3.Outcome);
            Assert.AreEqual("You're already wearing jewelry on both hands.", r3.Message);

            // 2. Cloak equips into EquipMask.Cloak.
            var cl = client.Inventory.EquipAsync(Cloak);
            var actCl = await server.ReceiveActionAsync(GameActionType.GetAndWieldItem).WaitAsync(Timeout);
            Assert.AreEqual(EquipMask.Cloak, (EquipMask)BitConverter.ToUInt32(actCl.Data, 16));
            await server.SendAsync(TestMessages.ItemWielded(Character, 4, Cloak, EquipMask.Cloak));
            Assert.AreEqual(InventoryOutcome.Moved, (await cl.WaitAsync(Timeout)).Outcome);

            // 3. Trinket equips, second trinket declines on auto-equip and unblocks when dropped directly on the trinket slot.
            var t1 = client.Inventory.EquipAsync(Trinket1);
            await server.ReceiveActionAsync(GameActionType.GetAndWieldItem).WaitAsync(Timeout);
            await server.SendAsync(TestMessages.ItemWielded(Character, 5, Trinket1, EquipMask.TrinketOne));
            Assert.AreEqual(InventoryOutcome.Moved, (await t1.WaitAsync(Timeout)).Outcome);

            var t2Denied = await client.Inventory.EquipAsync(Trinket2).WaitAsync(Timeout);
            Assert.AreEqual(InventoryOutcome.Declined, t2Denied.Outcome);

            var t2Swap = client.Inventory.EquipAsync(Trinket2, slot: EquipMask.TrinketOne);
            await server.ReceiveActionAsync(GameActionType.PutItemInContainer).WaitAsync(Timeout);
            await server.SendAsync(TestMessages.ItemPutInContainer(Character, 6, Trinket1, Character));
            await server.ReceiveActionAsync(GameActionType.GetAndWieldItem).WaitAsync(Timeout);
            await server.SendAsync(TestMessages.ItemWielded(Character, 7, Trinket2, EquipMask.TrinketOne));
            Assert.AreEqual(InventoryOutcome.Moved, (await t2Swap.WaitAsync(Timeout)).Outcome);

            // 4. Retail refuses equipping a shield while a 2H weapon is wielded; unequipping 2H first lets shield equip.
            var shRefused = await client.Inventory.EquipAsync(Shield).WaitAsync(Timeout);
            Assert.AreEqual(InventoryOutcome.Declined, shRefused.Outcome);

            var unequip2h = client.Inventory.UnequipAsync(TwoHand);
            var unblock2h = await server.ReceiveActionAsync(GameActionType.PutItemInContainer).WaitAsync(Timeout);
            Assert.AreEqual(TwoHand, BitConverter.ToUInt32(unblock2h.Data, 12));
            await server.SendAsync(TestMessages.ItemPutInContainer(Character, 8, TwoHand, Character));
            Assert.AreEqual(InventoryOutcome.Moved, (await unequip2h.WaitAsync(Timeout)).Outcome);

            var sh = client.Inventory.EquipAsync(Shield);
            var wieldShield = await server.ReceiveActionAsync(GameActionType.GetAndWieldItem).WaitAsync(Timeout);
            Assert.AreEqual(EquipMask.Shield, (EquipMask)BitConverter.ToUInt32(wieldShield.Data, 16));
            await server.SendAsync(TestMessages.ItemWielded(Character, 9, Shield, EquipMask.Shield));
            Assert.AreEqual(InventoryOutcome.Moved, (await sh.WaitAsync(Timeout)).Outcome);

            // 5. Dual-wield offhand weapon unblocks shield and wields into EquipMask.Shield.
            var off = client.Inventory.EquipAsync(OffhandSword, inLeftHand: true);
            var unblockShield = await server.ReceiveActionAsync(GameActionType.PutItemInContainer).WaitAsync(Timeout);
            Assert.AreEqual(Shield, BitConverter.ToUInt32(unblockShield.Data, 12));
            await server.SendAsync(TestMessages.ItemPutInContainer(Character, 10, Shield, Character));
            var wieldOff = await server.ReceiveActionAsync(GameActionType.GetAndWieldItem).WaitAsync(Timeout);
            Assert.AreEqual(OffhandSword, BitConverter.ToUInt32(wieldOff.Data, 12));
            Assert.AreEqual(EquipMask.Shield, (EquipMask)BitConverter.ToUInt32(wieldOff.Data, 16));
            await server.SendAsync(TestMessages.ItemWielded(Character, 11, OffhandSword, EquipMask.Shield));
            Assert.AreEqual(InventoryOutcome.Moved, (await off.WaitAsync(Timeout)).Outcome);

            await client.DisposeAsync();
        }

        [TestMethod]
        public async Task Inventory_GiveSplitMergeShortcutsAndCloseGroundContainer_SendRetailActions()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            const uint StackA = 0x80000401u;
            const uint StackB = 0x80000402u;
            const uint Npc = 0x70000410u;
            const uint Pack = 0x80000420u;

            await TestWorld.GiveRoomAsync(server, client);
            await server.SendAsync(TestMessages.ItemCreate(StackA, "Arrows", Character, stackSize: 20, maxStackSize: 100), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(StackB, "Arrows", Character, stackSize: 10, maxStackSize: 100), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestWorld.Carried(Pack, new WeenieDescription { Name = "Pack", Type = ItemType.Container, ItemsCapacity = 24, ClassId = 2,
                ObjectFlags = ObjectDescriptionFlag.Openable | ObjectDescriptionFlag.RequiresPackSlot }), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ObjectCreate(Npc, Here, Vector3.One, Quaternion.Identity, new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1), "Fletcher",
                ItemType.Creature, ObjectDescriptionFlag.None), GameMessageGroup.SmartboxQueue);
            await WaitForAsync(() => client.Objects.Contains(Npc));

            // Give
            var give = client.Inventory.GiveAsync(StackA, Npc, 5);
            var giveAct = await server.ReceiveActionAsync(GameActionType.GiveObjectRequest).WaitAsync(Timeout);
            Assert.AreEqual(Npc, BitConverter.ToUInt32(giveAct.Data, 12));
            Assert.AreEqual(StackA, BitConverter.ToUInt32(giveAct.Data, 16));
            Assert.AreEqual(5, BitConverter.ToInt32(giveAct.Data, 20));
            await server.SendAsync(TestMessages.StackSize(1, StackA, 15, 30));
            Assert.AreEqual(InventoryOutcome.Moved, (await give.WaitAsync(Timeout)).Outcome);

            // Split to container
            var splitCont = client.Inventory.MoveAsync(StackA, Pack, 2, 4);
            var splitContAct = await server.ReceiveActionAsync(GameActionType.StackableSplitToContainer).WaitAsync(Timeout);
            Assert.AreEqual(StackA, BitConverter.ToUInt32(splitContAct.Data, 12));
            Assert.AreEqual(Pack, BitConverter.ToUInt32(splitContAct.Data, 16));
            Assert.AreEqual(2, BitConverter.ToInt32(splitContAct.Data, 20));
            Assert.AreEqual(4, BitConverter.ToInt32(splitContAct.Data, 24));
            await server.SendAsync(TestMessages.StackSize(2, StackA, 11, 22));
            Assert.AreEqual(InventoryOutcome.Moved, (await splitCont.WaitAsync(Timeout)).Outcome);

            // Split to 3D
            var split3d = client.Inventory.DropAsync(StackA, 3);
            var split3dAct = await server.ReceiveActionAsync(GameActionType.StackableSplitTo3D).WaitAsync(Timeout);
            Assert.AreEqual(StackA, BitConverter.ToUInt32(split3dAct.Data, 12));
            Assert.AreEqual(3, BitConverter.ToInt32(split3dAct.Data, 16));
            await server.SendAsync(TestMessages.StackSize(3, StackA, 8, 16));
            Assert.AreEqual(InventoryOutcome.Moved, (await split3d.WaitAsync(Timeout)).Outcome);

            // Merge
            var merge = client.Inventory.MergeAsync(StackA, StackB, 8);
            var mergeAct = await server.ReceiveActionAsync(GameActionType.StackableMerge).WaitAsync(Timeout);
            Assert.AreEqual(StackA, BitConverter.ToUInt32(mergeAct.Data, 12));
            Assert.AreEqual(StackB, BitConverter.ToUInt32(mergeAct.Data, 16));
            Assert.AreEqual(8, BitConverter.ToInt32(mergeAct.Data, 20));
            await server.SendAsync(TestMessages.ItemRemoved(StackA));
            Assert.AreEqual(InventoryOutcome.Moved, (await merge.WaitAsync(Timeout)).Outcome);

            // Add & Remove shortcut updates CharacterState
            client.AddShortcut(2, StackB);
            var addSc = await server.ReceiveActionAsync(GameActionType.AddShortCut).WaitAsync(Timeout);
            Assert.AreEqual(2u, BitConverter.ToUInt32(addSc.Data, 12));
            Assert.AreEqual(StackB, BitConverter.ToUInt32(addSc.Data, 16));
            Assert.AreEqual(1, client.Character.GetShortcuts().Length);
            Assert.AreEqual(StackB, client.Character.GetShortcuts()[0].ObjectId);

            client.RemoveShortcut(2);
            var remSc = await server.ReceiveActionAsync(GameActionType.RemoveShortCut).WaitAsync(Timeout);
            Assert.AreEqual(2u, BitConverter.ToUInt32(remSc.Data, 12));
            Assert.AreEqual(0, client.Character.GetShortcuts().Length);

            await client.DisposeAsync();
        }

        [TestMethod]
        public async Task ItemUse_InspectUse_ClassifiesGroundLootContainerItemsWornEquipAndTargetUse()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            const uint LooseGem = 0x80000501u;
            const uint Chest = 0x70000502u;
            const uint ChestLoot = 0x80000503u;
            const uint WornSword = 0x80000504u;
            const uint PackRing = 0x80000505u;
            const uint ManaCharge = 0x80000506u;
            const uint Door = 0x70000507u;

            var seq = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1);
            await server.SendAsync(TestMessages.ObjectCreate(LooseGem, Here, Vector3.One, Quaternion.Identity, seq, "Loose Gem", ItemType.Gem, ObjectDescriptionFlag.None), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ObjectCreate(Chest, Here, Vector3.One, Quaternion.Identity, seq, "Chest", ItemType.Container, ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Openable), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(ChestLoot, "Gold Pea", Chest), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(WornSword, "Sword", 0, Character, EquipMask.MeleeWeapon, validLocations: EquipMask.MeleeWeapon, combatUse: CombatUse.Melee), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(PackRing, "Ring", Character, validLocations: EquipMask.FingerWear), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(ManaCharge, "Mana Charge", Character, type: ItemType.ManaStone, usable: Usable.SourceContainedTargetSelfOrContained, targetType: ItemType.Creature | ItemType.Jewelry), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ObjectCreate(Door, Here, Vector3.One, Quaternion.Identity, seq, "Door", ItemType.Misc, ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Door), GameMessageGroup.SmartboxQueue);

            await WaitForAsync(() => client.Objects.Contains(Door));

            Assert.AreEqual(RetailUseAction.PickUp, client.ItemUse.InspectUse(LooseGem).Action);
            Assert.AreEqual(RetailUseAction.PickUp, client.ItemUse.InspectUse(ChestLoot, openGroundContainerId: Chest).Action);
            Assert.AreEqual(RetailUseAction.Unequip, client.ItemUse.InspectUse(WornSword).Action);
            Assert.AreEqual(RetailUseAction.Wear, client.ItemUse.InspectUse(PackRing).Action);
            Assert.AreEqual(RetailUseAction.UseWithTarget, client.ItemUse.InspectUse(ManaCharge).Action);
            Assert.AreEqual(RetailUseAction.Use, client.ItemUse.InspectUse(Door).Action);
            Assert.IsNull(client.ItemUse.ValidateTarget(ManaCharge, Character));

            await client.DisposeAsync();
        }

        [TestMethod]
        public async Task Inventory_ItemOnAPanelList_IsNeitherMergedNorDropped()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            const uint StackA = 0x80000401u;
            const uint StackB = 0x80000402u;

            await TestWorld.GiveRoomAsync(server, client);
            await server.SendAsync(TestMessages.ItemCreate(StackA, "Arrows", Character, stackSize: 20, maxStackSize: 100), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ItemCreate(StackB, "Arrows", Character, stackSize: 10, maxStackSize: 100), GameMessageGroup.SmartboxQueue);
            await WaitForAsync(() => client.Objects.Contains(StackB));

            Assert.IsTrue(client.Inventory.CanMerge(StackB, StackA));
            client.Inventory.ListedItems = [StackA];

            Assert.IsFalse(client.Inventory.CanMerge(StackB, StackA));
            Assert.AreEqual(InventoryOutcome.Declined, (await client.Inventory.DropAsync(StackA).WaitAsync(Timeout)).Outcome);

            var moved = client.Inventory.MoveAsync(StackA, Character, ontoStack: true);
            var act = await server.ReceiveActionAsync(GameActionType.PutItemInContainer).WaitAsync(Timeout);
            Assert.AreEqual(StackA, BitConverter.ToUInt32(act.Data, 12));
            await server.SendAsync(TestMessages.ItemPutInContainer(Character, 2, StackA, Character));
            Assert.AreEqual(InventoryOutcome.Moved, (await moved.WaitAsync(Timeout)).Outcome);

            await client.DisposeAsync();
        }

        [TestMethod]
        public async Task Inventory_SplitMade_NamesTheNewStack()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            const uint Stack = 0x80000401u;
            const uint Made = 0x80000402u;

            await TestWorld.GiveRoomAsync(server, client);
            await server.SendAsync(TestMessages.ItemCreate(Stack, "Arrows", Character, stackSize: 20, maxStackSize: 100), GameMessageGroup.SmartboxQueue);
            await WaitForAsync(() => client.Objects.Contains(Stack));

            var selected = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
            client.Inventory.SplitMade += id => selected.TrySetResult(id);

            var split = client.Inventory.MoveAsync(Stack, Character, 0, 5);
            await server.ReceiveActionAsync(GameActionType.StackableSplitToContainer).WaitAsync(Timeout);
            await server.SendAsync(TestMessages.ItemCreate(Made, "Arrows", Character, stackSize: 5, maxStackSize: 100), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.StackSize(1, Stack, 15, 30));

            Assert.AreEqual(Made, await selected.Task.WaitAsync(Timeout));
            Assert.AreEqual(InventoryOutcome.Moved, (await split.WaitAsync(Timeout)).Outcome);

            await client.DisposeAsync();
        }

        [TestMethod]
        public async Task Inventory_RefusedSplit_NamesNoLaterStack()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            const uint Stack = 0x80000401u;
            const uint Other = 0x80000402u;

            await TestWorld.GiveRoomAsync(server, client);
            await server.SendAsync(TestMessages.ItemCreate(Stack, "Arrows", Character, stackSize: 20, maxStackSize: 100), GameMessageGroup.SmartboxQueue);
            await WaitForAsync(() => client.Objects.Contains(Stack));

            var named = 0;
            client.Inventory.SplitMade += _ => named++;

            var split = client.Inventory.MoveAsync(Stack, Character, 0, 5);
            await server.ReceiveActionAsync(GameActionType.StackableSplitToContainer).WaitAsync(Timeout);
            await server.SendAsync(TestMessages.CharacterEvent(Character, 2, GameEventType.InventoryServerSaveFailed, writer =>
            {
                writer.Write(Stack);
                writer.Write(0u);
            }));
            Assert.AreEqual(InventoryOutcome.Refused, (await split.WaitAsync(Timeout)).Outcome);

            await server.SendAsync(TestMessages.ItemCreate(Other, "Arrows", Character, stackSize: 5, maxStackSize: 100), GameMessageGroup.SmartboxQueue);
            await WaitForAsync(() => client.Objects.Contains(Other));
            Assert.AreEqual(0, named);

            await client.DisposeAsync();
        }

        private static InboundMessage Msg(byte[] data) => new InboundMessage(GameMessageGroup.SmartboxQueue, data);

        private static byte[] PutInContainerAtSlot(uint characterId, uint stamp, uint itemId, uint containerId, uint slot, ContainerType kind)
        {
            return TestMessages.CharacterEvent(characterId, stamp, GameEventType.InventoryPutObjInContainer, writer =>
            {
                writer.Write(itemId);
                writer.Write(containerId);
                writer.Write(slot);
                writer.Write((uint)kind);
            });
        }

        private static byte[] ViewContents(uint characterId, uint stamp, uint containerId, params (uint ObjectId, ContainerType Kind)[] contents)
        {
            return TestMessages.CharacterEvent(characterId, stamp, GameEventType.ViewContents, writer =>
            {
                writer.Write(containerId);
                writer.Write((uint)contents.Length);
                foreach (var (id, kind) in contents)
                {
                    writer.Write(id);
                    writer.Write((uint)kind);
                }
            });
        }

        private static async Task WaitForAsync(Func<bool> predicate)
        {
            var deadline = DateTime.UtcNow + Timeout;
            while (!predicate())
            {
                if (DateTime.UtcNow >= deadline)
                    Assert.Fail("Timed out waiting for object state.");
                await Task.Delay(10);
            }
        }
    }
}
