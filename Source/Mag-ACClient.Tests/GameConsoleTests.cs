using System;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Rendering;
using Mag_ACClient.Screens;
using Mag_ACClient.Ui;

namespace Mag_ACClient.Tests
{
    /// <summary>
    /// The console by itself: what it does with the keys, the lines sent and the text it is given.
    /// </summary>
    [TestClass]
    public class GameConsoleTests
    {
        private readonly GameConsole console = new GameConsole();
        private readonly UiContext ui = new UiContext(new FontSet());
        private readonly InputState input = new InputState();

        [TestMethod]
        public void Enter_StartsALine_AndEnterSendsIt()
        {
            // Until a line is started, what is typed isn't the console's.
            Assert.IsNull(Type("abc"));
            Assert.AreEqual("", console.Entry.Text);
            Assert.IsTrue(Shows(GameConsole.Hint));

            Press(UiKey.Enter);
            Assert.IsTrue(console.IsTyping);
            Assert.IsFalse(Shows(GameConsole.Hint));

            Type("hello there");
            Assert.AreEqual("hello there", Press(UiKey.Enter));

            // retail: the line is left once it is sent.
            Assert.IsFalse(console.IsTyping);
            Assert.AreEqual("", console.Entry.Text);
            CollectionAssert.AreEqual(new[] { "hello there" }, console.History.ToArray());

            // An empty line sends nothing and is left all the same.
            Press(UiKey.Enter);
            Assert.IsNull(Press(UiKey.Enter));
            Assert.IsFalse(console.IsTyping);
            Assert.AreEqual(1, console.History.Count);
        }

        [TestMethod]
        public void WithTheOptionToStayInChat_TheLineStaysOpen()
        {
            Press(UiKey.Enter);
            Type("one");

            Assert.AreEqual("one", Press(UiKey.Enter, staysInChat: true));
            Assert.IsTrue(console.IsTyping);

            Type("two");
            Assert.AreEqual("two", Press(UiKey.Enter, staysInChat: true));
        }

        [TestMethod]
        public void Escape_LeavesTheLine_AndEnterSelectsWhatWasLeft()
        {
            Press(UiKey.Enter);
            Type("half a thought");
            Assert.IsNull(Press(UiKey.Escape));

            Assert.IsFalse(console.IsTyping);
            Assert.AreEqual("half a thought", console.Entry.Text);
            Assert.IsTrue(Shows("half a thought"));

            // retail: Enter comes back to the line with all of it selected, so that typing starts it over.
            Press(UiKey.Enter);
            Assert.IsTrue(console.Entry.AllSelected);
            Type("x");
            Assert.AreEqual("x", console.Entry.Text);
        }

        [TestMethod]
        public void Tab_GoesToTheLineAndBack()
        {
            Press(UiKey.Tab);
            Assert.IsTrue(console.IsTyping);
            Type("kept");

            Press(UiKey.Tab);
            Assert.IsFalse(console.IsTyping);

            // Tab selects nothing, so what is typed next goes on the end.
            Press(UiKey.Tab);
            Type("!");
            Assert.AreEqual("kept!", console.Entry.Text);
        }

        [TestMethod]
        public void UpAndDown_CallBackTheLinesSent()
        {
            foreach (var line in new[] { "one", "two", "three" })
            {
                Press(UiKey.Enter);
                Type(line);
                Press(UiKey.Enter);
            }

            Press(UiKey.Enter);

            Press(UiKey.Up);
            Assert.AreEqual("three", console.Entry.Text);
            Press(UiKey.Up);
            Press(UiKey.Up);
            Assert.AreEqual("one", console.Entry.Text);

            // retail: at the oldest line it stays there.
            Press(UiKey.Up);
            Assert.AreEqual("one", console.Entry.Text);

            Press(UiKey.Down);
            Assert.AreEqual("two", console.Entry.Text);
            Press(UiKey.Down);
            Assert.AreEqual("three", console.Entry.Text);

            // Past the newest is an empty line, and from there Up starts at the newest again.
            Press(UiKey.Down);
            Assert.AreEqual("", console.Entry.Text);
            Press(UiKey.Up);
            Assert.AreEqual("three", console.Entry.Text);

            // A line called back and sent again is one more line sent.
            Press(UiKey.Enter);
            CollectionAssert.AreEqual(new[] { "one", "two", "three", "three" }, console.History.ToArray());
        }

        [TestMethod]
        public void Down_WithNoLineCalledBack_EmptiesTheLine()
        {
            Press(UiKey.Enter);
            Type("never mind");
            Press(UiKey.Down);

            Assert.AreEqual("", console.Entry.Text);
        }

        [TestMethod]
        public void OnlyTheLastLinesSent_AreKept()
        {
            for (var i = 0; i < GameConsole.MostHistory + 5; i++)
            {
                Press(UiKey.Enter);
                Type("line " + i);
                Press(UiKey.Enter);
            }

            Assert.AreEqual(GameConsole.MostHistory, console.History.Count);
            Assert.AreEqual("line 5", console.History[0]);
            Assert.AreEqual("line 104", console.History[GameConsole.MostHistory - 1]);
        }

