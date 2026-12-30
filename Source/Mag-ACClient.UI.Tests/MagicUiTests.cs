using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader.Entity;
using ACE.Entity.Enum;

using Mag_ACClient.Assets;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class MagicUiTests
    {
        // retail: CPlayerSystem::InqPlayerCoords and gmSpellbookUI::RecvNotice_SpellAdded
        [TestMethod]
        public void CoordinatesGoByLandCellAndAFirstLearnedSpellIsSelected()
        {
            Assert.AreEqual(0.0, HudMapState.CoordOfMeters(24456f));
            Assert.AreEqual(0.0, HudMapState.CoordOfMeters(24479f));
            Assert.AreEqual(-101.9, HudMapState.CoordOfMeters(0f), 1e-9);

            var hud = new HudController(loadRetailLayouts: false);
            hud.SetSpellbookEntries(new[] { new SpellbookEntry { SpellId = 1001, Name = "Flame Bolt I", School = MagicSchool.WarMagic, Level = 1 } }, 1001u);
            Assert.AreEqual(1001u, hud.SelectedSpellbookSpellId);
        }

        [TestMethod]
        public void SpellFormulaResolver_LevelsTargetsFiltersAndDurations_MatchRetail()
        {
            // Scarab-to-level table (Lead=1 .. Platinum/Dark=7, Mana=8).
            Assert.AreEqual(1u, SpellFormulaResolver.GetSpellLevel(new SpellBase { Formula = new() { 1u, 12u, 25u, 36u, 50u } }));
            Assert.AreEqual(6u, SpellFormulaResolver.GetSpellLevel(new SpellBase { Formula = new() { 110u, 12u, 25u, 36u, 50u } }));
            Assert.AreEqual(7u, SpellFormulaResolver.GetSpellLevel(new SpellBase { Formula = new() { 192u, 12u, 25u, 36u, 50u } }));
            Assert.AreEqual(8u, SpellFormulaResolver.GetSpellLevel(new SpellBase { Formula = new() { 193u, 12u, 25u, 36u, 50u } }));

            // Retail formula target-component resolution.
            Assert.AreEqual(ItemType.Creature, SpellFormulaResolver.GetFormulaTargetType(new uint[] { 1, 12, 25, 36, 0x31 }));
            Assert.AreEqual(SpellFormulaResolver.ItemEnchantableTarget, SpellFormulaResolver.GetFormulaTargetType(new uint[] { 1, 12, 25, 36, 0x39 }));
            Assert.AreEqual(SpellFormulaResolver.PortalMagicTarget, SpellFormulaResolver.GetFormulaTargetType(new uint[] { 1, 12, 25, 36, 0x3B }));
            Assert.AreEqual(ItemType.None, SpellFormulaResolver.GetFormulaTargetType(new uint[] { 1, 12, 25, 36, 0x3A }));
            Assert.AreEqual(ItemType.None, SpellFormulaResolver.GetFormulaTargetType(new uint[] { 1, 12, 25 }));

            // Intersection filter (school AND level).
            var mask = SpellBookFilterOptions.War | SpellBookFilterOptions.Void | SpellBookFilterOptions.Level7 | SpellBookFilterOptions.Level8;
            Assert.IsTrue(SpellFormulaResolver.AcceptsFilter(mask, MagicSchool.WarMagic, 7));
            Assert.IsTrue(SpellFormulaResolver.AcceptsFilter(mask, MagicSchool.VoidMagic, 8));
            Assert.IsFalse(SpellFormulaResolver.AcceptsFilter(mask, MagicSchool.LifeMagic, 7));
            Assert.IsFalse(SpellFormulaResolver.AcceptsFilter(mask, MagicSchool.WarMagic, 6));

            // Duration formatting (m:ss, h:mm:ss, truncated to whole seconds, blank for permanent or disabled).
            Assert.AreEqual("0:00", SpellFormulaResolver.FormatEnchantmentDuration(0.9));
            Assert.AreEqual("0:45", SpellFormulaResolver.FormatEnchantmentDuration(45.9));
            Assert.AreEqual("12:05", SpellFormulaResolver.FormatEnchantmentDuration(725.0));
            Assert.AreEqual("1:05:30", SpellFormulaResolver.FormatEnchantmentDuration(3930.0));
            Assert.AreEqual(string.Empty, SpellFormulaResolver.FormatEnchantmentDuration(null));
            Assert.AreEqual(string.Empty, SpellFormulaResolver.FormatEnchantmentDuration(45.0, showDuration: false));
        }

        [TestMethod]
        public void SpellBarDragTakesTheSpellOffAtOnceAndAWieldedCasterIsSelected()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR DAT files not available.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            hud.SetSpellbookEntries(new[]
            {
                new SpellbookEntry { SpellId = 1001, Name = "Flame Bolt I", School = MagicSchool.WarMagic, Level = 1 },
                new SpellbookEntry { SpellId = 1002, Name = "Flame Bolt II", School = MagicSchool.WarMagic, Level = 2 },
                new SpellbookEntry { SpellId = 1003, Name = "Flame Bolt III", School = MagicSchool.WarMagic, Level = 3 }
            });
            var bars = new uint[8][];
            bars[0] = new uint[] { 1001, 1002, 1003 };
            hud.SetSpellBars(bars);

            hud.CurrentEndowment = new HudEndowmentInfo(0x80000100u, "Silver Wand", 1002u, "Flame Bolt II", 0x0600137Bu, new ItemIconSpec(0x06001111u), true);
            Assert.IsTrue(hud.EndowmentSelected);
            hud.CurrentEndowment = null;
            Assert.IsFalse(hud.EndowmentSelected);

            var drawList = new UiDrawList();
            hud.CurrentCombatMode = CombatMode.Magic;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var removed = 0u;
            hud.SpellRemovedFromBar = (id, _) => removed = id;
            var added = (Id: 0u, Index: -2);
            hud.SpellAddedToBar = (id, _, index) => added = (id, index);
            var slots = hud.FindElement(0x100000B6u).Children;
            var from = slots[0].Bounds;
            var to = slots[1].Bounds;

            hud.HandleMouseDown(from.X + from.Width / 2, from.Y + from.Height / 2);
            hud.HandleMouseMove(to.X + to.Width / 2, to.Y + to.Height / 2);
            Assert.AreEqual(1001u, removed);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsFalse(slots[0].FindById(UiElement.ItemSlotGhostId)?.Visible ?? false);
            // retail: SpellCastSubMenu::OnItemListDragOver marks the slot under a dragged spell
            Assert.AreEqual(UiElement.DragAcceptStateAccept, slots[1].FindById(UiElement.ItemSlotDragAcceptId)?.StateId);

            hud.HandleMouseUp();
            Assert.AreEqual((1001u, 1), added);
            Assert.AreEqual(1001u, hud.SelectedSpellBarSpellId);

            // An empty slot takes a drop, the strip after the last whole slot does not.
            var list = hud.FindElement(0x100000B6u).Bounds;
            Assert.IsTrue(slots[slots.Count - 1].Bounds.Right < list.Right - 1, "The stock list is not a whole number of slots wide.");
            foreach (var (x, takes) in new[] { (slots[5].Bounds.X + 1, true), (list.Right - 1, false) })
            {
                hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
                added = default;
                hud.HandleMouseDown(from.X + from.Width / 2, from.Y + from.Height / 2);
                hud.HandleMouseMove(x, from.Y + from.Height / 2);
                hud.HandleMouseUp();
                Assert.AreEqual(takes, added.Id != 0);
                hud.SetSpellBars(bars);
            }
        }

        [TestMethod]
        public void RetailHud_SpellbookSpellbarIndicatorsAndEffects_WorkEndToEnd()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR DAT files not available.");

            var hud = new HudController(loadRetailLayouts: true);
            Assert.IsTrue(hud.RetailLayoutsLoaded);
            hud.Layout(1280, 720);

            var spells = new[]
            {
                new SpellbookEntry { SpellId = 1001, Name = "Flame Bolt VII", Description = "Hurls fire.", School = MagicSchool.WarMagic, Level = 7, IconId = 0x0600137Au, ManaCost = 35, DisplayOrder = 10 },
                new SpellbookEntry { SpellId = 1002, Name = "Strength Self VIII", Description = "Increases strength.", School = MagicSchool.CreatureEnchantment, Level = 8, IconId = 0x0600137Bu, ManaCost = 70, DisplayOrder = 20, Bitfield = SpellFormulaResolver.SpellFlagBeneficial | SpellFormulaResolver.SpellFlagSelfTargeted },
                new SpellbookEntry { SpellId = 1003, Name = "Corrosion VIII", Description = "Erodes armor.", School = MagicSchool.VoidMagic, Level = 8, IconId = 0x0600137Cu, ManaCost = 45, DisplayOrder = 30 }
            };
            hud.SetSpellbookEntries(spells);

            var bars = new uint[8][];
            for (var i = 0; i < 8; i++)
                bars[i] = Array.Empty<uint>();
            bars[0] = new uint[] { 1001, 1002 };
            bars[7] = new uint[] { 1003 };
            hud.SetSpellBars(bars);

            var drawList = new UiDrawList();
            hud.CurrentCombatMode = CombatMode.Magic;
            Assert.AreEqual(0u, hud.SelectedSpellBarSpellId);
            hud.StepSpellBarSelection(1);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);

            // Magic mode shows <COMB> -> 0x10000061 (SpellcastingPanel) and hides CombatWindow (0x1000005C).
            Assert.IsTrue(hud.FindElement(0x100006B5u).Visible);
            Assert.IsTrue(hud.FindElement(0x10000061u).Visible);
            Assert.IsFalse(hud.FindElement(0x1000005Cu).Visible);
            Assert.AreEqual(1001u, hud.SelectedSpellBarSpellId);
            Assert.AreEqual("Flame Bolt VII", hud.FindElement(0x1000048Bu).Text);
            Assert.AreEqual(UiElement.StateNormal, hud.FindElement(0x100000B2u).StateId);

            // Step selection & cast button invoke SpellCastRequested.
            uint castSpell = 0;
            hud.SpellCastRequested = id => castSpell = id;
            hud.StepSpellBarSelection(1);
            Assert.AreEqual(1002u, hud.SelectedSpellBarSpellId);
            hud.CastSelectedSpell();
            Assert.AreEqual(1002u, castSpell);

            // Step tab wraps 0 -> 7 (0x100005C2 / 0x100005C3), where nothing is selected yet.
            hud.StepSpellBarTab(-1);
            Assert.AreEqual(7, hud.ActiveSpellBarIndex);
            Assert.AreEqual(0u, hud.SelectedSpellBarSpellId);
            hud.StepSpellBarSelection(1);
            Assert.AreEqual(1003u, hud.SelectedSpellBarSpellId);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(hud.FindElement(0x100005C3u).Visible);
            Assert.IsFalse(hud.FindElement(0x100000AAu).Visible);

            // Endowment icon (0x100000B1) shows when CurrentEndowment is set.
            var endowEl = hud.FindElement(0x100000B1u);
            Assert.IsNotNull(endowEl);
            Assert.IsFalse(endowEl.Visible);
            hud.CurrentEndowment = new HudEndowmentInfo(0x80000100u, "Silver Wand", 1002u, "Strength Self VIII", 0x0600137Bu, new ItemIconSpec(0x06001111u), true);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(endowEl.Visible);

            // Spellbook filter buttons toggle SpellbookFilterMask and fire SpellbookFilterChanged.
            SpellBookFilterOptions? emittedMask = null;
            hud.SpellbookFilterChanged = m => emittedMask = m;
            var voidBtn = hud.FindElement(0x100005C0u);
            Assert.IsNotNull(voidBtn);
            voidBtn.Clicked(voidBtn);
            Assert.IsTrue(emittedMask.HasValue);
            Assert.AreEqual(SpellBookFilterOptions.None, emittedMask.Value & SpellBookFilterOptions.Void);

            // Local spell delete confirmation routes to SpellRemoveRequested, NOT server ConfirmationResponded.
            uint removedSpell = 0;
            bool serverConfirmCalled = false;
            hud.SpellRemoveRequested = id => removedSpell = id;
            hud.ConfirmationResponded = (_, _, _) => serverConfirmCalled = true;
            hud.SelectedSpellbookSpellId = 1001u;
            var delBtn = hud.FindElement(0x100002A5u);
            Assert.IsNotNull(delBtn);
            delBtn.Clicked(delBtn);
            Assert.IsTrue(hud.HasActiveConfirmation);
            hud.RespondToConfirmation(true);
            Assert.AreEqual(1001u, removedSpell);
            Assert.IsFalse(serverConfirmCalled);

            // All 6 <INDI> lamps update to exact retail states and open EffectsPanels (0x10000184 / 0x10000185).
            hud.SecondsSinceLastServerPacket = 1.0;
            hud.BurdenPercent = 150;
            hud.SetActiveEnchantments(new[]
            {
                new HudEnchantmentEntry { SpellId = 1002, Name = "Strength Self VIII", Description = "Increases strength.", IconId = 0x0600137Bu, RemainingSeconds = 120.0, IsBeneficial = true },
                new HudEnchantmentEntry { SpellId = 1003, Name = "Corrosion VIII", Description = "Erodes armor.", IconId = 0x0600137Cu, RemainingSeconds = 45.0, IsBeneficial = false }
            });
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);

            Assert.AreEqual(0x11u, hud.FindElement(0x100000F8u).StateId, "Link <= 5s -> Good (0x11)");
            Assert.AreEqual(UiElement.StateNormal, hud.FindElement(0x100000F5u).StateId, "Buffs lamp active");
            Assert.AreEqual(UiElement.StateNormal, hud.FindElement(0x100000F6u).StateId, "Debuffs lamp active");
            Assert.AreEqual(0x0Fu, hud.FindElement(0x100000F7u).StateId, "Burden 100..199% -> Over (0x0F)");
            Assert.AreEqual(UiElement.StateDisabled, hud.FindElement(0x100000F3u).StateId, "MiniGame inactive -> 0x0D");

            // Clicking Buffs lamp opens 0x10000184 and shows SELECT A SPELL in 0x10000126.
            var buffsLamp = hud.FindElement(0x100000F5u);
            buffsLamp.Clicked(buffsLamp);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(hud.ShowPanelsDock);
            Assert.AreEqual(HudPanelTab.Buffs, hud.ActiveTab);
            var buffsPanel = hud.FindElement(0x10000184u);
            Assert.IsTrue(buffsPanel.Visible);
            Assert.AreEqual("SELECT A SPELL", buffsPanel.FindById(0x10000126u).Text);

            // The rows are the dat's effect row template: icon, name and time left.
            void Click(UiElement el)
            {
                var x = el.Bounds.X + el.Bounds.Width / 2;
                var y = el.Bounds.Y + el.Bounds.Height / 2;
                hud.HandleMouseMove(x, y);
                hud.HandleMouseDown(x, y);
                hud.HandleMouseUp();
                hud.Layout(1280, 720);
                hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            }
            hud.Layout(1280, 720);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var effects = buffsPanel.FindById(0x10000123u);
            Assert.AreEqual(1, effects.Children.Count);
            var effectRow = effects.Children[0];
            Assert.AreEqual("Strength Self VIII", effectRow.FindById(0x1000012Au).Text);
            Assert.AreEqual("2:00", effectRow.FindById(0x1000012Bu).Text);
            Click(effectRow);
            var info = buffsPanel.FindById(0x10000126u);
            Assert.AreEqual("Strength Self VIII\n\nIncreases strength.", info.Text);
            Assert.AreEqual(UiElement.StateSelected, effectRow.StateId);
            Click(effectRow);
            Assert.AreEqual("SELECT A SPELL", info.Text);
            Assert.AreSame(info.TextScroll, buffsPanel.FindById(0x10000127u).ScrollbarTarget, "The info text's scrollbar is the sibling the dat names.");

            // The scrollbar lies over the rows and still takes its own clicks.
            var many = new List<HudEnchantmentEntry>();
            for (var i = 0; i < 20; i++)
                many.Add(new HudEnchantmentEntry { SpellId = (uint)(2000 + i), Name = $"Buff {i:D2}", IconId = 0x0600137Bu, RemainingSeconds = 60.0, IsBeneficial = true });
            hud.SetActiveEnchantments(many);
            hud.Layout(1280, 720);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Click(buffsPanel.FindById(0x10000124u).FindById(0x10000071u));
            Assert.IsTrue(effects.Children[0].AuthoredY < 0, "The down arrow scrolls the list.");

            // A greyed lamp sends nothing.
            hud.SetActiveEnchantments(Array.Empty<HudEnchantmentEntry>());
            hud.ShowPanelsDock = false;
            hud.Layout(1280, 720);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Click(buffsLamp);
            Assert.IsFalse(hud.ShowPanelsDock);
        }

        [TestMethod]
        public void SpellPanelListsUseTheDatRowsAndTakeTheirClicks()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true) { ShowPanelsDock = true };
            var drawList = new UiDrawList();
            void Sync()
            {
                hud.Layout(1280, 720);
                hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            }
            void Click(UiElement el)
            {
                var x = el.Bounds.X + el.Bounds.Width / 2;
                var y = el.Bounds.Y + el.Bounds.Height / 2;
                hud.HandleMouseMove(x, y);
                hud.HandleMouseDown(x, y);
                hud.HandleMouseUp();
                Sync();
            }

            hud.SelectTab(HudPanelTab.Spellbook);
            hud.SetSpellbookEntries(new[]
            {
                new SpellbookEntry { SpellId = 1001, Name = "Flame Bolt I", School = MagicSchool.WarMagic, Level = 1 },
                new SpellbookEntry { SpellId = 2002, Name = "Strength Self IV", School = MagicSchool.CreatureEnchantment, Level = 4 }
            });
            Sync();

            var book = hud.FindElement(0x10000295u);
            Assert.AreEqual(2, book.Children.Count);
            Assert.AreEqual("Strength Self IV", book.Children[1].FindById(0x10000344u).Text);
            Click(book.Children[1]);
            Assert.AreEqual(2002u, hud.SelectedSpellbookSpellId);
            Assert.IsFalse(book.Children[0].FindById(0x10000342u).Visible);
            Assert.IsTrue(book.Children[1].FindById(0x10000342u).Visible);

            // The level boxes are as wide as the dat makes them, and Delete still gets its own press.
            Click(hud.FindElement(0x100002A5u));
            Assert.IsTrue(hud.HasActiveConfirmation);
            hud.RespondToConfirmation(false);

            hud.TogglePanelSubPage(HudPanelTab.Spellbook, HudController.SpellComponentsPageId);
            hud.SetSpellComponents(new[]
            {
                new SpellComponentEntry { WeenieClassId = 784, Name = "Lead Scarab", Category = 0, OwnedCount = 12, DesiredCount = 25, SampleObjectId = 0x80000111u },
                new SpellComponentEntry { WeenieClassId = 20631, Name = "Prismatic Taper", Category = 5, OwnedCount = 3 }
            });
            Sync();

            var components = hud.FindElement(0x10000464u);
            Assert.AreEqual(4, components.Children.Count);
            Assert.AreEqual("SCARABS", components.Children[0].Text);
            Assert.AreEqual("TAPERS", components.Children[2].Text);
            var row = components.Children[1];
            Assert.AreEqual("12", row.FindById(0x1000046Au).Text);
            Assert.AreEqual("25", row.FindById(0x1000046Bu).Text);

            var picked = new List<uint>();
            hud.ComponentRowClicked = id => picked.Add(id);
            Click(row.FindById(0x10000469u));
            Click(components.Children[0]);
            CollectionAssert.AreEqual(new[] { 0x80000111u, 0u }, picked);

            uint desired = 0;
            hud.DesiredComponentLevelChanged = (_, d) => desired = d;
            Click(row.FindById(0x1000046Bu));
            Assert.IsTrue(hud.ComponentKeepFocused);
            hud.HandleChar('7');
            Sync();
            Assert.AreEqual("7", row.FindById(0x1000046Bu).Text);
            hud.HandleChatKey(ChatEditKey.Enter);
            Sync();
            Assert.AreEqual(7u, desired);
            Assert.AreEqual("7", row.FindById(0x1000046Bu).Text);

            // A keep box gives up the keyboard when its component is used up.
            Click(row.FindById(0x1000046Bu));
            hud.SetSpellComponents(new[] { new SpellComponentEntry { WeenieClassId = 20631, Name = "Prismatic Taper", Category = 5, OwnedCount = 3 } });
            Sync();
            Assert.IsFalse(hud.ComponentKeepFocused);

            // A newly learned spell is scrolled to, and the rows scrolled out take no click.
            hud.TogglePanelSubPage(HudPanelTab.Spellbook, HudController.SpellbookPageContentId);
            Sync();
            var many = new List<SpellbookEntry>();
            for (var i = 0; i < 20; i++)
                many.Add(new SpellbookEntry { SpellId = (uint)(3000 + i), Name = $"Spell {i}", School = MagicSchool.WarMagic, Level = 1 });
            hud.SetSpellbookEntries(many, 3019u);
            Sync();
            Assert.IsTrue(book.Children[19].Visible);
            Assert.IsFalse(book.Children[0].Visible);
            var shown = book.Children.FindIndex(r => r.Visible && r.Bounds.Y >= book.Bounds.Y);
            Click(book.Children[shown]);
            Assert.AreEqual((uint)(3000 + shown), hud.SelectedSpellbookSpellId);
        }

        [TestMethod]
        public void SpellbookAutoSelectsNewlyLearnedSpellAndComponentKeepBoxRejectsBeyond5000()
        {
            var hud = new HudController(loadRetailLayouts: false);
            hud.SetSpellbookEntries(new[]
            {
                new SpellbookEntry { SpellId = 1001, Name = "Flame Bolt I", School = MagicSchool.WarMagic, Level = 1 }
            });
            Assert.AreEqual(0u, hud.SelectedSpellbookSpellId, "Initial spellbook load should not force selection");

            hud.SetSpellbookEntries(new[]
            {
                new SpellbookEntry { SpellId = 1001, Name = "Flame Bolt I", School = MagicSchool.WarMagic, Level = 1 },
                new SpellbookEntry { SpellId = 2002, Name = "Strength Self IV", School = MagicSchool.CreatureEnchantment, Level = 4 }
            }, 2002u);
            Assert.AreEqual(2002u, hud.SelectedSpellbookSpellId, "Newly learned spell should auto-select");

            hud.SetSpellComponents(new[]
            {
                new SpellComponentEntry { WeenieClassId = 784, Name = "Lead Scarab", Category = 0, OwnedCount = 12, DesiredCount = 25 }
            });
            uint changedWcid = 0;
            uint changedDesired = 0;
            hud.DesiredComponentLevelChanged = (w, d) =>
            {
                changedWcid = w;
                changedDesired = d;
            };

            hud.FocusComponentKeepEntry(784, 25);
            Assert.IsTrue(hud.ComponentKeepFocused);
            foreach (var c in "9999")
                hud.HandleChar(c);
            hud.HandleChatKey(ChatEditKey.Enter);
            Assert.IsFalse(hud.ComponentKeepFocused);
            Assert.AreEqual(0u, changedWcid);

            hud.FocusComponentKeepEntry(784, 25);
            foreach (var c in "5000")
                hud.HandleChar(c);
            hud.HandleChatKey(ChatEditKey.Enter);
            Assert.AreEqual(784u, changedWcid);
            Assert.AreEqual(5000u, changedDesired);

            // Escape only leaves the field, which takes the number too.
            hud.FocusComponentKeepEntry(784, 25);
            foreach (var c in "40")
                hud.HandleChar(c);
            hud.HandleChatKey(ChatEditKey.Escape);
            Assert.IsFalse(hud.ComponentKeepFocused);
            Assert.AreEqual(40u, changedDesired);
        }
    }
}
