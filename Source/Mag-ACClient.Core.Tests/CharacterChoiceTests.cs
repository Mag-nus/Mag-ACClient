using System;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core.Tests
{
    [TestClass]
    public class CharacterChoiceTests
    {
        // In the server's order: ACE sends the character played last first.
        private static readonly CharacterIdentity[] list =
        {
            new CharacterIdentity(0x50000FE3, "+Jigsaw II War", 0),
            new CharacterIdentity(0x50000FE4, "Aardvark", 3600),
            new CharacterIdentity(0x50000FE2, "+Jigsaw II Missile", 0),
            new CharacterIdentity(0x50000FE5, "jigsaw", 0),
            new CharacterIdentity(0x50000FE1, "+Jigsaw II Two Hander", 0),
            new CharacterIdentity(0x50000FE0, "+Jigsaw II Heavy", 0),
        };

        [TestMethod]
        public void APlace_CountsInTheRetailClientsOrder()
        {
            // By name, a capital before a small letter, and the one waiting to be deleted last.
            Assert.AreEqual("+Jigsaw II Heavy", Find(null, 0));
            Assert.AreEqual("+Jigsaw II Missile", Find(null, 1));
            Assert.AreEqual("+Jigsaw II Two Hander", Find(null, 2));
            Assert.AreEqual("+Jigsaw II War", Find(null, 3));
            Assert.AreEqual("jigsaw", Find(null, 4));
            Assert.AreEqual("Aardvark", Find(null, 5));

            Assert.IsFalse(CharacterChoice.TryFind(list, null, 6, out _, out var problem));
            Assert.AreEqual("The account has 6 characters, so none is at place 6.", problem);

            Assert.AreEqual("0 +Jigsaw II Heavy (50000FE0), 1 +Jigsaw II Missile (50000FE2), 2 +Jigsaw II Two Hander (50000FE1), " +
                "3 +Jigsaw II War (50000FE3), 4 jigsaw (50000FE5), 5 Aardvark (50000FE4)", CharacterChoice.DescribePlaces(list));
        }

        [TestMethod]
        public void TheCursorStarts_OnTheServersFirstThatIsntWaitingToBeDeleted()
        {
            Assert.AreEqual(0x50000FE3u, CharacterChoice.FirstSelected(list));
            Assert.AreEqual(0x50000FE2u, CharacterChoice.FirstSelected(new[] { list[1], list[2] }));
            Assert.AreEqual(0x50000FE4u, CharacterChoice.FirstSelected(new[] { list[1] }));
            Assert.AreEqual(0u, CharacterChoice.FirstSelected(Array.Empty<CharacterIdentity>()));
        }

        [TestMethod]
        public void AName_IsFoundWithOrWithoutTheAdminsPlus()
        {
            Assert.AreEqual("+Jigsaw II Heavy", Find("jigsaw ii heavy", null));
            Assert.AreEqual("+Jigsaw II Heavy", Find("+Jigsaw II Heavy", null));
            Assert.AreEqual("Aardvark", Find("aardvark", null));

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
