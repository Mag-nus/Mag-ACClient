using System.Collections.Generic;
using System.Linq;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using Mag_ACClient.Assets;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class StringTableTextTests
    {
        private const string Error = "error";

        // The parts of a string are split at each "~", where the values go
        private static string Render(string text, params string[] values) => RenderNamed(text, [], values);

        private static string RenderNamed(string text, string[] names, params string[] values)
        {
            var result = Error;
            StringTableMetaLanguage.Render(text.Split('~'), values, names, null, ref result);
            return result;
        }

        [TestMethod]
        public void Render_TrimsExcessSpacesAfterTheVariablesAreIn()
        {
            Assert.AreEqual("Sentence one. Sentence two.", Render("  \n\t  Sentence one.  Sentence\t \ttwo.").Replace('\t', ' '));
            Assert.AreEqual("Tell him", Render("Tell ~ him", ""));
            Assert.AreEqual("  Hello   world", Render("{{keepspaces}}  Hello   world"));
        }

        [TestMethod]
        [DataRow("1", "1 time")]
        [DataRow("2", "2 times")]
        [DataRow("1,000", "1,000 times")]
        public void Render_PicksTheChoiceForTheNumber(string value, string expected) =>
            Assert.AreEqual(expected, Render("~ {time[1]|times}", value));

        [TestMethod]
        public void Render_TiesChoicesToVariablesByNumber()
        {
            const string text = "#1:~#1:{ day[1!b]| days[!b]}#2:{ [!b]}#2:~#2:{ hour[1!b]| hours[!b]}";
            Assert.AreEqual("1 day 5 hours", Render(text, "1", "5"));
            Assert.AreEqual("3 days", Render(text, "3", ""));
            Assert.AreEqual("1 hour", Render(text, "", "1"));
            Assert.AreEqual("They won", Render("#-1:~{He[m]|She[f]|They} won", "Asheron[n]"));
            Assert.AreEqual("She won", Render("#-1:~{He[m]|She[f]|They} won", "Isparian [f]"));
        }

        [TestMethod]
        public void Render_KeepsEscapedMarkup()
        {
            var text = Render("Rank: \\[~\\] \\{a\\|b\\}", StringTableMetaLanguage.Escape("[x]\"\n"));
            Assert.AreEqual("Rank: [[x]\"\n] {a|b}", StringTableMetaLanguage.Unescape(StringTableMetaLanguage.StripFlags(text)));
        }

        [TestMethod]
        public void Render_CapitalizesAfterACaret() => Assert.AreEqual("'The door is open", Render("^~ is open", "'the door"));

        [TestMethod]
        public void Render_GivesAnItemTheLettersOfItsParts() =>
            Assert.AreEqual("old sword of fire[vms]", RenderNamed("{{item}}~ ~ ~", ["PRE", "NAME", "POST"], "old[vx]", "sword[m]", "of fire[s]"));

        [TestMethod]
        [DataRow("~ {time[1]|times", "wrong markup")]
        [DataRow("~ {time|times}", "two choices without flags")]
        [DataRow("~ {[1]|times}", "a choice without text")]
        [DataRow("#1:~#1:~", "a number used twice")]
        [DataRow("~~{a[1]|b}", "nothing says which variable chooses")]
        [DataRow("^a", "nothing to capitalize")]
        public void Render_LeavesTheErrorWhenTheMarkupIsWrong(string text, string why) => Assert.AreEqual(Error, Render(text, "1", "2"), why);

        [TestMethod]
        public void Render_StopsAtAChoiceWithoutAVariable() => Assert.AreEqual("You died ", Render("You died {once[1]|often}."));

        private static readonly LanguageInfo English = new LanguageInfo
        {
            Base = 10,
            NumDecimalDigits = 5,
            GroupingSize = 3,
            Numerals = [.. "0123456789ABCDEF"],
            DecimalSeperator = ['.'],
            GroupingSeperator = [','],
            NegativeNumberFormat = [.. "-%s"]
        };

        [TestMethod]
        [DataRow(0, 0, "0")]
        [DataRow(1234567, 0, "1,234,567")]
        [DataRow(-1000, 0, "-1,000")]
        [DataRow(0.5, 2, "0.50")]
        [DataRow(1234.567, 2, "1,234.57")]
        [DataRow(9.6, 0, "10")]
        [DataRow(99.999, 2, "100.00")]
        public void NumberToText_WritesByTheLanguagesRules(double value, int decimals, string expected) =>
            Assert.AreEqual(expected, StringTableText.NumberToText(value, decimals, true, 0xFFFF, English));

        [TestMethod]
        public void NumberToText_WritesOtherBases() => Assert.AreEqual("0xFF", StringTableText.NumberToText(255, 0, false, 16, English));

        [TestMethod]
        public void Get_ReadsAStringInfo()
        {
            var literal = new StringInfo { m_strToken = StringInfo.LiteralToken, Text = "Sword\\nof fire [m]" };
            Assert.IsTrue(StringTableText.IsValid(literal));
            Assert.AreEqual("Sword\nof fire", StringTableText.Get(literal));

            var missing = StringTableText.Create(0x23000001, 0x1234);
            Assert.IsFalse(StringTableText.IsValid(missing));
            Assert.AreEqual("<string table error; token: 0x00001234 tableDID: 0x23000001>", StringTableText.Get(missing));
        }

        // Every text that our code fills in has to name the variables that the dat's string has
        [TestMethod]
        public void Get_FillsInTheStockTexts()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("No retail dats.");

            string Text(string id, params (string, object)[] variables) =>
                UiElement.FormatStringTableText(DatIds.UiStrings, SpellTable.ComputeHash(id), "fallback", variables);

            Assert.AreEqual("You have augmented your Innate Focus 1 time.\n\n", Text("ID_CharacterInfo_Augmentation_Attribute_Focus", ("NUM_AUGMENTATIONS", 1)));
            Assert.AreEqual("You have augmented your Innate Focus 10 times.\n\n", Text("ID_CharacterInfo_Augmentation_Attribute_Focus", ("NUM_AUGMENTATIONS", 10)));
            Assert.AreEqual("Natural Resistances: Poor\nDrain Resistances: Poor\nRegeneration Bonus: Hardy\n", Text("ID_CharacterInfo_Resists", ("REGEN", "Hardy"), ("RESIST", "Poor")));
            Assert.AreEqual("Rank: Sir [1,234 (+2)]", Text("ID_Allegiance_RankBuffed", ("TITLE", "Sir"), ("RANK", 1234), ("RANKBUFF", 2)));
            Assert.AreEqual("FPS: 60.00\nDEG: 1.50", Text("ID_SmartBox_FPS", ("fps", (60.0, 2)), ("deg", (1.5, 2))));
            StringAssert.StartsWith(Text("ID_Vitals_VitalBarLabel", ("CUR", 5)), "<string table error; token: 0x059385AC");
        }

        // Retail shows what its markup can't read as an error
        [TestMethod]
        public void Get_ReadsEveryStockString()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("No retail dats.");

            var failed = new List<string>();
            foreach (var tableId in DatManager.LanguageDat.AllFiles.Keys.Where(id => id >> 24 == 0x23))
                foreach (var data in DatManager.LanguageDat.ReadFromDat<StringTable>(tableId).StringTableData)
                {
                    var info = new StringInfo { TableId = tableId, StringId = data.Id };
                    foreach (var id in data.Variables)
                        info.Variables[id] = new StringInfoData { Type = 4, VarId = id, IntValue = 3 };
                    if (StringTableText.Get(info).StartsWith("<string table error"))
                        failed.Add($"{tableId:X8} {data.Id:X8}");
                }
            Assert.AreEqual(string.Empty, string.Join(", ", failed));
        }
    }
}
