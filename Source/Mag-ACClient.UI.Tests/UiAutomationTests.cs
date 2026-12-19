using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.UI;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class UiAutomationTests
    {
        private sealed class FakeScreen : IUiScreen
        {
            public bool RetailLayoutsLoaded => true;
            public Action<uint, uint> UiSoundTriggered { get; set; }
            public UiElement RootElement { get; init; }
            public IReadOnlyList<UiElement> InteractiveElements { get; init; } = Array.Empty<UiElement>();
            public void Layout(int width, int height) => RootElement?.Layout(new UiRect(0, 0, width, height), width, height);
            public void BuildDrawList(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> fontResolver = null, Func<Assets.ItemIconSpec, uint> iconResolver = null) { }
            public bool HandleMouseDown(int x, int y) => false;
            public void HandleMouseUp() { }
            public void HandleMouseMove(int x, int y) { }
            public bool HandleScroll(int x, int y, int delta) => false;
            public bool HandleChar(char c) => false;
        }

        [TestMethod]
        public void ParseScript_HandlesCommentsQuotesAndHexIds()
        {
            const string script = """
                # Comment line
                wait_phase CharacterSelect 15000
                click_element 0x100003A1
                type "Hello Dereth"
                assert_element 0x100003C4 text_contains="ALUVIANS"
                screenshot chargen.png
                exit
                """;

            var steps = UiAutomation.ParseScript(script);
            Assert.AreEqual(6, steps.Count);
            Assert.AreEqual("wait_phase", steps[0].Command);
            CollectionAssert.AreEqual(new[] { "CharacterSelect", "15000" }, steps[0].Args);
            Assert.IsTrue(UiAutomation.TryParseElementId(steps[1].Args[0], out var id));
            Assert.AreEqual(0x100003A1u, id);
            Assert.AreEqual("Hello Dereth", steps[2].Args[0]);
            Assert.AreEqual("text_contains=ALUVIANS", steps[3].Args[1]);
        }

        [TestMethod]
        public void FindUnreachableElements_DetectsBlockingOverlayAndPassesWhenTransparent()
        {
            var root = new UiElement { ElementId = 1, AuthoredWidth = 800, AuthoredHeight = 600, MouseVisible = false };
            var btn = new UiElement { ElementId = 0x100003C7u, Type = 1u, AuthoredX = 68, AuthoredY = 553, AuthoredWidth = 47, AuthoredHeight = 44, UiReadOrder = 1, MouseVisible = true };
            var overlay = new UiElement { ElementId = 0x100003D0u, Type = 3u, AuthoredX = 0, AuthoredY = 0, AuthoredWidth = 800, AuthoredHeight = 600, UiReadOrder = 2, MouseVisible = true };
            root.AddChild(btn);
            root.AddChild(overlay);
            var screen = new FakeScreen { RootElement = root, InteractiveElements = new[] { btn } };
            screen.Layout(800, 600);

            var blocked = UiAutomation.FindUnreachableElements(screen);
            Assert.AreEqual(1, blocked.Count);
            Assert.AreEqual(0x100003C7u, blocked[0].ElementId);
            Assert.AreEqual(0x100003D0u, blocked[0].HitElementId);

            overlay.MouseVisible = false;
            var clear = UiAutomation.FindUnreachableElements(screen);
            Assert.AreEqual(0, clear.Count);
        }

        [TestMethod]
        public void FindTextOverflows_DetectsUnclippedSpillAndIgnoresClipped()
        {
            var datFont = new ACE.DatLoader.FileTypes.Font
            {
                Id = 0x40000000u,
                MaxCharWidth = 8,
                MaxCharHeight = 16
            };
            var font = new UiFont(datFont, 128, 128);
            var root = new UiElement { ElementId = 1, AuthoredWidth = 400, AuthoredHeight = 300, MouseVisible = false };
            var box = new UiElement
            {
                ElementId = 0x100003C4u,
                AuthoredX = 10,
                AuthoredY = 10,
                AuthoredWidth = 100,
                AuthoredHeight = 32,
                Text = "Line one\nLine two\nLine three\nLine four",
                ClipChildren = false
            };
            root.AddChild(box);
            var screen = new FakeScreen { RootElement = root };
            screen.Layout(400, 300);

            var overflows = UiAutomation.FindTextOverflows(screen, _ => font);
            Assert.AreEqual(1, overflows.Count);
            Assert.AreEqual(0x100003C4u, overflows[0].ElementId);
            Assert.IsTrue(overflows[0].MeasuredHeight > overflows[0].AvailableHeight);

            box.ClipChildren = true;
            Assert.AreEqual(0, UiAutomation.FindTextOverflows(screen, _ => font).Count);
        }
    }
}
