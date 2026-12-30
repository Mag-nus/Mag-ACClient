using System;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core;
using Mag_ACClient;

namespace Mag_ACClient.Mods.Tests
{
    [TestClass]
    public class ObjectNameTests
    {
        private static WeenieDescription Thing(string name, MaterialType? material = null, ObjectDescriptionFlag flags = 0, ushort? stack = null) =>
            new() { Name = name, Material = material, ObjectFlags = flags, StackSize = stack };

        [TestMethod]
        public void Name_HasMaterialAndPluralAsRetail()
        {
            Assert.AreEqual("Silver Ring", KnownObject.NameOf(Thing("Ring", MaterialType.Silver), 1));
            Assert.AreEqual("Steel Salvaged", KnownObject.NameOf(Thing("Salvaged Steel", MaterialType.Steel), 1));
            // retail: trimmed only when the material was in the name
            Assert.AreEqual("Silver Ring ", KnownObject.NameOf(Thing("Ring ", MaterialType.Silver), 1));
            Assert.AreEqual("Admin", KnownObject.NameOf(Thing("+Admin", flags: ObjectDescriptionFlag.HiddenAdmin), 1));
            Assert.AreEqual("Arrows", KnownObject.NameOf(Thing("Arrow"), 250));
        }

        [TestMethod]
        public void ExamineTitle_HasMaterialAndRankTitleOnCharacterPagesOnly()
        {
            var ring = KnownObject.InShop(1, Thing("Ring", MaterialType.Silver), 2);
            Assert.AreEqual("Silver Ring", Title(ring, creature: false));

            var stack = KnownObject.InShop(1, Thing("Ring", MaterialType.Silver, stack: 2), 2);
            Assert.AreEqual("2 Silver Rings", Title(stack, creature: false));

            var someone = KnownObject.InShop(1, Thing("Someone"), 2);
            (PropertyInt, int)[] ranked = [(PropertyInt.AllegianceRank, 1), (PropertyInt.HeritageGroup, (int)HeritageGroup.Aluvian), (PropertyInt.Gender, (int)Gender.Male)];
            var title = Title(someone, creature: true, ranked, [(PropertyString.Template, "Warrior")]);
            StringAssert.EndsWith(title, " Someone");
            Assert.AreNotEqual("Someone", title);

            // A creature's page has no rank title, and neither has a character without a gender.
            Assert.AreEqual("Someone", Title(someone, creature: true, ranked));
            Assert.AreEqual("Someone", Title(someone, creature: true, [ranked[0], ranked[1]], [(PropertyString.Template, "Warrior")]));
        }

        private static string Title(KnownObject known, bool creature, (PropertyInt Property, int Value)[] ints = null, (PropertyString Property, string Value)[] strings = null)
        {
            var appraisal = new GameEventIdentifyObjectResponse
            {
                Success = true,
                Ints = Array.ConvertAll(ints ?? [], p => new IntPropertyValue(p.Property, p.Value)),
                Strings = Array.ConvertAll(strings ?? [], p => new StringPropertyValue(p.Property, p.Value)),
                Creature = creature ? new CreatureProfile() : null
            };
            return LiveSessionController.ToAppraisalData(appraisal, known).DisplayTitle;
        }
    }
}
