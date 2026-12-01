using System;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui.Tests
{
    /// <summary>
    /// The cell buffer, and what is drawn into it.
    /// </summary>
    [TestClass]
    public class DrawingTests
    {
        [TestMethod]
        public void Writing_ClipsToTheBufferAndToItsLimit()
        {
            var buffer = new ScreenBuffer(8, 2);

            Assert.AreEqual(5, buffer.Write(1, 0, "hello", Style.Of(Color.Red)));
            Assert.AreEqual(3, buffer.Write(0, 1, "longer than this", Style.Plain, 3));

            // Off the right edge, and off the buffer altogether: what fits is kept and nothing fails.
            buffer.Write(6, 1, "edge", Style.Plain);
            buffer.Write(0, 5, "nowhere", Style.Plain);
            buffer.Write(-2, 0, "ab", Style.Plain);

            Assert.AreEqual(" hello\nlon   ed\n", buffer.ToText());
            Assert.AreEqual(Color.Red, buffer[1, 0].Style.Foreground);
            Assert.AreEqual(Cell.Blank, buffer[20, 20]);
        }

        [TestMethod]
        public void WhatATerminalWouldTakeAsACommand_IsShownAsAQuestionMark()
        {
            var buffer = new ScreenBuffer(6, 1);
            buffer.Write(0, 0, "a\u001Bb\nc", Style.Plain);

            Assert.AreEqual("a?b?c", buffer.GetRow(0).TrimEnd());
        }

        [TestMethod]
        public void ABorder_GoesAroundAnArea_WithItsTitlesOnIt()
        {
            var buffer = new ScreenBuffer(14, 4);
            var area = buffer.Area;

            Border.Draw(buffer, area, BorderKind.Plain, Style.Plain);
            Border.Title(buffer, area, " Chat ", Style.Plain);
            Border.Title(buffer, area, " [2] ", Style.Plain, TitleAlignment.Right, bottom: true);

            Assert.AreEqual(
                "┌ Chat ──────┐\n" +
                "│            │\n" +
                "│            │\n" +
                "└─────── [2] ┘\n", buffer.ToText());

            // The other lines, a title in the middle, and one too long for its edge.
            var doubled = new ScreenBuffer(9, 3);
            Border.Draw(doubled, doubled.Area, BorderKind.Double, Style.Plain);
            Border.Title(doubled, doubled.Area, "mid", Style.Plain, TitleAlignment.Center);
            Border.Title(doubled, doubled.Area, "much too long", Style.Plain, bottom: true);
            Assert.AreEqual("╔══mid══╗\n║       ║\n╚much to╝\n", doubled.ToText());

            var rule = new ScreenBuffer(5, 2);
            Border.Draw(rule, rule.Area, BorderKind.Rounded, Style.Plain, topOnly: true);
            Assert.AreEqual("─────\n\n", rule.ToText());
        }

        [TestMethod]
        public void AHighlight_KeepsWhatIsWritten()
        {
            var buffer = new ScreenBuffer(5, 1);
            buffer.Write(0, 0, "Drudge", Style.Of(Color.Red));
            buffer.Highlight(new Rect(0, 0, 3, 1), Color.DarkGray, bold: true);

            Assert.AreEqual(new Cell('D', new Style(Color.Red, Color.DarkGray, true)), buffer[0, 0]);
            Assert.AreEqual(new Cell('d', Style.Of(Color.Red)), buffer[3, 0]);
        }

        [TestMethod]
        public void ARectangle_ShrinksToNothingAndNoFurther()
        {
            var area = new Rect(2, 3, 10, 6);

            Assert.AreEqual(new Rect(3, 4, 8, 4), area.Shrink(1));
            Assert.AreEqual(new Rect(5, 3, 5, 4), area.Shrink(0, 2, 2, 3));
            Assert.IsTrue(area.Shrink(6).IsEmpty);
            Assert.AreEqual(0, area.Shrink(20).Width);
        }

        [TestMethod]
        public void Text_IsBrokenAtSpaces()
        {
            CollectionAssert.AreEqual(new[] { "The quick", "brown fox", "jumps" }, TextWrap.Wrap("The quick brown fox jumps", 10));

            // A word wider than the line is cut, the text's own line breaks are kept, and an empty line stays one.
            CollectionAssert.AreEqual(new[] { "abcdefghij", "klm no" }, TextWrap.Wrap("abcdefghijklm no", 10));
            CollectionAssert.AreEqual(new[] { "one", "", "two" }, TextWrap.Wrap("one\n\ntwo", 10));
            CollectionAssert.AreEqual(new[] { "" }, TextWrap.Wrap(null, 10));
            Assert.AreEqual(0, TextWrap.Wrap("text", 0).Count);
        }
    }
}
