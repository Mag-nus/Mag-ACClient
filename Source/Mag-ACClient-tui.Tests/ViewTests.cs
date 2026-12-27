using System;
using System.Collections.Generic;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Tui.Drawing;
using Mag_ACClient.Tui.Layout;
using Mag_ACClient.Tui.Terminal;
using Mag_ACClient.Tui.Views;

namespace Mag_ACClient.Tui.Tests
{
    /// <summary>
    /// The input line, the windows drawn from a model, and what is written to the terminal.
    /// </summary>
    [TestClass]
    public class ViewTests
    {
        [TestMethod]
        public void TheInputLine_IsEditedWhereItsCursorIs()
        {
            var input = new TextInput();
            foreach (var character in "helo")
                input.Insert(character);

            input.MoveLeft();
            input.Insert('l');
            Assert.AreEqual("hello", input.Text);
            Assert.AreEqual(4, input.Cursor);

            input.MoveToStart();
            input.Delete();
            input.Backspace();
            Assert.AreEqual("ello", input.Text);

            input.MoveToEnd();
            input.Backspace();
            input.MoveRight();
            input.Insert('\t');
            Assert.AreEqual("ell", input.Text);
            Assert.AreEqual(3, input.Cursor);

            // A line wider than its window scrolls to keep the cursor in it, with a cell free for the cursor at the end.
            Assert.AreEqual(("ell", 3), input.GetView(10));
            Assert.AreEqual(("ll", 2), input.GetView(3));
            input.MoveToStart();
            Assert.AreEqual(("el", 0), input.GetView(2));
        }

        [TestMethod]
        public void LinesSentBefore_ComeBack()
        {
            var input = new TextInput();
            Send(input, "one");
            Send(input, "two");
            Send(input, "two");
            Send(input, "   ");

            foreach (var character in "draft")
                input.Insert(character);

            // The newest first; a line sent twice running is kept once, and a blank one not at all.
            input.RecallPrevious();
            Assert.AreEqual("two", input.Text);
            input.RecallPrevious();
            Assert.AreEqual("one", input.Text);
            input.RecallPrevious();
            Assert.AreEqual("one", input.Text);

            // And back down to what was being typed.
            input.RecallNext();
            input.RecallNext();
            Assert.AreEqual("draft", input.Text);
            Assert.AreEqual(5, input.Cursor);
            input.RecallNext();
            Assert.AreEqual("draft", input.Text);
        }

        [TestMethod]
        public void TheChatWindow_ShowsTheNewestLines_AndScrollsBack()
        {
            var model = new UiModel { Screen = AppScreen.Game };
            for (var i = 1; i <= 9; i++)
                model.AddLine(new ChatLine($"line {i}", Color.White, i == 9 ? ChatLineKind.Log : ChatLineKind.Chat));

            var frame = WindowFrame.Pane(null);
            var area = new Rect(0, 0, 40, 6);

            // Four rows inside the border: the last four lines, and a count on the title when there are more.
            var buffer = new ScreenBuffer(40, 6);
            ChatWindow.Draw(buffer, area, frame, false, model);
            StringAssert.StartsWith(buffer.GetRow(0), "┌ World Chat [9/9] ─");
            StringAssert.StartsWith(buffer.GetRow(1), "│line 6");
            StringAssert.StartsWith(buffer.GetRow(4), "│line 9");
            // The window is only just wide enough for its three views.
            StringAssert.StartsWith(buffer.GetRow(5), "\u2514 [1] Everything | [2] Chat | [3] Log \u2500\u2518");

            // Scrolled back three lines, and then further than there is.
            model.ChatScroll = 3;
            buffer = new ScreenBuffer(40, 6);
            ChatWindow.Draw(buffer, area, frame, false, model);
            StringAssert.StartsWith(buffer.GetRow(0), "┌ World Chat [6/9] ─");
            StringAssert.StartsWith(buffer.GetRow(4), "│line 6");

            model.ChatScroll = 50;
            buffer = new ScreenBuffer(40, 6);
            ChatWindow.Draw(buffer, area, frame, false, model);
            StringAssert.StartsWith(buffer.GetRow(1), "│line 1");

            // A new line while scrolled back leaves the window where it was.
            model.ChatScroll = 3;
            model.AddLine(new ChatLine("line 10", Color.White, ChatLineKind.Chat));
            Assert.AreEqual(4, model.ChatScroll);

            // The chat view leaves the log out, and the log view shows nothing else.
            model.ChatScroll = 0;
            model.ChatView = ChatView.Chat;
            Assert.AreEqual(9, ChatWindow.CountLines(model, 38));
            model.ChatView = ChatView.Log;
            Assert.AreEqual(1, ChatWindow.CountLines(model, 38));

            // A long line takes as many rows as it needs.
            model.ChatView = ChatView.Everything;
            model.AddLine(new ChatLine("a line that is rather longer than the window is wide", Color.White, ChatLineKind.Chat));
            Assert.AreEqual(12, ChatWindow.CountLines(model, 38));
        }

