using System;
using System.IO;
using System.Linq;
using System.Text;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class HelpWindowTests
    {
        private string gameFolder;

        [TestInitialize]
        public void WriteHelpFiles()
        {
            gameFolder = Directory.CreateTempSubdirectory().FullName;
            var help = Directory.CreateDirectory(Path.Combine(gameFolder, "helpcontent")).FullName;

            File.WriteAllText(Path.Combine(help, "ac-help.ksml"), """
                <?xml version="1.0"?>
                <ksml><head><meta name="Region#0x0" content="0,0,255,383"/></head><body>
                  <radiobutton text="Contents" checked="true" href="helpcontent/tab.ksml"/>
                  <iframe left="11" top="67" width="230" height="280"/>
                </body></ksml>
                """);
            File.WriteAllText(Path.Combine(help, "tab.ksml"), """
                <ksml><body><treeview left="15" top="18" width="202" height="252">
                  <option value="Book.ksml"><text text="Book"/><option value="Leaf.ksml"><text text="Leaf"/></option></option>
                </treeview></body></ksml>
                """);
            File.WriteAllText(Path.Combine(help, "ac-help-content.ksml"), """
                <ksml><head><meta name="Region#0x0" content="257,0,512,383"/></head><body>
                  <iframe left="16" top="82" width="220" height="254"/>
                </body></ksml>
                """, Encoding.Unicode);
            File.WriteAllText(Path.Combine(help, "book.ksml"), "<ksml><body>One & two</body></ksml>");
        }

        [TestCleanup]
        public void DeleteHelpFiles() => Directory.Delete(gameFolder, recursive: true);

        [TestMethod]
        public void PageWrapsWordsAndKeepsBoldAndLinks()
        {
            var body = HelpFolder.Parse("<body><h2>Head</h2><br/>aaa <b>bbb</b>\r\n   ccc <a href=\"x.ksml\">ddd</a><ul><li>item</li></ul></body>");

            // every character is 10 px wide
            var lines = HelpPageLayout.Build(body, 100, text => text.Length * 10);

            CollectionAssert.AreEqual(new[] { "Head", "", "aaa|bbb", "ccc|ddd", "\u2022|item" },
                lines.Select(line => string.Join("|", line.Select(run => run.Text))).ToArray());
            Assert.IsTrue(lines[2][1].Bold);
            Assert.AreEqual("x.ksml", lines[3][1].Link);
        }

        [TestMethod]
        public void TreeRowOpensItsPageBesideTheTabs()
        {
            var help = new HelpWindow(() => gameFolder);
            Assert.IsTrue(help.Open());
            Draw(help);
            Assert.IsFalse(help.Contains(300, 100), "the page window shows only once a page is chosen");

            // the first row of the tree: the frame's place plus the tree's
            Assert.IsTrue(help.HandleMouseDown(40, 90));
            help.HandleMouseUp();
            Draw(help);

            Assert.IsTrue(help.Contains(300, 100));
            Assert.IsTrue(help.Open(), "F1 again opens a fresh window");
            Draw(help);
            Assert.IsFalse(help.Contains(300, 100));
        }

        [TestMethod]
        public void NoHelpFolderOpensNothing()
        {
            var help = new HelpWindow(() => Path.Combine(gameFolder, "missing"));

            Assert.IsFalse(help.Open());
            Assert.IsFalse(help.IsOpen);
        }

        [TestMethod]
        public void FocusedHelpTakesTheKeys()
        {
            var help = Path.Combine(gameFolder, "helpcontent");
            WritePicture(Path.Combine(help, "box.bmp"), 100, 20);
            File.WriteAllText(Path.Combine(help, "tab.ksml"),
                "<ksml><body><editbox left=\"15\" top=\"0\" background=\"box.bmp\"/><listbox left=\"15\" top=\"30\" width=\"202\" height=\"200\"/></body></ksml>");
            var window = new HelpWindow(() => gameFolder);
            Assert.IsTrue(window.Open());
            Draw(window);
            Assert.IsTrue(window.HasFocus, "opening it gives it the keyboard");
            Assert.IsTrue(window.HandleEditKey(ChatEditKey.Enter));
            Assert.IsFalse(window.HandleChar('a'), "what is typed reaches the game's field too");

            Assert.IsFalse(window.HandleMouseDown(900, 700));
            Assert.IsFalse(window.HandleEditKey(ChatEditKey.Enter), "a press outside gives the keys back");

            window.HandleMouseDown(40, 75);
            window.PasteText("abc");

            Assert.IsTrue(window.HandleEditKey(ChatEditKey.Enter));
            Assert.IsTrue(window.HandleEditKey(ChatEditKey.SelectAll));
            Assert.AreEqual("abc", window.CopySelectedText(cut: true));
            Assert.IsTrue(window.HandleChar('\x1B'));
            Assert.IsFalse(window.WantsKeyboard, "Escape leaves the box");
            Assert.IsTrue(window.HasFocus);
        }

        [TestMethod]
        public void BadRegionStillOpens()
        {
            var main = Path.Combine(gameFolder, "helpcontent", "ac-help.ksml");
            File.WriteAllText(main, File.ReadAllText(main).Replace("0,0,255,383", "0,0,x"));

            Assert.IsTrue(new HelpWindow(() => gameFolder).Open());
        }

        // a blank 24 bit bitmap
        private static void WritePicture(string path, int width, int height)
        {
            var pixels = (width * 3 + 3) / 4 * 4 * height;
            using var writer = new BinaryWriter(File.Create(path));
            writer.Write((ushort)0x4D42);
            writer.Write(54 + pixels);
            writer.Write(0);
            writer.Write(54);
            writer.Write(40);
            writer.Write(width);
            writer.Write(height);
            writer.Write((ushort)1);
            writer.Write((ushort)24);
            writer.Write(new byte[24 + pixels]);
        }

        private static void Draw(HelpWindow help) =>
            help.Draw(new UiDrawList(), 1024, 768, _ => (0, 0), _ => null, new UiRect(0, 0, 1024, 768));
    }
}
