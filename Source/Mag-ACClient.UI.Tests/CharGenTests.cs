using System;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class CharGenTests
    {
        private static CharGenModel CreateSyntheticModel(uint attrCredits = 330, uint skillCredits = 52)
        {
            var cg = new CharGen();
            cg.StarterAreas.Add(new StarterArea { Name = "Holtburg" });
            cg.StarterAreas.Add(new StarterArea { Name = "Shoushi" });

            var hg = new HeritageGroupCG
            {
                Name = "Aluvian",
                SetupID = 0x02000001u,
                AttributeCredits = attrCredits,
                SkillCredits = skillCredits
            };
            hg.PrimaryStartAreas.Add(0);
            hg.SecondaryStartAreas.Add(1);
            hg.Skills.Add(new SkillCG { SkillNum = 6, NormalCost = 0, PrimaryCost = 6 }); // Free trained Sword/Melee
            hg.Templates.Add(new TemplateCG { Name = "Custom" });
            hg.Templates.Add(new TemplateCG
            {
                Name = "Bow Hunter",
                Strength = 40,
                Endurance = 40,
                Coordination = 100,
                Quickness = 80,
                Focus = 40,
                Self = 30,
                NormalSkillsList = { 6, 33 },
                PrimarySkillsList = { 33 }
            });
            var male = new SexCG { Name = "Male", SetupID = 0x02000001u };
            male.HairStyleList.Add(new HairStyleCG());
            male.HairColorList.Add(0x0F000001u);
            male.EyeStripList.Add(new EyeStripCG());
            male.EyeColorList.Add(0x04000001u);
            male.NoseStripList.Add(new FaceStripCG());
            male.MouthStripList.Add(new FaceStripCG());
            hg.Genders[1] = male;
            cg.HeritageGroups[1] = hg;

            var skills = new SkillTable();
            skills.SkillBaseHash[6] = new SkillBase
            {
                Name = "Melee Defense",
                TrainedCost = 6,
                SpecializedCost = 12,
                MinLevel = 1,
                Formula = new SkillFormula(PropertyAttribute.Quickness, PropertyAttribute.Coordination, 3)
            };
            skills.SkillBaseHash[33] = new SkillBase
            {
                Name = "Missile Weapons",
                TrainedCost = 6,
                SpecializedCost = 12,
                MinLevel = 2,
                Formula = new SkillFormula(PropertyAttribute.Coordination, PropertyAttribute.Undef, 2)
            };
            skills.SkillBaseHash[34] = new SkillBase
            {
                Name = "War Magic",
                TrainedCost = 12,
                SpecializedCost = 28,
                MinLevel = 2,
                Formula = new SkillFormula(PropertyAttribute.Focus, PropertyAttribute.Self, 4)
            };

            return new CharGenModel(cg, skills, _ => null, _ => null);
        }

        [TestMethod]
        public void Attributes_BalanceRoundRobinAndRespectLocksAndBudget()
        {
            var model = CreateSyntheticModel();
            model.ApplyDefaultTemplate();
            Assert.AreEqual(30, model.RemainingAttributeCredits);
            Assert.AreEqual(50, model.GetAttribute(CharGenAttr.Strength));

            // Raising Focus to 81 overspends by 1 -> pulls 1 point from Strength; next +1 rotates to Endurance.
            model.SetAttribute(CharGenAttr.Focus, 81);
            Assert.AreEqual(49, model.GetAttribute(CharGenAttr.Strength));
            Assert.AreEqual(50, model.GetAttribute(CharGenAttr.Endurance));

            model.SetAttribute(CharGenAttr.Focus, 82);
            Assert.AreEqual(49, model.GetAttribute(CharGenAttr.Strength));
            Assert.AreEqual(49, model.GetAttribute(CharGenAttr.Endurance));

            // Locking Self protects it from ever paying for another attribute's increase.
            model.SetLocked(CharGenAttr.Self, true);
            model.SetAttribute(CharGenAttr.Strength, 100);
            Assert.AreEqual(50, model.GetAttribute(CharGenAttr.Self));
            Assert.AreEqual(0, model.RemainingAttributeCredits);

            // At 60 total budget (all 10s), raising an attribute is refused and ApplyDefaultTemplate never overspends.
            var minModel = CreateSyntheticModel(attrCredits: 60);
            minModel.ApplyDefaultTemplate();
            Assert.AreEqual(0, minModel.RemainingAttributeCredits);
            Assert.AreEqual(CharGenModel.AttrMin, minModel.GetAttribute(CharGenAttr.Strength));
            Assert.AreEqual(0, minModel.GetAbsRemainingCredits(CharGenAttr.Strength));
            Assert.AreEqual(CharGenModel.AttrMin, minModel.SetAttribute(CharGenAttr.Strength, 40));

            // Locked attributes leaving partial headroom cap +10 raises instead of overspending budget.
            var lockedModel = CreateSyntheticModel(attrCredits: 330);
            lockedModel.ApplyDefaultTemplate();
            lockedModel.SetAttribute(CharGenAttr.Endurance, 70);
            lockedModel.SetLocked(CharGenAttr.Endurance, true);
            lockedModel.SetAttribute(CharGenAttr.Coordination, 70);
            lockedModel.SetLocked(CharGenAttr.Coordination, true);
            lockedModel.SetAttribute(CharGenAttr.Quickness, 70);
            lockedModel.SetLocked(CharGenAttr.Quickness, true);
            lockedModel.SetAttribute(CharGenAttr.Focus, 70);
            lockedModel.SetLocked(CharGenAttr.Focus, true);
            lockedModel.SetAttribute(CharGenAttr.Self, 35);
            lockedModel.SetLocked(CharGenAttr.Self, true);
            // Total locked = 70*4 + 35 = 315; Strength starts at 10 (remaining 5). Raising by +10 must cap at 15.
            lockedModel.SetAttribute(CharGenAttr.Strength, 10);
            Assert.AreEqual(5, lockedModel.RemainingAttributeCredits);
            Assert.AreEqual(15, lockedModel.SetAttribute(CharGenAttr.Strength, 20));
            Assert.AreEqual(0, lockedModel.RemainingAttributeCredits);
        }

        [TestMethod]
        public void FormatName_MatchesRetailSanitizationAndCasing()
        {
            Assert.AreEqual("Probe walker", CharGenModel.FormatName("probe walker"));
            Assert.AreEqual("Probe Walker", CharGenModel.FormatName("probe Walker"));
            Assert.AreEqual("Test IV", CharGenModel.FormatName("  tEST123  IV  "));
            Assert.AreEqual("MacDonald", CharGenModel.FormatName("mAcDonald"));
            Assert.AreEqual("O'Brien-smith", CharGenModel.FormatName("o'BRIEN-smith"));
            Assert.AreEqual(string.Empty, CharGenModel.FormatName("   1234   "));

            var model = CreateSyntheticModel();
            Assert.IsFalse(model.TrySetName(string.Empty));
            Assert.IsFalse(model.TrySetName(new string('a', 33)));
            Assert.IsTrue(model.TrySetName(new string('a', 32)));
            Assert.AreEqual(32, model.Name.Length);
        }

        [TestMethod]
        public void Skills_HonorHeritageOverridesFreeDefaultsAndScores()
        {
            var model = CreateSyntheticModel();
            model.ApplyDefaultTemplate();

            // Skill 6 is free Trained via heritage override -> starts Trained and cannot be untrained.
            Assert.AreEqual(SkillAdvancementClass.Trained, model.GetSkillLevel(6));
            Assert.IsFalse(model.DowngradeSkill(6));
            Assert.AreEqual(52, model.RemainingSkillCredits);

            // Specializing skill 6 costs 6 (override PrimaryCost).
            Assert.IsTrue(model.UpgradeSkill(6));
            Assert.AreEqual(SkillAdvancementClass.Specialized, model.GetSkillLevel(6));
            Assert.AreEqual(46, model.RemainingSkillCredits);

            // Training then specializing War Magic (12 -> 28) refunds 12 before charging 28.
            Assert.IsTrue(model.UpgradeSkill(34));
            Assert.AreEqual(34, model.RemainingSkillCredits);
            Assert.IsTrue(model.UpgradeSkill(34));
            Assert.AreEqual(18, model.RemainingSkillCredits);

            // Summary score for Missile Weapons (MinLevel 2) is 0 when untrained and (50/2 + 5) = 30 when trained.
            Assert.AreEqual(0, model.ComputeSkillScore(33));
            Assert.IsTrue(model.UpgradeSkill(33));
            Assert.AreEqual(30, model.ComputeSkillScore(33));
        }

        [TestMethod]
        public void FitTemplateAndBuildResult_ProducesValidWirePayload()
        {
            var model = CreateSyntheticModel();
            model.ApplyTemplate(1);
            Assert.AreEqual(1, model.FitTemplateToCharacter());

            model.ApplyDefaultTemplate();
            Assert.AreEqual(0, model.FitTemplateToCharacter());

            model.TrySetName("Aldric IV");
            var result = model.BuildResult(slot: 2);
            Assert.AreEqual(model.TotalNumSkills, result.Skills.Count);
            Assert.IsTrue(model.VerifyResult(result, out var verifyErr), verifyErr);
            Assert.AreNotEqual(0u, result.ClassId);
            Assert.AreEqual(0, result.Template);
            Assert.AreEqual(uint.MaxValue, result.Appearance.HeadgearStyle);
            Assert.AreEqual(uint.MaxValue, result.Appearance.ShirtStyle);
            Assert.AreEqual("Aldric IV", result.Name);
            Assert.AreEqual(2u, result.Slot);

            // Round-trip through ACE.Networking wire writer/reader (verifies Checksum).
            var buf = new byte[1024];
            var writer = new MessageWriter(buf);
            result.Write(ref writer);
            var reader = new MessageReader(buf.AsSpan(0, writer.Length));
            var decoded = CharacterGenerationResult.Read(ref reader);
            Assert.IsFalse(reader.Failed);
            Assert.AreEqual(result.Name, decoded.Name);
            Assert.AreEqual(result.Heritage, decoded.Heritage);
            Assert.AreEqual(result.Strength, decoded.Strength);
            Assert.AreEqual(result.Skills.Count, decoded.Skills.Count);
        }

        [TestMethod]
        public void RealEorDats_CharGenLoadsHeritagesOlthoiSkippingAndAppearance()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not found in workspace.");

            if (DatManager.PortalDat == null)
                DatManager.Initialize(dats, true);

            var model = CharGenModel.FromDats();
            Assert.IsNotNull(model);
            Assert.IsTrue(model.AvailableHeritages.Count >= 11, $"Expected EoR heritages, found {model.AvailableHeritages.Count}.");

            // Aluvian (1) preview builds a real SetupId + subpalettes.
            Assert.IsTrue(model.SetHeritage(1));
            var (setupId, _, spec) = model.BuildAppearanceSpec();
            Assert.AreNotEqual(0u, setupId);
            Assert.IsTrue(spec.SubPalettes.Count > 0, "Expected skin/hair/eye/clothing subpalettes.");

            // Olthoi (12) wizard skips Profession, Skills, and Town pages.
            Assert.IsTrue(model.SetHeritage(CharGenModel.HeritageOlthoi));
            Assert.IsTrue(model.IsOlthoi);
            var ctrl = new CharGenController(model, targetSlot: 0);
            Assert.AreEqual(CharGenPage.Heritage, ctrl.CurrentPage);
            ctrl.NextPage();
            Assert.AreEqual(CharGenPage.Appearance, ctrl.CurrentPage);
            ctrl.NextPage();
            Assert.AreEqual(CharGenPage.Summary, ctrl.CurrentPage);
            ctrl.PreviousPage();
            Assert.AreEqual(CharGenPage.Appearance, ctrl.CurrentPage);
        }

        [TestMethod]
        public void RealEorDats_CharGenMountsRetail0x21000038PagesInlineViewportsAndControls()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not found in workspace.");

            if (DatManager.PortalDat == null || DatManager.LanguageDat == null)
                DatManager.Initialize(dats, loadCell: false);

            var model = CharGenModel.FromDats();
            Assert.IsNotNull(model);
            var ctrl = new CharGenController(model, targetSlot: 0, loadRetailLayouts: true);
            Assert.IsTrue(ctrl.RetailLayoutsLoaded, "Expected retail layout 0x21000038 to mount.");

            var drawList = new UiDrawList();
            ctrl.Layout(800, 600);
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);

            // Heritage page visible, others hidden; Heritage art state matches Aluvian (0x10000021).
            Assert.IsTrue(ctrl.FindElement(0x100003D1u).Visible);
            Assert.IsFalse(ctrl.FindElement(0x100003D2u).Visible);
            Assert.AreEqual(0x10000021u, ctrl.FindElement(0x100003BEu).StateId);

            // Profession page renders attribute values and lock state toggle.
            ctrl.GoToPage(CharGenPage.Profession);
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(ctrl.FindElement(0x100003D2u).Visible);
            var strRow = ctrl.FindElement(0x100003E6u);
            Assert.AreEqual(model.GetAttribute(CharGenAttr.Strength).ToString(), strRow.FindById(0x100002EFu).Text);
            Assert.IsTrue(strRow.FindById(0x100002EEu).Visible);

            // Appearance page emits inline 3D viewport 0x100003BB, starts zoomed in on Face tab, and smoothly lerps zoom out/in.
            ctrl.GoToPage(CharGenPage.Appearance);
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(1, drawList.Viewports.Count);
            Assert.AreEqual(CharGenController.AppearanceViewportElementId, drawList.Viewports[0].ElementId);
            var preview = ctrl.GetPreviewState();
            Assert.IsTrue(preview.Visible);
            Assert.AreEqual(CharGenController.AppearanceViewportElementId, preview.InlineElementId);
            Assert.IsTrue(ctrl.IsZoomedIn);

            var zoomOutBtn = ctrl.FindElement(0x10000326u);
            ctrl.HandleMouseDown(zoomOutBtn.Bounds.X + 10, zoomOutBtn.Bounds.Y + 10);
            ctrl.HandleMouseUp();
            Assert.IsFalse(ctrl.IsZoomedIn);
            ctrl.Update(0.3);
            Assert.AreEqual(0.5f, ctrl.ZoomFactor, 0.05f);
            ctrl.Update(0.4);
            Assert.AreEqual(0f, ctrl.ZoomFactor, 1e-4f);

            // Summary page emits inline 3D viewport 0x10000406 and supports multi-word typing and full backspace.
            ctrl.GoToPage(CharGenPage.Summary);
            foreach (var ch in "Kai Ren")
                ctrl.HandleChar(ch);
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(1, drawList.Viewports.Count);
            Assert.AreEqual(CharGenController.SummaryViewportElementId, drawList.Viewports[0].ElementId);
            Assert.AreEqual("Kai Ren", ctrl.FindElement(0x10000402u).Text);
            Assert.IsTrue(ctrl.FindElement(0x10000402u).CaretVisible);
            for (var i = 0; i < 7; i++)
                ctrl.HandleChar('\b');
            Assert.AreEqual(string.Empty, model.Name);

            // Olthoi hides Profession, Skills, and Town tabs.
            model.SetHeritage(CharGenModel.HeritageOlthoi);
            ctrl.GoToPage(CharGenPage.Heritage);
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsFalse(ctrl.FindElement(0x100003F0u).Visible);
            Assert.IsFalse(ctrl.FindElement(0x100003F1u).Visible);
            Assert.IsFalse(ctrl.FindElement(0x100003F3u).Visible);
        }

        [TestMethod]
        public void RealEorDats_CharGenSkillsArrowsScrollbarsGenderColorWheelAndNameFocus()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not found in workspace.");

            if (DatManager.PortalDat == null || DatManager.LanguageDat == null)
                DatManager.Initialize(dats, loadCell: false);

            var model = CharGenModel.FromDats();
            Assert.IsNotNull(model);
            Assert.IsTrue(model.SetHeritage(1));
            var ctrl = new CharGenController(model, targetSlot: 0, loadRetailLayouts: true);
            Assert.IsTrue(ctrl.RetailLayoutsLoaded);

            var drawList = new UiDrawList();
            ctrl.Layout(1280, 720);

            // Skills page emits retail template skill icon, lit/dim green arrow textures, header bg, empty info box until clicked, and supports track drag at scaled viewport.
            ctrl.GoToPage(CharGenPage.Skills);
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(drawList.Quads.Any(q => q.TextureId == 0x06004CB6u || q.TextureId == 0x06004CB7u), "Expected retail up-arrow texture on Skills page.");
            Assert.IsTrue(drawList.Quads.Any(q => q.TextureId == 0x06004D3Fu), "Expected retail lit down-arrow texture on Skills page.");
            Assert.IsTrue(drawList.Quads.Any(q => q.TextureId == 0x06004D3Du), "Expected retail template skill row icon 0x06004D3D on Skills page.");
            Assert.IsTrue(drawList.Quads.Any(q => q.TextureId == 0x06004D0Bu), "Expected retail group header background 0x06004D0B on Skills page.");
            Assert.AreEqual(string.Empty, ctrl.FindElement(0x100003FBu)?.Text ?? string.Empty);

            var skillsList = ctrl.FindElement(0x100003F7u);
            ctrl.HandleMouseDown(skillsList.Bounds.X + 40, skillsList.Bounds.Y + 34);
            ctrl.HandleMouseUp();
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var infoTitle = ctrl.FindElement(0x100003FBu)?.Text ?? string.Empty;
            Assert.IsTrue(infoTitle.Contains("(") && infoTitle.EndsWith(")", StringComparison.Ordinal), "Expected '{name} ({score})' in Skills info title after clicking a skill.");
            var infoBody = ctrl.FindElement(0x100003FCu)?.Text ?? string.Empty;
            Assert.IsTrue(infoBody.Contains("Formula : ", StringComparison.Ordinal), "Expected SkillBase description and formula in Skills info body.");

            var skillsScroll = ctrl.FindElement(0x100003F8u);
            var skillsThumb = skillsScroll.FindById(0x00000001u);
            var thumbY0 = skillsThumb.Bounds.Y;
            ctrl.HandleMouseDown(skillsScroll.Bounds.X + skillsScroll.Bounds.Width / 2, skillsScroll.Bounds.Bottom - 25);
            ctrl.HandleMouseMove(skillsScroll.Bounds.X + skillsScroll.Bounds.Width / 2, skillsScroll.Bounds.Bottom - 20);
            ctrl.HandleMouseUp();
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(skillsThumb.Bounds.Y > thumbY0, "Dragging Skills scrollbar track should move thumb downward.");

            // Appearance page gender buttons use retail radio states 0x10000016/0x10000017 and stay visible when toggled.
            ctrl.GoToPage(CharGenPage.Appearance);
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var femaleBtn = ctrl.FindElement(0x100003A7u);
            var maleBtn = ctrl.FindElement(0x100003A8u);
            Assert.AreEqual(0x10000017u, maleBtn.StateId);
            Assert.AreEqual(0x10000016u, femaleBtn.StateId);
            ctrl.HandleMouseDown(femaleBtn.Bounds.X + 8, femaleBtn.Bounds.Y + 8);
            ctrl.HandleMouseUp();
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(femaleBtn.Visible && maleBtn.Visible);
            Assert.AreEqual(0x10000017u, femaleBtn.StateId);
            Assert.AreEqual(0x10000016u, maleBtn.StateId);

            // Color wheel on Hair keeps all 9 slots visible (enabled only for valid colors), shows active arrow, and tints swatch sprites with distinct non-gray colors.
            var wheel = ctrl.FindElement(0x100003B9u);
            var hairCount = Math.Min(9, model.CurrentSex.HairColorList.Count);
            Assert.IsTrue(hairCount > 0);
            var enabledSwatches = 0;
            var visibleArrows = 0;
            for (var i = 0; i < 9; i++)
            {
                var sw = wheel.FindById(0x1000030Fu + (uint)i);
                Assert.IsTrue(sw.Visible);
                if (sw.Enabled)
                    enabledSwatches++;
                if (wheel.FindById(0x10000318u + (uint)i).Visible)
                    visibleArrows++;
            }
            Assert.AreEqual(hairCount, enabledSwatches);
            Assert.AreEqual(1, visibleArrows);
            Assert.IsTrue(wheel.FindById(0x10000318u + (uint)model.HairColor).Visible);
            Assert.IsTrue(ctrl.FindElement(0x10000321u).Visible, "Shade slider should be visible for Hair.");

            var activeSwatches = drawList.Quads.Where(q => q.TextureId == 0x06004D46u && wheel.Bounds.Contains(q.Dest.X, q.Dest.Y)).ToList();
            var emptySwatches = drawList.Quads.Where(q => q.TextureId == 0x06005DA5u && wheel.Bounds.Contains(q.Dest.X, q.Dest.Y)).ToList();
            Assert.AreEqual(hairCount, activeSwatches.Count);
            Assert.AreEqual(9 - hairCount, emptySwatches.Count);
            Assert.IsTrue(activeSwatches.Select(q => q.ReplaceBlackColor).Distinct().Count() > 1, "Hair swatches should sample real hair colors instead of uniform gray.");

            // Switching to Eyes hides the shade slider, shows GradientPlug (0x06005DA6), and samples real iris colors.
            var eyesRow = ctrl.FindElement(0x100003AEu).FindById(0x100003B0u);
            ctrl.HandleMouseDown(eyesRow.Bounds.X + 8, eyesRow.Bounds.Y + 8);
            ctrl.HandleMouseUp();
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsFalse(ctrl.FindElement(0x10000321u).Visible, "Shade slider should hide for Eyes.");
            Assert.IsTrue(drawList.Quads.Any(q => q.TextureId == 0x06005DA6u && wheel.Bounds.Contains(q.Dest.X, q.Dest.Y)), "Eyes grad disc should draw GradientPlug (0x06005DA6).");
            var eyeSwatches = drawList.Quads.Where(q => q.TextureId == 0x06004D46u && wheel.Bounds.Contains(q.Dest.X, q.Dest.Y)).ToList();
            Assert.IsTrue(eyeSwatches.Take(Math.Min(9, model.CurrentSex.EyeColorList.Count)).Any(q => q.ReplaceBlackColor.R > 0 || q.ReplaceBlackColor.G > 0 || q.ReplaceBlackColor.B > 0), "Eye swatches should sample real iris colors instead of black.");

            // Switching to Skin enables 1 swatch (0x06004D46) + 8 empty slots (0x06005DA5) and restores the shade slider.
            var skinRow = ctrl.FindElement(0x100003AEu).FindById(0x100003B3u);
            ctrl.HandleMouseDown(skinRow.Bounds.X + 8, skinRow.Bounds.Y + 8);
            ctrl.HandleMouseUp();
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(ctrl.FindElement(0x10000321u).Visible, "Shade slider should be visible for Skin.");
            Assert.IsTrue(wheel.FindById(0x1000030Fu).Enabled && !wheel.FindById(0x10000310u).Enabled, "Skin should enable exactly 1 color wheel swatch.");
            var skinActive = drawList.Quads.Where(q => q.TextureId == 0x06004D46u && wheel.Bounds.Contains(q.Dest.X, q.Dest.Y)).ToList();
            var skinEmpty = drawList.Quads.Where(q => q.TextureId == 0x06005DA5u && wheel.Bounds.Contains(q.Dest.X, q.Dest.Y)).ToList();
            Assert.AreEqual(1, skinActive.Count);
            Assert.AreEqual(8, skinEmpty.Count);

            // Summary page starts Name field unfocused ('[ Name ]'), focuses on click ('_'), blurs on outside click, and drags Summary scrollbar.
            ctrl.GoToPage(CharGenPage.Summary);
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var nameEl = ctrl.FindElement(0x10000402u);
            Assert.AreEqual("[ Name ]", nameEl.Text);
            ctrl.HandleMouseDown(nameEl.Bounds.X + 8, nameEl.Bounds.Y + 8);
            ctrl.HandleMouseUp();
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(string.Empty, nameEl.Text);
            Assert.IsTrue(nameEl.CaretVisible);
            ctrl.HandleMouseDown(4, 4);
            ctrl.HandleMouseUp();
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual("[ Name ]", nameEl.Text);

            var summaryScroll = ctrl.FindElement(0x10000401u);
            var summaryThumb = summaryScroll.FindById(0x00000001u);
            var sumThumbY0 = summaryThumb.Bounds.Y;
            ctrl.HandleMouseDown(summaryScroll.Bounds.X + summaryScroll.Bounds.Width / 2, summaryScroll.Bounds.Bottom - 25);
            ctrl.HandleMouseMove(summaryScroll.Bounds.X + summaryScroll.Bounds.Width / 2, summaryScroll.Bounds.Bottom - 20);
            ctrl.HandleMouseUp();
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsTrue(summaryThumb.Bounds.Y > sumThumbY0, "Dragging Summary scrollbar track should move thumb downward.");
        }

        [TestMethod]
        public void RealEorDats_CharGenSkillsFormatAndAppearancePoseAndRotateToggle()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("EoR DAT files not available.");

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            if (DatManager.PortalDat == null || DatManager.LanguageDat == null)
                DatManager.Initialize(dats, loadCell: false);

            var model = CharGenModel.FromDats();
            Assert.IsNotNull(model);
            Assert.IsTrue(model.SetHeritage(1));
            model.ApplyTemplate(1);
            var ctrl = new CharGenController(model, targetSlot: 0, loadRetailLayouts: true);
            ctrl.Layout(800, 600);
            var drawList = new UiDrawList();

            // Skills page: selecting a specialized skill emits no brown row-highlight solid quad and uses exact retail single-newline Specialization Bonus format.
            ctrl.GoToPage(CharGenPage.Skills);
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var skillsList = ctrl.FindElement(0x100003F7u);
            ctrl.HandleMouseDown(skillsList.Bounds.X + 40, skillsList.Bounds.Y + 34);
            ctrl.HandleMouseUp();
            drawList.Clear();
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var infoBody = ctrl.FindElement(0x100003FCu).Text;
            Assert.IsFalse(infoBody.Contains("\n\n", StringComparison.Ordinal), "Retail ShowSkillsText has no blank line between description and bonus.");
            Assert.IsTrue(infoBody.Contains("Specialization Bonus  +10\nFormula : ", StringComparison.Ordinal), $"Unexpected skill body: {infoBody}");
            Assert.IsFalse(drawList.Quads.Any(q => q.TextureId == 0 && skillsList.Bounds.Contains(q.Dest.X, q.Dest.Y) && q.Color.R == 72), "Retail selected skill row has no brown highlight fill bar.");

            // Appearance page: Face zoom uses still pose (0 FPS) while Clothes zoom uses looping pose (30 FPS) with distinct animation DID.
            ctrl.GoToPage(CharGenPage.Appearance);
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var facePreview = ctrl.GetPreviewState();
            Assert.AreEqual(0f, facePreview.AnimationFps);
            Assert.AreNotEqual(0u, facePreview.AnimationId);

            var clothesTab = ctrl.FindElement(0x100003AAu);
            ctrl.HandleMouseDown(clothesTab.Bounds.X + 10, clothesTab.Bounds.Y + 10);
            ctrl.HandleMouseUp();
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var clothesPreview = ctrl.GetPreviewState();
            Assert.AreEqual(30f, clothesPreview.AnimationFps);
            Assert.AreNotEqual(0u, clothesPreview.AnimationId);
            Assert.AreNotEqual(facePreview.AnimationId, clothesPreview.AnimationId);

            // Rotate buttons toggle continuous 120 deg/s rotation (+CW for 0x10000323, -CCW for 0x10000324) and re-clicking stops.
            var cwBtn = ctrl.FindElement(0x10000323u);
            var ccwBtn = ctrl.FindElement(0x10000324u);
            var startHeading = ctrl.HeadingDegrees;
            ctrl.HandleMouseDown(cwBtn.Bounds.X + 10, cwBtn.Bounds.Y + 10);
            ctrl.HandleMouseUp();
            ctrl.Update(0.5);
            Assert.AreEqual((startHeading + 60f) % 360f, ctrl.HeadingDegrees, 0.1f);
            // Switching to CCW reverses direction without stopping first.
            ctrl.HandleMouseDown(ccwBtn.Bounds.X + 10, ccwBtn.Bounds.Y + 10);
            ctrl.HandleMouseUp();
            ctrl.Update(0.5);
            Assert.AreEqual(startHeading, ctrl.HeadingDegrees, 0.1f);
            // Re-clicking CCW stops rotation.
            ctrl.HandleMouseDown(ccwBtn.Bounds.X + 10, ccwBtn.Bounds.Y + 10);
            ctrl.HandleMouseUp();
            ctrl.Update(0.5);
            Assert.AreEqual(startHeading, ctrl.HeadingDegrees, 0.1f);
        }

        [TestMethod]
        public void WhiteBoxCharGenState_DynamicSkillCountEmptyClothingVerifyAndRandomizeRules()
        {
            var model = CreateSyntheticModel();
            // Synthetic skill table max key is 34 -> TotalNumSkills must be 35 (not hardcoded 55).
            Assert.AreEqual(35, model.TotalNumSkills);
            Assert.AreEqual("Test", CharGenModel.FormatName("[ ] Test"));

            // Locked attribute refuses SetAttribute when balancing.
            model.ApplyDefaultTemplate();
            model.SetLocked(CharGenAttr.Strength, true);
            Assert.AreEqual(50, model.SetAttribute(CharGenAttr.Strength, 80, balance: true));

            // RandomizeSkills greedy-fill spends down available skill credits.
            model.RandomizeSkills(new Random(42));
            Assert.IsTrue(model.RemainingSkillCredits <= 6, $"Expected greedy fill to spend credits, remaining={model.RemainingSkillCredits}");

            // RandomizeAll calls Reset() clearing Name.
            model.TrySetName("Aldric");
            Assert.AreEqual("Aldric", model.Name);
            model.RandomizeAll(new Random(7));
            Assert.AreEqual(string.Empty, model.Name);

            // Empty clothing lists emit uint.MaxValue (-1) and VerifyResult rejects invalid payloads.
            model.TrySetName("Aldric");
            var res = model.BuildResult(0);
            Assert.AreEqual(uint.MaxValue, res.Appearance.ShirtStyle);
            Assert.AreEqual(uint.MaxValue, res.Appearance.TrousersStyle);
            Assert.AreEqual(uint.MaxValue, res.Appearance.FootwearStyle);
            Assert.IsTrue(model.VerifyResult(res, out _));
            Assert.IsFalse(model.VerifyResult(res with { Strength = 200u }, out _));
            Assert.IsFalse(model.VerifyResult(res with { Name = string.Empty }, out _));
        }

        [TestMethod]
        public void WhiteBoxCharGenUi_ProfessionHealthLocksHeadgearTabGkSummaryAndEscape()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("EoR DAT files not available.");

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            if (DatManager.PortalDat == null || DatManager.LanguageDat == null)
                DatManager.Initialize(dats, loadCell: false);

            var model = CharGenModel.FromDats();
            Assert.IsNotNull(model);
            Assert.IsTrue(model.SetHeritage(1));
            var ctrl = new CharGenController(model, targetSlot: 0, loadRetailLayouts: true);
            ctrl.Layout(800, 600);
            var drawList = new UiDrawList();

            // Master page progress state updates per page when defined on 0x100003D0 (0x10000025..0x1000002A).
            var masterPage = ctrl.FindElement(0x100003D0u);
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.IsNotNull(masterPage);

            // Profession page: odd Endurance 55 -> Health = 28 ((End + 1) / 2); locked slider gets state 0x10000019 and ignores drags.
            ctrl.GoToPage(CharGenPage.Profession);
            model.SetAttribute(CharGenAttr.Endurance, 55);
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            if (masterPage.HasState(0x10000026u))
                Assert.AreEqual(0x10000026u, masterPage.StateId);
            Assert.AreEqual("28", ctrl.FindElement(0x100003E3u).FindById(0x100002F3u).Text);

            var strRow = ctrl.FindElement(0x100003E6u);
            var strSlider = strRow.FindById(0x100002EEu);
            var strBefore = model.GetAttribute(CharGenAttr.Strength);
            model.SetLocked(CharGenAttr.Strength, true);
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(0x10000019u, strSlider.StateId);
            ctrl.HandleMouseDown(strSlider.Bounds.X + strSlider.Bounds.Width - 5, strSlider.Bounds.Y + 4);
            ctrl.HandleMouseUp();
            Assert.AreEqual(strBefore, model.GetAttribute(CharGenAttr.Strength));

            // Appearance: Clothes tab + Zoom In keeps headgear visible (only Face tab hides headgear); zoom buttons stay Enabled.
            model.SetLocked(CharGenAttr.Strength, false);
            model.SetHeadgearStyle(0);
            ctrl.GoToPage(CharGenPage.Appearance);
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            var skinRow = ctrl.FindElement(0x100003AEu).FindById(0x100003B3u);
            var skinLeft = skinRow.FindById(0x1000030Au);
            Assert.IsTrue(skinLeft.Visible && !skinLeft.Enabled, "Skin spinner left arrow must stay visible in its disabled state.");
            Assert.IsTrue(ctrl.FindElement(0x10000325u).Enabled && ctrl.FindElement(0x10000326u).Enabled, "Zoom buttons stay enabled (Selected vs Normal).");

            var clothesTab = ctrl.FindElement(0x100003AAu);
            ctrl.HandleMouseDown(clothesTab.Bounds.X + 8, clothesTab.Bounds.Y + 8);
            ctrl.HandleMouseUp();
            var zoomInBtn = ctrl.FindElement(0x10000325u);
            ctrl.HandleMouseDown(zoomInBtn.Bounds.X + 8, zoomInBtn.Bounds.Y + 8);
            ctrl.HandleMouseUp();
            Assert.IsTrue(ctrl.IsZoomedIn);
            var clothesZoomPreview = ctrl.GetPreviewState();
            var withHat = model.BuildAppearanceSpec(hideHeadgear: false).Appearance;
            Assert.AreEqual(withHat.PartSwaps.Count, clothesZoomPreview.Appearance.PartSwaps.Count, "Zooming in on Clothes tab must keep headgear visible.");

            // Appearance rotation does not leak onto Summary page (Summary stays fixed at 180 deg).
            var cwBtn = ctrl.FindElement(0x10000323u);
            ctrl.HandleMouseDown(cwBtn.Bounds.X + 8, cwBtn.Bounds.Y + 8);
            ctrl.HandleMouseUp();
            ctrl.Update(0.5);
            Assert.AreNotEqual(180f, ctrl.HeadingDegrees);

            // Gear Knight (HG 6) shifts Skin row to Y=90; restoring Aluvian returns Y=180.
            model.SetHeritage(CharGenModel.HeritageGearKnight);
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(90, skinRow.AuthoredY);
            model.SetHeritage(1);
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(180, skinRow.AuthoredY);

            // Summary page fixes preview at 180 deg and triggers DoNameLimitDialog beyond 32 chars.
            ctrl.GoToPage(CharGenPage.Summary);
            ctrl.BuildDrawList(drawList, _ => (32, 32), _ => null);
            Assert.AreEqual(180f, ctrl.GetPreviewState().HeadingDegrees, 1e-4f);
            for (var i = 0; i < 32; i++)
                ctrl.HandleChar('a');
            Assert.IsFalse(ctrl.HasActiveModal);
            ctrl.HandleChar('b');
            Assert.IsTrue(ctrl.HasActiveModal, "Typing past 32 characters must trigger retail NameTooLong dialog.");
            ctrl.DismissModal();

            // Escape triggers Exit confirmation from any page (not stepping back).
            ctrl.HandleChar('\x1B');
            Assert.IsTrue(ctrl.HasActiveModal);
            Assert.AreEqual(CharGenPage.Summary, ctrl.CurrentPage);
        }

        private static string FindDatsFolder()
        {
            var dir = AppContext.BaseDirectory;
            for (var i = 0; i < 8 && dir != null; i++)
            {
                var candidate = Path.Combine(dir, "Dats");
                if (File.Exists(Path.Combine(candidate, "client_portal.dat")) && File.Exists(Path.Combine(candidate, "client_local_English.dat")))
                    return candidate;
                dir = Directory.GetParent(dir)?.FullName;
            }
            foreach (var fallback in new[] { @"D:\Games\Asheron's Call", @"D:\Programming\Asheron's Call\Dats\EoR", @"C:\Turbine\Asheron's Call" })
                if (File.Exists(Path.Combine(fallback, "client_portal.dat")) && File.Exists(Path.Combine(fallback, "client_local_English.dat")))
                    return fallback;
            return null;
        }
    }
}
