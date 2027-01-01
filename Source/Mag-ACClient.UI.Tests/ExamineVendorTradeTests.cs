using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;

using Mag_ACClient.Assets;
using Mag_ACClient.Core;
using Mag_ACClient.UI;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class ExamineVendorTradeTests
    {
        [TestMethod]
        public void VendorState_RetailPricingAndAcceptFilter_MatchRetail()
        {
            // Retail sell (player buys): ceil(rate * unit * count - 0.1), trade notes fixed at 1.15.
            Assert.AreEqual(125, VendorState.ComputeVendorSellPrice(1.25f, 100, 1, false));
            Assert.AreEqual(1250, VendorState.ComputeVendorSellPrice(1.25f, 100, 10, false));
            Assert.AreEqual(115, VendorState.ComputeVendorSellPrice(1.6f, 100, 1, true));
            Assert.AreEqual(1, VendorState.ComputeVendorSellPrice(0.01f, 1, 1, false));

            // Retail buy (vendor pays player): floor(rate * unit * count + 0.1), trade notes fixed at 1.0.
            Assert.AreEqual(80, VendorState.ComputeVendorBuyPrice(0.8f, 100, 1, false));
            Assert.AreEqual(100, VendorState.ComputeVendorBuyPrice(0.5f, 100, 1, true));
            Assert.AreEqual(1, VendorState.ComputeVendorBuyPrice(0.01f, 1, 1, false));

            var vendor = new VendorState
            {
                Categories = ItemType.MeleeWeapon | ItemType.PromissoryNote,
                MinValue = 10,
                MaxValue = 5000,
                DealsMagic = false
            };
            Assert.AreEqual(VendorAcceptability.Accepted, vendor.InqAcceptability(ItemType.MeleeWeapon, 500, isRetained: false));
            Assert.AreEqual(VendorAcceptability.NotTraded, vendor.InqAcceptability(ItemType.Food, 500, isRetained: false));
            Assert.AreEqual(VendorAcceptability.NotTraded, vendor.InqAcceptability(ItemType.MeleeWeapon, 500, isRetained: true));
            Assert.AreEqual(VendorAcceptability.NoValue, vendor.InqAcceptability(ItemType.MeleeWeapon, 0, isRetained: false));
            Assert.AreEqual(VendorAcceptability.TooCheap, vendor.InqAcceptability(ItemType.MeleeWeapon, 5, isRetained: false));
            Assert.AreEqual(VendorAcceptability.TooValuable, vendor.InqAcceptability(ItemType.MeleeWeapon, 6000, isRetained: false));
            // Trade notes are taken above the vendor's maximum.
            Assert.AreEqual(VendorAcceptability.Accepted, vendor.InqAcceptability(ItemType.PromissoryNote, 6000, isRetained: false));
        }

        [TestMethod]
        public void VendorBaskets_PricePerPieceAndKeepWhatCantBeSent_AsRetail()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR DAT files not available.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            hud.Vendor.VendorId = 0x70001234u;
            hud.Vendor.SellRate = 1.35f;
            hud.Vendor.PlayerPyreals = 5000;
            hud.Vendor.StockItems.Add(new VendorStockItem { ObjectId = 0x80009002u, Name = "Book", ItemType = ItemType.Writable, UnitValue = 15, MaxStackSize = 1 });
            hud.Vendor.SelectedStockIndex = 0;

            // What doesn't stack has an icon for each piece, and each is priced by itself: 3 times 21, not 61 for the three.
            hud.TryAddToBuyBasket(hud.Vendor.StockItems[0], 3);
            Assert.AreEqual(63, hud.Vendor.GetBuyBasketTotal());

            var busy = true;
            var bought = 0;
            hud.IsShopBusy = () => busy;
            hud.VendorBuyRequested = (_, _) => bought++;
            hud.SelectVendorTab(1);
            hud.BuildDrawList(new UiDrawList(), _ => (16, 16), null);
            var buyAll = hud.FindElement(0x100000CAu);
            buyAll.Clicked(buyAll);
            Assert.AreEqual(0, bought);
            Assert.AreEqual(1, hud.Vendor.BuyBasket.Count, "A request that can't be sent leaves the list.");

            busy = false;
            buyAll.Clicked(buyAll);
            Assert.AreEqual(1, bought);
            Assert.AreEqual(0, hud.Vendor.BuyBasket.Count);

            hud.Vendor.CategoryIndex = 3;
            hud.CloseVendor(confirmIfBasketsNonEmpty: false);
            Assert.AreEqual(0, hud.Vendor.CategoryIndex);
        }

        [TestMethod]
        public void PageKeys_PutTheCaretAtTheTopOfTheNewView()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR DAT files not available.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1024, 768);
            var font = new UiFont(new ACE.DatLoader.FileTypes.Font { Id = 0x40000001u, MaxCharWidth = 8, MaxCharHeight = 16 }, 128, 128);
            hud.CurrentExamine = new AppraisalData { ObjectId = 1u, Kind = AppraisalKind.Item, IsInscribable = true, CanEditInscription = true, Inscription = new string('\n', 60) };
            hud.ShowExaminePanel = true;
            hud.BuildDrawList(new UiDrawList(), _ => (32, 32), _ => font);
            hud.InscriptionFocused = true;
            var inscription = hud.FindElement(0x1000013Eu);
            var page = inscription.TextScroll.ViewSize - 16;

            int Press(ChatEditKey key)
            {
                hud.HandleChatKey(key);
                hud.BuildDrawList(new UiDrawList(), _ => (32, 32), _ => font);
                return inscription.CaretIndex;
            }

            for (var i = 0; i < 60; i++)
                Press(ChatEditKey.PageUp);
            Assert.AreEqual(0, inscription.CaretIndex);

            // The caret's own line doesn't matter, only the view's, which then starts at the whole line the caret is on.
            Press(ChatEditKey.Down);
            var first = (page - 1) / 16;
            var second = (first * 16 + page - 1) / 16;
            Assert.AreEqual(first, Press(ChatEditKey.PageDown));
            Assert.AreEqual(second, Press(ChatEditKey.PageDown));
            Assert.AreEqual(second * 16, inscription.TextScroll.Offset);
            Assert.AreEqual((second * 16 - page - 1) / 16, Press(ChatEditKey.PageUp));
        }

        [TestMethod]
        public void MultiLineText_ScrollsToACursorThatLeavesTheView()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR DAT files not available.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1024, 768);
            var font = new UiFont(new ACE.DatLoader.FileTypes.Font { Id = 0x40000001u, MaxCharWidth = 8, MaxCharHeight = 16 }, 128, 128);
            hud.CurrentExamine = new AppraisalData { ObjectId = 1u, Kind = AppraisalKind.Item, IsInscribable = true, CanEditInscription = true, Inscription = new string('\n', 60) };
            hud.ShowExaminePanel = true;
            hud.BuildDrawList(new UiDrawList(), _ => (32, 32), _ => font);
            hud.InscriptionFocused = true;
            var inscription = hud.FindElement(0x1000013Eu);

            void Press(ChatEditKey key)
            {
                hud.HandleChatKey(key);
                hud.BuildDrawList(new UiDrawList(), _ => (32, 32), _ => font);
            }

            for (var i = 0; i < 61; i++)
                Press(ChatEditKey.Down);
            var scroll = inscription.TextScroll;
            Assert.AreEqual(scroll.MaxOffset, scroll.Offset, "the cursor's line is the last one");

            scroll.MoveTo(0);
            hud.BuildDrawList(new UiDrawList(), _ => (32, 32), _ => font);
            Assert.AreEqual(0, scroll.Offset, "scrolling by hand is not undone while the cursor stays put");

            Press(ChatEditKey.Up);
            Assert.AreEqual(60 * 16 - scroll.ViewSize, scroll.Offset, "line 59 comes into view at the bottom");
        }

        [TestMethod]
        public void RetailHud_LongSpellTextShowsItsScrollbar()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR DAT files not available.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1024, 768);
            var font = new UiFont(new ACE.DatLoader.FileTypes.Font { Id = 0x40000001u, MaxCharWidth = 8, MaxCharHeight = 16 }, 128, 128);
            hud.CurrentExamine = new AppraisalData { ObjectId = 1u, Kind = AppraisalKind.Spell, Name = "Long", Description = new string('\n', 40) };
            hud.ShowExaminePanel = true;

            // The text is measured while it is drawn, and the scrollbar follows on the next frame.
            var drawList = new UiDrawList();
            for (var i = 0; i < 2; i++)
                hud.BuildDrawList(drawList, _ => (32, 32), _ => font);
            Assert.IsTrue(hud.FindElement(0x10000164u).Visible);

            hud.CurrentExamine = new AppraisalData { ObjectId = 2u, Kind = AppraisalKind.Spell, Name = "Short", Description = "Short." };
            for (var i = 0; i < 2; i++)
                hud.BuildDrawList(drawList, _ => (32, 32), _ => font);
            Assert.IsFalse(hud.FindElement(0x10000164u).Visible);
        }

        [TestMethod]
        public void RetailHud_ExamineBookVendorAndTrade_WorkEndToEnd()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR DAT files not available.");

            var hud = new HudController(loadRetailLayouts: true);
            Assert.IsTrue(hud.RetailLayoutsLoaded);
            hud.Layout(1280, 720);
            var drawList = new UiDrawList();

            // 1. Examine Panel: Item, Creature/Character, and Spell pages inside 0x2100006B.
            var itemExam = new AppraisalData
            {
                ObjectId = 0x80002001u,
                Kind = AppraisalKind.Item,
                Name = "Silver Ring",
                Appraisal = ExamineTextTests.Appraisal(ints: [(ACE.Entity.Enum.Properties.PropertyInt.Value, 500), (ACE.Entity.Enum.Properties.PropertyInt.EncumbranceVal, 15)]),
                IsInscribable = true,
                CanEditInscription = true,
                Inscription = "Old text",
                ScribeName = "Tester"
            };
            hud.CurrentExamine = itemExam;
            hud.ShowExaminePanel = true;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);

            Assert.IsTrue(hud.FindElement(0x100005F7u).Visible);
            Assert.IsTrue(hud.FindElement(0x1000012Eu).Visible);
            Assert.IsFalse(hud.FindElement(0x10000140u).Visible);
            Assert.IsFalse(hud.FindElement(0x10000153u).Visible);
            Assert.AreEqual("Silver Ring", hud.FindElement(0x1000012Du).Text);
            Assert.AreEqual("--Tester", hud.FindElement(0x1000013Fu).Text);

            uint submittedObj = 0;
            string submittedText = null;
            hud.InscriptionSubmitted = (id, text) =>
            {
                submittedObj = id;
                submittedText = text;
            };
            hud.InscriptionFocused = true;
            hud.HandleChar('!');
            hud.HandleChatKey(ChatEditKey.Enter);
            hud.HandleChatKey(ChatEditKey.WordLeft);
            hud.HandleChar('n');
            hud.HandleChatKey(ChatEditKey.Escape);
            Assert.AreEqual(0x80002001u, submittedObj);
            Assert.AreEqual("Old ntext!\n", submittedText, "Enter adds a line, the caret moves by words, and Escape sends the text.");
            Assert.IsFalse(hud.InscriptionFocused);

            // Switch to Creature/Character page.
            var charExam = new AppraisalData
            {
                ObjectId = 0x50000001u,
                Kind = AppraisalKind.Creature,
                IsCreature = true,
                IsPlayer = true,
                IsCharacterPage = true,
                Name = "Adventurer",
                Level = 126,
                Species = "Human",
                Heritage = "Aluvian",
                Profession = "Bow Hunter",
                PkStatusText = "Non-Player Killer",
                AllegianceName = "House of Holtburg"
            };
            charExam.CreatureStats.Add(new AppraisalStatRow("Strength", "100"));
            hud.CurrentExamine = charExam;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsFalse(hud.FindElement(0x1000012Eu).Visible);
            Assert.IsTrue(hud.FindElement(0x10000140u).Visible);
            Assert.AreEqual("126", hud.FindElement(0x1000014Cu).Text);
            Assert.IsTrue(hud.FindElement(0x1000014Fu).Visible);
            Assert.AreEqual("Aluvian", hud.FindElement(0x10000150u).Text);

            // Switch to Spell page.
            var spellExam = new AppraisalData
            {
                ObjectId = 1001u,
                Kind = AppraisalKind.Spell,
                Name = "Flame Bolt VII",
                SpellSchoolName = "War Magic",
                SpellLevel = 7,
                SpellManaCost = 35,
                SpellDurationText = "Instant",
                SpellRangeText = "54.7 yds",
                Description = "Shoots a bolt of fire."
            };
            spellExam.SpellComponents.Add(new SpellComponentRequirement("Platinum Scarab", 0x06001100u, WeenieClassId: 691));
            hud.CurrentExamine = spellExam;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(hud.FindElement(0x10000153u).Visible);
            Assert.AreEqual("School: War Magic", hud.FindElement(0x1000015Eu).Text);
            Assert.AreEqual("Mana: 35", hud.FindElement(0x10000160u).Text);

            // The formula is a row of icons, ghosted while the component is not in the pack; a click on an owned one selects it.
            var icon = hud.FindElement(0x1000032Du).Children.Single();
            Assert.AreEqual(0x06001100u, icon.ImageTextureId);
            Assert.IsTrue(icon.FindById(0x10000330u).Visible);
            uint clickedComponent = 0;
            hud.SpellComponentIconClicked = id => clickedComponent = id;
            hud.SetSpellComponents(new[] { new SpellComponentEntry { WeenieClassId = 691, Name = "Platinum Scarab", OwnedCount = 1, SampleObjectId = 0x80000111u } });
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsFalse(icon.FindById(0x10000330u).Visible);
            hud.HandleMouseDown(icon.Bounds.X + 4, icon.Bounds.Y + 4);
            hud.HandleMouseUp();
            Assert.AreEqual(0x80000111u, clickedComponent);

            // 2. Book Panel (<BOOK> 0x10000182 inside <PANS>).
            uint modBook = 0;
            int modPage = -1;
            string modText = null;
            uint addBook = 0;
            uint delBook = 0;
            int delPage = -1;
            hud.BookPageModifyRequested = (b, p, t) =>
            {
                modBook = b;
                modPage = p;
                modText = t;
            };
            hud.BookPageAddRequested = b => addBook = b;
            hud.BookPageDeleteRequested = (b, p) =>
            {
                delBook = b;
                delPage = p;
            };

            // Opening a 0-page writable book automatically requests a first page.
            hud.OpenBook(0x80003000u, "Empty Tome", maxPages: 5, maxCharsPerPage: 1000, playerId: 0x50000001u, Array.Empty<BookPageEntry>());
            Assert.AreEqual(0x80003000u, addBook);
            addBook = 0;

            hud.OpenBook(0x80003001u, "Journal", maxPages: 5, maxCharsPerPage: 1000, playerId: 0x50000001u, new[]
            {
                new BookPageEntry { AuthorId = 0x50000001u, AuthorName = "Hero", Text = "Day 1", Loaded = true }
            });
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(hud.FindElement(0x10000182u).Visible);
            Assert.AreEqual("Journal", hud.FindElement(0x1000010Fu).Text);
            Assert.AreEqual("Page 1", hud.FindElement(0x1000047Bu).Text);

            // retail: gmBookUI::UpdateMenu shows a PSR the author's account too, and no one else
            var signed = new[] { new BookPageEntry { AuthorId = 0x50000002u, AuthorName = "Scribe", AuthorAccount = "quill", Text = "ink", Loaded = true } };
            foreach (var (psr, line) in new[] { (true, "- Scribe <quill>"), (false, "- Scribe") })
            {
                hud.Book.ShowsAuthorAccounts = psr;
                hud.OpenBook(0x80003002u, "Signed", maxPages: 1, maxCharsPerPage: 1000, playerId: 0x50000001u, signed);
                hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
                Assert.AreEqual(line, hud.FindElement(0x1000047Bu).Parent.Text);
            }
            hud.OpenBook(0x80003001u, "Journal", maxPages: 5, maxCharsPerPage: 1000, playerId: 0x50000001u, new[]
            {
                new BookPageEntry { AuthorId = 0x50000001u, AuthorName = "Hero", Text = "Day 1", Loaded = true }
            });

            // Edit text and turn forward past last page -> auto-saves page 0 AND requests BookAddPage.
            hud.BookEditFocused = true;
            hud.HandleChar('!');
            hud.TurnBookPage(1);
            Assert.AreEqual(0x80003001u, modBook);
            Assert.AreEqual(0, modPage);
            Assert.AreEqual("Day 1!", modText);
            Assert.AreEqual(0x80003001u, addBook);

            // A blank own page is deleted when it is left, and leaves the list at once.
            hud.ApplyBookPageAdded(0x80003001u, 1, success: true);
            hud.Book.EditText = "   ";
            hud.TurnBookPage(-1);
            Assert.AreEqual(0x80003001u, delBook);
            Assert.AreEqual(1, delPage);
            Assert.AreEqual(1, hud.Book.Pages.Count);

            // 3. Vendor Panel (0x10000062 inside <ENVP> 0x100005FD).
            hud.Vendor.VendorId = 0x70001234u;
            hud.Vendor.VendorName = "Barkeeper";
            hud.Vendor.SellRate = 1.25f;
            hud.Vendor.BuyRate = 0.8f;
            hud.Vendor.PlayerPyreals = 5000;
            hud.Vendor.StockItems.Add(new VendorStockItem
            {
                ObjectId = 0x80009001u,
                Name = "Health Potion",
                ItemType = ItemType.Food,
                UnitValue = 100,
                StockAmount = 10,
                MaxStackSize = 25
            });
            hud.Vendor.SelectedStockIndex = 0;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);

            Assert.IsTrue(hud.FindElement(0x100005FDu).Visible);
            Assert.IsTrue(hud.FindElement(0x10000062u).Visible);
            Assert.AreEqual("Health Potion", hud.FindElement(0x100000C0u).Text);
            Assert.AreEqual("costs 125p (you have 5,000p)", hud.FindElement(0x100000C1u).Text);

            // The slider starts at 1 on the vendor's goods and sets how many are bought.
            Assert.AreEqual(1, hud.SelectedStackSplitAmount);
            hud.SelectedStackSplitAmount = 3;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual("cost 375p (you have 5,000p)", hud.FindElement(0x100000C1u).Text);
            hud.SelectedStackSplitAmount = 1;

            // Add selected stock item to buy basket via Buy Add button (0x100000C3) and verify Buy Total (0x100000C7).
            hud.FindElement(0x100000C3u).Clicked(hud.FindElement(0x100000C3u));
            Assert.AreEqual(1, hud.Vendor.BuyBasket.Count);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual("Buying 1 item worth 125p", hud.FindElement(0x100000C7u).Text);

            // Buy All (0x100000CA) fires VendorBuyRequested and clears the buy basket.
            uint boughtVendor = 0;
            IReadOnlyList<(uint ObjectId, int Count)> boughtList = null;
            hud.VendorBuyRequested = (v, list) =>
            {
                boughtVendor = v;
                boughtList = list;
            };
            hud.FindElement(0x100000CAu).Clicked(hud.FindElement(0x100000CAu));
            Assert.AreEqual(0x70001234u, boughtVendor);
            Assert.AreEqual(1, boughtList.Count);
            Assert.AreEqual(0x80009001u, boughtList[0].ObjectId);

            // Re-add an item to the buy basket so closing vendor triggers the local confirmation dialog.
            hud.FindElement(0x100000C3u).Clicked(hud.FindElement(0x100000C3u));
            Assert.AreEqual(1, hud.Vendor.BuyBasket.Count);
            bool vendorClosedFired = false;
            hud.VendorClosed = () => vendorClosedFired = true;
            hud.CloseVendor(confirmIfBasketsNonEmpty: true);
            Assert.IsTrue(hud.HasActiveConfirmation);
            Assert.IsFalse(vendorClosedFired);
            hud.RespondToConfirmation(true);
            Assert.IsTrue(vendorClosedFired);
            Assert.IsFalse(hud.Vendor.IsOpen);

            // 4. Secure Trade Panel (0x1000005F inside <ENVP> 0x100005FD).
            hud.Trade.PartnerName = "Merchant Friend";
            hud.Trade.Visible = true;
            hud.Trade.AddSelfItem(new HudItemEntry { ObjectId = 0x80007001u, Name = "Pyreal" });
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);

            Assert.IsTrue(hud.FindElement(0x100005FDu).Visible);
            Assert.IsTrue(hud.FindElement(0x1000005Fu).Visible);
            Assert.AreEqual("Merchant Friend", hud.FindElement(0x1000007Eu).Text);

            bool? acceptToggled = null;
            bool resetFired = false;
            bool tradeCloseFired = false;
            hud.TradeAcceptToggled = v => acceptToggled = v;
            hud.TradeResetRequested = () => resetFired = true;
            hud.TradeCloseRequested = () => tradeCloseFired = true;

            hud.FindElement(0x10000086u).Clicked(hud.FindElement(0x10000086u));
            Assert.AreEqual(true, acceptToggled);
            hud.FindElement(0x1000008Au).Clicked(hud.FindElement(0x1000008Au));
            Assert.IsTrue(resetFired);
            hud.FindElement(0x1000008Bu).Clicked(hud.FindElement(0x1000008Bu));
            Assert.IsTrue(tradeCloseFired);
        }

        [TestMethod]
        public void VendorSizeHotbarMainPackLampBookAndInscription_MatchRetail()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR DAT files not available.");

            var hud = new HudController(loadRetailLayouts: true);
            Assert.IsTrue(hud.RetailLayoutsLoaded);
            hud.Layout(1280, 720);
            var drawList = new UiDrawList();

            // 1. Vendor <ENVP> does not shrink across repeated frames.
            hud.Vendor.VendorId = 0x70001234u;
            hud.Vendor.VendorName = "Barkeeper";
            var envPanel = hud.FindElement(0x100005FDu);
            var initialW = envPanel.AuthoredWidth;
            var initialH = envPanel.AuthoredHeight;
            for (var f = 0; f < 10; f++)
                hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(initialW, envPanel.AuthoredWidth);
            Assert.AreEqual(initialH, envPanel.AuthoredHeight);
            Assert.IsTrue(envPanel.Bounds.Width >= 600 && envPanel.Bounds.Height >= 110);

            // 2. Empty hotbar slots keep ItemSlotNumeralId hidden (no white corner overlay).
            var firstShortcutHost = hud.FindElement(0x100001A7u);
            Assert.IsNotNull(firstShortcutHost);
            Assert.IsTrue(firstShortcutHost.Children.Count > 0);
            var numeralOverlay = firstShortcutHost.Children[0].FindById(UiElement.ItemSlotNumeralId);
            Assert.IsNotNull(numeralOverlay);
            Assert.IsFalse(numeralOverlay.Visible);

            // 3. Main Backpack icon can be dragged onto a toolbar shortcut (and not dropped on 3D world).
            hud.SetInventoryContents(0x5000000Fu, null, null, null);
            hud.CharacterName = "+Claude";
            hud.ShowPanelsDock = true;
            hud.SelectTab(HudPanelTab.Inventory);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var mainPackSlot = hud.FindElement(0x100001C9u).Children[0];
            var shortcutSlot = firstShortcutHost.Children[0];
            uint droppedShortcutObj = 0;
            int droppedShortcutIdx = -1;
            hud.ItemDroppedOnShortcut = (p, idx) =>
            {
                droppedShortcutObj = p.Item.ObjectId;
                droppedShortcutIdx = idx;
            };
            hud.HandleMouseDown(mainPackSlot.Bounds.X + 4, mainPackSlot.Bounds.Y + 4);
            hud.HandleMouseMove(shortcutSlot.Bounds.X + 4, shortcutSlot.Bounds.Y + 4);
            hud.HandleMouseUp();
            Assert.AreEqual(0x5000000Fu, droppedShortcutObj);
            Assert.AreEqual(0, droppedShortcutIdx);

            // Dragging a Main Pack shortcut off the toolbar still fires ShortcutRemoved.
            hud.SetToolbarShortcuts(new[] { new HudShortcutEntry { SlotIndex = 0, ObjectId = 0x5000000Fu, Name = "+Claude" } });
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            int removedSlot = -1;
            hud.ShortcutRemoved = idx => removedSlot = idx;
            hud.HandleMouseDown(shortcutSlot.Bounds.X + 4, shortcutSlot.Bounds.Y + 4);
            hud.HandleMouseMove(10, 10);
            hud.HandleMouseUp();
            Assert.AreEqual(0, removedSlot);

            // A shortcut dropped on the world or on a pack only leaves the toolbar: the item itself stays where it is.
            hud.SetInventoryContents(0x5000000Fu, new[] { new HudItemEntry { ObjectId = 0x50000055u, Name = "Shield" } }, null, null);
            hud.SetToolbarShortcuts(new[] { new HudShortcutEntry { SlotIndex = 0, ObjectId = 0x50000055u, Name = "Shield" } });
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var itemMoved = false;
            hud.ItemDroppedOnWorld = (_, _, _) => itemMoved = true;
            hud.ItemDroppedOnContainer = (_, _, _) => itemMoved = true;
            foreach (var (dropX, dropY) in new[] { (10, 10), (mainPackSlot.Bounds.X + 4, mainPackSlot.Bounds.Y + 4) })
            {
                removedSlot = -1;
                hud.HandleMouseDown(shortcutSlot.Bounds.X + 4, shortcutSlot.Bounds.Y + 4);
                hud.HandleMouseMove(dropX, dropY);
                hud.HandleMouseUp();
                Assert.AreEqual(0, removedSlot);
                Assert.IsFalse(itemMoved);
            }
            Assert.AreEqual(0u, hud.WaitingItemId);

            // 4. Clicking an <INDI> lamp clears the pressed green dashed border (child 0x100000F2) on MouseUp.
            var buffsLamp = hud.FindElement(0x100000F5u);
            var pressedBorderChild = buffsLamp.FindById(0x100000F2u);
            Assert.IsNotNull(pressedBorderChild);
            hud.SetActiveEnchantments(new[] { new HudEnchantmentEntry { SpellId = 1002, Name = "Strength Self VIII", RemainingSeconds = 120.0, IsBeneficial = true } });
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            hud.HandleMouseMove(buffsLamp.Bounds.X + 4, buffsLamp.Bounds.Y + 4);
            hud.HandleMouseDown(buffsLamp.Bounds.X + 4, buffsLamp.Bounds.Y + 4);
            Assert.AreEqual(0x0600749Bu, pressedBorderChild.ImageTextureId);
            hud.HandleMouseUp();
            hud.HandleMouseMove(0, 0);
            Assert.AreEqual(0u, pressedBorderChild.ImageTextureId);

            // 5. Book author signature renders in footer element 0x10000473 as "- Author".
            hud.OpenBook(0x80003001u, "Journal", maxPages: 5, maxCharsPerPage: 1000, playerId: 0x5000000Fu, new[]
            {
                new BookPageEntry { AuthorId = 0x5000000Fu, AuthorName = "Alduressa", Text = "Page text", Loaded = true }
            });
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual("- Alduressa", hud.FindElement(0x10000473u).Text);

            // 6. Examine Inscription keeps black ink (0xFF000000) on parchment even when hovered and clicked.
            hud.CurrentExamine = new AppraisalData
            {
                ObjectId = 0x80002001u,
                Kind = AppraisalKind.Item,
                Name = "Silver Ring",
                IsInscribable = true,
                CanEditInscription = true,
                Inscription = "Forged"
            };
            hud.ShowExaminePanel = true;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var inscrEl = hud.FindElement(0x1000013Eu);
            hud.HandleMouseMove(inscrEl.Bounds.X + 4, inscrEl.Bounds.Y + 4);
            hud.HandleMouseDown(inscrEl.Bounds.X + 4, inscrEl.Bounds.Y + 4);
            hud.HandleMouseUp();
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(new UiColor(0, 0, 0, 255), inscrEl.TextColor);
        }

        [TestMethod]
        public void RetailHud_Pass1_VendorCloseAndDoubleClickInscriptionSignatureStackEntryAndErrorFormat()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR DAT files not available.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.CharacterName = "+Claude";
            hud.Layout(1024, 768);
            var drawList = new UiDrawList();

            // 1. Vendor stock double-click buys immediately; Buy/Sell basket double-click removes with retail chat message; Close button 0x100000D6 is clickable through Type=8 tab container 0x100000B8.
            hud.Vendor.VendorId = 0x70005678u;
            hud.Vendor.VendorName = "Renald";
            hud.Vendor.PlayerPyreals = 1000;
            hud.Vendor.StockItems.Add(new VendorStockItem { ObjectId = 0x8000A001u, Name = "Health Kit", ItemType = ItemType.Misc, UnitValue = 100, StackSize = 1, StockAmount = 5 });
            hud.Vendor.BuyBasket.Add(new VendorBasketEntry { ObjectId = 0x8000A002u, Name = "Mana Potion", PluralName = "Mana Potions", UnitValue = 50, Count = 2, IsStackable = true });
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);

            uint boughtVendor = 0;
            uint boughtItem = 0;
            int boughtQty = 0;
            hud.VendorBuyRequested = (vid, items) =>
            {
                boughtVendor = vid;
                boughtItem = items[0].ObjectId;
                boughtQty = items[0].Count;
            };

            var stockList = hud.FindElement(0x100000BDu);
            Assert.IsNotNull(stockList);
            var sx = stockList.Bounds.X + 10;
            var sy = stockList.Bounds.Y + stockList.Bounds.Height / 2;
            hud.HandleMouseDown(sx, sy);
            hud.HandleMouseUp();
            Assert.AreEqual(0u, boughtItem);
            hud.Update(0.1);
            hud.HandleMouseDown(sx, sy);
            hud.HandleMouseUp();
            Assert.AreEqual(0x70005678u, boughtVendor);
            Assert.AreEqual(0x8000A001u, boughtItem);
            Assert.AreEqual(1, boughtQty);

            // Double-click Buy basket item decrements by 1 (retail RemoveProfileFromList 1), then removes when count hits 0, logging "Removing <name> from shopping list".
            hud.SelectVendorTab(1);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var buyList = hud.FindElement(0x100000C5u);
            Assert.IsNotNull(buyList);
            var bx = buyList.Bounds.X + 10;
            var by = buyList.Bounds.Y + buyList.Bounds.Height / 2;
            hud.HandleMouseDown(bx, by);
            hud.HandleMouseUp();
            hud.Update(0.1);
            hud.HandleMouseDown(bx, by);
            hud.HandleMouseUp();
            Assert.AreEqual(1, hud.Vendor.BuyBasket.Count);
            Assert.AreEqual(1, hud.Vendor.BuyBasket[0].Count);
            // What is selected keeps its plural, and the line is worded for the count before the one is taken off.
            Assert.IsTrue(hud.ScreenNotices.Any(e => e.Text.Contains("Removing Mana Potions from shopping list")));
            hud.Update(0.1);
            hud.HandleMouseDown(bx, by);
            hud.HandleMouseUp();
            hud.Update(0.1);
            hud.HandleMouseDown(bx, by);
            hud.HandleMouseUp();
            Assert.AreEqual(0, hud.Vendor.BuyBasket.Count);
            Assert.IsTrue(hud.ScreenNotices.Any(e => e.Text.Contains("Removing Mana Potion from shopping list")));

            // Clicking Vendor Close button 0x100000D6 closes the vendor cleanly.
            var closeBtn = hud.FindElement(0x100000D6u);
            Assert.IsNotNull(closeBtn);
            bool closed = false;
            hud.VendorClosed = () => closed = true;
            var cx = closeBtn.Bounds.X + closeBtn.Bounds.Width / 2;
            var cy = closeBtn.Bounds.Y + closeBtn.Bounds.Height / 2;
            hud.HandleMouseDown(cx, cy);
            hud.HandleMouseUp();
            Assert.IsTrue(closed);
            Assert.IsFalse(hud.Vendor.IsOpen);

            // 2. Adding and removing an inscription updates ScribeName and signature element 0x1000013F immediately without re-examine.
            hud.CurrentExamine = new AppraisalData
            {
                ObjectId = 0x8000B001u,
                Kind = AppraisalKind.Item,
                Name = "Silver Ring",
                IsInscribable = true,
                CanEditInscription = true
            };
            hud.ShowExaminePanel = true;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var inscrEl = hud.FindElement(0x1000013Eu);
            var sigEl = hud.FindElement(0x1000013Fu);
            hud.HandleMouseDown(inscrEl.Bounds.X + 4, inscrEl.Bounds.Y + 4);
            hud.HandleMouseUp();
            Assert.IsTrue(hud.InscriptionFocused);
            hud.HandleChar('H');
            hud.HandleChar('i');
            hud.HandleChar('\x1B');
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual("+Claude", hud.CurrentExamine.ScribeName);
            Assert.AreEqual("--+Claude", sigEl.Text);

            // Clearing the inscription clears the signature immediately too.
            hud.HandleMouseDown(inscrEl.Bounds.X + 4, inscrEl.Bounds.Y + 4);
            hud.HandleMouseUp();
            hud.HandleChatKey(ChatEditKey.TextEnd);
            hud.HandleChar('\b');
            hud.HandleChar('\b');
            hud.HandleChar('\x1B');
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsNull(hud.CurrentExamine.ScribeName);
            Assert.IsFalse(sigEl.Visible);

            // A locked inscription says why when clicked.
            hud.CurrentExamine = new AppraisalData { ObjectId = 0x8000B002u, Kind = AppraisalKind.Item, IsInscribable = true, Inscription = "Mine", ScribeName = "Other" };
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual("--Other", sigEl.Text);
            hud.HandleMouseDown(inscrEl.Bounds.X + 4, inscrEl.Bounds.Y + 4);
            hud.HandleMouseUp();
            Assert.IsFalse(hud.InscriptionFocused);
            Assert.AreEqual("Only Other can change the inscription", hud.ScreenNotices[0].Text);

            // An admin or a PSR is shown the scribe's account.
            hud.CurrentExamine.ScribeAccount = "staff";
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual("--Other <staff>", sigEl.Text);

            // 3. Toolbar stack split entry selects-all on focus so typing digits replaces cleanly and commits on Enter or world click.
            hud.TargetName = "Pyreal";
            hud.SetSelectedItemDetails(0x8000C001u, 500);
            hud.FocusStackSplitEntry();
            Assert.IsTrue(hud.StackSplitFocused);
            hud.HandleChar('2');
            hud.HandleChar('5');
            hud.HandleChar('\r');
            Assert.IsFalse(hud.StackSplitFocused);
            Assert.AreEqual(25, hud.SelectedStackSplitAmount);

            hud.FocusStackSplitEntry();
            hud.HandleChar('7');
            hud.HandleMouseDown(2, 2);
            Assert.IsFalse(hud.StackSplitFocused);
            Assert.AreEqual(7, hud.SelectedStackSplitAmount);

            hud.FocusStackSplitEntry();
            hud.HandleChar('9');
            Assert.IsTrue(hud.HandleChatKey(ChatEditKey.Escape));
            Assert.IsTrue(hud.StackSplitFocused);
            hud.HandleChar('\r');
            Assert.AreEqual(9, hud.SelectedStackSplitAmount);

            // 4. Failure codes print retail's text, and the ones retail is silent about print nothing.
            Assert.AreEqual("You don't have all the components for this spell.", Failure(WeenieError.YouDontHaveAllTheComponents));
            Assert.AreEqual("You don't have enough Mana to cast this spell.", Failure(WeenieError.YouDontHaveEnoughManaToCast));
            Assert.AreEqual("You're too busy!", Failure(WeenieError.YoureTooBusy));
            Assert.AreEqual("Out of Range!", Failure(WeenieError.MissileOutOfRange));
            Assert.IsNull(Failure(WeenieError.MagicInvalidSpellType));
            Assert.IsNull(Failure(WeenieError.None));
        }

        private static string Failure(WeenieError error) => FailureMessages.TryGet((uint)error, null, out _, out var text) ? text : null;

        [TestMethod]
        public void RetailHud_Pass2_DeepInheritanceNumeralsTabsDropdownsRealSlotsAndCombatLabels()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR DAT files not available.");

            var hud = new HudController(loadRetailLayouts: true);
            Assert.IsTrue(hud.RetailLayoutsLoaded);
            hud.Layout(1280, 720);
            var drawList = new UiDrawList();

            // 1. Hotbar occupied shortcut slots use DAT numeral sprite textures (0x0600109E..0x060010A0 from 0x10000346), never "0" (0x0600109D) or text.
            hud.SetToolbarShortcuts(new[]
            {
                new HudShortcutEntry { SlotIndex = 0, ObjectId = 0x80001001u, Name = "Sword" },
                new HudShortcutEntry { SlotIndex = 1, ObjectId = 0x80001002u, Name = "Shield" },
                new HudShortcutEntry { SlotIndex = 2, ObjectId = 0x80001003u, Name = "Potion" }
            });
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);

            uint[] expectedNumerals = { 0x0600109Eu, 0x0600109Fu, 0x060010A0u };
            for (var i = 0; i < 3; i++)
            {
                var slot = hud.FindElement(0x100001A7u + (uint)i).Children[0];
                var numeral = slot.FindById(UiElement.ItemSlotNumeralId);
                Assert.IsTrue(numeral.Visible);
                Assert.AreEqual(expectedNumerals[i], numeral.ImageTextureId);
                Assert.IsNull(numeral.Text);
            }

            // 2. Vendor deep inheritance (Buy button centered + pressed state preserved across frames), tabs 0x0B/0x0C, real ItemList slots, scrollbar overflow, and Category dropdown.
            hud.Vendor.VendorId = 0x70005555u;
            hud.Vendor.VendorName = "Armorer";
            hud.Vendor.SellRate = 1.25f;
            hud.Vendor.BuyRate = 0.8f;
            hud.Vendor.PlayerPyreals = 50000;
            for (var i = 0; i < 18; i++)
                hud.Vendor.StockItems.Add(new VendorStockItem
                {
                    ObjectId = 0x8000A000u + (uint)i,
                    Name = i < 2 ? $"Steel Blade {i}" : $"Leather Helm {i}",
                    UnitValue = 100 + i * 10,
                    StockAmount = 5,
                    MaxStackSize = 25,
                    ItemType = i < 2 ? ItemType.MeleeWeapon : ItemType.Armor
                });
            hud.Vendor.SelectedStockIndex = 0;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);

            var buyNowBtn = hud.FindElement(0x100000C2u);
            Assert.AreEqual(1u, buyNowBtn.Type);
            Assert.AreEqual(1u, buyNowBtn.HorizontalJustification);
            Assert.AreEqual(1u, buyNowBtn.VerticalJustification);
            Assert.IsTrue(buyNowBtn.HasPressedState);

            // Pressing Buy button keeps StatePressed (0x3) + 1px pressed margin across BuildDrawList frames, and restores margins on MouseUp.
            hud.HandleMouseDown(buyNowBtn.Bounds.X + 8, buyNowBtn.Bounds.Y + 8);
            Assert.AreEqual(UiElement.StatePressed, buyNowBtn.StateId);
            Assert.AreEqual(1, buyNowBtn.MarginLeft);
            Assert.AreEqual(1, buyNowBtn.MarginTop);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(UiElement.StatePressed, buyNowBtn.StateId);
            hud.HandleMouseUp();
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(UiElement.StateNormal, buyNowBtn.StateId);
            Assert.AreEqual(0, buyNowBtn.MarginLeft);
            Assert.AreEqual(0, buyNowBtn.MarginTop);

            // Vendor tabs use retail states 0x0C (selected) and 0x0B (unselected) with tab art textures.
            var tabItems = hud.FindElement(0x100000B9u);
            var tabBuying = hud.FindElement(0x100000BAu);
            Assert.AreEqual(UiElement.StateTabSelected, tabItems.StateId);
            Assert.AreEqual(0x06005F11u, tabItems.ImageTextureId);
            Assert.AreEqual(UiElement.StateTabUnselected, tabBuying.StateId);
            Assert.AreEqual(0x06005F12u, tabBuying.ImageTextureId);

            // Real Vendor stock slots are populated (not empty) and horizontal scrollbar 0x100000BE shows on overflow (18 > 15 slots).
            var stockList = hud.FindElement(0x100000BDu);
            Assert.IsTrue(stockList.Children.Count >= 15);
            Assert.IsNull(stockList.CustomDraw);
            var stockScroll = hud.FindElement(0x100000BEu);
            Assert.IsTrue(stockScroll.Visible);

            // The shop opens filtered to its first category, "Armor" (16 items); the dropdown switches to "Weapons".
            var catMenu = hud.FindElement(0x100000BFu);
            var catLabel = catMenu.FindById(0x1000034Du);
            Assert.AreEqual("Armor", catLabel.Text);
            Assert.AreEqual(16, hud.Vendor.GetFilteredStockItems().Count);
            hud.HandleMouseDown(catMenu.Bounds.X + 8, catMenu.Bounds.Y + 8);
            Assert.IsTrue(hud.HasOpenDropdown);
            Assert.AreEqual(UiElement.StateSelected, catMenu.StateId);
            // Entries are: [0]="Armor", [1]="Weapons". Click row 1.
            var weaponsRow = hud.FindElement(0x10000350u).Children[1];
            Assert.AreEqual(catMenu.Bounds.Bottom - 1 + weaponsRow.Bounds.Height, weaponsRow.Bounds.Y);
            hud.HandleMouseDown(weaponsRow.Bounds.X + 12, weaponsRow.Bounds.Y + 9);
            Assert.IsFalse(hud.HasOpenDropdown);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual("Weapons", catLabel.Text);
            Assert.AreEqual(hud.Vendor.StockItems.Count - 16, hud.Vendor.GetFilteredStockItems().Count);
            hud.CloseVendor(confirmIfBasketsNonEmpty: false);

            // 3. Book page dropdown opens, lists all pages, and jumps directly to clicked page.
            int requestedPage = -1;
            hud.BookPageRequested = (_, p) => requestedPage = p;
            hud.OpenBook(0x80003333u, "Chronicle", maxPages: 10, maxCharsPerPage: 1000, playerId: 0x50000001u, new[]
            {
                new BookPageEntry { AuthorId = 0x50000001u, AuthorName = "Scribe", Text = "Page one", Loaded = true },
                new BookPageEntry { AuthorId = 0x50000001u, AuthorName = "Scribe", Text = "Page two", Loaded = true },
                new BookPageEntry { AuthorId = 0x50000001u, AuthorName = "Scribe", Text = null, Loaded = false }
            });
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var bookMenu = hud.FindElement(0x10000470u);
            hud.HandleMouseDown(bookMenu.Bounds.X + 12, bookMenu.Bounds.Y + 6);
            Assert.IsTrue(hud.HasOpenDropdown);
            // The popup is at most 90 pixels high, so the ten pages scroll; page 3 is the third row.
            Assert.AreEqual(90, hud.FindElement(0x10000475u).Bounds.Height);
            Assert.IsTrue(hud.FindElement(0x10000477u).Visible);
            var pageRow = hud.FindElement(0x10000476u).Children[2];
            hud.HandleMouseDown(pageRow.Bounds.X + 12, pageRow.Bounds.Y + 9);
            Assert.IsFalse(hud.HasOpenDropdown);
            Assert.AreEqual(2, hud.Book.CurrentPageIndex);
            Assert.AreEqual(2, requestedPage);

            // 4. Spellcasting UI: populated 0x10000341 background grid slots, 0x0B/0x0C tabs, visible scroll arrows with left arrow at X=0, and Cast button 3-slice art.
            hud.SetSpellbookEntries(new[]
            {
                new SpellbookEntry { SpellId = 1u, Name = "Strength Self I", IconId = 0x0600137Au, ManaCost = 15, School = MagicSchool.CreatureEnchantment, Level = 1 }
            });
            hud.SetSpellBars(new[] { new uint[] { 1u } });
            hud.CurrentCombatMode = CombatMode.Magic;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);

            var spellTab1 = hud.FindElement(0x100000A3u);
            var spellTab2 = hud.FindElement(0x100000A4u);
            Assert.AreEqual(UiElement.StateTabSelected, spellTab1.StateId);
            Assert.AreEqual(0x06005EB8u, spellTab1.ImageTextureId);
            Assert.AreEqual(UiElement.StateTabUnselected, spellTab2.StateId);
            Assert.AreEqual(0x06005EB9u, spellTab2.ImageTextureId);

            var spellPage0 = hud.FindElement(0x100000AAu);
            var spellList = spellPage0.FindById(0x100000B6u);
            Assert.IsTrue(spellList.Children.Count >= 10);
            Assert.AreEqual(0x06001A97u, spellList.Children[1].ImageTextureId);
            var firstSpellNumeral = spellList.Children[0].FindById(UiElement.ItemSlotNumeralId);
            Assert.IsTrue(firstSpellNumeral.Visible);
            Assert.AreEqual(0x060019EDu, firstSpellNumeral.ImageTextureId);

            var spellScroll = spellPage0.FindById(0x100000B5u);
            Assert.IsTrue(spellScroll.Visible);
            var spellLeftArrow = spellScroll.FindById(0x10000072u);
            var spellRightArrow = spellScroll.FindById(0x10000071u);
            Assert.AreEqual(0, spellLeftArrow.AuthoredX);
            Assert.AreEqual(spellScroll.AuthoredWidth - spellRightArrow.AuthoredWidth, spellRightArrow.AuthoredX);

            var castBtn = hud.FindElement(0x100000B2u);
            Assert.AreEqual(3, castBtn.Children.Count);

            // 5. Combat window checkboxes have all three retail labels.
            hud.CurrentCombatMode = CombatMode.Melee;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual("Repeat Attacks", hud.FindElement(0x10000053u).Text);
            Assert.AreEqual("Auto Target", hud.FindElement(0x10000054u).Text);
            Assert.AreEqual("Keep in View", hud.FindElement(0x10000055u).Text);
        }

        [TestMethod]
        public void Pass5_SlumlordTradeNotes_PayForPyreals_MatchRetail()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR DAT files not available.");

            // 1. Slumlord Trade Note (MMD 20630 = 250,000 pyreals) satisfies Coinstack (273) payment requirements.
            var slumlord = new HudSlumlordState();
            slumlord.Open(
                slumlordId: 0x70001000u,
                dwellingId: 100,
                ownerId: 0,
                ownerName: null,
                houseTypeId: 1,
                maintenanceFree: false,
                buyPayments: new[] { new HudHousePaymentEntry(500000, 0, HudSlumlordState.CoinstackWcid, "Pyreal", "Pyreals") },
                rentPayments: Array.Empty<HudHousePaymentEntry>());
            Assert.IsFalse(slumlord.IsBuyEnabled());
            Assert.IsTrue(slumlord.TryStageItem(new HudItemEntry { ObjectId = 0x80001001u, WeenieClassId = 20630u, StackCount = 2, Name = "Trade Note (250,000)" }));
            Assert.IsTrue(slumlord.IsBuyEnabled(), "2x MMDs (500,000 pyreals) must satisfy a 500,000 pyreal purchase.");
            Assert.IsFalse(slumlord.TryStageItem(new HudItemEntry { ObjectId = 0x80001002u, WeenieClassId = 20630u, StackCount = 1, Name = "Extra MMD" }), "Overpaying with another Trade Note must be rejected.");
        }

        [TestMethod]
        public void Pass5_BookMultiAuthorEorExamineAndPanelRestore_MatchRetail()
        {
            // 2. Book multi-author: another author's page is read only, and an own blank page is what blocks a further one.
            var book = new BookState { BookId = 0x80002000u, MaxPages = 5, PlayerId = 100u };
            book.Pages.Add(new BookPageEntry { AuthorId = 200u, AuthorName = "Other", Text = "Hello guestbook", Loaded = true });
            book.CurrentPageIndex = 0;
            book.EditText = "Hello guestbook";
            Assert.IsFalse(book.CanEditCurrentPage);
            Assert.IsFalse(book.IsOwnBlankPage);

            book.Pages.Add(new BookPageEntry { AuthorId = 100u, AuthorName = "Me", Text = string.Empty, Loaded = true });
            book.CurrentPageIndex = 1;
            book.EditText = string.Empty;
            Assert.IsTrue(book.IsOwnBlankPage);

            // 4. Panel dock restores previously shown primary panel when closing a transient panel (Book/Vitae/Buffs).
            var hud = new HudController(loadRetailLayouts: false);
            hud.ShowPanelsDock = true;
            hud.SelectTab(HudPanelTab.Inventory);
            hud.SelectTab(HudPanelTab.Vitae);
            Assert.AreEqual(HudPanelTab.Vitae, hud.ActiveTab);
            hud.CloseDockOrRestorePrevious();
            Assert.IsTrue(hud.ShowPanelsDock);
            Assert.AreEqual(HudPanelTab.Inventory, hud.ActiveTab);
        }

        [TestMethod]
        public void Pass6_EorOptionsCapsMessageSafetyYellowSpewAndSocialRules_MatchRetail()
        {
            // 1. EoR 11.6096 DefaultOptions2 (0x02948700) defaults HearPKDeath ON; Options UI has Stretch UI & Hear PK Deaths.
            var defaultOpt2 = CharacterOptions2.Default;
            Assert.AreEqual((CharacterOptions2)0x02948700u, defaultOpt2);
            Assert.AreEqual((CharacterOptions2)0x02948700u, HudOptionsState.DefaultCharacterOptions2);
            var toggles = HudOptionsState.CharacterOptionRows.Where(r => !r.IsHeader).ToList();
            Assert.AreEqual(50, toggles.Count);
            Assert.IsTrue(toggles.Any(r => r.Token == "ID_PlayerOption_SideBySideVitals" && r.Option == CharacterOption.SideBySideVitals));
            Assert.IsTrue(toggles.Any(r => r.Token == "ID_PlayerOption_HearPKDeaths" && r.Option == CharacterOption.ListenToPKDeathMessages));

            // 2. EoR 11.6096 Friend & Squelch list caps raised from 50 to 100.
            Assert.AreEqual(100, Friends.MostFriends);

            // 3. EoR 11.6096 ClientCommunicationSystem::IsMessageSafe rejects >255 chars, newlines, and <tell: markup.
            Assert.IsTrue(Mag_ACClient.Core.Chat.IsMessageSafe(new string('a', 255)));
            Assert.IsFalse(Mag_ACClient.Core.Chat.IsMessageSafe(new string('a', 256)));
            Assert.IsFalse(Mag_ACClient.Core.Chat.IsMessageSafe("hello\nworld"));
            Assert.IsFalse(Mag_ACClient.Core.Chat.IsMessageSafe("click <tell:IIDString:1:Bob>here</tell>"));

            // 4. EoR 11.6096 gmSpewBoxUI opaque yellow + consecutive dedupe, plus StayInChatMode and PopupString modal.
            var hud = new HudController(loadRetailLayouts: false);
            hud.AddChatMessage("Cannot log off while in mid-air.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
            hud.AddChatMessage("Cannot log off while in mid-air.", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
            Assert.AreEqual(1, hud.ScreenNotices.Count, "Consecutive identical spew-box notices must deduplicate.");
            Assert.AreEqual(new UiColor(255, 255, 0, 255), hud.ScreenNotices[0].Color);

            hud.ShowPopupNotice("Server announcement popup");
            Assert.IsTrue(hud.HasActiveConfirmation);
            hud.RespondToConfirmation(true);
            Assert.IsFalse(hud.HasActiveConfirmation);

            hud.StayInChatMode = true;
            hud.ChatFocused = true;
            hud.Chat.InsertChar('h');
            hud.Chat.InsertChar('i');
            hud.HandleChatKey(ChatEditKey.Enter);
            Assert.IsTrue(hud.ChatFocused, "StayInChatMode must keep chat focused after submit.");
        }
    }
}
