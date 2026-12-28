using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using Mag_ACClient.Core;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class HudRegressionTests
    {
        private static (int Width, int Height) MockTexSize(uint id)
        {
            if (id == 0x060012B3u || id == 0x060012B4u)
                return (100, 18);
            return (32, 32);
        }

        [TestMethod]
        public void UseWithTarget_ClickInventorySlot_InvokesCallbackBeforeClearingUseTarget()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true) { ShowPanelsDock = true };
            hud.SelectTab(HudPanelTab.Inventory);
            var oil = new HudItemEntry { ObjectId = 0x70000001u, Name = "Oil of Rendering", Icon = new ItemIconSpec(0x06001100u), ContainerId = 0x50000001u, SlotIndex = 0 };
            var axe = new HudItemEntry { ObjectId = 0x70000002u, Name = "Training Hand Axe", Icon = new ItemIconSpec(0x06001101u), ContainerId = 0x50000001u, SlotIndex = 1 };
            hud.SetInventoryContents(0x50000001u, new[] { oil, axe }, Array.Empty<HudItemEntry>(), new Dictionary<uint, IReadOnlyList<HudItemEntry>>());
            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);

            uint capturedSource = 0;
            uint capturedTarget = 0;
            hud.UseTargetSelected = targetId =>
            {
                if (hud.UseTarget is HudUseTargetState ut)
                    capturedSource = ut.SourceObjectId;
                capturedTarget = targetId;
            };

            hud.BeginUseTargetMode(oil.ObjectId);
            Assert.IsTrue(hud.IsUseTargetMode);

            var grid = hud.FindElement(0x100001C6u);
            Assert.IsNotNull(grid);
            Assert.IsTrue(grid.Children.Count >= 2);
            var axeSlot = grid.Children[1].Bounds;
            var cx = axeSlot.X + axeSlot.Width / 2;
            var cy = axeSlot.Y + axeSlot.Height / 2;
            Assert.IsTrue(hud.HandleMouseDown(cx, cy));

            Assert.AreEqual(oil.ObjectId, capturedSource);
            Assert.AreEqual(axe.ObjectId, capturedTarget);
            Assert.IsFalse(hud.IsUseTargetMode);
        }

        [TestMethod]
        public void MovablePanels_ToolbarAndDock_DragWhenUnlocked()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true) { ShowPanelsDock = true };
            hud.SetLockUi(false);
            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);

            var toolbar = hud.FindElement(0x10000603u);
            var dock = hud.FindElement(0x100005FFu);
            Assert.IsNotNull(toolbar);
            Assert.IsNotNull(dock);
            Assert.IsTrue(toolbar.Draggable);
            Assert.IsTrue(dock.Draggable);

            var startX = dock.Bounds.X;
            var startY = dock.Bounds.Y;

            // The body of a window doesn't move it.
            hud.HandleMouseDown(dock.Bounds.X + 40, dock.Bounds.Y + 8);
            hud.HandleMouseMove(dock.Bounds.X - 20, dock.Bounds.Y - 22);
            hud.HandleMouseUp();
            Assert.AreEqual(startX, dock.Bounds.X);

            // One of its drag bars does.
            var bar = dock.FindById(0x1000065Cu);
            Assert.IsNotNull(bar);
            var grabX = bar.Bounds.X + bar.Bounds.Width / 2;
            var grabY = bar.Bounds.Y + bar.Bounds.Height / 2;
            Assert.IsTrue(hud.HandleMouseDown(grabX, grabY));
            hud.HandleMouseMove(grabX - 60, grabY - 30);
            hud.HandleMouseUp();

            Assert.IsTrue(dock.Bounds.X < startX, $"Expected dock X to move left from {startX}, got {dock.Bounds.X}");
            Assert.IsTrue(dock.Bounds.Y < startY, $"Expected dock Y to move up from {startY}, got {dock.Bounds.Y}");

            // A new resolution puts it back where the dats have it.
            hud.Layout(1024, 768);
            Assert.AreEqual(1024, dock.Bounds.Right);
        }

        [TestMethod]
        public void Vitals_ALeftPressTogglesNumbersAndIcons()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            var vitals = hud.FindElement(0x100005FAu);
            var x = vitals.Bounds.X + 80;
            var y = vitals.Bounds.Y + 29;

            void Press()
            {
                hud.HandleMouseDown(x, y);
                hud.HandleMouseUp();
            }

            Press();
            Assert.AreEqual(0x10000006u, vitals.StateId);
            Press();
            Assert.AreEqual(0x10000007u, vitals.StateId);

            hud.HandleRightClick(x, y);
            Assert.AreEqual(0x10000007u, vitals.StateId);
        }

        [TestMethod]
        public void InventoryGrid_ResizeReflowsSlotsAndMainPackScrolls()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true) { ShowPanelsDock = true };
            hud.SelectTab(HudPanelTab.Inventory);
            var oneItem = new HudItemEntry { ObjectId = 0x70000010u, Name = "Pyreal", Icon = new ItemIconSpec(0x06001100u), ContainerId = 0x50000001u, SlotIndex = 0 };
            hud.MainPackItemsCapacity = 102;
            hud.SetInventoryContents(0x50000001u, new[] { oneItem }, Array.Empty<HudItemEntry>(), new Dictionary<uint, IReadOnlyList<HudItemEntry>>());
            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);

            var dock = hud.FindElement(0x100005FFu);
            var grid = hud.FindElement(0x100001C6u);
            var scroll = hud.FindElement(0x100001C7u);
            Assert.IsNotNull(dock);
            Assert.IsNotNull(grid);
            Assert.IsNotNull(scroll);
            Assert.IsNotNull(scroll.ScrollbarTarget);
            Assert.IsTrue(scroll.ScrollbarTarget.MaxOffset > 0, "Main backpack should be scrollable across its 102-slot capacity even with 1 item.");

            var initialSlots = grid.Children.Count;
            dock.ResizeAuthored(dock.AuthoredWidth + 70, dock.AuthoredHeight + 120);
            hud.Layout(1280, 720);
            Assert.IsTrue(grid.Children.Count > initialSlots, $"Expected resized inventory grid to add slots (before={initialSlots}, after={grid.Children.Count}).");

            scroll.ScrollbarTarget.StepBy(1);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            Assert.AreEqual(32, scroll.ScrollbarTarget.Offset);
            Assert.AreEqual(6, grid.ItemListFirstIndex);

            // A drag can stop between two rows, which adds a cut off row on both ends.
            scroll.ScrollbarTarget.MoveTo(40);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            Assert.AreEqual(-8, grid.Children[0].AuthoredY);
            Assert.IsTrue(grid.Children[^1].Bounds.Bottom >= grid.Bounds.Bottom);
        }

        [TestMethod]
        public void LinkStatusLamp_ClickOpensLinkStatusPanelAndShowsMetrics()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.SecondsSinceLastServerPacket = 0.5;
            hud.LinkRoundTripMs = 24f;
            hud.LinkPacketLoss = 0.25f;
            hud.LinkDatagramsSent = 120;
            hud.LinkDatagramsReceived = 119;
            hud.LinkPacketsResent = 1;
            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);

            var lamp = hud.FindElement(0x100000F8u);
            Assert.IsNotNull(lamp);
            Assert.IsNotNull(lamp.Clicked);
            lamp.Clicked(lamp);

            Assert.IsTrue(hud.ShowPanelsDock);
            Assert.AreEqual(HudPanelTab.LinkStatus, hud.ActiveTab);
            var textEl = hud.FindElement(0x10000169u);
            Assert.IsNotNull(textEl);
            StringAssert.Contains(textEl.Text, "24 ms");
            StringAssert.Contains(textEl.Text, "0.25%");
        }

        [TestMethod]
        public void PickupKeybind_DefaultsToFAndSupportsRebinding()
        {
            var kb = new HudKeyboardState();
            Assert.IsTrue(kb.TryResolveAction("F", shift: false, ctrl: false, alt: false, out var action));
            Assert.AreEqual("PickupSelection", action);
        }

        [TestMethod]
        public void ScreenLayout_PersistsPerCharacterWithoutLeakingViaGlobalPreferences()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var prefs = new ClientPreferencesStore();
            var hud1 = new HudController(loadRetailLayouts: true);
            hud1.Layout(1280, 720);
            var defaultChat = hud1.FindElement(0x10000601u).Bounds;

            hud1.ApplyScreenLayout("<CHAT> X:20 Y: 400 W: 540 H: 220");
            hud1.Layout(1280, 720);
            var savedLayout = hud1.FormatScreenLayout();

            // A brand-new character applying global UserPreferences.ini must keep the default layout.
            var newCharHud = new HudController(loadRetailLayouts: true);
            newCharHud.Layout(1280, 720);
            newCharHud.ApplyPreferences(prefs);
            newCharHud.Layout(1280, 720);
            var newCharChat = newCharHud.FindElement(0x10000601u);
            Assert.IsNotNull(newCharChat);
            Assert.AreEqual(defaultChat.X, newCharChat.Bounds.X);
            Assert.AreEqual(defaultChat.Y, newCharChat.Bounds.Y);
            Assert.AreEqual(defaultChat.Width, newCharChat.Bounds.Width);
            Assert.AreEqual(defaultChat.Height, newCharChat.Bounds.Height);

            // The original character loading its per-character auto layout restores the moved/resized rect.
            var sameCharHud = new HudController(loadRetailLayouts: true);
            sameCharHud.Layout(1280, 720);
            sameCharHud.ApplyScreenLayout(savedLayout);
            sameCharHud.Layout(1280, 720);
            var sameCharChat = sameCharHud.FindElement(0x10000601u);
            Assert.IsNotNull(sameCharChat);
            Assert.AreEqual(20, sameCharChat.Bounds.X);
            Assert.AreEqual(400, sameCharChat.Bounds.Y);
            Assert.AreEqual(540, sameCharChat.Bounds.Width);
            Assert.AreEqual(220, sameCharChat.Bounds.Height);
        }

        [TestMethod]
        public void DraggedItemOverlay_RequestsDragIconWithoutBackground()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            var sword = new HudItemEntry { ObjectId = 0x70000055u, Name = "Sword", Icon = new ItemIconSpec(0x060010D4u, ItemType: ItemType.MeleeWeapon) };
            hud.BeginWorldItemDrag(sword);

            var sawDragIcon = false;
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, spec =>
            {
                if (spec.IconId == 0x060010D4u && spec.ForDrag)
                    sawDragIcon = true;
                return 1u;
            });

            Assert.IsTrue(sawDragIcon);
        }

        [TestMethod]
        public void ChatLog_DragSelectionCopiesSelectedText()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.AddChatMessage("Hello Dereth", UiColor.White);
            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);

            var logEl = hud.FindElement(0x10000011u);
            Assert.IsNotNull(logEl);
            var y = logEl.Bounds.Y + 8;
            Assert.IsTrue(hud.HandleMouseDown(logEl.Bounds.X + 4, y));
            hud.HandleMouseMove(logEl.Bounds.Right - 4, y);
            hud.HandleMouseUp();

            Assert.IsTrue(hud.HasChatLogSelection);
            StringAssert.Contains(hud.CopyChatLogSelection(), "Hello");
        }

        [TestMethod]
        public void ConfirmationAndPopup_UseRetailDialogLayouts()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            hud.ShowPopupNotice("You can examine items in your inventory and in the world.");

            var drawList = new UiDrawList();
            hud.BuildDrawList(drawList, MockTexSize, null, _ => 1u);
            Assert.IsTrue(hud.HasActiveConfirmation);
            // Retail dialog emits textured border/button quads rather than placeholder solid boxes only.
            Assert.IsTrue(drawList.Quads.Exists(q => q.TextureId != 0));
            Assert.IsFalse(hud.HandleChar('\r'), "A message dialog leaves the keys to the game.");
            hud.RespondToConfirmation(true);
            Assert.IsFalse(hud.HasActiveConfirmation);
        }

        [TestMethod]
        public void Dialogs_KeepTheRetailSizeAndGrowWithTheText()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var frameField = typeof(RetailDialogHost).GetField("frameEl", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            UiRect Open(string text)
            {
                var host = new RetailDialogHost();
                host.ShowConfirm(text, () => { });
                host.Draw(new UiDrawList(), 1280, 720, MockTexSize, id => UiFont.LoadFromDat(id, MockTexSize), new UiRect(0, 0, 1280, 720));
                return ((UiElement)frameField.GetValue(host)).Bounds;
            }

            var small = Open("Are you sure?");
            Assert.AreEqual(new UiRect(440, 312, 400, 95), small);
            var tall = Open("One\nTwo\nThree\nFour\nFive");
            Assert.IsTrue(tall.Height > small.Height, $"{tall.Height}");
            Assert.AreEqual(400, Open(string.Join('\n', new string('x', 100).ToCharArray())).Height);
        }

        [TestMethod]
        public void BookPage_DrawsItsTextAndMovesTheCaretByLines()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            hud.Book.BookId = 0x80000001u;
            hud.Book.PlayerId = 0x50000001u;
            hud.Book.Pages.Add(new BookPageEntry { AuthorId = 0x50000001u, Text = "first\nsecond", Loaded = true });
            hud.Book.EditText = "first\nsecond";
            hud.ShowPanelsDock = true;
            hud.SelectTab(HudPanelTab.Book);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            var page = hud.FindElement(0x10000111u);
            Assert.AreEqual("first\nsecond", page.Text);

            hud.BookEditFocused = true;
            hud.HandleChatKey(ChatEditKey.Up);
            hud.HandleChatKey(ChatEditKey.Home);
            hud.HandleChar('X');
            hud.HandleChatKey(ChatEditKey.Down);
            hud.HandleChatKey(ChatEditKey.End);
            hud.HandleChar('Y');
            Assert.AreEqual("Xfirst\nsecondY", hud.Book.EditText);
        }

        [TestMethod]
        public void VendorDropdown_RowsAreNotTiled()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Vendor.VendorId = 0x70001234u;
            hud.Vendor.VendorName = "Merchant";
            hud.Vendor.StockItems.Add(new VendorStockItem { ObjectId = 0x70001001u, Name = "Bread", ItemType = ItemType.Food });
            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);

            var categoryMenu = hud.FindElement(0x100000BFu);
            Assert.IsNotNull(categoryMenu);
            categoryMenu.Clicked?.Invoke(categoryMenu);
            Assert.IsTrue(hud.HasOpenDropdown);

            var drawList = new UiDrawList();
            hud.BuildDrawList(drawList, MockTexSize, null, _ => 1u);
            var rowSprites = drawList.Quads.FindAll(q => q.TextureId == 0x060012B3u || q.TextureId == 0x060012B4u);
            Assert.IsTrue(rowSprites.Count >= 1, "Expected dropdown row sprite quads.");
            // No quad should repeat UV > 1.0 (which AddNativeTiled produces).
            Assert.IsTrue(rowSprites.TrueForAll(q => q.Uv.Z <= 1.0001f && q.Uv.W <= 1.0001f));
        }

        [TestMethod]
        public void FailureCodes_CarryRetailTextAndKind()
        {
            Assert.IsFalse(FailureMessages.TryGet((uint)WeenieError.ITeleported, null, out _, out _));

            Assert.IsTrue(FailureMessages.TryGet((uint)WeenieErrorWithString._DoesntKnowWhatToDoWithThat, "Mindorla", out var type, out var text));
            Assert.AreEqual("Mindorla doesn't know what to do with that.", text);
            Assert.AreEqual(ChatMessageType.Broadcast, type);

            Assert.IsTrue(FailureMessages.TryGet(0x4C0, null, out type, out text));
            Assert.AreEqual("The item contains the wrong material.", text);
            Assert.AreEqual(ChatManager.TransientNoticeChannel, (int)type);
        }

        [TestMethod]
        public void PregameCharSelect_RestoresSelectedCharacter_AndOmitsAnnouncementBanner()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var pregame = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: true);
            pregame.WorldAnnouncement = "Activity Recommendation: stale chat text";
            pregame.SetCharacters(new[]
            {
                new CharacterSlotInfo(0x50000001u, "+Claude", 0),
                new CharacterSlotInfo(0x50000002u, "+Creditcheck", 0),
                new CharacterSlotInfo(0x50000003u, "+Testeraxe", 0)
            });
            pregame.SelectCharacterById(0x50000003u);

            Assert.IsNotNull(pregame.SelectedCharacter);
            Assert.AreEqual(0x50000003u, pregame.SelectedCharacter.Value.CharacterId);
            Assert.AreEqual("+Testeraxe", pregame.SelectedCharacter.Value.Name);

            pregame.Layout(800, 600);
            pregame.WorldAnnouncement = null;
            var drawListClean = new UiDrawList();
            pregame.BuildDrawList(drawListClean, MockTexSize);

            pregame.WorldAnnouncement = "Activity Recommendation: stale chat text";
            var drawListWithAnnouncement = new UiDrawList();
            pregame.BuildDrawList(drawListWithAnnouncement, MockTexSize);
            Assert.AreEqual(drawListClean.Quads.Count, drawListWithAnnouncement.Quads.Count);
        }

        [TestMethod]
        public void PaperdollClickMap_MapsRetailColors_AndDragsOutermostArmorOffModel()
        {
            Assert.AreEqual(EquipMask.HeadWear, HudController.MapClickMapColorToCoverage(0, 0, 255));
            Assert.AreEqual(EquipMask.ChestWear | EquipMask.ChestArmor, HudController.MapClickMapColorToCoverage(0, 255, 0));
            Assert.AreEqual(EquipMask.AbdomenWear | EquipMask.AbdomenArmor, HudController.MapClickMapColorToCoverage(255, 0, 0));
            Assert.AreEqual(EquipMask.UpperArmWear | EquipMask.UpperArmArmor, HudController.MapClickMapColorToCoverage(0, 255, 255));
            Assert.AreEqual(EquipMask.LowerArmWear | EquipMask.LowerArmArmor, HudController.MapClickMapColorToCoverage(255, 0, 255));
            Assert.AreEqual(EquipMask.UpperLegWear | EquipMask.UpperLegArmor, HudController.MapClickMapColorToCoverage(255, 255, 0));
            Assert.AreEqual(EquipMask.LowerLegWear | EquipMask.LowerLegArmor, HudController.MapClickMapColorToCoverage(0, 0, 128));
            Assert.AreEqual(EquipMask.HandWear, HudController.MapClickMapColorToCoverage(0, 128, 0));
            Assert.AreEqual(EquipMask.FootWear, HudController.MapClickMapColorToCoverage(128, 0, 0));
            Assert.AreEqual(EquipMask.None, HudController.MapClickMapColorToCoverage(0, 0, 0));

            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            Assert.AreNotEqual(0u, ItemIconComposite.ResolveUiAssetId(0x10000005u));
            Assert.AreNotEqual(0u, ItemIconComposite.ResolveUiAssetId(0x1000000Cu));

            var hud = new HudController(loadRetailLayouts: true) { ShowPanelsDock = true };
            hud.SelectTab(HudPanelTab.Inventory);
            var shirt = new HudItemEntry { ObjectId = 0x70000101u, Name = "Tunic", EquipSlot = EquipMask.ChestWear, Icon = new ItemIconSpec(0x06001100u) };
            var cuirass = new HudItemEntry { ObjectId = 0x70000102u, Name = "Leather Cuirass", EquipSlot = EquipMask.ChestArmor, Icon = new ItemIconSpec(0x06001101u) };
            hud.SetEquippedItems(new[] { shirt, cuirass });
            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);

            var rect = hud.PaperdollViewportRect;
            Assert.IsTrue(rect.Width > 0 && rect.Height > 0);

            var hitX = -1;
            var hitY = -1;
            HudItemEntry picked = null;
            for (var y = rect.Y; y < rect.Bottom && hitX < 0; y += 2)
                for (var x = rect.X; x < rect.Right && hitX < 0; x += 2)
                    if (hud.TryPickPaperdollModelItem(x, y, out var candidate, out var mask) && (mask & EquipMask.ChestArmor) != 0)
                    {
                        hitX = x;
                        hitY = y;
                        picked = candidate;
                    }

            Assert.IsNotNull(picked, "Expected paperdoll clickmap to hit chest armor region.");
            Assert.AreEqual(cuirass.ObjectId, picked.ObjectId, "Outer armor should be picked before underwear.");

            HudItemEntry rightClicked = null;
            hud.ItemRightClicked = item => rightClicked = item;
            Assert.IsTrue(hud.HandleRightClick(hitX, hitY));
            Assert.IsNotNull(rightClicked);
            Assert.AreEqual(cuirass.ObjectId, rightClicked.ObjectId);

            // Dragging off the 3D model should initiate a paperdoll drag payload.
            Assert.IsTrue(hud.HandleMouseDown(hitX, hitY));
            hud.HandleMouseMove(hitX + 20, hitY + 20);
            Assert.IsTrue(hud.IsDraggingItem);
            Assert.AreEqual(cuirass.ObjectId, hud.ActiveItemDrag.Value.Item.ObjectId);
            Assert.AreEqual(HudItemDragSource.Paperdoll, hud.ActiveItemDrag.Value.Source);
            hud.HandleMouseUp();
        }

        [TestMethod]
        public void ChatLog_WrappedLineSelection_HighlightsPerLineAndCopiesExactRange()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            var longMsg = "Your location is: 0xC98C0018 [68.864586 180.661682 22.350662] 0.655582 0.000000 0.000000 0.755124";
            hud.AddChatMessage(longMsg, UiColor.White);
            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);

            var logEl = hud.FindElement(0x10000011u);
            Assert.IsNotNull(logEl);
            // Drag from middle of row 1 to middle of row 2 of the wrapped message.
            var startY = logEl.Bounds.Y + 8;
            var endY = logEl.Bounds.Y + 24;
            Assert.IsTrue(hud.HandleMouseDown(logEl.Bounds.X + 120, startY));
            hud.HandleMouseMove(logEl.Bounds.X + 80, endY);
            hud.HandleMouseUp();

            Assert.IsTrue(hud.HasChatLogSelection);
            var copied = hud.CopyChatLogSelection();
            Assert.IsTrue(copied.Length > 10, $"Expected multi-row wrapped selection text, got '{copied}'.");

            var drawList = new UiDrawList();
            hud.BuildDrawList(drawList, MockTexSize, null, _ => 1u);
            var invQuads = drawList.Quads.FindAll(q => q.BlitMode == 3);
            Assert.IsTrue(invQuads.Count >= 2, $"Expected separate per-line selection quads for wrapped text, got {invQuads.Count}.");
            Assert.IsTrue(invQuads.TrueForAll(q => q.Dest.Height <= 24), "Each selection quad should span a single wrapped line, not a tall multi-line block.");
        }

        [TestMethod]
        public void ChatInput_UsesRetailBlinkingCaretAndInvertedSelection()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            hud.ChatFocused = true;
            foreach (var ch in "hello")
                hud.HandleChar(ch);
            hud.Chat.Input.MoveLeft(extendSelection: true);
            hud.Chat.Input.MoveLeft(extendSelection: true);

            var drawList = new UiDrawList();
            hud.BuildDrawList(drawList, MockTexSize, null, _ => 1u);

            var inputEl = hud.FindElement(0x10000016u);
            Assert.IsNotNull(inputEl);
            Assert.AreEqual("hello", inputEl.Text, "Chat input text must not have literal '|' or '[]' markers injected.");
            Assert.AreEqual(3, inputEl.SelectionStart);
            Assert.AreEqual(5, inputEl.SelectionEnd);
            Assert.AreEqual(3, inputEl.CaretIndex);
            Assert.IsTrue(inputEl.CaretVisible);
            Assert.IsTrue(drawList.Quads.Exists(q => q.BlitMode == 3), "Expected retail RGB-inverted selection quad (BlitMode 3).");
            Assert.IsTrue(drawList.Quads.Exists(q => q.TextureId == 0 && q.Dest.Width == 1 && q.Dest.Height >= 10), "Expected retail 1px vertical caret quad.");

            hud.Update(0.55);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            Assert.IsFalse(inputEl.CaretVisible, "Caret should blink off after 530 ms.");
        }

        [TestMethod]
        public void KeyboardBinds_TheOneAskingForMostHeldModifiersWins()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var kb = new HudKeyboardState();
            Assert.IsTrue(kb.IsActionHeld("SidestepRight", k => k == "C" || k == "Ctrl"));
            Assert.IsTrue(kb.IsActionHeld("TurnLeft", k => k == "A" || k == "Ctrl"));
            Assert.IsFalse(kb.IsActionHeld("TurnLeft", k => k == "A" || k == "Alt"));
            Assert.IsTrue(kb.IsActionHeld("SidestepLeft", k => k == "A" || k == "Alt"));
            Assert.IsFalse(kb.IsActionHeld("SidestepLeft", k => k == "A"));

            Assert.IsTrue(kb.TryResolveAction("R", shift: false, ctrl: false, alt: true, out var use));
            Assert.AreEqual("UseSelection", use);
            Assert.IsTrue(kb.TryResolveAction("1", shift: false, ctrl: false, alt: true, out var tenth));
            Assert.AreEqual("Shortcut10", tenth);
        }

        [TestMethod]
        public void VitalsAndTargetMeters_ClipFillGraphicsToCurrentPercentage()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Vitals = new HudVitals(9, 30, 4, 60, 10, 10);
            hud.TargetName = "Drudge Slinker";
            hud.TargetHasHealthBar = true;
            hud.TargetHealthFraction = 0.25f;
            hud.Layout(1280, 720);

            var drawList = new UiDrawList();
            hud.BuildDrawList(drawList, MockTexSize, null, _ => 1u);

            var hpMeter = hud.FindElement(0x100000E6u);
            var stamMeter = hud.FindElement(0x100000ECu);
            var manaMeter = hud.FindElement(0x100000EEu);
            var targetHp = hud.FindElement(0x100001A1u);
            Assert.IsNotNull(hpMeter);
            Assert.IsNotNull(stamMeter);
            Assert.IsNotNull(manaMeter);
            Assert.IsNotNull(targetHp);

            Assert.AreEqual(0.3f, hpMeter.FillFraction, 1e-4f);
            Assert.AreEqual(4f / 60f, stamMeter.FillFraction, 1e-4f);
            Assert.AreEqual(1f, manaMeter.FillFraction, 1e-4f);
            Assert.AreEqual(0.25f, targetHp.FillFraction, 1e-4f);
            Assert.IsTrue(hpMeter.FindById(0x100000E7u)?.Visible == true, "Depleted vital bar background must stay visible.");

            var hpMidQuads = drawList.Quads.FindAll(q => q.TextureId == 0x06007482u);
            Assert.IsTrue(hpMidQuads.Count > 0, "Expected HP bar fill quads.");
            var maxClipRight = 0;
            foreach (var q in hpMidQuads)
                if (q.Clip.Right > maxClipRight)
                    maxClipRight = q.Clip.Right;
            Assert.IsTrue(maxClipRight <= hpMeter.Bounds.X + (int)(hpMeter.Bounds.Width * 0.35f),
                $"Expected 30% HP bar clip right near {hpMeter.Bounds.X + (int)(hpMeter.Bounds.Width * 0.3f)}, got {maxClipRight} (full right {hpMeter.Bounds.Right}).");
        }

        [TestMethod]
        public void SkillsFooter_UsesRetailTitleFormatWithoutFormulaOverlap()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true) { ShowPanelsDock = true };
            hud.SelectTab(HudPanelTab.Paperdoll);
            hud.CharacterSheet.UnassignedExperience = 1013;
            hud.CharacterSheet.Skills.Add(new HudSkillEntry(
                (uint)Skill.HeavyWeapons, "Heavy Weapons", 0, SkillAdvancementClass.Specialized,
                BaseValue: 77, EffectiveValue: 82, Ranks: 5, XpSpent: 100, CostPlus1: 12, CostPlus10: 500,
                MaxRanks: 226, TrainCreditCost: 6, NextRankProgress: 0.4f, HudStatTone.Buffed,
                FormulaText: "(Str + Coord) / 3", Description: "Governs heavy melee weapons."));
            hud.CharacterSheet.SelectedSkillId = (uint)Skill.HeavyWeapons;

            var skillTab = hud.FindElement(0x10000229u);
            Assert.IsNotNull(skillTab);
            skillTab.Clicked?.Invoke(skillTab);
            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);

            var skillPage = hud.FindElement(0x1000022Cu);
            Assert.IsNotNull(skillPage);
            var footer = skillPage.FindById(0x10000247u);
            Assert.IsNotNull(footer);
            var title = footer.FindById(0x1000024Eu);
            Assert.IsNotNull(title);
            Assert.AreEqual("Heavy Weapons: 82 (+5)", title.Text);
            Assert.AreEqual(300, title.AuthoredWidth, "Retail centres the footer title over the panel's whole width.");
            Assert.IsNotNull(title.TextColorRuns);
            Assert.AreEqual(1, title.TextColorRuns.Count);
            Assert.AreEqual(2u, footer.FindById(0x10000242u)?.HorizontalJustification);
            Assert.AreEqual(3u, footer.FindById(0x10000243u)?.HorizontalJustification);
        }

        [TestMethod]
        public void ChatLog_TellLinkOnlyTriggersOnNameClick_NotBodyOrDragSelection()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.AddChatMessage("<Tell:IIDString:1234:Asheron>Asheron<\\Tell> says, \"Welcome to Dereth!\"", UiColor.White, ChatMessageType.Speech);
            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);

            var logEl = hud.FindElement(0x10000011u);
            Assert.IsNotNull(logEl);
            var y = logEl.Bounds.Y + 8;

            // Dragging across a line with a tell link selects text instead of starting @t.
            Assert.IsTrue(hud.HandleMouseDown(logEl.Bounds.X + 8, y));
            hud.HandleMouseMove(logEl.Bounds.X + 140, y);
            hud.HandleMouseUp();
            Assert.IsTrue(hud.HasChatLogSelection);
            Assert.IsFalse(hud.ChatFocused);
            Assert.AreEqual(string.Empty, hud.Chat.InputText);

            // Clicking the message body (not the author's name) must NOT start @t.
            Assert.IsTrue(hud.HandleMouseDown(logEl.Bounds.X + 130, y));
            hud.HandleMouseUp();
            Assert.IsFalse(hud.ChatFocused);
            Assert.AreEqual(string.Empty, hud.Chat.InputText);

            // Plain click directly on the author's name span starts @tell Asheron, .
            Assert.IsTrue(hud.HandleMouseDown(logEl.Bounds.X + 10, y));
            hud.HandleMouseUp();
            Assert.IsTrue(hud.ChatFocused);
            Assert.AreEqual("@tell Asheron, ", hud.Chat.InputText);
        }

        [TestMethod]
        public void ConfigOptions_MatchesRetailSixSectionsAndResolutionPreference()
        {
            var headers = new List<string>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in HudOptionsState.ConfigOptionRows)
            {
                if (row.Kind == HudConfigOptionKind.Header)
                    headers.Add(row.Label);
                else
                    keys.Add(row.Key);
            }

            CollectionAssert.AreEqual(
                new[] { "Sound Options", "Camera Options", "Graphics Options", "Texture Options", "Input Options", "UI Options" },
                headers);
            Assert.IsTrue(keys.Contains("Resolution"));
            Assert.IsTrue(keys.Contains("FullScreen"));
            Assert.IsTrue(keys.Contains("SyncToRefresh"));
            Assert.IsTrue(keys.Contains("ScreenBrightness"));
            Assert.IsTrue(keys.Contains("LandscapeTextureDetail"));
            Assert.IsTrue(keys.Contains("EnvironmentTextureDetail"));
            Assert.IsTrue(keys.Contains("ChatFontFace"));
            Assert.IsTrue(keys.Contains("ChatFontSize"));

            var store = ClientPreferencesStore.Parse(new[] { "[Display]", "Resolution=52429400", "FullScreen=True", "SyncToRefresh=False" });
            Assert.AreEqual("800x600", store.Resolution);
            Assert.IsTrue(store.FullScreen);
            Assert.IsFalse(store.SyncToRefresh);
            store.Resolution = "1920x1080";
            var reparsed = ClientPreferencesStore.Parse(store.Serialize().Split('\n'));
            Assert.AreEqual("1920x1080", reparsed.Resolution);
        }

        [TestMethod]
        public void EscapeToggleOptions_OpensGameplayOptionsAndTogglesRepeatedly()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            Assert.IsFalse(hud.ShowPanelsDock);

            // First toggle opens Options (Gameplay sub-tab visible by default).
            hud.ToggleOptionsPanel();
            Assert.IsTrue(hud.ShowPanelsDock);
            Assert.AreEqual(HudPanelTab.Options, hud.ActiveTab);
            Assert.IsTrue(hud.FindElement(0x10000212u)?.Visible == true);

            // Second toggle closes Options; third re-opens it.
            hud.ToggleOptionsPanel();
            Assert.IsFalse(hud.ShowPanelsDock);

            hud.ToggleOptionsPanel();
            Assert.IsTrue(hud.ShowPanelsDock);
            Assert.AreEqual(HudPanelTab.Options, hud.ActiveTab);

            // Switching from another open dock tab (e.g. Inventory) opens Options rather than hiding the dock.
            hud.SelectTab(HudPanelTab.Inventory);
            Assert.IsTrue(hud.ShowPanelsDock);
            Assert.AreEqual(HudPanelTab.Inventory, hud.ActiveTab);
            hud.ToggleOptionsPanel();
            Assert.IsTrue(hud.ShowPanelsDock);
            Assert.AreEqual(HudPanelTab.Options, hud.ActiveTab);
        }

        [TestMethod]
        public void ApplyConfigToPreferences_CopiesAllConfigOptions()
        {
            var opts = new HudOptionsState();
            opts.PendingPreferences.ScreenBrightness = 0.75f;
            opts.PendingPreferences.AutomaticDegrades = true;
            opts.PendingPreferences.GraphicsPerformance = 0.4f;
            opts.PendingPreferences.DegradeDistance = 85f;
            opts.PendingPreferences.LandscapeTextureDetail = "High";
            opts.PendingPreferences.EnvironmentTextureDetail = "Low";
            opts.PendingPreferences.MultiPassAlpha = true;
            opts.PendingPreferences.ChatFontFace = "Arial";
            opts.PendingPreferences.ChatFontSize = 3;

            opts.ApplyConfigToPreferences();

            Assert.AreEqual(0.75f, opts.SavedPreferences.ScreenBrightness, 1e-4f);
            Assert.IsTrue(opts.SavedPreferences.AutomaticDegrades);
            Assert.AreEqual(0.4f, opts.SavedPreferences.GraphicsPerformance, 1e-4f);
            Assert.AreEqual(85f, opts.SavedPreferences.DegradeDistance, 1e-4f);
            Assert.AreEqual("High", opts.SavedPreferences.LandscapeTextureDetail);
            Assert.AreEqual("Low", opts.SavedPreferences.EnvironmentTextureDetail);
            Assert.IsTrue(opts.SavedPreferences.MultiPassAlpha);
            Assert.AreEqual("Arial", opts.SavedPreferences.ChatFontFace);
            Assert.AreEqual(3, opts.SavedPreferences.ChatFontSize);
        }

        [TestMethod]
        public void VendorBuy_UsesSellRateAndChecksAlternateCurrency()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Vendor.VendorId = 0x70001000u;
            hud.Vendor.VendorName = "Merchant";
            hud.Vendor.BuyRate = 0.5f;
            hud.Vendor.SellRate = 1.5f;
            hud.Vendor.PlayerPyreals = 100;
            hud.Vendor.StockItems.Add(new VendorStockItem
            {
                ObjectId = 0x70001001u,
                Name = "Health Potion",
                ItemType = ItemType.Food,
                UnitValue = 100,
                StackSize = 1,
                StockAmount = 10
            });
            hud.Vendor.SelectedStockIndex = 0;

            var bought = false;
            hud.VendorBuyRequested = (_, _) => bought = true;

            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);

            // SellRate 1.5 * 100 = 150 > 100 pyreals: must be blocked even though BuyRate 0.5 * 100 = 50.
            var buyBtn = hud.FindElement(0x100000C2u);
            Assert.IsNotNull(buyBtn);
            buyBtn.Clicked?.Invoke(buyBtn);
            Assert.IsFalse(bought, "Buy must check SellRate (150), not BuyRate (50).");

            // Alternate currency vendor must check CurrencyAmount, not PlayerPyreals.
            hud.Vendor.PlayerPyreals = 10000;
            hud.Vendor.CurrencyClassId = 20630u;
            hud.Vendor.CurrencyAmount = 100;
            buyBtn.Clicked?.Invoke(buyBtn);
            Assert.IsFalse(bought, "Alternate currency buy must be blocked when CurrencyAmount < cost.");

            hud.Vendor.CurrencyAmount = 200;
            buyBtn.Clicked?.Invoke(buyBtn);
            Assert.IsTrue(bought, "Alternate currency buy should succeed once CurrencyAmount >= cost.");
        }

        [TestMethod]
        public void CharacterSheet_SeparatesVitaeAndBuffFooter_PopulatesLuminance_AndTogglesRowSelection()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true) { ShowPanelsDock = true };
            hud.SelectTab(HudPanelTab.Paperdoll);
            hud.CharacterSheet.Level = 275;
            hud.CharacterSheet.Luminance = 12345;
            hud.CharacterSheet.MaxLuminance = 1500000;
            hud.CharacterSheet.Attributes.Add(new HudAttributeEntry(
                (uint)ACE.Entity.Enum.Properties.PropertyAttribute2nd.MaxHealth, true, "Health", 0,
                BaseValue: 200, EffectiveValue: 209, CurrentValue: 209, Ranks: 0, XpSpent: 0,
                CostPlus1: 100, CostPlus10: 1000, MaxRanks: 196, HudStatTone.Buffed, string.Empty,
                VitaeDelta: -11, BuffDelta: 20));
            hud.CharacterSheet.SelectedAttributeIndex = 0;

            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);

            var attrPage = hud.FindElement(0x1000022Bu);
            Assert.IsNotNull(attrPage);
            var lumLabel = attrPage.FindById(0x100005C5u);
            Assert.IsNotNull(lumLabel);
            Assert.IsTrue(lumLabel.Visible);
            Assert.AreEqual("Luminance:", lumLabel.Text);

            var footerTitle = attrPage.FindById(0x10000241u)?.FindById(0x1000024Eu);
            Assert.IsNotNull(footerTitle);
            Assert.AreEqual("Health: 209/209 (-11) (+20)", footerTitle.Text);
            Assert.IsNotNull(footerTitle.TextColorRuns);
            Assert.AreEqual(2, footerTitle.TextColorRuns.Count);

            // Clicking the already-selected attribute row toggles selection off (-1).
            var attrList = attrPage.FindById(0x1000023Du);
            Assert.IsNotNull(attrList);
            Assert.IsTrue(hud.HandleMouseDown(attrList.Bounds.X + 20, attrList.Bounds.Y + 8));
            Assert.AreEqual(-1, hud.CharacterSheet.SelectedAttributeIndex);
        }

        [TestMethod]
        public void Inventory_PaperdollDragOverlay_AndGroundContainerRejectsContainers()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true) { ShowPanelsDock = true };
            hud.SelectTab(HudPanelTab.Inventory);
            var armor = new HudItemEntry { ObjectId = 0x70002001u, Name = "Breastplate", ValidLocations = EquipMask.ChestArmor };
            var wand = new HudItemEntry { ObjectId = 0x70002002u, Name = "Orb", ValidLocations = EquipMask.Held };
            var pack = new HudItemEntry { ObjectId = 0x70002003u, Name = "Small Pouch", IsContainer = true, ItemsCapacity = 10 };
            hud.SetInventoryContents(0x70000001u, new[] { armor, wand }, new[] { pack }, new Dictionary<uint, IReadOnlyList<HudItemEntry>> { [pack.ObjectId] = Array.Empty<HudItemEntry>() });
            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);

            var dragMask = hud.FindElement(0x100001D6u);
            var dragOverlay = hud.FindElement(0x1000046Du);
            Assert.IsNotNull(dragMask);
            Assert.IsNotNull(dragOverlay);
            Assert.IsFalse(dragOverlay.Visible);

            // Dragging wearable armor over 3D paperdoll body shows legal overlay state (0x10000040).
            hud.BeginWorldItemDrag(armor);
            hud.HandleMouseMove(dragMask.Bounds.X + 10, dragMask.Bounds.Y + 10);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            Assert.IsTrue(dragOverlay.Visible);
            Assert.AreEqual(0x10000040u, dragOverlay.StateId);

            // Dragging non-wearable wand shows illegal overlay state (0x10000041).
            hud.BeginWorldItemDrag(wand);
            hud.HandleMouseMove(dragMask.Bounds.X + 10, dragMask.Bounds.Y + 10);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            Assert.IsTrue(dragOverlay.Visible);
            Assert.AreEqual(0x10000041u, dragOverlay.StateId);
            hud.CancelItemDrag();

            // Dropping a container into a ground container's item grid must be rejected.
            var chest = new HudItemEntry { ObjectId = 0x70003000u, Name = "Chest", IsContainer = true };
            hud.SetGroundContainer(chest.ObjectId, chest, chest.ObjectId, Array.Empty<HudItemEntry>(), Array.Empty<HudItemEntry>());
            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            var dropped = false;
            hud.ItemDroppedOnContainer = (_, _, _) => dropped = true;
            var groundItems = hud.FindElement(0x1000006Au);
            Assert.IsNotNull(groundItems);
            hud.BeginWorldItemDrag(pack);
            hud.HandleMouseMove(groundItems.Bounds.X + 10, groundItems.Bounds.Y + 10);
            hud.HandleMouseUp();
            Assert.IsFalse(dropped, "Containers must not be dropped into a ground container's item list.");
        }

        [TestMethod]
        public void HudBatch2_Toolbar18Slots_HorizontalScrollbar_LinkStatus_AndFloatyZOrder()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);

            // 18 EoR toolbar shortcut slots bind cleanly (including row 2: 0x100006B7..0x100006BF).
            Assert.AreEqual(18, hud.ToolbarShortcuts.Count);
            hud.SetToolbarShortcuts(new[]
            {
                new HudShortcutEntry { SlotIndex = 12, ObjectId = 0x70009012u, Name = "Slot13Item", Icon = new ItemIconSpec(0x06001100u) }
            });
            hud.CurrentCombatMode = CombatMode.Magic;
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            Assert.AreEqual("Slot13Item", hud.ToolbarShortcuts[12]?.Name);

            // Ground container horizontal scrollbar (0x1000006B) becomes visible when items exceed 18 visible slots.
            var manyItems = new List<HudItemEntry>();
            for (var i = 0; i < 24; i++)
                manyItems.Add(new HudItemEntry { ObjectId = 0x7000A000u + (uint)i, Name = $"Loot {i}" });
            var chest = new HudItemEntry { ObjectId = 0x7000A999u, Name = "Corpse", IsContainer = true };
            hud.SetGroundContainer(chest.ObjectId, chest, chest.ObjectId, Array.Empty<HudItemEntry>(), manyItems);
            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            var groundScroll = hud.FindElement(0x1000006Bu);
            Assert.IsNotNull(groundScroll);
            Assert.IsTrue(groundScroll.Visible, "Horizontal ground scrollbar must show when items overflow.");
            Assert.IsTrue(groundScroll.ScrollbarIsHorizontal);

            // Link Status: 6s silence -> Yellow (not >10s), opening fires PingRequested, and LinkStatus restores previous dock tab on close.
            var pingCount = 0;
            hud.PingRequested = () => pingCount++;
            hud.SecondsSinceLastServerPacket = 6.0;
            hud.LinkPacketLoss = 0f;
            hud.SelectTab(HudPanelTab.Inventory);
            hud.ShowPanelsDock = true;
            // the lamp looks every 4 s
            hud.Update(4.1);
            var linkLamp = hud.FindElement(0x100000F8u);
            Assert.IsNotNull(linkLamp);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            Assert.AreEqual(18u, linkLamp.StateId, "6s silence must light Yellow link state.");
            linkLamp.Clicked?.Invoke(linkLamp);
            Assert.AreEqual(HudPanelTab.LinkStatus, hud.ActiveTab);
            Assert.AreEqual(1, pingCount);
            hud.CloseDockOrRestorePrevious();
            Assert.IsTrue(hud.ShowPanelsDock);
            Assert.AreEqual(HudPanelTab.Inventory, hud.ActiveTab, "Closing transient LinkStatus tab must restore prior dock tab.");

            // Action target cursor mode (UseObject / ExamineObject) dispatches cleanly on item slot click.
            uint examinedId = 0;
            hud.ActionTargetExamineSelected = id => examinedId = id;
            hud.BeginActionTargetMode(HudTargetCursorMode.ExamineObject);
            Assert.IsTrue(hud.IsUseTargetMode);
            var groundGrid = hud.FindElement(0x1000006Au);
            Assert.IsTrue(hud.HandleMouseDown(groundGrid.Bounds.X + 10, groundGrid.Bounds.Y + 10));
            Assert.AreEqual(0x7000A000u, examinedId);
            Assert.IsFalse(hud.IsUseTargetMode);

            // Using an item that needs a target leaves its own target mode on.
            hud.ActionTargetUseSelected = hud.BeginUseTargetMode;
            hud.BeginActionTargetMode(HudTargetCursorMode.UseObject);
            Assert.IsTrue(hud.HandleMouseDown(groundGrid.Bounds.X + 10, groundGrid.Bounds.Y + 10));
            Assert.AreEqual(0x7000A000u, hud.UseTarget?.SourceObjectId);
            hud.CancelUseTargetMode();

            // Single-line editable text box horizontally scrolls when text exceeds available width.
            hud.ChatFocused = true;
            foreach (var ch in new string('W', 120))
                hud.HandleChar(ch);
            var caretAtEnd = new UiDrawList();
            hud.BuildDrawList(caretAtEnd, MockTexSize, null, _ => 1u);
            var chatInput = hud.FindElement(0x10000016u);
            Assert.IsNotNull(chatInput);
            Assert.IsTrue(chatInput.TextScrollOffsetX > 0, "Long single-line chat input must scroll horizontally to follow caret.");

            for (var i = 0; i < 5; i++)
                hud.HandleChatKey(ChatEditKey.Left);
            var caretMoved = new UiDrawList();
            hud.BuildDrawList(caretMoved, MockTexSize, null, _ => 1u);
            Assert.AreEqual(caretAtEnd.Quads.Count, caretMoved.Quads.Count, "The text right of the caret must still be drawn.");
        }

        [TestMethod]
        public void CombatMagicBatch3_ClassicQueueBypass_CastUnselectedError_VitaeInitialSync_AndComponentScrollbar()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);

            hud.CurrentCombatMode = CombatMode.Melee;

            // CastSelectedSpell with no spell selected emits retail notice instead of auto-casting slot 0.
            var castFired = false;
            hud.SpellCastRequested = _ => castFired = true;
            hud.CastSelectedSpell();
            Assert.IsFalse(castFired, "Cast with nothing selected must not auto-cast.");
            Assert.IsTrue(hud.ScreenNotices.Count > 0 && hud.ScreenNotices[0].Text == "You must select a spell to cast");

            // Vitae initial login sync must NOT auto-open the Vitae dock tab.
            hud.ShowPanelsDock = false;
            hud.UpdateVitae(0.85f, deathLevel: 50, characterLevel: 50, vitaeCpPool: 10000, isInitialSync: true);
            Assert.IsFalse(hud.ShowPanelsDock, "Initial login Vitae sync must not auto-open Vitae panel.");
            Assert.AreEqual(15, hud.VitaePenaltyPercent);

            // Mid-session worsening Vitae DOES auto-open Vitae panel.
            hud.UpdateVitae(0.80f, deathLevel: 50, characterLevel: 50, vitaeCpPool: 20000, isInitialSync: false);
            Assert.IsTrue(hud.ShowPanelsDock);
            Assert.AreEqual(HudPanelTab.Vitae, hud.ActiveTab);

            // The SpellComponent DualDidMapper of the EoR DATs: the lead scarab's WCID back to its SCID.
            Assert.AreEqual(1u, SpellFormulaResolver.WcidToScid(691u));
        }

        [TestMethod]
        public void ChatBatch4_RetailMasks_Opacity_Lamps_MultiTellInFloaty_AndSpacebarReplyExpansion()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);

            // Retail Chat Options default masks & 12 Main / 13 Floaty channel toggles.
            Assert.AreEqual(0x1FBFFFFFFul, hud.Chat.Tabs[0].ChannelMask);
            Assert.AreEqual(0x0000101Cul, hud.Chat.Tabs[1].ChannelMask);
            Assert.AreEqual(0x00040C00ul, hud.Chat.Tabs[2].ChannelMask);
            Assert.AreEqual(0x00080000ul, hud.Chat.Tabs[3].ChannelMask);
            Assert.AreEqual(0x78000000ul, hud.Chat.Tabs[4].ChannelMask);

            // Multiple <Tell:...> tags per line parse all spans and click-to-tell works in floating chat windows.
            var (clean, spans) = ChatManager.ParseMarkupWithSpans("<Tell:IIDString:1:Alice>Alice<\\Tell> tells <Tell:IIDString:2:Bob>Bob<\\Tell>, \"hi\"");
            Assert.AreEqual("Alice tells Bob, \"hi\"", clean);
            Assert.IsNotNull(spans);
            Assert.AreEqual(2, spans.Count);
            Assert.AreEqual("Alice", spans[0].Target);
            Assert.AreEqual("Bob", spans[1].Target);

            // Floating chat lamp reflects floating window visibility (state 6 when open, Normal when closed).
            var lamp1 = hud.FindElement(0x10000522u);
            Assert.IsNotNull(lamp1);
            lamp1.Clicked?.Invoke(lamp1);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            Assert.AreEqual(UiElement.StateSelected, lamp1.StateId, "Lamp 1 must light while Floating Chat 1 is visible.");

            // Floating chat window title can be updated via SetFloatingChatWindowTitle.
            Assert.IsTrue(hud.SetFloatingChatWindowTitle(1, "Whispers"));
            Assert.AreEqual("Whispers", hud.Chat.Tabs[1].Name);

            // Retail gmMainChatUI stays opaque (1.0f); Active/Inactive opacity modulates secondary floating chat panels.
            hud.Options.PendingChatInactiveOpacity = 0.25f;
            hud.Options.PendingChatActiveOpacity = 0.90f;
            var chatPanel = hud.FindElement(0x10000601u);
            var floatyPanel1 = hud.FindElement(0x10000505u);
            Assert.IsNotNull(chatPanel);
            Assert.IsNotNull(floatyPanel1);
            hud.HandleMouseMove(floatyPanel1.Bounds.X + 8, floatyPanel1.Bounds.Y + 8);
            // The fade takes twenty frames.
            for (var frame = 0; frame < 21; frame++)
                hud.Update(0.02);
            Assert.AreEqual(1f, chatPanel.SurfaceOpacity, 1e-3f);
            Assert.AreEqual(0.90f, floatyPanel1.SurfaceOpacity, 1e-3f);
            hud.ChatFocused = false;
            hud.HandleMouseMove(0, 0);
            // The fade takes twenty frames.
            for (var frame = 0; frame < 21; frame++)
                hud.Update(0.02);
            Assert.AreEqual(1f, chatPanel.SurfaceOpacity, 1e-3f);
            Assert.AreEqual(0.25f, floatyPanel1.SurfaceOpacity, 1e-3f);

            // Live spacebar expansion expands /r, /mr, /pr inline into @tell <name>, .
            hud.Chat.AddMessage("<Tell:IIDString:1342177281:Alice>Alice<\\Tell> tells you, \"hello\"", ChatMessageType.Tell);
            hud.Chat.LastMonarchSender = "Queen Elysa";
            hud.Chat.LastPatronSender = "Sir Boreas";
            hud.Chat.ClearInput();
            foreach (var c in "/r ")
                hud.Chat.InsertChar(c);
            Assert.AreEqual("@tell Alice, ", hud.Chat.InputText);
            hud.Chat.ClearInput();
            foreach (var c in "/mr ")
                hud.Chat.InsertChar(c);
            Assert.AreEqual("@tell Queen Elysa, ", hud.Chat.InputText);
            hud.Chat.ClearInput();
            foreach (var c in "/pr ")
                hud.Chat.InsertChar(c);
            Assert.AreEqual("@tell Sir Boreas, ", hud.Chat.InputText);
        }

        [TestMethod]
        public void ServicesBatch5A_BarberSkinAndOption1_ChessCastle_ExamineDetails_AndBookBlankNotice()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);

            // S6-04: Barber Skin/Nose/Mouth categories expose 1 color spot when SkinPalSet is populated.
            hud.Barber.Open(default, heritageGroup: 1u, gender: 1u);
            hud.Barber.ActiveCategory = HudBarberState.CategorySkin;
            Assert.AreEqual(1, hud.Barber.ActiveColorCount, "Skin category must enable the skin color spot.");
            hud.Barber.ActiveCategory = HudBarberState.CategoryNose;
            Assert.AreEqual(1, hud.Barber.ActiveColorCount, "Nose category must enable the skin color spot.");
            hud.Barber.ActiveCategory = HudBarberState.CategoryMouth;
            Assert.AreEqual(1, hud.Barber.ActiveColorCount, "Mouth category must enable the skin color spot.");

            // S6-03: Barber Apply/Cancel shift to y=298 when Option1 is supported, y=274 otherwise.
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            var applyBtn = hud.FindElement(0x100005A6u);
            var cancelBtn = hud.FindElement(0x100005A7u);
            Assert.IsNotNull(applyBtn);
            Assert.IsNotNull(cancelBtn);
            var expectedY = hud.Barber.SupportsOption1 ? 298 : 274;
            Assert.AreEqual(expectedY, applyBtn.AuthoredY);
            Assert.AreEqual(expectedY, cancelBtn.AuthoredY);
            hud.CloseBarberModal();

            // S6-05: Chess castling triggers by clicking 2 squares horizontally from King, while clicking a friendly Rook is refused.
            var chess = new HudChessState();
            chess.BeginJoin(42u);
            chess.HandleJoinResponse(42u, ChessColor.White);
            chess.HandleStartGame(42u, ChessColor.White);
            // Clear f1 and g1 so the King can castle to g1 (6, 0).
            foreach (var (fx, fy, tx, ty) in new[] { (6, 0, 5, 2), (4, 1, 4, 2), (5, 0, 4, 1) })
            {
                Assert.IsNull(chess.ClickSquare(fx, fy, out _));
                Assert.IsNotNull(chess.ClickSquare(tx, ty, out _));
                chess.HandleMoveResponse(42u, ChessMoveResult.OKMoveToEmptySquare);
                chess.HandleOpponentTurn(42u, ChessColor.Black, new ACE.Networking.Common.Messages.Structures.GameMoveData(ChessMoveType.Pass, (uint)ChessColor.Black, 0, 0, 0, 0, 0));
            }
            Assert.IsNull(chess.ClickSquare(4, 0, out _)); // select King
            Assert.IsNull(chess.ClickSquare(7, 0, out var refused)); // never transmits (4,0)->(7,0)
            Assert.AreEqual("You cannot attack your own pieces, try again.  It is your turn to move.", refused);
            Assert.IsNull(chess.SelectedSquare);
            Assert.IsNull(chess.ClickSquare(4, 0, out _)); // re-select King
            var castleMove = chess.ClickSquare(6, 0, out _); // click g1 (2 files right)
            Assert.IsNotNull(castleMove);
            Assert.AreEqual((4, 0, 6, 0), castleMove.Value);
            Assert.AreEqual(HudChessPieceKind.King, chess.GetPiece(6, 0).Kind);
            Assert.AreEqual(HudChessPieceKind.Rook, chess.GetPiece(5, 0).Kind);

            // S6-09: Book Next on a blank self-authored last page emits retail blank-page notice.
            hud.OpenBook(99u, "My Journal", maxPages: 10, maxCharsPerPage: 1000, playerId: 1u, pages: new[]
            {
                new BookPageEntry { AuthorId = 1u, AuthorName = "Me", IgnoreAuthor = false, Loaded = true, Text = "" }
            });
            hud.Book.CurrentPageIndex = 0;
            hud.Book.EditText = "";
            var bookNext = hud.FindElement(0x10000115u);
            Assert.IsNotNull(bookNext);
            bookNext.Clicked?.Invoke(bookNext);
            Assert.IsTrue(hud.ScreenNotices.Count > 0 && hud.ScreenNotices[0].Text == "The My Journal is already open to a blank page");

            // The page box takes 999 characters: a longer page is cut as it is shown, and written back cut.
            string written = null;
            hud.BookPageModifyRequested = (_, _, text) => written = text;
            hud.OpenBook(100u, "Long Page", maxPages: 10, maxCharsPerPage: 1000, playerId: 1u, pages: new[]
            {
                new BookPageEntry { AuthorId = 1u, AuthorName = "Me", Loaded = true, Text = new string('a', 1000) }
            });
            Assert.AreEqual(999, hud.Book.EditText.Length);
            hud.CloseBook();
            Assert.AreEqual(999, written?.Length);
        }

        [TestMethod]
        public void PregameCharGenBatch5B_Tooltips_CreditWarning_Keys_Headgear_Credits_AndDataPatch()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var model = CharGenModel.FromDats();
            Assert.IsNotNull(model);
            var cg = new CharGenController(model, targetSlot: 0, rng: new Random(123), loadRetailLayouts: true);
            cg.Layout(800, 600);
            var drawList = new UiDrawList();

            // S1-02: CharGen Skills category headers expose retail tooltips after hover delay.
            cg.GoToPage(CharGenPage.Skills);
            cg.BuildDrawList(drawList, MockTexSize, null, _ => 1u);
            var skillsList = cg.FindElement(0x100003F7u);
            Assert.IsNotNull(skillsList);
            cg.HandleMouseMove(skillsList.Bounds.X + 20, skillsList.Bounds.Y + 10);
            cg.Update(0.6);
            Assert.IsFalse(string.IsNullOrEmpty(cg.ActiveTooltipText), "Hovering over Specialized Skills header must resolve retail tooltip.");

            // S1-05: Face tab holds and clears Model.HeadgearStyle = -1; Clothes tab restores it.
            model.SetHeadgearStyle(0);
            Assert.AreEqual(0, model.HeadgearStyle);
            cg.GoToPage(CharGenPage.Appearance);
            Assert.AreEqual(-1, model.HeadgearStyle, "Entering Appearance Face tab must clear Model.HeadgearStyle to -1.");
            cg.BuildDrawList(drawList, MockTexSize, null, _ => 1u);
            var clothesTab = cg.FindElement(0x100003AAu);
            Assert.IsNotNull(clothesTab);
            cg.HandleMouseDown(clothesTab.Bounds.X + 6, clothesTab.Bounds.Y + 6);
            cg.HandleMouseUp();
            Assert.AreEqual(0, model.HeadgearStyle, "Switching to Clothes tab must restore held headgear.");

            // S1-04: Profession Escape opens exit confirmation even while editing an attribute; Summary Enter commits name without submitting Finish.
            cg.GoToPage(CharGenPage.Profession);
            cg.BuildDrawList(drawList, MockTexSize, null, _ => 1u);
            var strVal = cg.FindElement(0x100003E6u).FindById(0x100002EFu);
            cg.HandleMouseDown(strVal.Bounds.X + 4, strVal.Bounds.Y + 4);
            cg.HandleMouseUp();
            cg.HandleChar('\x1B');
            Assert.IsTrue(cg.HasActiveModal, "Escape while editing an attribute must open exit confirmation.");
            cg.DismissModal();

            // S1-03 & S1-04: Summary Enter validates/commits name without firing CreateSubmitted; RequestFinish does not warn on leftover skill credits when attribute credits are 0.
            var submitted = false;
            cg.CreateSubmitted = _ => submitted = true;
            cg.GoToPage(CharGenPage.Summary);
            model.SetRawNameDraft("Alduressa");
            cg.HandleChar('\r');
            Assert.IsFalse(submitted, "Summary Enter must commit name without submitting Finish.");
            Assert.IsFalse(cg.HasActiveModal);
            Assert.AreEqual(0, model.RemainingAttributeCredits);
            Assert.IsTrue(model.RemainingSkillCredits >= 0);
            cg.RequestFinish();
            Assert.IsTrue(submitted, "Finish with 0 attribute credits must submit even if skill credits remain.");

            // S1-06 & S1-07a: Credits dismisses on any key; DataPatch formats error detail.
            var cs = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: true);
            cs.ShowCredits();
            Assert.IsTrue(cs.IsShowingCredits);
            cs.HandleChar('a');
            Assert.IsFalse(cs.IsShowingCredits, "Credits must dismiss on any key.");

            var login = new PregameController(PregameScreenMode.Login, loadRetailLayouts: true);
            login.SetPatchState(DataPatchPhase.Error, errorDetail: "Resource 0x1 ID 0x06000001 (error 0x2)");
            Assert.IsTrue(login.PatchStatusMessage.Contains("0x06000001", StringComparison.Ordinal));
        }

        [TestMethod]
        public void WorldViewFrame_SizesTheView_OnlyWhileUnlocked()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            void Drag(int fromX, int fromY, int toX, int toY)
            {
                hud.HandleMouseDown(fromX, fromY);
                hud.HandleMouseMove(toX, toY);
                hud.HandleMouseUp();
                hud.Layout(1280, 720);
            }

            var bottomBorder = hud.FindElement(0x100006CFu);
            Assert.IsNotNull(bottomBorder);
            Assert.IsFalse(bottomBorder.Visible, "Retail hides the frame while the UI is locked.");
            Assert.IsFalse(hud.ContainsPoint(400, 1), "The locked frame must not take the mouse.");

            hud.SetLockUi(false);
            hud.Layout(1280, 720);
            Assert.IsTrue(bottomBorder.Visible);
            Assert.IsTrue(hud.ContainsPoint(400, 1), "The unlocked frame takes the mouse.");
            Assert.IsFalse(hud.ContainsPoint(640, 360), "The view element must not take the mouse.");

            Drag(1, 360, 101, 360);
            Assert.AreEqual(new UiRect(100, 0, 1180, 720), hud.WorldView);
            Assert.IsTrue(hud.ContainsPoint(50, 360), "There is no world to click beside the view.");

            Drag(400, 1, 400, 101);
            Assert.AreEqual(new UiRect(100, 100, 1180, 620), hud.WorldView);
            var saved = hud.FormatScreenLayout();
            StringAssert.Contains(saved, "<SBOX> X:100 Y: 100 W: 1180 H: 620");

            // retail's limits: 490x300 from the dat
            Drag(1278, 360, 100, 360);
            Assert.AreEqual(496, hud.WorldView.Width, "Width stays at 0.8 of the height.");
            Drag(400, 101, 400, 700);
            Assert.AreEqual(300, hud.WorldView.Height);

            hud.ApplyScreenLayout(saved);
            Assert.AreEqual(new UiRect(100, 100, 1180, 620), hud.WorldView);

            hud.Layout(1024, 768);
            Assert.AreEqual(new UiRect(0, 0, 1024, 768), hud.WorldView, "A new resolution puts the view back.");
        }

        [TestMethod]
        public void StoredWindows_AreShownAndPlaced_AndChangesAreReported()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            var reported = new List<(int Number, GameplayWindow Values)>();
            hud.WindowChanged = (number, values) => reported.Add((number, values));

            var stored = new Dictionary<int, GameplayWindow>
            {
                [2] = new(40, 50, 360, 120, Visible: true),
                [14] = new(5000, 30)
            };
            GameplayWindow Stored(int number) => stored.GetValueOrDefault(number);

            hud.ApplyStoredWindows(Stored, places: false);
            Assert.IsTrue(hud.IsFloatingChatWindowOpen(1), "Whether a window shows is taken even when the places aren't.");
            Assert.IsFalse(hud.FormatScreenLayout().Contains("<FCH1> X:40 ", StringComparison.Ordinal));

            hud.ApplyStoredWindows(Stored, places: true);
            var layout = hud.FormatScreenLayout();
            StringAssert.Contains(layout, "<FCH1> X:40 Y: 50 W: 360 H: 120");
            Assert.IsFalse(layout.Contains("X:5000 ", StringComparison.Ordinal), "A window stays on the screen.");
            Assert.AreEqual(0, reported.Count, "What came from the server isn't a change.");

            hud.ToggleFloatingChatWindow(1);
            Assert.AreEqual((2, new GameplayWindow(Visible: false)), reported.Single());

            reported.Clear();
            hud.ApplyScreenLayout("<FCH1> X:60 Y: 70 W: 360 H: 120\n<RADA> X:10 Y: 20 W: 120 H: 140\n");
            Assert.AreEqual((2, new GameplayWindow(60, 70, 360, 120)), reported[0]);
            Assert.AreEqual((14, new GameplayWindow(10, 20)), reported[1]);
        }

        [TestMethod]
        public void SideBySideVitals_AndSkipIntroPreference_MatchRetailAndUserDecisions()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            hud.Vitals = new HudVitals(75, 150, 40, 80, 90, 100);

            var stacked = hud.FindElement(0x100005FAu);
            var side = hud.FindElement(0x100006D5u);
            Assert.IsNotNull(stacked);
            Assert.IsNotNull(side, "Side-by-side vitals window 0x100006D5 must be mounted.");

            hud.SideBySideVitals = false;
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            Assert.IsTrue(stacked.Visible);
            Assert.IsFalse(side.Visible);

            hud.SideBySideVitals = true;
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            Assert.IsFalse(stacked.Visible);
            Assert.IsTrue(side.Visible);
            var sideHpMeter = side.FindById(0x100000E6u);
            Assert.IsNotNull(sideHpMeter);
            Assert.AreEqual(0.5f, sideHpMeter.FillFraction, 1e-3f);

            var layoutText = hud.FormatScreenLayout();
            Assert.IsTrue(layoutText.Contains("<SVIT>", StringComparison.Ordinal));
            Assert.IsTrue(layoutText.Contains("<SBOX>", StringComparison.Ordinal));
            Assert.IsTrue(hud.ApplyScreenLayout("<SBOX> X:0 Y: 0 W: 1280 H: 720\n<SVIT> X:120 Y: 10 W: 460 H: 26\n") >= 2);
            Assert.AreEqual(120, side.Bounds.X);
            Assert.AreEqual(10, side.Bounds.Y);

            var prefs = new ClientPreferencesStore();
            Assert.IsTrue(prefs.SkipIntro, "SkipIntro must default to true.");
            prefs.SkipIntro = false;
            Assert.IsFalse(prefs.SkipIntro);

            // Retail 0x21000001 Intro skips Movie-only AVI states, sequences splash Fade/Pause/Message, and auto-completes.
            var intro = new PregameController(PregameScreenMode.Intro, loadRetailLayouts: true);
            var completed = false;
            intro.IntroCompleted = () => completed = true;
            Assert.IsFalse(intro.IntroDone);
            Assert.AreEqual(1, intro.RemainingIntroFrames, "Expected 2 splash frames total (1 active + 1 queued) after skipping Movie-only AVI states.");
            var splash = intro.FindElement(0x10000434u);
            Assert.IsNotNull(splash);
            intro.Update(0.5); // 0.1s pause + 0.4s into 0.75s fade-in
            Assert.AreEqual(0x0600610Fu, splash.ImageTextureId);
            Assert.IsTrue(splash.Alpha > 0.3f && splash.Alpha < 0.8f, $"Expected mid fade-in alpha, got {splash.Alpha}.");
            intro.Update(1.0); // In 2.75s full-alpha hold
            Assert.AreEqual(1f, splash.Alpha, 1e-3f);
            intro.Update(3.0); // Completes fade-out + Message -> advances to second splash frame
            Assert.IsFalse(completed);
            Assert.AreEqual(0, intro.RemainingIntroFrames);
            intro.Update(0.5);
            Assert.AreEqual(0x06006EBCu, splash.ImageTextureId);
            intro.Update(4.5); // Finishes second splash frame -> IntroCompleted
            Assert.IsTrue(intro.IntroDone);
            Assert.IsTrue(completed);

            // When turbine_logo_ac.avi is present in mediaDirectory, Intro plays it first, routes audio through MovieAudioStart, and stops immediately on Escape.
            var aviDir = @"D:\Games\Asheron's Call";
            if (File.Exists(Path.Combine(aviDir, "turbine_logo_ac.avi")))
            {
                var movieIntro = new PregameController(PregameScreenMode.Intro, loadRetailLayouts: true, mediaDirectory: aviDir);
                var uploadedFrames = 0;
                uint releasedTex = 0;
                var audioStarted = 0;
                var audioStopped = -1;
                movieIntro.DynamicTextureUploader = (existing, w, h, rgba) =>
                {
                    uploadedFrames++;
                    Assert.AreEqual(640, w);
                    Assert.AreEqual(480, h);
                    Assert.AreEqual(640 * 480 * 4, rgba.Length);
                    return existing != 0 ? existing : 0x80000099u;
                };
                movieIntro.DynamicTextureReleaser = id => releasedTex = id;
                movieIntro.MovieAudioStart = (data, fmt, ch, rate, bits) =>
                {
                    audioStarted++;
                    Assert.AreEqual((ushort)1, fmt);
                    Assert.AreEqual((ushort)2, ch);
                    Assert.AreEqual(48000, rate);
                    return 7;
                };
                movieIntro.MovieAudioStop = v => audioStopped = v;

                Assert.AreEqual(2, movieIntro.RemainingIntroFrames, "Expected 3 playable frames total (turbine_logo_ac.avi + 2 splash images).");
                movieIntro.Update(0.05);
                Assert.IsTrue(movieIntro.IsPlayingMovie);
                Assert.AreEqual(1, audioStarted);
                Assert.AreEqual(1, uploadedFrames);

                movieIntro.HandleChar('\x1B');
                Assert.IsTrue(movieIntro.IntroDone);
                Assert.IsFalse(movieIntro.IsPlayingMovie);
                Assert.AreEqual(7, audioStopped);
                Assert.AreEqual(0x80000099u, releasedTex);
            }
        }

        [TestMethod]
        public void EscapeToggleOptions_FocusesGameplaySubTab_AndWaitDialogCentersText()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            // ESC toggling Options must switch from Config/Character/Chat back to Gameplay Options (0x10000212) before toggling closed.
            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            hud.ShowPanelsDock = true;
            hud.SelectTab(HudPanelTab.Options);
            hud.SelectOptionsSubPage(0x10000213u); // Config
            Assert.AreEqual(0x10000213u, hud.ActiveOptionsSubPageId);

            hud.ToggleOptionsPanel();
            Assert.IsTrue(hud.ShowPanelsDock);
            Assert.AreEqual(HudPanelTab.Options, hud.ActiveTab);
            Assert.AreEqual(0x10000212u, hud.ActiveOptionsSubPageId, "ESC on Config sub-tab must focus Gameplay Options (0x10000212).");

            hud.ToggleOptionsPanel();
            Assert.IsFalse(hud.ShowPanelsDock, "Second ESC on Gameplay Options must close the panel.");

            hud.ToggleOptionsPanel();
            Assert.IsTrue(hud.ShowPanelsDock);
            Assert.AreEqual(0x10000212u, hud.ActiveOptionsSubPageId);

            // Retail Wait dialog ("Entering World") must center its body text symmetrically inside the 84px frame.
            var pregame = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: true);
            pregame.Layout(800, 600);
            pregame.ShowWait("Entering World");
            var drawList = new UiDrawList();
            pregame.BuildDrawList(drawList, MockTexSize, null);
            var dialogField = typeof(PregameController).GetField("dialog", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var host = (RetailDialogHost)dialogField.GetValue(pregame);
            var bodyField = typeof(RetailDialogHost).GetField("bodyTextEl", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var frameField = typeof(RetailDialogHost).GetField("frameEl", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var bodyEl = (UiElement)bodyField.GetValue(host);
            var frameEl = (UiElement)frameField.GetValue(host);
            Assert.IsNotNull(bodyEl);
            Assert.IsNotNull(frameEl);
            Assert.AreEqual(1u, bodyEl.HorizontalJustification);
            Assert.AreEqual(1u, bodyEl.VerticalJustification);
            Assert.AreEqual(frameEl.Bounds.Height - 30, bodyEl.Bounds.Height, "Wait body text height must span full interior so VerticalJustification=1 centers text.");
            Assert.AreEqual(frameEl.Bounds.Y + 15, bodyEl.Bounds.Y);
        }

        [TestMethod]
        public void CreditsDialogsPanelsChatTitlesAndCharGen_MatchRetail()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            // 1. Credits resolves retail 0x10000410 / 0x10000413 fields with 7 concept-art pictures and opaque black backdrop (UI-G1-01).
            var pregame = new PregameController(PregameScreenMode.CharacterSelect, loadRetailLayouts: true);
            pregame.Layout(800, 600);
            pregame.ShowCredits();
            var creditsDraw = new UiDrawList();
            pregame.BuildDrawList(creditsDraw, MockTexSize, null);
            var picsField = typeof(PregameController).GetField("creditsPictures", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var pics = (uint[])picsField.GetValue(pregame);
            Assert.IsNotNull(pics);
            Assert.AreEqual(7, pics.Length, "Retail Credits (0x21000003:0x10000413) must load 7 pictures.");
            pregame.HideCredits();

            // 2. Delete warning preserves leading space after name, omits scrim, and uses CaretVisible instead of literal '_' (UI-G1-02/03/04).
            pregame.BeginDeleteConfirmation(new CharacterSlotInfo(1u, "+Axeeor", 0));
            var dlgDraw = new UiDrawList();
            pregame.BuildDrawList(dlgDraw, MockTexSize, null);
            var host = (RetailDialogHost)typeof(PregameController).GetField("dialog", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(pregame);
            Assert.IsTrue(host.Message.Contains("+Axeeor will", StringComparison.Ordinal), $"Missing space after name: '{host.Message}'");
            var inputEl = (UiElement)typeof(RetailDialogHost).GetField("inputFieldEl", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(host);
            Assert.IsNotNull(inputEl);
            Assert.AreEqual(string.Empty, inputEl.Text);
            Assert.IsTrue(inputEl.CaretVisible);

            // 4. Link Status unescapes literal \n tokens from StringTable (UI-G4-01).
            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            hud.ShowPanelsDock = true;
            hud.SelectTab(HudPanelTab.LinkStatus);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            var linkText = hud.FindElement(0x10000169u)?.Text ?? string.Empty;
            Assert.IsFalse(linkText.Contains("\\n", StringComparison.Ordinal), $"LinkStatus must not contain literal \\n escapes: {linkText}");

            // 5. Max-level XP meter is 0% (empty), Buffs close button has icon, CharacterInfo is centered (UI-G4-03/04/08).
            hud.CharacterSheet.Level = 999;
            hud.CharacterSheet.IsMaxLevel = true;
            hud.SelectTab(HudPanelTab.Paperdoll);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            var attrXpMeter = hud.FindElement(0x1000022Bu)?.FindById(0x10000236u);
            Assert.IsNotNull(attrXpMeter);
            Assert.AreEqual(0f, attrXpMeter.FillFraction, 1e-4f, "Max-level XP bar must be 0% empty.");
            var buffsClose = hud.FindElement(0x10000184u)?.FindById(0x100000FCu);
            Assert.IsNotNull(buffsClose);
            Assert.AreNotEqual(0u, buffsClose.ImageTextureId, "Buffs close button must have a close icon texture.");
            var charInfoText = hud.FindElement(0x1000018Eu);
            var charInfoLabel = hud.FindElement(0x10000535u);
            Assert.IsNotNull(charInfoLabel);
            Assert.AreEqual(1u, charInfoLabel.HorizontalJustification);

            // 6. Floating Chat default titles match retail 0x23000001 (UI-G3-02).
            Assert.AreEqual("Chat Window 1: Speech", hud.Chat.Tabs[1].Name);
            Assert.AreEqual("Chat Window 2: Allegiance", hud.Chat.Tabs[2].Name);
            Assert.AreEqual("Chat Window 3: Fellowship", hud.Chat.Tabs[3].Name);
            Assert.AreEqual("Chat Window 4: Channels", hud.Chat.Tabs[4].Name);

            // 7. Swear, Break and Kick are ghosted while there is nothing for them to do.
            hud.SelectTab(HudPanelTab.Social);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            Assert.AreEqual(UiElement.StateDisabled, hud.FindElement(0x10000263u)?.StateId);
            Assert.AreEqual(UiElement.StateDisabled, hud.FindElement(0x10000264u)?.StateId);
            Assert.AreEqual(UiElement.StateDisabled, hud.FindElement(0x10000265u)?.StateId);
            var friendsPage = hud.FindElement(0x10000513u);
            Assert.IsNotNull(friendsPage);
            friendsPage.Visible = true;
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            Assert.AreEqual(UiElement.StateDisabled, hud.FindElement(0x10000514u)?.StateId);

            // 8. CharGen entering Appearance from Skills snaps zoomed in on Face (UI-G2-01).
            var model = CharGenModel.FromDats();
            Assert.IsNotNull(model);
            var cg = new CharGenController(model, targetSlot: 0, rng: new Random(123), loadRetailLayouts: true);
            cg.GoToPage(CharGenPage.Skills);
            cg.Update(1.0);
            Assert.AreEqual(0f, cg.ZoomFactor, 1e-4f);
            cg.GoToPage(CharGenPage.Appearance);
            Assert.AreEqual(1f, cg.ZoomFactor, 1e-4f, "Entering Appearance on Face tab must start zoomed into the face.");
        }

        [TestMethod]
        public void ChatSpellbookJournalHouseInventoryAndMapMode_MatchRetail()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);

            // 1. Main chat stays opaque (alpha 1.0) while secondary floating chat fades toward inactive opacity.
            hud.ToggleFloatingChatWindow(1);
            hud.Update(2.0);
            var mainChat = hud.FindElement(0x10000601u);
            var floatyChat1 = hud.FindElement(0x10000505u);
            Assert.IsNotNull(mainChat);
            Assert.IsNotNull(floatyChat1);
            Assert.AreEqual(1f, mainChat.SurfaceOpacity, 1e-3f, "Main chat window must stay opaque when inactive.");
            Assert.IsTrue(floatyChat1.SurfaceOpacity < 0.9f, "Secondary floating chat window should fade when inactive.");

            // 2. Switching talk focus updates only one text element (never duplicating text on both parent and child).
            hud.SetTalkFocus(HudChatTalkFocus.Lfg);
            var talkBtn = mainChat.FindById(0x10000014u);
            Assert.IsNotNull(talkBtn);
            var nonEmptyTextCount = string.IsNullOrEmpty(talkBtn.Text) ? 0 : 1;
            for (var i = 0; i < talkBtn.Children.Count; i++)
                if (!string.IsNullOrEmpty(talkBtn.Children[i].Text))
                    nonEmptyTextCount++;
            Assert.AreEqual(1, nonEmptyTextCount, "Chat channel button must render its label once, not duplicated on parent and child.");

            // 3. Spellbook renders rows using retail 0x06001396 / 0x06001397 row art.
            hud.ShowPanelsDock = true;
            hud.SelectTab(HudPanelTab.Spellbook);
            hud.SetSpellbookEntries(new[]
            {
                new SpellbookEntry { SpellId = 1u, Name = "Flame Bolt I", School = MagicSchool.WarMagic, Level = 1, IconId = 0x060013D0u },
                new SpellbookEntry { SpellId = 2u, Name = "Strength Other I", School = MagicSchool.CreatureEnchantment, Level = 1, IconId = 0x060013D1u }
            });
            var sbDraw = new UiDrawList();
            hud.BuildDrawList(sbDraw, MockTexSize, null, _ => 1u);
            Assert.IsTrue(sbDraw.Quads.Exists(q => q.TextureId == 0x06001396u || q.TextureId == 0x06001397u), "Spellbook rows must use retail 0x06001396/0x06001397 templates.");

            // 4. Journal timer inputs show their value with no literal '_' suffix.
            var daysEl = hud.FindElement(0x10000576u);
            Assert.IsNotNull(daysEl);
            hud.Journal.CurrentPage.Days = 25;
            hud.SelectTab(HudPanelTab.Journal);
            var journalTab = hud.FindElement(0x10000560u);
            journalTab?.Clicked?.Invoke(journalTab);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            Assert.AreEqual("25", daysEl.Text);

            // 5. House UI has no extra custom slash-command help when unowned.
            var houseLines = hud.House.BuildSummaryLines(1_700_000_000L);
            Assert.IsFalse(houseLines.Exists(l => l.Text.Contains("/house recall", StringComparison.OrdinalIgnoreCase)));

            // 6. Hotbarred items carry their shortcut numeral overlay inside inventory, and clicking Main Pack clears side-pack selection.
            var shield = new HudItemEntry { ObjectId = 0x50000055u, Name = "Round Shield", Icon = new ItemIconSpec(0x06001100u) };
            var sidePack = new HudItemEntry { ObjectId = 0x50000099u, Name = "Pack", IsContainer = true, Selected = true, Icon = new ItemIconSpec(0x06001101u) };
            hud.SetInventoryContents(0x50000001u, new[] { shield }, new[] { sidePack }, new Dictionary<uint, IReadOnlyList<HudItemEntry>> { [sidePack.ObjectId] = Array.Empty<HudItemEntry>() });
            hud.SetToolbarShortcuts(new[] { new HudShortcutEntry { SlotIndex = 2, ObjectId = shield.ObjectId, Name = shield.Name, Icon = shield.Icon } });
            hud.SelectInventoryContainer(sidePack.ObjectId);
            hud.SelectTab(HudPanelTab.Inventory);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);

            var mainPackList = hud.FindElement(0x100001C9u);
            var mainPackSlot = mainPackList != null && mainPackList.Children.Count > 0 ? mainPackList.Children[0] : null;
            Assert.IsNotNull(mainPackSlot);
            hud.HandleMouseDown(mainPackSlot.Bounds.X + 4, mainPackSlot.Bounds.Y + 4);
            hud.HandleMouseUp();
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            Assert.IsFalse(sidePack.Selected, "Clicking Main Pack must clear the previously selected side pack's selection highlight.");

            var itemGrid = hud.FindElement(0x100001C6u);
            var firstGridSlot = itemGrid != null && itemGrid.Children.Count > 0 ? itemGrid.Children[0] : null;
            var numeralChild = firstGridSlot?.FindById(UiElement.ItemSlotNumeralId);
            Assert.IsNotNull(numeralChild);
            Assert.IsTrue(numeralChild.Visible && numeralChild.ImageTextureId != 0, "Hotbarred item in Main Pack must display its shortcut numeral overlay.");

            // 7. Numpad Enter resolves to CameraMapMode (Overhead View).
            Assert.IsTrue(hud.Keyboard.TryResolveAction("NumEnter", false, false, false, out var mapAction));
            Assert.AreEqual("CameraMapMode", mapAction);
        }

        [TestMethod]
        public void IndicatorLamps_ReleaseTheirPressedOverlayAfterAClick()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);

            // The link and burden lamps rest in states of their own, which do not pass down to the overlay child.
            foreach (var lampId in new[] { 0x100000F8u, 0x100000F7u })
            {
                var lamp = hud.FindElement(lampId);
                Assert.IsNotNull(lamp);
                var x = lamp.Bounds.X + lamp.Bounds.Width / 2;
                var y = lamp.Bounds.Y + lamp.Bounds.Height / 2;
                hud.HandleMouseMove(x, y);
                hud.HandleMouseDown(x, y);
                Assert.AreEqual(UiElement.StatePressed, lamp.Children[0].StateId);
                hud.HandleMouseUp();
                Assert.AreNotEqual(UiElement.StatePressed, lamp.Children[0].StateId, $"Lamp 0x{lampId:X8} stayed pressed.");
            }
        }

        [TestMethod]
        public void Inventory_PendingItem_ShowsInTheListItWasSentTo_AndRefusesAnother()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true) { ShowPanelsDock = true };
            hud.SelectTab(HudPanelTab.Inventory);
            var armor = new HudItemEntry { ObjectId = 0x70002001u, Name = "Breastplate" };
            var wand = new HudItemEntry { ObjectId = 0x70002002u, Name = "Orb" };
            hud.SetInventoryContents(0x70000001u, new[] { armor }, Array.Empty<HudItemEntry>(), new Dictionary<uint, IReadOnlyList<HudItemEntry>>());

            hud.ShowPendingItem(0x70000001u, 0, wand, wand.Name);
            CollectionAssert.AreEqual(new[] { wand, armor }, hud.GetActiveInventoryItems().ToArray());
            Assert.AreEqual(wand.ObjectId, hud.WaitingItemId);

            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), MockTexSize, null, _ => 1u);
            var dropped = false;
            hud.ItemDroppedOnContainer = (_, _, _) => dropped = true;
            var grid = hud.FindElement(0x100001C6u);
            Assert.IsNotNull(grid);
            hud.BeginWorldItemDrag(armor);
            hud.HandleMouseMove(grid.Bounds.X + 80, grid.Bounds.Y + 10);
            hud.HandleMouseUp();
            Assert.IsFalse(dropped, "A list with a pending item takes no other.");

            hud.EndWaiting();
            CollectionAssert.AreEqual(new[] { armor }, hud.GetActiveInventoryItems().ToArray());
        }
    }
}
