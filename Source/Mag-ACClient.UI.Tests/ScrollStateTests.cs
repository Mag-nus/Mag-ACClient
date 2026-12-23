using ACE.Entity.Enum;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.UI;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class ScrollStateTests
    {
        [TestMethod]
        public void StepsAndPages_FollowTheListAndTextRules()
        {
            var list = new ScrollState();
            list.Measure(1000, 20, 95);
            list.StepBy(1);
            Assert.AreEqual(20, list.Offset);
            list.PageBy(1);
            Assert.AreEqual(115, list.Offset);
            list.PageBy(100);
            Assert.AreEqual(905, list.Offset);
            Assert.IsTrue(list.IsAtEnd);

            var text = new ScrollState(isText: true);
            text.Measure(1000, 20, 95);
            text.PageBy(1);
            Assert.AreEqual(75, text.Offset);
        }

        [TestMethod]
        public void Show_MovesByTheLeastAmount()
        {
            var scroll = new ScrollState();
            scroll.Measure(1000, 20, 95);
            scroll.Show(40, 20);
            Assert.AreEqual(0, scroll.Offset);
            scroll.Show(200, 20);
            Assert.AreEqual(125, scroll.Offset);
            scroll.Show(100, 20);
            Assert.AreEqual(100, scroll.Offset);
        }

        [TestMethod]
        public void Chat_FollowsNewLinesOnlyAtItsEnd_AndKeepsItsPlaceWhenOldLinesGo()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var font = UiFont.LoadFromDat(0x40000000u, _ => (256, 256));
            var chat = new ChatManager();
            void AddLines(int count)
            {
                // Ten characters each with the line end.
                for (var i = 0; i < count; i++)
                    chat.AddMessage($"line {i:D4}", ChatMessageType.Broadcast);
                chat.ActiveTab.MeasureLines(font, 300, font.LineHeight, font.LineHeight * 5);
            }

            var scroll = chat.ActiveTab.Scroll;
            var full = ChatManager.MaxScrollback / 10;
            var kept = ChatManager.TrimmedScrollback / 10;
            AddLines(full);
            Assert.AreEqual(font.LineHeight * (full - 5), scroll.Offset);
            AddLines(1);
            Assert.AreEqual(kept, chat.ActiveTab.Lines.Count);
            Assert.IsTrue(scroll.IsAtEnd);

            AddLines(full - kept);
            scroll.MoveTo(font.LineHeight * 400 + 3);
            AddLines(1);
            Assert.AreEqual(font.LineHeight * (400 - (full + 1 - kept)) + 3, scroll.Offset);
        }
    }
}
