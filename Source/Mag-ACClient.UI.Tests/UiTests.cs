using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader.FileTypes;

using Mag_ACClient.UI;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class UiTests
    {
        [TestMethod]
        public void UiAnchor_ResolvesFixedFollowCenterAndProportionalEdges()
        {
            // Far-right anchored (leftEdge=2, rightEdge=1): shifts by +480 when width grows 800 -> 1280.
            var farRight = UiAnchor.Resolve(700, 10, 80, 40, leftEdge: 2, topEdge: 1, rightEdge: 1, bottomEdge: 0, 800, 600, 1280, 720);
            Assert.AreEqual(1180, farRight.X);
            Assert.AreEqual(80, farRight.Width);
            Assert.AreEqual(10, farRight.Y);
            Assert.AreEqual(40, farRight.Height);

            // Centered (leftEdge=3, rightEdge=3): stays centered in 1280.
            var centered = UiAnchor.Resolve(300, 20, 200, 30, leftEdge: 3, topEdge: 1, rightEdge: 3, bottomEdge: 0, 800, 600, 1280, 720);
            Assert.AreEqual(540, centered.X);
            Assert.AreEqual(200, centered.Width);

            // Stretch across width (leftEdge=1, rightEdge=1): grows by +480.
            var stretch = UiAnchor.Resolve(10, 10, 780, 20, leftEdge: 1, topEdge: 1, rightEdge: 1, bottomEdge: 0, 800, 600, 1280, 720);
            Assert.AreEqual(10, stretch.X);
            Assert.AreEqual(1260, stretch.Width);
        }

        [TestMethod]
        public void UiFont_HandlesSignedKerningOffsetsAndBackgroundOutline()
        {
            var font = MakeTestFont(fgTex: 0x06000010u, bgTex: 0x06000011u, hBefore: -1, width: 8, height: 10, hAfter: 2, vBefore: 1, border: 1);
            var uiFont = new UiFont(font, 64, 64, 64, 64);

            // Advance = -1 + 8 + 2 = 9 per char -> "AA" = 18 px wide.
            var (w, h) = uiFont.Measure("AA");
            Assert.AreEqual(18, w);
            Assert.AreEqual(12, h);

            var list = new UiDrawList();
            uiFont.EmitText(list, "A", 10, 20, 100, UiColor.White, UiColor.Black, new UiRect(0, 0, 200, 200));
            // 1 background outline quad + 1 foreground quad.
            Assert.AreEqual(2, list.Quads.Count);
            Assert.AreEqual(0x06000011u, list.Quads[0].TextureId);
            Assert.AreEqual(new UiRect(8, 20, 10, 12), list.Quads[0].Dest);
            Assert.AreEqual(0x06000010u, list.Quads[1].TextureId);
            Assert.AreEqual(new UiRect(9, 21, 8, 10), list.Quads[1].Dest);
        }

        [TestMethod]
        public void UiElement_LowerZLevelIsFrontmostForHitTestAndDrawnLast()
        {
            var root = new UiElement { AuthoredWidth = 200, AuthoredHeight = 200 };
            var back = new UiElement { ElementId = 1, AuthoredWidth = 100, AuthoredHeight = 100, ZLevel = 5, BackgroundColor = UiColor.Black };
            var front = new UiElement { ElementId = 2, AuthoredWidth = 100, AuthoredHeight = 100, ZLevel = -1, BackgroundColor = UiColor.White };
            root.AddChild(back);
            root.AddChild(front);
            root.Layout(new UiRect(0, 0, 200, 200), 200, 200);

            Assert.AreSame(front, root.HitTest(50, 50));

            var list = new UiDrawList();
            root.EmitDraws(list, _ => (0, 0), _ => null, new UiRect(0, 0, 200, 200));
            Assert.AreEqual(2, list.Quads.Count);
            // Back (ZLevel 5) drawn first, Front (ZLevel -1) drawn last (on top).
            Assert.AreEqual(UiColor.Black, list.Quads[0].Color);
            Assert.AreEqual(UiColor.White, list.Quads[1].Color);

            // Equal ZLevel siblings: later sibling drawn on top and hit-tested first.
            var siblingA = new UiElement { ElementId = 3, AuthoredWidth = 100, AuthoredHeight = 100, ZLevel = -1 };
            var siblingB = new UiElement { ElementId = 4, AuthoredWidth = 100, AuthoredHeight = 100, ZLevel = -1 };
            root.AddChild(siblingA);
            root.AddChild(siblingB);
            root.Layout(new UiRect(0, 0, 200, 200), 200, 200);
            Assert.AreSame(siblingB, root.HitTest(50, 50));
        }

        [TestMethod]
        public void HudController_RoutesTabClicksChatInputAndPanelDrag()
        {
            var hud = new HudController(loadRetailLayouts: false);
            hud.Layout(800, 600);

            // Click Spellbook tab (tab index 2 at dock X=538 + 4 + 2*48 = 638, Y=340 + 4 = 344).
            Assert.IsTrue(hud.HandleMouseDown(650, 350));
            hud.HandleMouseUp();
            Assert.AreEqual(HudPanelTab.Spellbook, hud.ActiveTab);

            // Submit chat line via input box.
            string submitted = null;
            hud.ChatSubmitted = s => submitted = s;
            Assert.IsTrue(hud.HandleMouseDown(50, 570));
            hud.HandleMouseUp();
            Assert.IsTrue(hud.ChatFocused);
            foreach (var c in "hello\r")
                Assert.IsTrue(hud.HandleChar(c));
            Assert.AreEqual("hello", submitted);
            Assert.AreEqual(1, hud.ChatLines.Count);
        }

        private static Font MakeTestFont(uint fgTex, uint bgTex, sbyte hBefore, byte width, byte height, sbyte hAfter, sbyte vBefore, uint border)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write(0x40000001u); // Id
                w.Write(12u);         // MaxCharHeight
                w.Write(10u);         // MaxCharWidth
                w.Write(1u);          // NumCharacters
                w.Write((ushort)'A'); // Unicode
                w.Write((ushort)4);   // OffsetX
                w.Write((ushort)4);   // OffsetY
                w.Write(width);
                w.Write(height);
                w.Write(unchecked((byte)hBefore));
                w.Write(unchecked((byte)hAfter));
                w.Write(unchecked((byte)vBefore));
                w.Write(border);      // NumHorizontalBorderPixels
                w.Write(border);      // NumVerticalBorderPixels
                w.Write(10u);         // BaselineOffset
                w.Write(fgTex);
                w.Write(bgTex);
            }
            ms.Position = 0;
            using var r = new BinaryReader(ms);
            var font = new Font();
            font.Unpack(r);
            return font;
        }
    }
}
