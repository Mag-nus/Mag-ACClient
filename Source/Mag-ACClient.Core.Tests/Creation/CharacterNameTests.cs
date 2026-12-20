using System;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Core.Creation;

namespace Mag_ACClient.Core.Tests.Creation
{
    [TestClass]
    public class CharacterNameTests
    {
        [TestMethod]
        [DataRow("bob", "Bob")]
        [DataRow("BOB SMITH", "Bob Smith")]
        [DataRow("bob smith", "Bob smith")]
        [DataRow("  bob   smith  ", "Bob smith")]
        [DataRow("b0b sm1th!", "Bb smth")]
        [DataRow("o'neil", "O'neil")]
        [DataRow("o'Neil", "O'Neil")]
        // An apostrophe stays after a letter, even at the end.
        [DataRow("'bob'", "Bob'")]
        [DataRow("anne-marie", "Anne-marie")]
        [DataRow("anne-Marie", "Anne-Marie")]
        [DataRow("-anne-", "Anne")]
        [DataRow("macLeod", "MacLeod")]
        [DataRow("mcDuff", "McDuff")]
        [DataRow("tom vonBraun", "Tom vonBraun")]
        [DataRow("henry VIII", "Henry VIII")]
        [DataRow("henry viii", "Henry viii")]
        [DataRow("", "")]
        [DataRow("123", "")]
        public void Format_TidiesANameAsTheRetailClientDoes(string typed, string expected)
        {
            Assert.AreEqual(expected, CharacterName.Format(typed));
        }

        [TestMethod]
        public void Format_CutsANameAtThirtyTwoCharacters()
        {
            Assert.AreEqual(CharacterName.MaxLength, CharacterName.Format(new string('a', 40)).Length);
        }
    }
}
