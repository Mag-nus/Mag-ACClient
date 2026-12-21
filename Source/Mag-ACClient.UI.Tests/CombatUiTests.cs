using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.Entity.Enum;

using Mag_ACClient.Assets;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class CombatUiTests
    {
        private static bool TryLoadRetailDats()
        {
            if (DatManager.LanguageDat != null)
                return true;

            var candidates = new[]
            {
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
            StringAssert.Contains(penText, "5%");
        }

        [TestMethod]
        public void RetailHud_CombatBarPowerBarStanceIconsAndVitae_WorkEndToEnd()
        {
            if (!TryLoadRetailDats())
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

            // Classic hold-to-charge: keeps charging past DesiredAttackPower (overcharge) while held,
            // fires at held power + queues slider repeat follow-up on release, and finishes filling on early release.
            AttackHeight? firedHeight = null;
            float firedPower = -1f;
            AttackHeight? repeatFollowUpHeight = null;
            float repeatFollowUpPower = -1f;
            hud.AttackRequested = (h, p) =>
            {
                firedHeight = h;
                firedPower = p;
            };
            hud.RepeatPowerFollowUpRequested = (h, p) =>
            {
                repeatFollowUpHeight = h;
                repeatFollowUpPower = p;
            };
            hud.DesiredAttackPower = 0.5f;
            hud.BeginAttackCharge(AttackHeight.High);
            hud.Update(0.25);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsFalse(hud.FindElement(0x10000613u).Visible, "Plain Combat mode must keep floaty <PBAR> hidden.");
            Assert.AreEqual(0.25f, hud.FindElement(0x10000050u).FillFraction, 0.02f);
            Assert.IsNull(firedHeight);

            // Holding past 0.5 overcharges to 0.75 without prematurely auto-firing.
            hud.Update(0.50);
            Assert.IsNull(firedHeight, "Holding attack in Classic mode must continue overcharging past DesiredAttackPower.");
            hud.ReleaseAttackCharge();
            Assert.AreEqual(AttackHeight.High, firedHeight);
            Assert.AreEqual(0.75f, firedPower, 0.02f);
            Assert.AreEqual(AttackHeight.High, repeatFollowUpHeight);
            Assert.AreEqual(0.5f, repeatFollowUpPower, 0.01f);

            // Early release in Classic mode finishes filling to DesiredAttackPower before firing.
            firedHeight = null;
            firedPower = -1f;
            hud.BeginAttackCharge(AttackHeight.Medium);
            hud.Update(0.15);
            hud.ReleaseAttackCharge();
            Assert.IsNull(firedHeight, "Early release in Classic mode must finish filling to DesiredAttackPower first.");
            hud.Update(0.40);
            Assert.AreEqual(AttackHeight.Medium, firedHeight);
            Assert.AreEqual(0.5f, firedPower, 0.01f);

            // AdvancedCombatUi hides <COMB> and shows <PBAR> on charge, firing actual charged level on release and holding <PBAR> until CancelAttackCharge.
            firedHeight = null;
            firedPower = -1f;
            hud.AdvancedCombatUi = true;
            hud.IsDualWieldStance = true; // 0.8s full charge
            hud.BeginAttackCharge(AttackHeight.Low);
            hud.Update(0.4); // 50% of 0.8s
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsFalse(hud.FindElement(0x100006B5u).Visible);
            Assert.IsTrue(hud.FindElement(0x10000613u).Visible);
            Assert.AreEqual(0.5f, hud.FindElement(0x10000034u).FillFraction, 0.02f);
            hud.ReleaseAttackCharge();
            Assert.AreEqual(AttackHeight.Low, firedHeight);
            Assert.AreEqual(0.5f, firedPower, 0.02f);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(hud.FindElement(0x10000613u).Visible, "Advanced Combat <PBAR> stays visible until AttackDone.");
            hud.CancelAttackCharge();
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
            if (!TryLoadRetailDats())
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
            hud.StepSpellBarSelection(1);
            Assert.AreEqual(2u, hud.SelectedSpellBarSpellId);
            hud.SelectSpellBarTab(1);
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
            hud.IsSelectedSpellTargetCompatible = true;
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(UiElement.StateNormal, castBtn.StateId);
            Assert.AreEqual("CAST Heal Self I on Drudge", castBtn.TooltipText);

            // Endowment caption shows "ItemName (SpellName)".
            hud.CurrentEndowment = new HudEndowmentInfo(0x80001234u, "Silver Wand", 1, "Flame Bolt I", 0x06001000u, new ItemIconSpec(0x06001000u), ItemType.Creature, false);
            hud.SelectFirstSpellBarSelection();
            Assert.IsTrue(hud.EndowmentSelected);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var captionEl = hud.FindElement(0x1000048Bu);
            Assert.IsNotNull(captionEl);
            Assert.AreEqual("Silver Wand (Flame Bolt I)", captionEl.Text);
        }
    }
}
