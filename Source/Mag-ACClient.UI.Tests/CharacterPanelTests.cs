using System;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class CharacterPanelTests
    {
        private static bool TryLoadRetailDats()
        {
            if (DatManager.LanguageDat != null && DatManager.PortalDat != null)
                return true;

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var dir = AppContext.BaseDirectory;
            for (var i = 0; i < 8 && dir != null; i++, dir = Directory.GetParent(dir)?.FullName)
            {
                var candidate = Path.Combine(dir, "Dats");
                if (File.Exists(Path.Combine(candidate, "client_local_English.dat")))
                {
                    DatManager.Initialize(candidate, true);
                    return DatManager.LanguageDat != null && DatManager.PortalDat != null;
                }
            }
            return false;
        }

        [TestMethod]
        public void ComputeXpCost_MatchesRetailSingleTenAndCapClamping()
        {
            var table = new uint[] { 0, 100, 300, 600, 1000, 1500 };

            Assert.AreEqual(100u, HudCharacterSheetState.ComputeXpCost(table, 0, 0, 1, out var d1));
            Assert.AreEqual(1, d1);

            Assert.AreEqual(1500u, HudCharacterSheetState.ComputeXpCost(table, 0, 0, 10, out var d10));
            Assert.AreEqual(5, d10);

            // Partial XP already spent reduces cost of next point.
            Assert.AreEqual(250u, HudCharacterSheetState.ComputeXpCost(table, 2, 350, 1, out var dPartial));
            Assert.AreEqual(1, dPartial);

            // At max rank returns 0.
            Assert.AreEqual(0u, HudCharacterSheetState.ComputeXpCost(table, 5, 1500, 1, out var dMax));
            Assert.AreEqual(0, dMax);
        }

        [TestMethod]
        public void RetailCharacterPanel_SwitchesTabsRaisesStatsConfirmsTrainingAndSetsTitle()
        {
            if (!TryLoadRetailDats())
                Assert.Inconclusive("Retail DATs not found.");

            var hud = new HudController(loadRetailLayouts: true)
            {
                CharacterName = "Aldric",
                ShowPanelsDock = true
            };
            hud.SelectTab(HudPanelTab.Paperdoll);

            var sheet = hud.CharacterSheet;
            sheet.Name = "Aldric";
            sheet.HeritageGenderText = "Male Aluvian";
            sheet.DisplayTitleId = 1u;
            sheet.DisplayTitleName = "Vanguard";
            sheet.Level = 25;
            sheet.TotalExperience = 1_250_000;
            sheet.UnassignedExperience = 50_000;
            sheet.AvailableSkillCredits = 10;
            sheet.Attributes.Add(new HudAttributeEntry((uint)PropertyAttribute.Strength, false, "Strength", 0, 60, 70, 70, 5, 500, 1000, 12000, 190, HudStatTone.Buffed, string.Empty));
            sheet.Attributes.Add(new HudAttributeEntry((uint)PropertyAttribute2nd.MaxHealth, true, "Health", 0, 120, 120, 115, 10, 1000, 2000, 25000, 196, HudStatTone.Base, string.Empty));
            sheet.Skills.Add(new HudSkillEntry((uint)Skill.HeavyWeapons, "Heavy Weapons", 0, SkillAdvancementClass.Specialized, 100, 115, 20, 4000, 1500, 18000, 226, 6, 0.4f, HudStatTone.Buffed, "(Str + Coord) / 3", string.Empty));
            sheet.Skills.Add(new HudSkillEntry((uint)Skill.ItemTinkering, "Item Tinkering", 0, SkillAdvancementClass.Untrained, 20, 20, 0, 0, 0, 0, 208, 2, 0f, HudStatTone.Base, "(Focus + Coord) / 2", string.Empty));
            sheet.Titles.Add(new HudTitleEntry(1u, "Vanguard"));
            sheet.Titles.Add(new HudTitleEntry(2u, "Holtburg Hero"));

            var drawList = new UiDrawList();
            void Sync()
            {
                hud.Layout(1280, 720);
                hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            }
            void Click(uint id)
            {
                Sync();
                var el = hud.FindElement(id);
                Assert.IsNotNull(el, $"Missing element 0x{id:X8}.");
                var cx = el.Bounds.X + el.Bounds.Width / 2;
                var cy = el.Bounds.Y + el.Bounds.Height / 2;
                hud.HandleMouseMove(cx, cy);
                hud.HandleMouseDown(cx, cy);
                hud.HandleMouseUp();
                Sync();
            }

            // Default unselected state matches retail: CharFooterStateDefault ("Select an Attribute to Improve", right-aligned totals, dock 310x372, active toolbar button selected).
            Sync();
            var dockEl = hud.FindElement(0x100005FEu);
            Assert.IsNotNull(dockEl);
            Assert.AreEqual(372, dockEl.Bounds.Height);
            Assert.AreEqual(UiElement.StateSelected, hud.FindElement(0x10000199u)?.StateId);
            var attrPage = hud.FindElement(0x1000022Bu);
            Assert.IsNotNull(attrPage);
            Assert.AreEqual("Select an Attribute to Improve", attrPage.FindById(0x1000024Eu)?.Text);
            Assert.AreEqual("Skill Credits Available:", attrPage.FindById(0x10000242u)?.Text);
            Assert.AreEqual("Unassigned Experience:", attrPage.FindById(0x10000244u)?.Text);
            Assert.AreEqual(3u, attrPage.FindById(0x10000245u)?.HorizontalJustification);

            // Select Strength and click Raise +1 -> fires RaiseAttributeRequested.
            sheet.SelectedAttributeIndex = 0;
            PropertyAttribute raisedAttr = default;
            uint raisedXp = 0;
            hud.RaiseAttributeRequested = (a, x) =>
            {
                raisedAttr = a;
                raisedXp = x;
            };
            Sync();
            var attrRaiseBtn = attrPage.FindById(0x10000246u);
            Assert.IsNotNull(attrRaiseBtn);
            hud.HandleMouseMove(attrRaiseBtn.Bounds.X + attrRaiseBtn.Bounds.Width / 2, attrRaiseBtn.Bounds.Y + attrRaiseBtn.Bounds.Height / 2);
            hud.HandleMouseDown(attrRaiseBtn.Bounds.X + attrRaiseBtn.Bounds.Width / 2, attrRaiseBtn.Bounds.Y + attrRaiseBtn.Bounds.Height / 2);
            hud.HandleMouseUp();
            Assert.AreEqual(PropertyAttribute.Strength, raisedAttr);
            Assert.AreEqual(1000u, raisedXp);

            // Switch to Skills tab (0x10000229), select untrained skill, click Train -> opens Yes/No confirmation -> Enter confirms.
            Click(0x10000229u);
            sheet.SelectedSkillId = (uint)Skill.ItemTinkering;
            Sync();
            Skill trainedSkill = default;
            int trainedCredits = 0;
            hud.TrainSkillRequested = (s, c) =>
            {
                trainedSkill = s;
                trainedCredits = c;
            };
            var skillRaiseBtn = hud.FindElement(0x1000022Cu)?.FindById(0x10000246u);
            Assert.IsNotNull(skillRaiseBtn);
            hud.HandleMouseMove(skillRaiseBtn.Bounds.X + skillRaiseBtn.Bounds.Width / 2, skillRaiseBtn.Bounds.Y + skillRaiseBtn.Bounds.Height / 2);
            hud.HandleMouseDown(skillRaiseBtn.Bounds.X + skillRaiseBtn.Bounds.Width / 2, skillRaiseBtn.Bounds.Y + skillRaiseBtn.Bounds.Height / 2);
            hud.HandleMouseUp();
            Assert.IsTrue(hud.HasActiveConfirmation);
            hud.HandleChar('\r');
            Assert.AreEqual(Skill.ItemTinkering, trainedSkill);
            Assert.AreEqual(2, trainedCredits);

            // Switch to Titles tab (0x10000538), select title #2, click Set as Display Title (0x10000535).
            Click(0x10000538u);
            sheet.SelectedTitleId = 2u;
            uint chosenTitle = 0;
            hud.SetDisplayTitleRequested = id => chosenTitle = id;
            Click(0x10000535u);
            Assert.AreEqual(2u, chosenTitle);

            // Clicking Burden lamp opens CharacterInfo page (0x10000183).
            Click(0x100000F7u);
            Assert.AreEqual(HudPanelTab.CharacterInfo, hud.ActiveTab);
        }

        [TestMethod]
        public void BuildCharacterInfoSummary_CoversAllRetailSectionsMasteriesLuminanceAndAugmentations()
        {
            var props = new System.Collections.Generic.Dictionary<PropertyInt, int>
            {
                [PropertyInt.CreationTimestamp] = 1_700_000_000,
                [PropertyInt.Age] = 90_060,
                [PropertyInt.NumDeaths] = 2,
                [PropertyInt.Enlightenment] = 3,
                [PropertyInt.ChessRank] = 1525,
                [PropertyInt.FakeFishingSkill] = 42,
                [PropertyInt.MeleeMastery] = 2,
                [PropertyInt.RangedMastery] = 8,
                [PropertyInt.SummoningMastery] = 2,
                [PropertyInt.LumAugDamageRating] = 8,
                [PropertyInt.LumAugDamageReductionRating] = 6,
                [PropertyInt.LumAugItemManaUsage] = 3,
                [PropertyInt.LumAugSkilledSpec] = 4,
                [PropertyInt.LumAugAllSkills] = 2,
                [PropertyInt.AugmentationInnateStrength] = 5,
                [PropertyInt.AugmentationResistanceNether] = 2,
                [PropertyInt.AugmentationSpecializeSalvaging] = 1,
                [PropertyInt.AugmentationIncreasedCarryingCapacity] = 3,
                [PropertyInt.AugmentationInfusedVoidMagic] = 1,
                [PropertyInt.AugmentationJackOfAllTrades] = 1
            };

            var summary = HudCharacterSheetState.BuildCharacterInfoSummary(
                p => props.TryGetValue(p, out var v) ? v : null,
                effectiveStrength: 230,
                effectiveEndurance: 220,
                innateStrength: 100,
                innateEndurance: 100,
                innateCoordination: 60,
                innateQuickness: 10,
                innateFocus: 10,
                innateSelf: 50,
                encumbranceVal: 12000,
                encumbranceCapacity: 10000,
                loadRatio: 1.2f);

            StringAssert.Contains(summary, "You have died twice.");
            StringAssert.Contains(summary, "Enlightenment: 3");
            StringAssert.Contains(summary, "Health/Stamina Resistance: Indomitable");
            StringAssert.Contains(summary, "Regeneration Bonus: Resilient");
            StringAssert.Contains(summary, "Innate Attributes: Str 100, End 100, Coord 60, Quick 10, Focus 10, Self 50");
            StringAssert.Contains(summary, "Chess Rank: 1525");
            StringAssert.Contains(summary, "Fishing Skill: 42");
            StringAssert.Contains(summary, "Melee Mastery: Swords");
            StringAssert.Contains(summary, "Ranged Mastery: Bows");
            StringAssert.Contains(summary, "Summoning Mastery: Necromancer");
            StringAssert.Contains(summary, "Aura of the Craft (Damage): +5");
            StringAssert.Contains(summary, "Aura of Specialization (Damage): +3");
            StringAssert.Contains(summary, "Aura of Temperance (Mana Use): +15%");
            StringAssert.Contains(summary, "Aura of Specialization (Specialized Skills): +8");
            StringAssert.Contains(summary, "Aura of the World (All Skills): +2");
            StringAssert.Contains(summary, "Reinforcement of the Lugians (Strength): 5");
            StringAssert.Contains(summary, "Nether Resistance: 2");
            StringAssert.Contains(summary, "Master of the Art (Specialized Salvaging)");
            StringAssert.Contains(summary, "Infused Void Magic: 1");
            StringAssert.Contains(summary, "Jack of All Trades");
            StringAssert.Contains(summary, "You are burdened by 2000 units");
            StringAssert.Contains(summary, "Carrying Capacity Augmentations: 3 (+60% load capacity)");
        }

        [TestMethod]
        public void WorldItemDragAndVitaeFlow_MatchRetailBehavior()
        {
            if (!TryLoadRetailDats())
                Assert.Inconclusive("Retail DATs not found.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);

            // World item drag sets World drag source and shows 3D WorldHoverTooltip immediately (0s delay).
            var worldItem = new HudItemEntry { ObjectId = 0x80001234u, Name = "Pyreal", StackCount = 500 };
            hud.BeginWorldItemDrag(worldItem);
            Assert.IsTrue(hud.IsDraggingItem);
            Assert.AreEqual(HudItemDragSource.World, hud.ActiveItemDrag.Value.Source);
            hud.WorldHoverTooltip = "Town Crier";
            hud.Update(0.01);
            Assert.AreEqual("Town Crier", hud.ActiveTooltipText);
            hud.CancelItemDrag();

            // Vitae worsening auto-opens Vitae panel and illuminates the Vitae lamp; clearing restores Disabled state.
            hud.UpdateVitae(0.95f, deathLevel: 20, characterLevel: 20, vitaeCpPool: 0);
            Assert.IsTrue(hud.ShowPanelsDock);
            Assert.AreEqual(HudPanelTab.Vitae, hud.ActiveTab);
            Assert.AreEqual(5, hud.VitaePenaltyPercent);
            StringAssert.Contains(hud.VitaePanelText, "5%");

            hud.UpdateVitae(1.0f, deathLevel: 20, characterLevel: 20, vitaeCpPool: 0);
            Assert.AreEqual(0, hud.VitaePenaltyPercent);
            Assert.AreEqual("Your Vitae, or life force, is at full strength.", hud.VitaePanelText);
        }

        [TestMethod]
        public void CharacterInfoRankTitlePrefixAndPaperdollZoomRotateAndExamineViewport()
        {
            var summary = HudCharacterSheetState.BuildCharacterInfoSummary(
                _ => 0,
                effectiveStrength: 100,
                effectiveEndurance: 100,
                innateStrength: 60,
                innateEndurance: 60,
                innateCoordination: 60,
                innateQuickness: 60,
                innateFocus: 60,
                innateSelf: 60,
                encumbranceVal: 0,
                encumbranceCapacity: 15000,
                loadRatio: 0f,
                allegianceRankTitle: "High Queen",
                characterName: "Elysa");
            StringAssert.StartsWith(summary, "High Queen Elysa");

            var baseCam = HudController.GetPaperdollCameraPosition(HeritageGroup.Aluvian, 0f);
            var zoomedIn = HudController.GetPaperdollCameraPosition(HeritageGroup.Aluvian, -0.5f);
            var zoomedOut = HudController.GetPaperdollCameraPosition(HeritageGroup.Aluvian, 0.5f);
            Assert.IsTrue(zoomedIn.Y > baseCam.Y, "Negative zoom offset moves camera closer to portrait");
            Assert.IsTrue(zoomedOut.Y < baseCam.Y, "Positive zoom offset moves camera farther from portrait");

            var hud = new HudController(loadRetailLayouts: false);
            hud.AdjustPaperdollZoom(2);
            Assert.IsTrue(hud.PaperdollZoomOffset < 0f);
            hud.PaperdollCurrentHeading = 90f;
            hud.ResetPaperdollCamera();
            Assert.AreEqual(HudController.PaperdollHeadingDegrees, hud.PaperdollCurrentHeading);
            Assert.AreEqual(0f, hud.PaperdollZoomOffset);
        }
    }
}
