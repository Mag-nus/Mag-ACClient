using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.Entity.Enum;

using Mag_ACClient.UI;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class Slice3BCombatUiTests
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

            // Classic hold-to-charge: fills 0x10000050 (keeps <PBAR> hidden) and fires when reaching DesiredAttackPower (0.5).
            AttackHeight? firedHeight = null;
            float firedPower = -1f;
            hud.AttackRequested = (h, p) =>
            {
                firedHeight = h;
                firedPower = p;
            };
            hud.DesiredAttackPower = 0.5f;
            hud.BeginAttackCharge(AttackHeight.High);
            hud.Update(0.25);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsFalse(hud.FindElement(0x10000613u).Visible, "Plain Combat mode must keep floaty <PBAR> hidden.");
            Assert.AreEqual(0.25f, hud.FindElement(0x10000050u).FillFraction, 0.02f);
            Assert.IsNull(firedHeight);

            hud.Update(0.30);
            Assert.AreEqual(AttackHeight.High, firedHeight);
            Assert.AreEqual(0.5f, firedPower, 0.01f);
            hud.ReleaseAttackCharge();

            // AdvancedCombatUi hides <COMB> and shows <PBAR> on charge, firing actual charged level on release.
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

            // 7-notch power step.
            hud.AdvancedCombatUi = false;
            hud.DesiredAttackPower = 0.5f;
            hud.StepDesiredAttackPower(1);
            Assert.AreEqual(0.5f + 1f / 6f, hud.DesiredAttackPower, 1e-3f);

            // Vitae lamp (<INDI> 0x100000F4) updates state & Vitae panel text.
            var vitaeLamp = hud.FindElement(0x100000F4u);
            Assert.IsNotNull(vitaeLamp);
            hud.UpdateVitae(1.0f, 0, 50, 0);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(UiElement.StateDisabled, vitaeLamp.StateId);

            hud.UpdateVitae(0.90f, 50, 50, 0);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(UiElement.StateNormal, vitaeLamp.StateId);
            Assert.AreEqual(10, hud.VitaePenaltyPercent);
        }
    }
}
