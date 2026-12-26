using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.UI;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class UiOutlineTests
    {
        [TestMethod]
        public void Changes_NamesTheWindowAndIgnoresMovesAndBlipDistance()
        {
            var before = new[]
            {
                "status: burden under",
                "root @0,0 800x600",
                "  indicatorsPanel @0,0 150x30",
                "    buffsLamp [dim] @25,5 20x20 button",
                "  radarPanel @660,0 120x140",
                "    blip \"Drudge\" orange, 20 m ahead left",
            };
            var after = new[]
            {
                "status: burden under",
                "root @0,0 800x600",
                "  indicatorsPanel @40,40 150x30",
                "    buffsLamp [lit] @65,45 20x20 button",
                "  radarPanel @660,0 120x140",
                "    blip \"Drudge\" orange, 5 m behind",
            };

            CollectionAssert.AreEqual(new[]
            {
                "- indicatorsPanel: buffsLamp [dim] button",
                "+ indicatorsPanel: buffsLamp [lit] button",
            }, UiOutline.Changes(before, after));
        }
    }
}