        [TestMethod]
        public void TheDashboard_KeepsItsCursorInView()
        {
            var rows = new List<ObjectRow>();
            for (var i = 1; i <= 20; i++)
                rows.Add(new ObjectRow((uint)i, $"Thing {i}", 'I', Color.White, i * 1.5f, 0, i % 2 == 0));

            var model = new UiModel { Screen = AppScreen.Game, World = new WorldSnapshot { Nearby = rows } };
            var frame = WindowFrame.Pane(null);
            var area = new Rect(0, 0, 36, 9);

            // Seven rows inside the border, of which the last two are the rule and the keys: five rows of list.
            model.Cursor = 0;
            var buffer = new ScreenBuffer(36, 9);
            DashboardWindow.Draw(buffer, area, frame, true, model);
            StringAssert.StartsWith(buffer.GetRow(0), "╔ [1] Near | [2] Inv | [3] Char ═");
            StringAssert.StartsWith(buffer.GetRow(1), "║> [I] Thing 1         [1.5m]");
            StringAssert.StartsWith(buffer.GetRow(5), "║  [I] Thing 5         [7.5m]");
            StringAssert.StartsWith(buffer.GetRow(7), "║ [E]xamine ");
            StringAssert.StartsWith(buffer.GetRow(8), "╚ [4] Spells | [5] Equip ═");

            // The row under the cursor has the selection's background, and the tab that is showing is bold.
            Assert.AreEqual(Color.DarkGray, buffer[5, 1].Style.Background);
            Assert.AreEqual(Color.Default, buffer[5, 2].Style.Background);
            Assert.IsTrue(buffer[3, 0].Style.Bold);
            Assert.IsFalse(buffer[14, 0].Style.Bold);

            // Further down the list scrolls just enough, and what can be picked up says so.
            model.Cursor = 11;
            buffer = new ScreenBuffer(36, 9);
            DashboardWindow.Draw(buffer, area, frame, true, model);
            StringAssert.StartsWith(buffer.GetRow(1), "║  [I] Thing 8 ");
            StringAssert.StartsWith(buffer.GetRow(5), "║> [I] Thing 12 ");
            StringAssert.StartsWith(buffer.GetRow(7), "║ [E]xamine   [F] Pick Up");

            // A tab of text has no keys, and something in a side pack is set in under it.
            Assert.AreEqual(string.Empty, DashboardWindow.GetVerbs(DashboardTab.Character, ObjectRow.Plain("Level 5")));
            Assert.AreEqual("[E]xamine   [D]rop", DashboardWindow.GetVerbs(DashboardTab.Inventory, rows[0]));

            model.Tab = DashboardTab.Inventory;
            model.World = new WorldSnapshot { Inventory = new[] { new ObjectRow(1, "Pack", 'C', Color.White), new ObjectRow(2, "Arrow (x40)", 'I', Color.White, null, 1) } };
            buffer = new ScreenBuffer(36, 9);
            DashboardWindow.Draw(buffer, area, frame, false, model);
            StringAssert.StartsWith(buffer.GetRow(0), "┌ [1] Near | [2] Inv | [3] Char ─");
            StringAssert.StartsWith(buffer.GetRow(1), "│> [C] Pack");
            StringAssert.StartsWith(buffer.GetRow(2), "│    [I] Arrow (x40)");
        }

        [TestMethod]
        public void ABox_SitsInTheMiddle_OverWhatIsUnderIt()
        {
            var model = new UiModel { Screen = AppScreen.Selection };
            model.Show(new Dialog { Title = " Message ", Text = "The server is going down for maintenance in five minutes." });
            model.Show(new Dialog { Title = " Second ", Text = "Next." });

            var buffer = new ScreenBuffer(50, 12);
            Assert.IsNull(GameView.Draw(buffer, model, TuiSettings.Default));

            var text = buffer.ToText();
            StringAssert.Contains(text, "─ Message ─");
            StringAssert.Contains(text, "The server is going down for maintenance");
            StringAssert.Contains(text, "in five minutes.");
            StringAssert.Contains(text, "[Enter] OK");
            Assert.IsFalse(text.Contains("Second"));

            // The one behind it comes up when the first is answered.
            model.CloseDialog();
            Assert.AreEqual(" Second ", model.Dialog.Title);
            model.CloseDialog();
            Assert.IsNull(model.Dialog);
        }

        [TestMethod]
        public void OnlyWhatChanged_IsWrittenToTheTerminal()
        {
            var first = new ScreenBuffer(6, 2);
            first.Write(0, 0, "Health", Style.Of(Color.Red));

            // The first frame is written whole: the screen is cleared, and each row follows a move to its start.
            var whole = AnsiWriter.Write(null, first, null);
            StringAssert.StartsWith(whole, "\u001B[?25l\u001B[2J\u001B[1;1H\u001B[0;31mHealth\u001B[2;1H\u001B[0m      ");
            StringAssert.EndsWith(whole, "\u001B[0m");

            // A frame that is the same writes no cells.
            var same = new ScreenBuffer(6, 2);
            same.Write(0, 0, "Health", Style.Of(Color.Red));
            Assert.AreEqual("\u001B[?25l\u001B[0m", AnsiWriter.Write(first, same, null));

            // One cell changed, in bold on a bright background, and the cursor shown where typing goes.
            var next = new ScreenBuffer(6, 2);
            next.Write(0, 0, "Health", Style.Of(Color.Red));
            next.Set(4, 1, '!', new Style(Color.White, Color.DarkGray, true));
            Assert.AreEqual("\u001B[?25l\u001B[2;5H\u001B[0;1;97;100m!\u001B[0m\u001B[1;3H\u001B[?25h", AnsiWriter.Write(first, next, (2, 0)));

            // A frame of another size is written whole again.
            StringAssert.StartsWith(AnsiWriter.Write(first, new ScreenBuffer(3, 1), null), "\u001B[?25l\u001B[2J\u001B[1;1H");
        }

        private static void Send(TextInput input, string line)
        {
            foreach (var character in line)
                input.Insert(character);

            input.Submit();
        }
    }
}
