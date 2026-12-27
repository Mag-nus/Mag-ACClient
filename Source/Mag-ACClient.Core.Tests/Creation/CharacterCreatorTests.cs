using System;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;

using Mag_ACClient.Core.Creation;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests.Creation
{
    /// <summary>
    /// The creation model on the retail dat files, which these tests are inconclusive without.
    /// </summary>
    [TestClass]
    public class CharacterCreatorTests
    {
        private static CharacterCreator NewCreator()
        {
            return CharacterCreator.From(DatFiles.Physics, new Random(1));
        }

        [TestMethod]
        public void NewCharacter_HasNothingSpentButWhatTheHeritageGives()
        {
            var creator = NewCreator();

            Assert.AreEqual(13, creator.Heritages.Count);
            Assert.AreEqual(HeritageGroup.Aluvian, creator.Heritage);
            Assert.AreEqual(330, creator.AttributeCredits);
            Assert.AreEqual(270, creator.RemainingAttributeCredits);
            Assert.AreEqual(52, creator.RemainingSkillCredits);
            // A skill that costs nothing to train starts trained, and can't be lowered.
            Assert.AreEqual(SkillAdvancementClass.Trained, creator.GetSkillLevel(Skill.Run));
            Assert.AreEqual(SkillAdvancementClass.Trained, creator.GetSkillLevel(Skill.ArcaneLore));
            Assert.IsFalse(creator.SetSkillLevel(Skill.Run, SkillAdvancementClass.Untrained));
            Assert.AreEqual(SkillAdvancementClass.Untrained, creator.GetSkillLevel(Skill.MeleeDefense));
        }

        [TestMethod]
        public void SetSkillLevel_ChargesTheWholeCostOfTheLevel_AndGivesItBack()
        {
            var creator = NewCreator();

            Assert.IsTrue(creator.SetSkillLevel(Skill.MeleeDefense, SkillAdvancementClass.Specialized));
            Assert.AreEqual(32, creator.RemainingSkillCredits);
            Assert.IsTrue(creator.SetSkillLevel(Skill.MeleeDefense, SkillAdvancementClass.Trained));
            Assert.AreEqual(42, creator.RemainingSkillCredits);
            Assert.IsTrue(creator.SetSkillLevel(Skill.MeleeDefense, SkillAdvancementClass.Untrained));
            Assert.AreEqual(52, creator.RemainingSkillCredits);
        }

        [TestMethod]
        public void SetSkillLevel_RefusesWhatTheCreditsDontCover()
        {
            var creator = NewCreator();

            foreach (var skill in creator.Skills.Where(skill => skill.Level == SkillAdvancementClass.Untrained))
                creator.SetSkillLevel(skill.Id, SkillAdvancementClass.Specialized);

            Assert.IsTrue(creator.RemainingSkillCredits >= 0);
            Assert.IsTrue(creator.Skills.Any(skill => skill.Level == SkillAdvancementClass.Untrained));
        }

        [TestMethod]
        public void Set_TakesFromTheOthersThatArentLocked()
        {
            var creator = NewCreator();
            creator.ApplyTemplate(1);
            Assert.AreEqual(0, creator.RemainingAttributeCredits);

            var strength = creator.Get(PropertyAttribute.Strength);
            var endurance = creator.Get(PropertyAttribute.Endurance);
            creator.SetLocked(PropertyAttribute.Endurance, true);
            creator.Set(PropertyAttribute.Strength, strength + 30);

            Assert.AreEqual(strength + 30, creator.Get(PropertyAttribute.Strength));
            Assert.AreEqual(endurance, creator.Get(PropertyAttribute.Endurance));
            Assert.AreEqual(0, creator.RemainingAttributeCredits);
            Assert.IsTrue(CharacterCreator.Attributes.All(attribute => creator.Get(attribute) >= CharacterCreator.MinAttribute));
        }

        [TestMethod]
        public void Set_KeepsAnAttributeWithinItsLimits()
        {
            var creator = NewCreator();

            creator.Set(PropertyAttribute.Focus, 500);
            Assert.AreEqual(CharacterCreator.MaxAttribute, creator.Get(PropertyAttribute.Focus));

            creator.Set(PropertyAttribute.Focus, 0);
            Assert.AreEqual(CharacterCreator.MinAttribute, creator.Get(PropertyAttribute.Focus));
        }

        [TestMethod]
        public void FittedTemplate_IsTheProfessionApplied_AndNoneOnceTheCharacterLeavesIt()
        {
            var creator = NewCreator();

            for (var template = 1; template < creator.Templates.Count; template++)
            {
                creator.ApplyTemplate(template);
                Assert.AreEqual(template, creator.FittedTemplate(), creator.Templates[template]);
            }

            creator.ApplyTemplate(0);
            Assert.AreEqual(0, creator.FittedTemplate());
        }

        [TestMethod]
        public void ToResult_CarriesTheChoices()
        {
            var creator = NewCreator();
            creator.SetHeritage(HeritageGroup.Sho);
            creator.SetGender(Gender.Female);
            creator.ApplyTemplate(4);
            creator.SetName("test character");

            var result = creator.ToResult(-1);

            Assert.AreEqual(HeritageGroup.Sho, result.Heritage);
            Assert.AreEqual(2u, result.Gender);
            Assert.AreEqual(4, result.Template);
            Assert.AreEqual("Test character", result.Name);
            Assert.AreEqual(uint.MaxValue, result.Slot);
            // retail: the weenie class of a human player
            Assert.AreEqual(1u, result.ClassId);
            Assert.AreEqual(55, result.Skills.Count);
            Assert.AreEqual(330u, result.Strength + result.Endurance + result.Coordination + result.Quickness + result.Focus + result.Self);
            // The heritage's own town
            Assert.AreEqual(1u, result.StartArea);
            // The colors are palette templates that the gender's list has.
            Assert.IsTrue(new uint[] { 9, 12, 15, 11, 14, 6, 4, 18, 17 }.Contains(result.Appearance.ShirtColor));
            Assert.IsTrue(result.Appearance.SkinShade >= 0 && result.Appearance.SkinShade <= 1);
        }

        [TestMethod]
        public void EveryHeritageAndGender_MakesARequestWithinItsLists()
        {
            var creator = NewCreator();

            foreach (var heritage in creator.Heritages)
            {
                creator.SetHeritage(heritage.Id);

                foreach (var gender in creator.Genders)
                {
                    creator.SetGender(gender.Id);
                    creator.RandomizeAppearance();

                    var result = creator.ToResult(0);

                    Assert.IsTrue(result.Appearance.HairStyle < creator.FeatureCount(AppearanceFeature.HairStyle), heritage.Name);
                    Assert.IsTrue(result.Appearance.Eyes < creator.FeatureCount(AppearanceFeature.Eyes), heritage.Name);
                    Assert.IsTrue(creator.RemainingAttributeCredits >= 0, heritage.Name);
                    Assert.IsTrue(creator.StartAreas.Any(area => area.Id == creator.StartArea), heritage.Name);
                }
            }
        }

        [TestMethod]
        public void SetGearStyle_GoesRoundToNoHeadgear()
        {
            var creator = NewCreator();

            creator.SetGearStyle(GearSlot.Headgear, 0);
            creator.SetGearStyle(GearSlot.Headgear, creator.GetGearStyle(GearSlot.Headgear) - 1);

            Assert.AreEqual(-1, creator.GetGearStyle(GearSlot.Headgear));
            Assert.IsNull(creator.GearStyleName(GearSlot.Headgear));
            Assert.AreEqual(uint.MaxValue, creator.ToResult(0).Appearance.HeadgearStyle);

            creator.SetGearStyle(GearSlot.Shirt, -1);
            Assert.AreEqual(creator.GearStyleCount(GearSlot.Shirt) - 1, creator.GetGearStyle(GearSlot.Shirt));
        }
    }
}
