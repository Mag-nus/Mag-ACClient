using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;

using Mag_ACClient.Assets;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class InventoryUiTests
    {
        [TestMethod]
        public void UiElement_SetItemSlotContent_PopulatesAllRetailOverlays()
        {
            var slot = new UiElement { ElementId = 1 };
            slot.AddChild(new UiElement { ElementId = UiElement.ItemSlotIconChildId });
            slot.AddChild(new UiElement { ElementId = UiElement.ItemSlotSelectedChildId });
            slot.AddChild(new UiElement { ElementId = UiElement.ItemSlotOpenContainerId });
            slot.AddChild(new UiElement { ElementId = UiElement.ItemSlotTextId });
            slot.AddChild(new UiElement { ElementId = UiElement.ItemSlotQuantityId });
            slot.AddChild(new UiElement { ElementId = UiElement.ItemSlotCapacityBarId });
            slot.AddChild(new UiElement { ElementId = UiElement.ItemSlotStructureBarId });
            slot.AddChild(new UiElement { ElementId = UiElement.ItemSlotGhostId });
            slot.AddChild(new UiElement { ElementId = UiElement.ItemSlotNumeralId });
            typeof(UiElement).GetProperty(nameof(UiElement.ShortcutNumeralTextures))
                .SetValue(slot.FindById(UiElement.ItemSlotNumeralId), new uint[] { 0x060019EDu, 0x060019EEu, 0x060019EFu, 0x060019F0u });
            slot.AddChild(new UiElement { ElementId = UiElement.ItemSlotDragAcceptId });

            UiElement.SetItemSlotContent(
                slot,
                iconTextureId: 0x06001234u,
                selected: true,
                openContainer: true,
                stackCount: 75,
                capacityFraction: 0.5f,
                structureFraction: 0.4f,
                ghosted: true,
                shortcutNumeral: 4,
                dragAcceptState: UiElement.DragAcceptStateAccept,
                tooltip: "Pyreal (75)");

            Assert.AreEqual(0x06001234u, slot.FindById(UiElement.ItemSlotIconChildId).ImageTextureId);
            Assert.IsTrue(slot.FindById(UiElement.ItemSlotSelectedChildId).Visible);
            Assert.IsTrue(slot.FindById(UiElement.ItemSlotOpenContainerId).Visible);
            Assert.AreEqual("75", slot.FindById(UiElement.ItemSlotQuantityId).Text);
            Assert.IsTrue(slot.FindById(UiElement.ItemSlotCapacityBarId).Visible);
            Assert.AreEqual(0.5f, slot.FindById(UiElement.ItemSlotCapacityBarId).FillFraction, 1e-4f);
            Assert.IsTrue(slot.FindById(UiElement.ItemSlotStructureBarId).Visible);
            Assert.AreEqual(0.4f, slot.FindById(UiElement.ItemSlotStructureBarId).FillFraction, 1e-4f);
            Assert.IsTrue(slot.FindById(UiElement.ItemSlotGhostId).Visible);
            var numeral = slot.FindById(UiElement.ItemSlotNumeralId);
            Assert.IsTrue(numeral.Visible);
            Assert.AreEqual(0x060019F0u, numeral.ImageTextureId);
            Assert.IsNull(numeral.Text);
            Assert.IsTrue(slot.FindById(UiElement.ItemSlotDragAcceptId).Visible);
            Assert.AreEqual("Pyreal (75)", slot.TooltipText);

            UiElement.ResetItemSlotEmpty(slot);
            Assert.IsFalse(slot.FindById(UiElement.ItemSlotGhostId).Visible);
            Assert.IsFalse(slot.FindById(UiElement.ItemSlotCapacityBarId).Visible);
            Assert.IsFalse(slot.FindById(UiElement.ItemSlotStructureBarId).Visible);
            Assert.IsFalse(slot.FindById(UiElement.ItemSlotDragAcceptId).Visible);
            Assert.AreEqual(string.Empty, slot.FindById(UiElement.ItemSlotTextId).Text);
            Assert.IsNull(slot.TooltipText);
        }

        [TestMethod]
        public void RetailHud_SidePacksPaperdollGroundContainerAndDragDrop_WorkEndToEnd()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR DAT files not available.");

            var hud = new HudController(loadRetailLayouts: true);
            Assert.IsTrue(hud.RetailLayoutsLoaded);
            hud.ShowPanelsDock = true;
            hud.SelectTab(HudPanelTab.Inventory);
            hud.Layout(1280, 720);

            const uint MainPackId = 0x50000001u;
            const uint SidePackId = 0x80000010u;
            const uint SwordId = 0x80000020u;
            const uint ArrowsId = 0x80000021u;
            const uint ChestId = 0x70000030u;
            const uint LootId = 0x80000031u;

            var sword = new HudItemEntry { ObjectId = SwordId, Name = "Iron Sword", Icon = new ItemIconSpec(0x06001100u), StackCount = 1, ContainerId = MainPackId, SlotIndex = 0 };
            var arrows = new HudItemEntry { ObjectId = ArrowsId, Name = "Arrows", Icon = new ItemIconSpec(0x06001101u), StackCount = 50, MaxStackSize = 250, ContainerId = SidePackId, SlotIndex = 0 };
            var pack = new HudItemEntry { ObjectId = SidePackId, Name = "Belt Pouch", Icon = new ItemIconSpec(0x06001102u), IsContainer = true, ItemsCapacity = 24, ItemCount = 1, ContainerId = MainPackId, SlotIndex = 0 };
            var wornRing = new HudItemEntry { ObjectId = 0x80000040u, Name = "Gold Ring", Icon = new ItemIconSpec(0x06001103u), EquipSlot = EquipMask.FingerWearLeft };
            var chest = new HudItemEntry { ObjectId = ChestId, Name = "Chest", Icon = new ItemIconSpec(0x06001104u), IsContainer = true, ItemsCapacity = 120, ItemCount = 1 };
            var loot = new HudItemEntry { ObjectId = LootId, Name = "Pyreal", Icon = new ItemIconSpec(0x06001105u), StackCount = 100, ContainerId = ChestId, SlotIndex = 0 };

            hud.SetInventoryContents(
                MainPackId,
                new[] { sword },
                new[] { pack },
                new Dictionary<uint, IReadOnlyList<HudItemEntry>> { [SidePackId] = new[] { arrows } });
            hud.SetEquippedItems(new[] { wornRing });
            hud.SetGroundContainer(ChestId, chest, ChestId, Array.Empty<HudItemEntry>(), new[] { loot });

            var drawList = new UiDrawList();
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);

            // Ground container mounted & visible with loot item.
            var groundPage = hud.FindElement(0x1000005Du);
            Assert.IsNotNull(groundPage, "Retail ExternalContainerPanel (0x1000005D) must mount.");
            Assert.IsTrue(groundPage.Visible);
            var groundGrid = hud.FindElement(0x1000006Au);
            Assert.IsNotNull(groundGrid);
            Assert.IsTrue(groundGrid.Children.Count > 0);
            Assert.AreEqual(0x06001105u, groundGrid.Children[0].FindById(UiElement.ItemSlotIconChildId).ImageTextureId);

            // Paperdoll ring slot populated, body slots hidden by default and toggled by Slots checkbox.
            var leftRingSlot = hud.FindElement(0x100001DCu);
            Assert.IsNotNull(leftRingSlot);
            Assert.AreEqual(0x06001103u, leftRingSlot.Children[0].FindById(UiElement.ItemSlotIconChildId).ImageTextureId);
            var headSlot = hud.FindElement(0x100005ABu);
            Assert.IsNotNull(headSlot);
            Assert.IsFalse(headSlot.Visible);
            hud.SetShowPaperdollBodySlots(true);
            Assert.IsTrue(headSlot.Visible);
            hud.SetShowPaperdollBodySlots(false);
            var slotsCheckbox = hud.FindElement(0x100005BEu).Bounds;
            Assert.IsTrue(hud.HandleMouseDown(slotsCheckbox.X + slotsCheckbox.Width / 2, slotsCheckbox.Y + slotsCheckbox.Height / 2));
            hud.HandleMouseUp();
            Assert.IsTrue(hud.ShowPaperdollBodySlots, "A press on the Slots checkbox must not go to the doll under it.");
            hud.SetShowPaperdollBodySlots(false);

            // Side pack click switches active inventory view to Belt Pouch and displays Arrows.
            var sidePacksEl = hud.FindElement(0x100001CAu);
            Assert.IsNotNull(sidePacksEl);
            var sidePackSlot = sidePacksEl.Children[0];
            var px = sidePackSlot.Bounds.X + sidePackSlot.Bounds.Width / 2;
            var py = sidePackSlot.Bounds.Y + sidePackSlot.Bounds.Height / 2;
            Assert.IsTrue(hud.HandleMouseDown(px, py));
            hud.HandleMouseUp();
            Assert.AreEqual(SidePackId, hud.ActiveInventoryContainerId);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual("Contents of Belt Pouch", hud.FindElement(0x100001C5u).Text);
            var invGrid = hud.FindElement(0x100001C6u);
            Assert.AreEqual(0x06001101u, invGrid.Children[0].FindById(UiElement.ItemSlotIconChildId).ImageTextureId);

            // Switch back to main pack and drag Iron Sword onto paperdoll Weapon slot (0x100001DF).
            hud.SelectInventoryContainer(MainPackId);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);

            EquipMask? droppedEquipMask = null;
            uint droppedItemId = 0;
            hud.ItemDroppedOnPaperdoll = (payload, mask) =>
            {
                droppedItemId = payload.Item.ObjectId;
                droppedEquipMask = mask;
            };

            var invSlot0 = invGrid.Children[0];
            var weaponSlot = hud.FindElement(0x100001DFu).Children[0];
            Assert.IsTrue(hud.HandleMouseDown(invSlot0.Bounds.X + 10, invSlot0.Bounds.Y + 10));
            hud.HandleMouseMove(weaponSlot.Bounds.X + 10, weaponSlot.Bounds.Y + 10);
            Assert.IsTrue(hud.IsDraggingItem);
            hud.HandleMouseUp();
            Assert.IsFalse(hud.IsDraggingItem);
            Assert.AreEqual(SwordId, droppedItemId);
            Assert.IsTrue(droppedEquipMask.HasValue && (droppedEquipMask.Value & EquipMask.MeleeWeapon) != 0);

            // Drag Iron Sword onto toolbar shortcut slot 1 (0x100001A7).
            int droppedShortcut = -1;
            hud.ItemDroppedOnShortcut = (payload, idx) => droppedShortcut = idx;
            var shortcut0 = hud.FindElement(0x100001A7u).Children[0];
            Assert.IsTrue(hud.HandleMouseDown(invSlot0.Bounds.X + 10, invSlot0.Bounds.Y + 10));
            hud.HandleMouseMove(shortcut0.Bounds.X + 10, shortcut0.Bounds.Y + 10);
            hud.HandleMouseUp();
            Assert.AreEqual(0, droppedShortcut);

            // Drag Iron Sword onto empty 3D world space -> ItemDroppedOnWorld.
            uint worldDroppedId = 0;
            hud.ItemDroppedOnWorld = (payload, _, _) => worldDroppedId = payload.Item.ObjectId;
            Assert.IsTrue(hud.HandleMouseDown(invSlot0.Bounds.X + 10, invSlot0.Bounds.Y + 10));
            hud.HandleMouseMove(200, 200);
            hud.HandleMouseUp();
            Assert.AreEqual(SwordId, worldDroppedId);

            // Double-click Iron Sword -> ItemActivated.
            uint activatedId = 0;
            hud.ItemActivated = item => activatedId = item.ObjectId;
            Assert.IsTrue(hud.HandleMouseDown(invSlot0.Bounds.X + 10, invSlot0.Bounds.Y + 10));
            hud.HandleMouseUp();
            hud.Update(0.10);
            Assert.IsTrue(hud.HandleMouseDown(invSlot0.Bounds.X + 10, invSlot0.Bounds.Y + 10));
            hud.HandleMouseUp();
            Assert.AreEqual(SwordId, activatedId);

            // UseTarget mode: clicking Iron Sword selects it and exits UseTarget mode; right-click cancels.
            uint useTargetHit = 0;
            hud.UseTargetSelected = id => useTargetHit = id;
            hud.BeginUseTargetMode(0x80000099u);
            Assert.IsTrue(hud.IsUseTargetMode);
            Assert.IsTrue(hud.HandleMouseDown(invSlot0.Bounds.X + 10, invSlot0.Bounds.Y + 10));
            hud.HandleMouseUp();
            Assert.AreEqual(SwordId, useTargetHit);
            Assert.IsFalse(hud.IsUseTargetMode);

            // The pointer on an item's icon targets the item; off the icons it is the world's.
            hud.HandleMouseMove(invSlot0.Bounds.X + 10, invSlot0.Bounds.Y + 10);
            Assert.AreEqual(SwordId, hud.ItemUnderPointer);
            hud.HandleMouseMove(200, 200);
            Assert.IsNull(hud.ItemUnderPointer);

            hud.BeginUseTargetMode(0x80000099u);
            Assert.IsTrue(hud.HandleRightClick(200, 200));
            Assert.IsFalse(hud.IsUseTargetMode);

            // Stack splitter shows for stacks >= 2 and hides otherwise.
            hud.TargetName = "Arrows";
            hud.SetSelectedItemDetails(ArrowsId, stackCount: 50);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(hud.FindElement(0x100001A3u).Visible);
            Assert.IsTrue(hud.FindElement(0x100001A4u).Visible);
            Assert.AreEqual("50", hud.FindElement(0x100001A3u).Text);

            // The chest strip has only the chest's pack slots, and the empty one takes a pack but no item.
            var houseChest = new HudItemEntry { ObjectId = ChestId, Name = "Chest", Icon = chest.Icon, IsContainer = true, ItemsCapacity = 120, ContainersCapacity = 1 };
            hud.SetGroundContainer(ChestId, houseChest, ChestId, Array.Empty<HudItemEntry>(), new[] { loot });
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var chestStrip = hud.FindElement(0x10000067u);
            Assert.AreEqual(1, chestStrip.Children.Count(c => c.Visible));
            var chestPackSlot = chestStrip.Children[0];
            uint StateOverChestPackSlot(UiElement from)
            {
                Assert.IsTrue(hud.HandleMouseDown(from.Bounds.X + 10, from.Bounds.Y + 10));
                hud.HandleMouseMove(chestPackSlot.Bounds.X + 10, chestPackSlot.Bounds.Y + 10);
                hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
                var state = chestPackSlot.FindById(UiElement.ItemSlotDragAcceptId).StateId;
                hud.CancelItemDrag();
                return state;
            }
            Assert.AreEqual(UiElement.DragAcceptStateAccept, StateOverChestPackSlot(sidePackSlot));
            Assert.AreEqual(UiElement.DragAcceptStateRefuse, StateOverChestPackSlot(invSlot0));

            // Close Ground Container notifies and hides.
            uint closedContainer = 0;
            hud.GroundContainerClosed = id => closedContainer = id;
            hud.CloseGroundContainer(notify: true);
            Assert.AreEqual(ChestId, closedContainer);
            Assert.IsFalse(hud.GroundContainer.IsOpen);
        }

        [TestMethod]
        public void RetailHud_Pass3_PaperdollViewportZOrderAndHeritageCameras()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            // Retail gmPaperDollUI::UpdateForRace camera framing per heritage group.
            Assert.AreEqual(new System.Numerics.Vector3(0.12f, -2.40f, 0.88f), HudController.GetPaperdollCameraPosition(HeritageGroup.Aluvian));
            Assert.AreEqual(new System.Numerics.Vector3(0.12f, -3.00f, 0.88f), HudController.GetPaperdollCameraPosition(HeritageGroup.Gearknight));
            Assert.AreEqual(new System.Numerics.Vector3(0.12f, -3.00f, 0.88f), HudController.GetPaperdollCameraPosition(HeritageGroup.Tumerok));
            Assert.AreEqual(new System.Numerics.Vector3(0.12f, -3.40f, 1.00f), HudController.GetPaperdollCameraPosition(HeritageGroup.Lugian));
            Assert.AreEqual(new System.Numerics.Vector3(0.12f, -3.40f, 0.88f), HudController.GetPaperdollCameraPosition(HeritageGroup.Empyrean));
            Assert.AreEqual(new System.Numerics.Vector3(0.12f, -3.40f, 0.88f), HudController.GetPaperdollCameraPosition(HeritageGroup.Olthoi));
            Assert.AreEqual(new System.Numerics.Vector3(0.12f, -3.40f, 0.88f), HudController.GetPaperdollCameraPosition(HeritageGroup.OlthoiAcid));

            var hud = new HudController();
            hud.ShowPanelsDock = true;
            hud.Layout(1280, 720);
            var drawList = new UiDrawList();
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);

            // Inventory open + body slots off -> Paperdoll 0x100001D5 emits one inline viewport after background quads and before equipment slot overlays.
            Assert.IsTrue(hud.IsPaperdollViewportActive);
            Assert.IsFalse(hud.PaperdollViewportRect.IsEmpty);
            Assert.AreEqual(1, drawList.Viewports.Count);
            var vp = drawList.Viewports[0];
            Assert.AreEqual(HudController.PaperdollViewportElementId, vp.ElementId);
            Assert.AreEqual(hud.PaperdollViewportRect, vp.Bounds);
            Assert.IsTrue(vp.QuadIndex > 0, "Paperdoll viewport must render after the inventory panel background.");
            Assert.IsTrue(vp.QuadIndex < drawList.Quads.Count, "Paperdoll equipment slots and overlays must render after the 3D viewport.");

            // Where nothing is worn the doll stands for the player.
            const uint PlayerId = 0x50000001u;
            hud.SetInventoryContents(PlayerId, null, null, null);
            var examined = 0u;
            hud.ItemRightClicked = item => examined = item.ObjectId;
            var doll = hud.PaperdollViewportRect;
            for (var y = doll.Y; y < doll.Y + doll.Height && examined == 0; y += 4)
                for (var x = doll.X; x < doll.X + doll.Width && examined == 0; x += 4)
                    if (hud.TryPickPaperdollModelItem(x, y, out _, out _))
                        hud.HandleRightClick(x, y);
            Assert.AreEqual(PlayerId, examined);

            // Toggling body slots on hides the 3D viewport.
            hud.SetShowPaperdollBodySlots(true);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsFalse(hud.IsPaperdollViewportActive);
            Assert.AreEqual(0, drawList.Viewports.Count);

            // Closing the panels dock also suppresses the 3D viewport.
            hud.SetShowPaperdollBodySlots(false);
            hud.ShowPanelsDock = false;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsFalse(hud.IsPaperdollViewportActive);
            Assert.AreEqual(0, drawList.Viewports.Count);
        }

        [TestMethod]
        public void RetailHud_SlotTooltipsDragStatesAndPackStrip_MatchRetail()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR DAT files not available.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.ShowPanelsDock = true;
            hud.SelectTab(HudPanelTab.Inventory);

            const uint MainPackId = 0x50000001u;
            var sword = new HudItemEntry { ObjectId = 0x80000020u, Name = "Iron Sword", Icon = new ItemIconSpec(0x06001100u), ValidLocations = EquipMask.MeleeWeapon, ContainerId = MainPackId };
            var ring = new HudItemEntry { ObjectId = 0x80000040u, Name = "Gold Ring", Icon = new ItemIconSpec(0x06001103u), EquipSlot = EquipMask.FingerWearLeft };
            var arrows = new HudItemEntry { ObjectId = 0x80000041u, Name = "Arrow", PluralName = "Arrows", StackCount = 50, Icon = new ItemIconSpec(0x06001101u), EquipSlot = EquipMask.MissileAmmo };
            var packs = new List<HudItemEntry>();
            for (var i = 0u; i < 8; i++)
                packs.Add(new HudItemEntry { ObjectId = 0x80000100u + i, Name = $"Pack {i + 1}", Icon = new ItemIconSpec(0x06001102u), IsContainer = true, ItemsCapacity = 24 });

            hud.CharacterName = "Asheron";
            hud.MainPackItemsCapacity = 102;
            hud.MainPackContainersCapacity = 8;
            hud.SetInventoryContents(MainPackId, new[] { sword }, packs, null);
            hud.SetEquippedItems(new[] { ring, arrows });

            var drawList = new UiDrawList();
            void Draw()
            {
                hud.Layout(1280, 720);
                hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            }
            Draw();

            Assert.AreEqual("Asheron", hud.FindElement(0x100001C9u).Children[0].TooltipText);
            Assert.AreEqual("Gold Ring (worn)\nDouble-click to take off", hud.FindElement(0x100001DCu).Children[0].TooltipText);
            Assert.AreEqual("Arrows (wielded)\nDouble-click to unwield", hud.FindElement(0x100001E0u).Children[0].TooltipText);
            Assert.AreEqual("Drag necklaces here to wear them", hud.FindElement(0x100001DAu).Children[0].TooltipText);

            // The slot's icon and overlays are what the mouse is over; the slot has the text.
            var ringSlot = hud.FindElement(0x100001DCu).Children[0];
            hud.HandleMouseMove(ringSlot.Bounds.X + 10, ringSlot.Bounds.Y + 10);
            hud.Update(1.0);
            Assert.AreEqual(ringSlot.TooltipText, hud.ActiveTooltipText);

            // A sword dragged over the doll: refused by the neck, taken by the weapon and shield slots while legal.
            var grid = hud.FindElement(0x100001C6u).Children[0].Bounds;
            Assert.IsTrue(hud.HandleMouseDown(grid.X + 10, grid.Y + 10));
            uint StateOver(uint slotId)
            {
                var slot = hud.FindElement(slotId).Children[0];
                hud.HandleMouseMove(slot.Bounds.X + 10, slot.Bounds.Y + 10);
                Draw();
                return slot.FindById(UiElement.ItemSlotDragAcceptId).StateId;
            }
            Assert.AreEqual(UiElement.DragAcceptStateRefuse, StateOver(0x100001DAu));
            Assert.AreEqual(UiElement.DragAcceptStateAccept, StateOver(0x100001DFu));
            Assert.AreEqual(UiElement.DragAcceptStateAccept, StateOver(0x100001E1u));
            hud.IsWieldLegal = _ => false;
            Assert.AreEqual(UiElement.DragAcceptStateRefuse, StateOver(0x100001DFu));
            hud.CancelItemDrag();

            // Eight packs in a strip seven slots tall: the last is a scroll away.
            var strip = hud.FindElement(0x100001CAu);
            var scrollbar = hud.FindElement(0x100001CBu);
            Assert.AreEqual(7, strip.Children.Count);
            Assert.IsTrue(scrollbar.Visible);
            var top = strip.Children[0].Bounds;
            Assert.IsTrue(hud.HandleScroll(top.X + 10, top.Y + 10, -1));
            Draw();
            Assert.AreEqual(1, strip.ItemListFirstIndex);
            Assert.AreEqual("Pack 8", strip.Children[6].TooltipText);

            // Fewer than the strip holds: no slot past the capacity, and no scrollbar.
            hud.MainPackContainersCapacity = 3;
            hud.SetInventoryContents(MainPackId, new[] { sword }, new[] { packs[0] }, null);
            Draw();
            Assert.AreEqual(3, strip.Children.Count(c => c.Visible));
            Assert.IsFalse(scrollbar.Visible);
        }
    }
}