        [TestMethod]
        public void TheKeys_MoveTheCaretAndTakeCharactersAway()
        {
            Press(UiKey.Enter);
            Type("say hello  world");

            Press(UiKey.Left, control: true);
            Assert.AreEqual(11, console.Entry.Cursor);
            Press(UiKey.Left, control: true);
            Assert.AreEqual(4, console.Entry.Cursor);
            Press(UiKey.Right, control: true);
            Assert.AreEqual(11, console.Entry.Cursor);

            Press(UiKey.Home);
            Assert.AreEqual(0, console.Entry.Cursor);
            Press(UiKey.Delete);
            Press(UiKey.Right);
            Press(UiKey.Right);
            Press(UiKey.Backspace);
            Assert.AreEqual("a hello  world", console.Entry.Text);
            Assert.AreEqual(1, console.Entry.Cursor);

            // What is typed goes in at the caret.
            Type("h");
            Assert.AreEqual("ah hello  world", console.Entry.Text);

            Press(UiKey.End);
            Assert.AreEqual(15, console.Entry.Cursor);
        }

        [TestMethod]
        public void TheLine_TakesNoMoreThanItsLimit()
        {
            Press(UiKey.Enter);
            Type(new string('a', ChatEntry.MostCharacters + 20));

            Assert.AreEqual(ChatEntry.MostCharacters, console.Entry.Text.Length);
        }

        [TestMethod]
        public void TextIsShown_NewestAtTheBottom_AndWrappedToTheWidth()
        {
            console.Add("first", Theme.Text);
            console.Add("a line that is much too long to fit across the console and so goes on to a second row and a third "
                + "because there is a great deal of it to be written out in full", Theme.Good);
            Frame();

            var first = ui.Draw.Texts.First(run => run.Text == "first");
            var long1 = ui.Draw.Texts.First(run => run.Text.StartsWith("a line that is", StringComparison.Ordinal));
            var long2 = ui.Draw.Texts.Last(run => run.Text.EndsWith("in full", StringComparison.Ordinal));

            Assert.IsTrue(first.Y < long1.Y && long1.Y < long2.Y);
            Assert.AreEqual(Theme.Good, long2.Color);
        }

        [TestMethod]
        public void TextPastTheLimit_LosesItsOldestLines()
        {
            for (var i = 0; i < 400; i++)
                console.Add($"{i:D4} " + new string('x', 44), Theme.Text);

            var kept = console.Lines.Sum(line => line.Text.Length + 1);

            Assert.IsTrue(kept <= GameConsole.MostCharacters, $"{kept} characters are kept.");
            Assert.IsTrue(kept > GameConsole.CharactersKept - 2500);
            Assert.IsTrue(console.Lines[0].Text.StartsWith("0", StringComparison.Ordinal) && !console.Lines[0].Text.StartsWith("0000", StringComparison.Ordinal));
            Assert.IsTrue(console.Lines[console.Lines.Count - 1].Text.StartsWith("0399", StringComparison.Ordinal));
        }

        [TestMethod]
        public void TextThatComesWhileOlderTextIsRead_StaysBelow_AndAMarkSaysSo()
        {
            for (var i = 0; i < 40; i++)
                console.Add("line " + i, Theme.Text);

            Press(UiKey.Enter);
            Assert.IsTrue(Shows("line 39"));

            Press(UiKey.PageUp);
            var scrolled = console.Scroll;
            Assert.IsTrue(scrolled > 0);
            Assert.IsFalse(Shows("line 39"));
            Assert.IsFalse(Shows(GameConsole.MoreBelow));

            console.Add("something new", Theme.Text);
            Frame();
            Assert.AreEqual(scrolled + 1, console.Scroll);
            Assert.IsFalse(Shows("something new"));
            Assert.IsTrue(Shows(GameConsole.MoreBelow));

            // Control+Home is the oldest text, and Control+End the newest.
            Press(UiKey.Home, control: true);
            Assert.IsTrue(Shows("line 0"));

            Press(UiKey.End, control: true);
            Frame();
            Assert.AreEqual(0, console.Scroll);
            Assert.IsTrue(Shows("something new"));
            Assert.IsFalse(Shows(GameConsole.MoreBelow));

            // The wheel moves it too.
            console.TurnWheel(1);
            Frame();
            Assert.AreEqual(3, console.Scroll);
            Press(UiKey.PageDown);
            Assert.AreEqual(0, console.Scroll);
        }

        [TestMethod]
        public void Reset_ForgetsTheText_AndKeepsTheLinesSent()
        {
            console.Add("heard", Theme.Text);
            Press(UiKey.Enter);
            Type("said");
            Press(UiKey.Enter);
            Press(UiKey.Enter);
            Type("unsent");

            console.Reset();

            Assert.AreEqual(0, console.Lines.Count);
            Assert.AreEqual("", console.Entry.Text);
            Assert.IsFalse(console.IsTyping);
            Assert.AreEqual(1, console.History.Count);
        }

        private bool Shows(string text)
        {
            return ui.Draw.Texts.Any(run => run.Text.Contains(text, StringComparison.Ordinal));
        }

        private string Type(string text)
        {
            input.Typed.AddRange(text);
            return Frame();
        }

        private string Press(UiKey key, bool control = false, bool staysInChat = false)
        {
            input.Control = control;
            input.Keys.Add(key);
            var sent = Frame(staysInChat);
            input.Control = false;

            return sent;
        }

        private string Frame(bool staysInChat = false)
        {
            ui.Begin(input, 1280, 820, 0);
            var sent = console.Draw(ui, new RectF(12, 600, 640, 208), staysInChat);
            ui.End();
            input.EndFrame();

            return sent;
        }
    }
}
