using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;

using Mag_ACClient.Assets;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class CombatUiTests
    {
        [TestMethod]
        public void CombatMessageFormatter_MatchesRetailVerbsPrefixesDamageWordsBodyPartsAndVitae()
        {
            // Attacker: 2 spaces after Critical hit!, Recklessness!, singular point, slashing damage.
            var atk = CombatMessageFormatter.FormatAttackerNotification(
                "Drudge Skulker",
                DamageType.Slash,
                0.60,
                1,
                criticalHit: true,
                AttackConditions.Overpower | AttackConditions.Recklessness);
            Assert.AreEqual("Critical hit!  Overpower! Recklessness! You mangle Drudge Skulker for 1 point of slashing damage!", atk);

            // Defender: 1 space after Critical hit!, Reckless!, body part formatting, CritProt suffix.
            var def = CombatMessageFormatter.FormatDefenderNotification(
                "Olthoi Soldier",
                DamageType.Acid,
                0.20,
                42,
                3u,
                criticalHit: true,
                AttackConditions.Recklessness | AttackConditions.CriticalProtectionAugmentation);
            Assert.AreEqual("Critical hit! Reckless! Olthoi Soldier sears your upper arm for 42 points of acid damage! Your Critical Protection augmentation allows you to avoid a critical hit!", def);

            // Combined damage type mask uses fallback "hit" verb and joined damage word.
            var combo = CombatMessageFormatter.FormatAttackerNotification(
                "Golem",
                DamageType.Fire | DamageType.Cold,
                0.35,
                15,
                criticalHit: false,
                AttackConditions.None);
            Assert.AreEqual("You hit Golem for 15 points of cold/fire damage!", combo);

            Assert.AreEqual("Drudge evaded your attack.", CombatMessageFormatter.FormatEvasionAttacker("Drudge"));
            Assert.AreEqual("You evaded Drudge!", CombatMessageFormatter.FormatEvasionDefender("Drudge"));

            // Vitae formula: full vs 5% penalty.
            var (fullPct, fullNeed, fullText) = CombatMessageFormatter.FormatVitaePanel(1.0f, 0, 50, 0);
            Assert.AreEqual(0, fullPct);
            Assert.AreEqual(0L, fullNeed);
            StringAssert.Contains(fullText, "full strength");

            var (penPct, penNeed, penText) = CombatMessageFormatter.FormatVitaePanel(0.95f, 50, 50, 100);
            Assert.AreEqual(5, penPct);
            Assert.IsTrue(penNeed > 0);
            StringAssert.Contains(penText, "reduced by 5%. A reduction of less than 15% will not hinder you much, but beware losing much more than that.");
            StringAssert.Contains(penText, "life force.\n\nThis means");
        }

        [TestMethod]
        public void RetailHud_CombatBarPowerBarStanceIconsAndVitae_WorkEndToEnd()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR DAT files not available.");

            var hud = new HudController(loadRetailLayouts: true);
            Assert.IsTrue(hud.RetailLayoutsLoaded);
            hud.Layout(1280, 720);

            var drawList = new UiDrawList();
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);

            // Peace mode: peace icon visible, melee/missile/magic icons hidden, <COMB> hidden.
            Assert.IsTrue(hud.FindElement(0x10000192u).Visible);
            Assert.IsFalse(hud.FindElement(0x10000193u).Visible);
            Assert.IsFalse(hud.FindElement(0x100006B5u).Visible);

            // Melee mode: melee icon visible, <COMB> and 0x1000005C visible, Recklessness hidden until trained.
            hud.CurrentCombatMode = CombatMode.Melee;
            hud.RecklessnessTrained = false;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsFalse(hud.FindElement(0x10000192u).Visible);
            Assert.IsTrue(hud.FindElement(0x10000193u).Visible);
            Assert.IsTrue(hud.FindElement(0x100006B5u).Visible);
            Assert.IsTrue(hud.FindElement(0x1000005Cu).Visible);
            Assert.IsFalse(hud.FindElement(0x100005EFu).Visible);

            hud.RecklessnessTrained = true;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(hud.FindElement(0x100005EFu).Visible);

            // The buttons say when they go down and come up, but not when the mouse has left them by then.
            var button = hud.FindElement(0x10000057u);
            AttackHeight? held = null;
            hud.AttackButtonChanged = (height, pressed) => held = pressed ? height : null;
            hud.HandleMouseDown(button.Bounds.X + 2, button.Bounds.Y + 2);
            Assert.AreEqual(AttackHeight.High, held);
            hud.HandleMouseMove(1, 1);
            hud.HandleMouseUp();
            Assert.AreEqual(AttackHeight.High, held);
            hud.HandleMouseDown(button.Bounds.X + 2, button.Bounds.Y + 2);
            hud.HandleMouseUp();
            Assert.IsNull(held);

            // A window in front of the button takes the press.
            var cover = new UiElement { AuthoredWidth = 2000, AuthoredHeight = 2000, ZLevel = -1000 };
            hud.RootElement.AddChild(cover);
            cover.Layout(new UiRect(0, 0, 2000, 2000), 2000, 2000);
            hud.HandleMouseDown(button.Bounds.X + 2, button.Bounds.Y + 2);
            Assert.IsNull(held);
            hud.HandleMouseUp();
            cover.Visible = false;

            // The classic bar fills the combat panel, and the advanced one floats.
            hud.SetAttackPowerBar(HudPowerBarMode.Combat, 0.25f);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsFalse(hud.FindElement(0x10000613u).Visible, "Plain Combat mode must keep floaty <PBAR> hidden.");
            // The classic bar lies inside the slider, and is drawn to its own level and not to the slider's.
            var meter = hud.FindElement(0x10000050u);
            drawList.Clear();
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var fill = drawList.Quads.Where(q => q.TextureId == 0x06001200u).ToList();
            Assert.AreNotEqual(0, fill.Count);
            Assert.IsTrue(fill.All(q => Math.Abs(q.Clip.Width - meter.Bounds.Width * 0.25f) <= 2f), "The bar must be drawn to a quarter of its width.");

            hud.AdvancedCombatUi = true;
            hud.SetAttackPowerBar(HudPowerBarMode.AdvancedCombat, 0.5f);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsFalse(hud.FindElement(0x100006B5u).Visible);
            Assert.IsTrue(hud.FindElement(0x10000613u).Visible);
            Assert.AreEqual(0.5f, hud.FindElement(0x10000034u).FillFraction, 0.02f);

            // A jump has the bar until it is over.
            hud.SetJumpPowerBar(true, 0.75f);
            hud.SetAttackPowerBar(HudPowerBarMode.AdvancedCombat, 0.5f);
            Assert.AreEqual(HudPowerBarMode.Jump, hud.ActivePowerBarMode);
            hud.SetJumpPowerBar(false, 0f);
            hud.SetAttackPowerBar(HudPowerBarMode.None, 0f);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsFalse(hud.FindElement(0x10000613u).Visible);

            // The records coming from the server have the floaty bar, with their count.
            hud.SetDownloadPowerBar(25, 125);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(hud.FindElement(0x10000613u).Visible);
            Assert.AreEqual(0.2f, hud.FindElement(0x10000034u).FillFraction, 0.02f);
            Assert.AreEqual("Download: 25 / 125", hud.FindElement(0x10000035u).Text);
            // Stretched with the screen, the bar stops at the dat's largest width.
            hud.Layout(1280, 720);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(810, hud.FindElement(0x10000613u).Bounds.Width);
            hud.SetDownloadPowerBar(0, 0);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsFalse(hud.FindElement(0x10000613u).Visible);

            // 7-notch power step snaps to 1/6 notches and is ignored in Peace mode.
            hud.AdvancedCombatUi = false;
            hud.DesiredAttackPower = 0.52f;
            hud.StepDesiredAttackPower(1);
            Assert.AreEqual(0.5f + 1f / 6f, hud.DesiredAttackPower, 1e-3f);
            hud.CurrentCombatMode = CombatMode.NonCombat;
            var beforePeace = hud.DesiredAttackPower;
            hud.StepDesiredAttackPower(1);
            Assert.AreEqual(beforePeace, hud.DesiredAttackPower, 1e-4f);

            // Indicators Logout button (0x100000FA = 268435706) opens retail logout confirmation before firing LeaveWorldRequested.
            var logoutFired = false;
            hud.LeaveWorldRequested = () => logoutFired = true;
            var logoutBtn = hud.FindElement(0x100000FAu);
            Assert.IsNotNull(logoutBtn);
            logoutBtn.Clicked?.Invoke(logoutBtn);
            Assert.IsFalse(logoutFired, "Logout must wait for confirmation.");
            Assert.IsTrue(hud.HasActiveConfirmation);
            hud.RespondToConfirmation(accepted: true);
            Assert.IsTrue(logoutFired);

            // Vitae lamp (<INDI> 0x100000F4) updates state, Vitae panel text, and auto-opens Vitae tab on worsening.
            var vitaeLamp = hud.FindElement(0x100000F4u);
            Assert.IsNotNull(vitaeLamp);
            hud.ShowPanelsDock = false;
            hud.UpdateVitae(1.0f, 0, 50, 0);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(UiElement.StateDisabled, vitaeLamp.StateId);
            Assert.IsFalse(hud.ShowPanelsDock);

            hud.UpdateVitae(0.90f, 50, 50, 0);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(UiElement.StateNormal, vitaeLamp.StateId);
            Assert.AreEqual(10, hud.VitaePenaltyPercent);
            Assert.IsTrue(hud.ShowPanelsDock && hud.ActiveTab == HudPanelTab.Vitae, "Worsening Vitae must auto-open the Vitae panel.");
        }

        [TestMethod]
        public void Spellbar_PerTabSelectionEndowmentCaptionAndCastButtonCompat_MatchRetail()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR DAT files not available.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            hud.CurrentCombatMode = CombatMode.Magic;
            hud.SetSpellbookEntries(new[]
            {
                new SpellbookEntry { SpellId = 1, Name = "Flame Bolt I", School = MagicSchool.WarMagic, Level = 1, ManaCost = 10 },
                new SpellbookEntry { SpellId = 2, Name = "Heal Self I", School = MagicSchool.LifeMagic, Level = 1, ManaCost = 10 },
                new SpellbookEntry { SpellId = 3, Name = "Strength Other I", School = MagicSchool.CreatureEnchantment, Level = 1, ManaCost = 15 }
            });
            hud.SetSpellBars(new[] { new uint[] { 1, 2 }, new uint[] { 3 } });

            // Select slot 2 on tab 0, switch to tab 1, switch back to tab 0 -> tab 0 remembers spell 2.
            hud.SelectSpellBarTab(0);
            Assert.AreEqual(0u, hud.SelectedSpellBarSpellId);
            hud.StepSpellBarSelection(1);
            Assert.AreEqual(1u, hud.SelectedSpellBarSpellId);
            hud.StepSpellBarSelection(1);
            Assert.AreEqual(2u, hud.SelectedSpellBarSpellId);
            hud.SelectSpellBarTab(1);
            Assert.AreEqual(0u, hud.SelectedSpellBarSpellId);
            hud.StepSpellBarSelection(1);
            Assert.AreEqual(3u, hud.SelectedSpellBarSpellId);
            hud.SelectSpellBarTab(0);
            Assert.AreEqual(2u, hud.SelectedSpellBarSpellId);

            // Targeted spell disables Cast button when target missing or incompatible, enables with target name when valid.
            var drawList = new UiDrawList();
            hud.SelectedSpellRequiresTarget = true;
            hud.IsSelectedSpellTargetCompatible = false;
            hud.TargetName = string.Empty;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var castBtn = hud.FindElement(0x100000B2u);
            Assert.IsNotNull(castBtn);
            Assert.AreEqual(UiElement.StateDisabled, castBtn.StateId);
            StringAssert.Contains(castBtn.TooltipText, "select a target");

            hud.TargetName = "Drudge";
            hud.TargetAppropriateName = "Drudge";
            hud.IsSelectedSpellTargetCompatible = true;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(UiElement.StateNormal, castBtn.StateId);
            Assert.AreEqual("CAST Heal Self I on Drudge", castBtn.TooltipText);

            // Endowment caption shows "ItemName (SpellName)".
            hud.CurrentEndowment = new HudEndowmentInfo(0x80001234u, "Silver Wand", 1, "Flame Bolt I", 0x06001000u, new ItemIconSpec(0x06001000u), false);
            hud.SelectFirstSpellBarSelection();
            Assert.IsTrue(hud.EndowmentSelected);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var captionEl = hud.FindElement(0x1000048Bu);
            Assert.IsNotNull(captionEl);
            Assert.AreEqual("Silver Wand (Flame Bolt I)", captionEl.Text);
        }
    }
}
