using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class ExamineTextTests
    {
        public static GameEventIdentifyObjectResponse Appraisal(bool success = true, (PropertyInt, int)[] ints = null, (PropertyFloat, double)[] floats = null,
            (PropertyString, string)[] strings = null) => new()
        {
            Success = success,
            Ints = (ints ?? []).Select(p => new IntPropertyValue(p.Item1, p.Item2)).ToList(),
            Floats = (floats ?? []).Select(p => new FloatPropertyValue(p.Item1, p.Item2)).ToList(),
            Strings = (strings ?? []).Select(p => new StringPropertyValue(p.Item1, p.Item2)).ToList()
        };

        private static List<string> Lines(GameEventIdentifyObjectResponse appraisal, EquipMask locations = EquipMask.None) =>
            ItemAppraisalFormatter.Format(new AppraisalData
            {
                Appraisal = appraisal,
                Object = new WeenieDescription { ValidLocations = locations, Priority = CoverageMask.OuterwearChest | CoverageMask.Head },
                ShieldSkill = 100,
                ShieldAdvancement = SkillAdvancementClass.Trained
            }).Select(l => l.Text).ToList();

        [TestMethod]
        public void Weapon_HasRetailsOrderWordsAndSpacing()
        {
            var appraisal = Appraisal(
                ints: [(PropertyInt.Value, 12500), (PropertyInt.ItemWorkmanship, 7), (PropertyInt.ImbuedEffect, 1), (PropertyInt.Bonded, -1), (PropertyInt.WeaponType, 2)],
                floats: [(PropertyFloat.WeaponDefense, 1.12)],
                strings: [(PropertyString.ShortDesc, "A keen blade.")]) with
            {
                Weapon = new WeaponProfile(DamageType.Slash | DamageType.Pierce, 25, (Skill)45, 48, 0.5, 1.0, 1.0, 0.0, 1.15, 0)
            };

            CollectionAssert.AreEqual(new[]
            {
                "Value: 12,500",
                "Burden: Unknown",
                "Workmanship: Flawless (7)",
                "",
                "Skill: Light Weapons (Sword)",
                "Damage: 24 - 48, Slashing/Piercing",
                "Speed: Fast (25)",
                "Bonus to Attack Skill: +15%.",
                "Bonus to Melee Defense: +12.0%.",
                "",
                "Properties: Critical Strike, Dropped on Death",
                "This item cannot be further imbued.",
                "",
                "",
                "A keen blade."
            }, Lines(appraisal, EquipMask.MeleeWeapon));
        }

        [TestMethod]
        public void Armor_RatesProtectionsAndHalvesATrainedShieldSkill()
        {
            var appraisal = Appraisal(ints: [(PropertyInt.ArmorLevel, 100)]) with
            {
                Armor = new ArmorProfile(1.2f, 2.5f, 0.4f, 0.0f, -0.5f, 0.8f, 1.6f, 1.0f)
            };

            var lines = Lines(appraisal, EquipMask.Shield);
            CollectionAssert.Contains(lines, "Base Shield Level: 100");
            CollectionAssert.Contains(lines, "Effective Shield Level : 50 (with Shield skill)");
            CollectionAssert.Contains(lines, "Armor Level: 100");
            CollectionAssert.Contains(lines, "Slashing: Above Average  (120)");
            CollectionAssert.Contains(lines, "Piercing: Unparalleled  (200)");
            // 0.4f and 0.8f are just over retail's double bounds.
            CollectionAssert.Contains(lines, "Bludgeoning: Below Average  (40)");
            CollectionAssert.Contains(lines, "Acid: Average  (80)");

            CollectionAssert.Contains(Lines(Appraisal(), EquipMask.ChestArmor), "Covers Head, Chest");
        }

        [TestMethod]
        public void UnknownValuesAndHooks_FollowRetail()
        {
            var lines = Lines(Appraisal(ints:
            [
                (PropertyInt.ItemWorkmanship, 0), (PropertyInt.WieldRequirements, 2), (PropertyInt.WieldSkillType, 9999), (PropertyInt.WieldDifficulty, 100)
            ]));
            CollectionAssert.Contains(lines, "Workmanship: crafted (0)");
            CollectionAssert.Contains(lines, "Wield requires base  100");

            var locked = Appraisal() with { Bools = [new BoolPropertyValue(PropertyBool.Locked, false)] };
            CollectionAssert.Contains(Lines(locked), "Unlocked");
            var hook = ItemAppraisalFormatter.Format(new AppraisalData
            {
                Appraisal = locked,
                Object = new WeenieDescription { HookType = HookType.Floor, HookItemTypes = ItemType.Armor }
            }).Select(l => l.Text).ToList();
            CollectionAssert.DoesNotContain(hook, "Unlocked");
        }

        [TestMethod]
        public void FailedAssessment_ShowsUnknowns()
        {
            var lines = Lines(Appraisal(success: false) with { Spells = [1u] });
            CollectionAssert.Contains(lines, "Value: ???");
            CollectionAssert.Contains(lines, "Burden: Unknown");
            Assert.AreEqual(2, lines.Count(l => l == "Spells: unknown."));

            var creature = new AppraisalData();
            CreatureExamineText.Fill(creature, Appraisal(success: false) with { Creature = new CreatureProfile(100, 200, null, null) }, 0);
            Assert.AreEqual("???", creature.CreatureStats.First(r => r.Label == "Strength").Value);
            Assert.AreEqual("50 %", creature.CreatureStats.First(r => r.Label == "Health").Value);
            Assert.AreEqual("???", creature.CreatureStats.First(r => r.Label == "Mana").Value);
        }

        [TestMethod]
        public void Capacity_UnlimitedContainerGetsNoLine()
        {
            static IEnumerable<string> Held(byte items, byte containers) => ItemAppraisalFormatter.Format(new AppraisalData
            {
                Appraisal = Appraisal(),
                Object = new WeenieDescription { ItemsCapacity = items, ContainersCapacity = containers }
            }).Select(l => l.Text).Where(t => t.StartsWith("Can hold"));

            CollectionAssert.AreEqual(new[] { "Can hold up to 120 items and 10 containers." }, Held(120, 10).ToList());
            Assert.IsFalse(Held(255, 255).Any());
        }

        [TestMethod]
        public void CharacterPage_ListsRetailsRows()
        {
            var data = new AppraisalData { IsCharacterPage = true };
            CreatureExamineText.Fill(data, Appraisal(
                ints: [(PropertyInt.AllegianceRank, 3), (PropertyInt.AllegianceFollowers, 1), (PropertyInt.DamageRating, 5), (PropertyInt.Age, 2 * 2592000 + 5)])
                with { ArmorLevels = new BodyArmorLevels(100, 100, 10049, 0, 0, 0, 0, 0, 0) }, 0);

            CollectionAssert.AreEqual(new[]
            {
                "Alleg. Monarch:|1 Follower",
                "|",
                "Head/Chest/Groin|AL: 100/100/*50",
                "Bicep/Wrist/Hand|AL: 0/0/0",
                "Thigh/Shin/Foot|AL: 0/0/0",
                "|",
                "Dmg/CritDmg|Rating: 5/0",
                "|",
                "Time in Dereth:|2mo 5s",
                "* = Unenchantable|"
            }, data.CreatureRows.Select(r => $"{r.Label}|{r.Value}").ToList());
        }
    }
}
