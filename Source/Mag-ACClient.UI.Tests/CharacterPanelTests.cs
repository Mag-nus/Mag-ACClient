using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class CharacterPanelTests
    {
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
            if (!RetailDats.TryLoad())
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
            var dockEl = hud.FindElement(0x100005FFu);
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
            int raisedPoints = 0;
            hud.RaiseAttributeRequested = (a, points) =>
            {
                raisedAttr = a;
                raisedPoints = points;
            };
            Sync();
            var attrRaiseBtn = attrPage.FindById(0x10000246u);
            Assert.IsNotNull(attrRaiseBtn);
            hud.HandleMouseMove(attrRaiseBtn.Bounds.X + attrRaiseBtn.Bounds.Width / 2, attrRaiseBtn.Bounds.Y + attrRaiseBtn.Bounds.Height / 2);
            hud.HandleMouseDown(attrRaiseBtn.Bounds.X + attrRaiseBtn.Bounds.Width / 2, attrRaiseBtn.Bounds.Y + attrRaiseBtn.Bounds.Height / 2);
            hud.HandleMouseUp();
            Assert.AreEqual(PropertyAttribute.Strength, raisedAttr);
            Assert.AreEqual(1, raisedPoints);

            // Switch to Skills tab (0x10000229), select untrained skill, click Train -> opens Yes/No confirmation -> Enter confirms.
            // Every footer button waits until the raised stat's row has changed.
            sheet.Attributes[0] = sheet.Attributes[0] with { XpSpent = sheet.Attributes[0].XpSpent + 1000u };
            hud.Update(0.01);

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
            hud.RespondToConfirmation(true);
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
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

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
                rawStrength: 230,
                rawEndurance: 220,
                innateStrength: 100,
                innateEndurance: 100,
                innateCoordination: 60,
                innateQuickness: 10,
                innateFocus: 10,
                innateSelf: 50,
                encumbranceVal: 12000,
                encumbranceCapacity: 10000,
                loadRatio: 1.2f);

            foreach (var line in new[]
            {
                "You were born on 11/1",
                "You have played for 1 day 1 hour 1 minute.",
                "You have died twice.\nEnlightenment Tiers: 3\n\nNatural Resistances: Indomitable\nDrain Resistances: Indomitable\nRegeneration Bonus: Resilient\n",
                "Innate Strength: 100\nInnate Endurance: 100\nInnate Coordination: 60\nInnate Quickness: 10\nInnate Focus: 10\nInnate Self: 50\n\nChess Rank: 1,525\nFishing Skill: 42\n\n",
                "Your melee mastery is Swords.\nYour ranged mastery is Bows.\n\nYour summoning mastery is Necromancer.\n\nLuminance Augmentations:\n\n",
                "Aura of Valor. Your Damage Rating is increased by 5.\n\nAura of Destruction. Your Seer grants you an increase to Damage Rating of 3.\n\n",
                "Aura of Mana Flow. The mana consumption of your items is decreased by a rating of 15.",
                "Aura of the Specialist. Your Seer grants you an increase to all Specialized skills of 8.",
                "You have augmented your Innate Strength 5 times.",
                "You have specialized Salvaging using the Ciandra's Essence Augmentation Gem.",
                "You are currently overburdened by 2,000 burden units.",
                "You have been augmented 3 times with the Might of the Seventh Mule. This has increased your carrying capacity by 60%."
            })
                StringAssert.Contains(summary, line);
        }

        [TestMethod]
        public void WorldItemDragAndVitaeFlow_MatchRetailBehavior()
        {
            if (!RetailDats.TryLoad())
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
    }
}
