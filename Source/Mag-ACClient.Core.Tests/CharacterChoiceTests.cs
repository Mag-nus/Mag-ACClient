using System;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client.Messages;

namespace Mag_ACClient.Core.Tests
{
    [TestClass]
    public class CharacterChoiceTests
    {
        // As ACE sends them: the character played last first, then the others.
        private static readonly CharacterIdentity[] list =
        {
            new CharacterIdentity(0x50000003, "Heavy", 0),
            new CharacterIdentity(0x50000001, "+Melee", 0),
            new CharacterIdentity(0x50000002, "Missile", 0),
        };

        [TestMethod]
        public void APlace_CountsInTheOrderTheCharactersWereMade()
        {
            Assert.AreEqual("+Melee", Find(null, 0));
            Assert.AreEqual("Missile", Find(null, 1));
            Assert.AreEqual("Heavy", Find(null, 2));

            Assert.IsFalse(CharacterChoice.TryFind(list, null, 3, out _, out var problem));
            Assert.AreEqual("The account has 3 characters, so none is at place 3.", problem);
        }

        [TestMethod]
        public void AName_IsFoundWithOrWithoutTheAdminsPlus()
        {
            Assert.AreEqual("Heavy", Find("heavy", null));
            Assert.AreEqual("+Melee", Find("Melee", null));
            Assert.AreEqual("+Melee", Find("+melee", null));

            Assert.IsFalse(CharacterChoice.TryFind(list, "Archer", null, out _, out var problem));
            Assert.AreEqual("The account has no character named 'Archer'.", problem);
        }

        private static string Find(string name, int? place)
        {
            Assert.IsTrue(CharacterChoice.TryFind(list, name, place, out var character, out var problem), problem);
            return character.Name;
        }
    }
}
