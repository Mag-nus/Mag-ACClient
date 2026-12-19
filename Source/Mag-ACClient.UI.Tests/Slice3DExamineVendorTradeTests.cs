using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.Entity.Enum;

using Mag_ACClient.Assets;
using Mag_ACClient.UI;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class Slice3DExamineVendorTradeTests
    {
        private static bool TryLoadRetailDats()
        {
            if (DatManager.LanguageDat != null)
                return true;

            var candidates = new[]
            {
                @"D:\Programming\Asheron's Call\ACEmulator\Dats\EoR",
                @"D:\Programming\Asheron's Call\Dats\EoR",
                @"C:\Turbine\Asheron's Call"
            };
            foreach (var dir in candidates)
            {
                if (File.Exists(Path.Combine(dir, "client_local_English.dat")) && File.Exists(Path.Combine(dir, "client_portal.dat")))
                {
                    DatManager.Initialize(dir, loadCell: false);
                    return DatManager.LanguageDat != null;
                }
            }
            return false;
        }

        [TestMethod]
        public void ItemAppraisalFormatter_BlocksHighlightsAndStackTitle_MatchRetail()
        {
            var data = new AppraisalData
            {
                ObjectId = 0x80001001u,
                Name = "Prismatic Sword",
                StackSize = 1,
                Value = 12500,
                Burden = 450,
                MaterialName = "Steel",
                Workmanship = 7.5,
                TinkerCount = 10,
                EquipmentSetName = "Defender",
                WeaponSkillName = "HeavyWeapons",
                MaxDamage = 48,
                DamageVariance = 0.5,
                DamageType = DamageType.Slash | DamageType.Pierce,
                DamageTone = AppraisalTone.ModHigh,
                WeaponTime = 25,
                SpeedTone = AppraisalTone.ModLow,
                AttackBonus = 1.15,
                MeleeDefenseBonus = 1.12,
                HasCrushingBlow = true,
                IsAttuned = true,
                IsBonded = true,
                CannotBeSold = true,
                ItemLevel = 3,
                ItemXp = 500000,
                ItemMaxXp = 1000000,
                Spellcraft = 320,
                ManaCurrent = 1200,
                ManaMax = 1500,
                ManaRate = -0.05,
                CraftsmanName = "Alduressa",
                ShortDescription = "A keen blade.",
                Inscription = "Handle with care",
                ScribeName = "Alduressa"
            };
            data.Spells.Add("Blood Drinker VII");
            data.ActivationRequirements.Add("Activation requires Arcane Lore: 150");

            var lines = ItemAppraisalFormatter.Format(data, ClientFeatureFlags.CreateRetail());
            var joined = string.Join("\n", lines.Select(l => l.Text));

            StringAssert.Contains(joined, "Value: 12,500");
            StringAssert.Contains(joined, "Burden: 450");
            StringAssert.Contains(joined, "Steel");
            StringAssert.Contains(joined, "Workmanship");
            StringAssert.Contains(joined, "10 times");
            StringAssert.Contains(joined, "Damage: 24 - 48");
            StringAssert.Contains(joined, "Speed: Fast (25)");
            StringAssert.Contains(joined, "Crushing Blow");
            StringAssert.Contains(joined, "Attuned");
            StringAssert.Contains(joined, "Bonded");
            StringAssert.Contains(joined, "This item cannot be sold.");
            StringAssert.Contains(joined, "Item Level: 3 (500,000 / 1,000,000 XP)");
            StringAssert.Contains(joined, "Spells: Blood Drinker VII");
            StringAssert.Contains(joined, "Spellcraft: 320");
            StringAssert.Contains(joined, "Mana: 1,200 / 1,500 (1 pt / 20 sec)");
            StringAssert.Contains(joined, "Crafted by Alduressa");

            Assert.AreEqual(AppraisalTone.ModHigh, lines.First(l => l.Text.StartsWith("Damage:")).Tone);
            Assert.AreEqual(AppraisalTone.ModLow, lines.First(l => l.Text.StartsWith("Speed:")).Tone);

            // Stacked item DisplayTitle prepends count.
            var stack = new AppraisalData { Name = "Mana Stone", StackSize = 5 };
            Assert.AreEqual("5 Mana Stone", stack.DisplayTitle);
        }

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
                Categories = ItemType.MeleeWeapon | ItemType.Armor,
                MinValue = 10,
                MaxValue = 5000,
                DealsMagic = false
            };
            Assert.IsTrue(vendor.AcceptsItemForSale(ItemType.MeleeWeapon, 500, hasMagic: false));
            Assert.IsFalse(vendor.AcceptsItemForSale(ItemType.MeleeWeapon, 0, hasMagic: false));
            Assert.IsFalse(vendor.AcceptsItemForSale(ItemType.Food, 500, hasMagic: false));
            Assert.IsFalse(vendor.AcceptsItemForSale(ItemType.MeleeWeapon, 5, hasMagic: false));
            Assert.IsFalse(vendor.AcceptsItemForSale(ItemType.MeleeWeapon, 6000, hasMagic: false));
            Assert.IsFalse(vendor.AcceptsItemForSale(ItemType.MeleeWeapon, 500, hasMagic: true));

            // Unlimited vendor (-1 sentinels) accepts any positive unit value in its categories.
            var unlimited = new VendorState
            {
                Categories = ItemType.MeleeWeapon,
                MinValue = -1,
                MaxValue = -1,
                DealsMagic = true
            };
            Assert.IsTrue(unlimited.AcceptsItemForSale(ItemType.MeleeWeapon, 1000000, hasMagic: true));
            Assert.IsFalse(unlimited.AcceptsItemForSale(ItemType.MeleeWeapon, 0, hasMagic: false));
        }

        [TestMethod]
        public void RetailHud_ExamineBookVendorAndTrade_WorkEndToEnd()
        {
            if (!TryLoadRetailDats())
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
                Value = 500,
                Burden = 15,
                IsInscribable = true,
                CanEditInscription = true,
                Inscription = "Old text",
                ScribeName = "Tester"
            };
            hud.CurrentExamine = itemExam;
            hud.ShowExaminePanel = true;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);

            Assert.IsTrue(hud.FindElement(0x100005F2u).Visible);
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
            Assert.AreEqual(0x80002001u, submittedObj);
            Assert.AreEqual("Old text!", submittedText);
            Assert.IsFalse(hud.InscriptionFocused);

            // Switch to Creature/Character page.
            var charExam = new AppraisalData
            {
                ObjectId = 0x50000001u,
                Kind = AppraisalKind.Creature,
                IsCreature = true,
                IsPlayer = true,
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
            spellExam.SpellComponents.Add(new SpellComponentRequirement("Platinum Scarab", 0x06001100u, Missing: false));
            hud.CurrentExamine = spellExam;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(hud.FindElement(0x10000153u).Visible);
            Assert.AreEqual("School: War Magic", hud.FindElement(0x1000015Eu).Text);
            Assert.AreEqual("Mana: 35", hud.FindElement(0x10000160u).Text);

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

            // Edit text and turn forward past last page -> auto-saves page 0 AND requests BookAddPage.
            hud.BookEditFocused = true;
            hud.HandleChar('!');
            hud.TurnBookPage(1);
            Assert.AreEqual(0x80003001u, modBook);
            Assert.AreEqual(0, modPage);
            Assert.AreEqual("Day 1!", modText);
            Assert.AreEqual(0x80003001u, addBook);

            // Whitespace-only author-owned page sends BookDeletePage even on a 1-page book.
            hud.Book.EditText = "   ";
            hud.Book.Dirty = true;
            hud.CommitBookPageIfDirty();
            Assert.AreEqual(0x80003001u, delBook);
            Assert.AreEqual(0, delPage);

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
                UnitValue = 100,
                StockAmount = 10,
                MaxStackSize = 25
            });
            hud.Vendor.SelectedStockIndex = 0;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);

            Assert.IsTrue(hud.FindElement(0x100005FDu).Visible);
            Assert.IsTrue(hud.FindElement(0x10000062u).Visible);
            Assert.AreEqual("Health Potion", hud.FindElement(0x100000C0u).Text);
            Assert.AreEqual("125 pyreals", hud.FindElement(0x100000C1u).Text);

            // Add selected stock item to buy basket via Buy Add button (0x100000C3) and verify Buy Total (0x100000C7).
            hud.FindElement(0x100000C3u).Clicked(hud.FindElement(0x100000C3u));
            Assert.AreEqual(1, hud.Vendor.BuyBasket.Count);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            StringAssert.Contains(hud.FindElement(0x100000C7u).Text, "125 pyreals");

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
        public void RetailHud_Wave3Polish_EnvSizeHotbarMainPackIndiBookAuthorAndInscriptionColor()
        {
            if (!TryLoadRetailDats())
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

            // 4. Clicking an <INDI> lamp clears the pressed green dashed border (child 0x100000F2) on MouseUp.
            var buffsLamp = hud.FindElement(0x100000F5u);
            var pressedBorderChild = buffsLamp.FindById(0x100000F2u);
            Assert.IsNotNull(pressedBorderChild);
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
            if (!TryLoadRetailDats())
                Assert.Inconclusive("EoR DAT files not available.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.CharacterName = "+Claude";
            hud.Layout(1024, 768);
            var drawList = new UiDrawList();

            // 1. Vendor stock double-click buys immediately; Buy/Sell basket double-click removes with retail chat message; Close button 0x100000D6 is clickable through Type=8 tab container 0x100000B8.
            hud.Vendor.VendorId = 0x70005678u;
            hud.Vendor.VendorName = "Renald";
            hud.Vendor.StockItems.Add(new VendorStockItem { ObjectId = 0x8000A001u, Name = "Health Kit", UnitValue = 100, StackSize = 1, StockAmount = 5 });
            hud.Vendor.BuyBasket.Add(new VendorBasketEntry { ObjectId = 0x8000A002u, Name = "Mana Potion", UnitValue = 50, Count = 2, MaxCount = 10 });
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
            Assert.IsTrue(hud.Chat.ActiveTab.Lines.Any(e => e.Text.Contains("Removing Mana Potion from shopping list")));
            hud.Update(0.1);
            hud.HandleMouseDown(bx, by);
            hud.HandleMouseUp();
            hud.Update(0.1);
            hud.HandleMouseDown(bx, by);
            hud.HandleMouseUp();
            Assert.AreEqual(0, hud.Vendor.BuyBasket.Count);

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
            hud.HandleChar('\r');
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual("+Claude", hud.CurrentExamine.ScribeName);
            Assert.AreEqual("--+Claude", sigEl.Text);

            // Clearing the inscription clears the signature immediately too.
            hud.HandleMouseDown(inscrEl.Bounds.X + 4, inscrEl.Bounds.Y + 4);
            hud.HandleMouseUp();
            hud.HandleChar('\b');
            hud.HandleChar('\b');
            hud.HandleChar('\r');
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsNull(hud.CurrentExamine.ScribeName);
            Assert.IsFalse(sigEl.Visible);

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

            // 4. WeenieError formatting maps spell/use errors to exact retail chat messages (and silent codes to null).
            Assert.AreEqual("You don't have all the components for this spell.", CombatMessageFormatter.FormatWeenieError(WeenieError.YouDontHaveAllTheComponents));
            Assert.AreEqual("You don't have enough Mana to cast this spell.", CombatMessageFormatter.FormatWeenieError(WeenieError.YouDontHaveEnoughManaToCast));
            Assert.AreEqual("You're too busy!", CombatMessageFormatter.FormatWeenieError(WeenieError.YoureTooBusy));
            Assert.AreEqual("Out of Range!", CombatMessageFormatter.FormatWeenieError(WeenieError.MissileOutOfRange));
            Assert.IsNull(CombatMessageFormatter.FormatWeenieError(WeenieError.MagicInvalidSpellType));
            Assert.IsNull(CombatMessageFormatter.FormatWeenieError(WeenieError.None));
        }
    }
}
