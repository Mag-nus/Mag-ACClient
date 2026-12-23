using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class TextEditorTests
    {
        [TestMethod]
        public void WordMoves_FollowRetailWordRules()
        {
            var editor = new TextEditor();
            editor.SetText("one  two three");
            editor.MoveWordLeft();
            Assert.AreEqual(9, editor.CaretIndex);
            editor.MoveWordLeft();
            Assert.AreEqual(5, editor.CaretIndex);
            editor.MoveWordLeft();
            Assert.AreEqual(0, editor.CaretIndex);
            editor.MoveWordRight(extendSelection: true);
            Assert.AreEqual("one  ", editor.SelectedText);
        }

        [TestMethod]
        public void InsertText_KeepsLinesOnlyInMultiLineFieldsAndStopsAtTheLimit()
        {
            var editor = new TextEditor { MaxLength = 5 };
            editor.InsertText("ab\r\ncdefg");
            Assert.AreEqual("abcde", editor.Text);

            editor = new TextEditor { OneLine = false };
            editor.InsertText("ab\r\ncd");
            Assert.AreEqual("ab\ncd", editor.Text);

            editor = new TextEditor { DigitsOnly = true };
            editor.SetText("12");
            editor.SelectAll();
            editor.InsertText("x34");
            Assert.AreEqual("34", editor.Text);
        }

        [TestMethod]
        public void Edits_ReportOnlyRealChanges()
        {
            var edits = 0;
            var editor = new TextEditor { Edited = () => edits++ };
            editor.SetText("ab");
            editor.Delete();
            editor.MoveCaret(0);
            editor.Backspace();
            Assert.AreEqual(0, edits);
            editor.Delete();
            Assert.AreEqual("b", editor.Text);
            Assert.AreEqual(1, edits);
        }

        [TestMethod]
        public void ClickingInAField_PutsTheCaretThereAndEditsInTheMiddle()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            hud.ChatFocused = true;
            foreach (var c in "Helo there")
                hud.HandleChar(c);
            hud.BuildDrawList(new UiDrawList(), _ => (256, 256), null, _ => 1u);

            var chat = hud.FindElement(0x10000016u);
            hud.HandleMouseDown(chat.Bounds.X + 1, chat.Bounds.Y + chat.Bounds.Height / 2);
            hud.HandleMouseUp();
            Assert.AreEqual(0, hud.Chat.Input.CaretIndex);
            hud.HandleChatKey(ChatEditKey.Right);
            hud.HandleChatKey(ChatEditKey.Right);
            hud.HandleChar('l');
            Assert.AreEqual("Hello there", hud.Chat.InputText);
        }
    }
}
