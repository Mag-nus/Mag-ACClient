using System.Reflection;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class HudParityTests
    {
        [TestMethod]
        public void HitTest_MouseVisibleFalsePassesThroughContainerToChildrenOrWorld()
        {
            var container = new UiElement
            {
                ElementId = 1,
                AuthoredWidth = 400,
                AuthoredHeight = 300,
                MouseVisible = false
            };
            var child = new UiElement
            {
                ElementId = 2,
                AuthoredX = 10,
                AuthoredY = 10,
                AuthoredWidth = 50,
                AuthoredHeight = 30,
                MouseVisible = true
            };
            container.AddChild(child);
            container.Layout(new UiRect(0, 0, 400, 300), 400, 300);

            Assert.AreSame(child, container.HitTest(25, 20));
            Assert.IsNull(container.HitTest(200, 200));
        }

        [TestMethod]
        public void HudController_TooltipsRespectDelayExpiryAndMovementReset()
        {
            var hud = new HudController(loadRetailLayouts: false);
            hud.Layout(800, 600);
            hud.WorldHoverTooltip = "Holtburg Lifestone";

            hud.HandleMouseMove(400, 300);
            hud.Update(0.10);
            Assert.IsNull(hud.ActiveTooltipText);

            hud.Update(0.20);
            Assert.AreEqual("Holtburg Lifestone", hud.ActiveTooltipText);

            // Cursor movement >= 2 px clears tooltip and resets timer.
            hud.HandleMouseMove(405, 300);
            Assert.IsNull(hud.ActiveTooltipText);

            // Tooltip expires after 10 seconds idle.
            hud.Update(0.30);
            Assert.AreEqual("Holtburg Lifestone", hud.ActiveTooltipText);
            hud.Update(10.0);
            Assert.IsNull(hud.ActiveTooltipText);

            // A dialog that lets clicks through hides only what is under it, and one that blocks them hides everything.
            hud.ShowConfirmation(ConfirmationType.Fellowship, 42u, "Join fellowship?");
            hud.HandleMouseMove(10, 10);
            hud.Update(0.30);
            Assert.AreEqual("Holtburg Lifestone", hud.ActiveTooltipText);
            hud.RespondToConfirmation(false);
            hud.ShowPopupNotice("Wait", modal: true);
            hud.Update(0.30);
            Assert.IsNull(hud.ActiveTooltipText);
        }

        [TestMethod]
        public void HudController_ScreenNoticeRowsExpireByTheLayout()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("retail dats not found");
            var hud = new HudController(loadRetailLayouts: true);
            for (var i = 1; i <= 6; i++)
                hud.AddScreenNotice($"Notice {i}");

            Assert.AreEqual(4, hud.ScreenNotices.Count);
            Assert.AreSame(hud.ScreenNotices[0].Row, hud.ScreenNotices[0].Row.Parent.Children[0]);
            var list = hud.ScreenNotices[0].Row.Parent;

            hud.Update(4.9);
            Assert.AreEqual(4, list.Children.Count);
            hud.Update(0.2);
            Assert.AreEqual(0, hud.ScreenNotices.Count);
            Assert.AreEqual(0, list.Children.Count);
        }

        [TestMethod]
        public void HudController_ScreenNoticesStackAndExpire()
        {
            var hud = new HudController(loadRetailLayouts: false);
            for (var i = 1; i <= 7; i++)
                hud.AddScreenNotice($"Notice {i}");

            // Four lines, newest on top, and a repeat of the top one adds nothing.
            hud.AddScreenNotice("Notice 7");
            Assert.AreEqual(4, hud.ScreenNotices.Count);
            Assert.AreEqual("Notice 7", hud.ScreenNotices[0].Text);
            Assert.AreEqual("Notice 4", hud.ScreenNotices[3].Text);

            hud.Update(4.5);
            Assert.AreEqual(4, hud.ScreenNotices.Count);
            // The repeat starts the time of the top one again.
            hud.AddScreenNotice("Notice 7");
            hud.Update(0.6);
            Assert.AreEqual(1, hud.ScreenNotices.Count);
            hud.Update(4.5);
            Assert.AreEqual(0, hud.ScreenNotices.Count);
            // Faded notices stay readable.
            Assert.AreEqual(9, hud.NoticeHistory.Count);
        }

        [TestMethod]
        public void HudController_ConfirmationDialogHandlesAcceptDeclineAndCancel()
        {
            var hud = new HudController(loadRetailLayouts: false);
            hud.Layout(800, 600);

            ConfirmationType? lastType = null;
            uint lastContext = 0;
            bool? lastAccepted = null;
            hud.ConfirmationResponded = (t, c, a) =>
            {
                lastType = t;
                lastContext = c;
                lastAccepted = a;
            };

            hud.ShowConfirmation(ConfirmationType.Fellowship, 42u, "Join fellowship?");
            Assert.IsTrue(hud.HasActiveConfirmation);
            Assert.IsFalse(hud.ContainsPoint(10, 10), "A fellowship request must not block clicks beside it.");
            Assert.IsFalse(hud.AnyTextInputFocused, "A request must not take the movement keys.");

            // Enter and Escape don't answer a request.
            hud.HandleChar('\r');
            hud.HandleChar('\x1B');
            Assert.IsTrue(hud.HasActiveConfirmation);
            hud.RespondToConfirmation(true);
            Assert.IsFalse(hud.HasActiveConfirmation);
            Assert.AreEqual(ConfirmationType.Fellowship, lastType);
            Assert.AreEqual(42u, lastContext);
            Assert.AreEqual(true, lastAccepted);

            hud.ShowConfirmation(ConfirmationType.SwearAllegiance, 99u, "Swear allegiance?");
            hud.RespondToConfirmation(false);
            Assert.AreEqual(99u, lastContext);
            Assert.AreEqual(false, lastAccepted);

            // Server cancel matches both ConfirmationType and ContextId, and queued confirmations advance cleanly.
            lastAccepted = null;
            hud.ShowConfirmation(ConfirmationType.CraftInteraction, 123u, "Craft item?");
            hud.ShowConfirmation(ConfirmationType.Yes_No, 124u, "Second prompt?");
            hud.CancelConfirmation(ConfirmationType.Fellowship, 123u); // wrong type -> ignored
            Assert.IsTrue(hud.HasActiveConfirmation);
            hud.CancelConfirmation(ConfirmationType.CraftInteraction, 123u); // removes first, reveals second
            Assert.IsTrue(hud.HasActiveConfirmation);
            Assert.IsTrue(hud.ContainsPoint(10, 10), "A gameplay question blocks every click.");

            // A server popup opens on top of the unanswered question.
            hud.ShowPopupNotice("Popup");
            Assert.AreEqual("Popup", hud.ActiveConfirmationText);
            hud.RespondToConfirmation(true);
            Assert.AreEqual("Second prompt?", hud.ActiveConfirmationText);
            hud.RespondToConfirmation(true);
            Assert.AreEqual(ConfirmationType.Yes_No, lastType);
            Assert.AreEqual(124u, lastContext);
            Assert.AreEqual(true, lastAccepted);
            Assert.IsFalse(hud.HasActiveConfirmation);
        }

        [TestMethod]
        public void ClientPreferencesStore_RoundTripsSectionsAndPreservesNetKeys()
        {
            var ini = new[]
            {
                "[Net]",
                "UserSpecifiedPort=9005",
                "ComputeUniquePort=False",
                "BindInterface=10.1.0.0/16",
                "",
                "[Misc]",
                "TooltipEnable=False",
                "TooltipDelay=0.50",
                "",
                "[Input]",
                "InvertMouseLookYAxis=True",
                "UseMouseTurning=True",
                "",
                "[UI]",
                "ChatFontFace=PalatinoLinotype",
                "ChatFontSize=Small",
                "CustomUnknownKey=KeepMe"
            };

            var prefs = ClientPreferencesStore.Parse(ini);
            Assert.AreEqual(9005, prefs.UserSpecifiedPort);
            Assert.IsFalse(prefs.ComputeUniquePort);
            Assert.AreEqual("10.1.0.0/16", prefs.BindInterface);
            Assert.IsFalse(prefs.ShowTooltips);
            Assert.AreEqual(0.5f, prefs.TooltipDelay, 0.001f);
            Assert.IsTrue(prefs.InvertMouseY);
            Assert.IsTrue(prefs.TurnWithTheMouse);
            Assert.AreEqual("PalatinoLinotype", prefs.ChatFontFace);
            Assert.AreEqual("Palatino Linotype", prefs.ChatFontFaceLabel);
            Assert.AreEqual(1, prefs.ChatFontSize);

            prefs.FieldOfView = 105f;
            prefs.ChatFontFace = "Times New Roman";
            prefs.ChatFontSize = 4;

            var reparsed = ClientPreferencesStore.Parse(prefs.Serialize().Split('\n'));
            Assert.AreEqual(9005, reparsed.UserSpecifiedPort);
            Assert.AreEqual("10.1.0.0/16", reparsed.BindInterface);
            Assert.AreEqual(105f, reparsed.FieldOfView, 0.01f);
            Assert.AreEqual("TimesNewRoman", reparsed.GetString("UI", "ChatFontFace"));
            Assert.AreEqual("XL", reparsed.GetString("UI", "ChatFontSize"));
            Assert.IsNull(reparsed.GetString("Chat", "FontSize", null));
            Assert.AreEqual("KeepMe", reparsed.GetString("UI", "CustomUnknownKey"));
            Assert.IsFalse(reparsed.ShowTooltips);
            Assert.IsTrue(reparsed.InvertMouseY);
        }

        [TestMethod]
        public void LogoutQuestion_IsAskedOnceAtATime()
        {
            var hud = new HudController(loadRetailLayouts: false);
            var left = 0;
            hud.LeaveWorldRequested += () => left++;
            var ask = typeof(HudController).GetMethod("RequestLogoffWithConfirmation", BindingFlags.NonPublic | BindingFlags.Instance);

            ask.Invoke(hud, null);
            ask.Invoke(hud, null);
            hud.RespondToConfirmation(false);
            Assert.IsFalse(hud.HasActiveConfirmation);

            ask.Invoke(hud, null);
            hud.RespondToConfirmation(true);
            Assert.AreEqual(1, left);
        }

        [TestMethod]
        public void Wheel_ScrollsSidewaysListsToo()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var hud = new HudController();
            object Get(string field) => typeof(HudController).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(hud);
            foreach (var field in new[] { "invItemGridEl", "spellbookListEl", "journalNotesEntryEl", "examineInscriptionEl",
                "vendorStockListEl", "vendorStockScrollEl", "vendorBuyListEl", "vendorSellListEl",
                "groundItemsEl", "groundItemsScrollEl", "salvageItemsListEl", "slumlordBuyListEl", "slumlordMaintListEl",
                "tradePartnerListEl", "tradeSelfListEl" })
                Assert.IsNotNull(((UiElement)Get(field)).Scrolled, field);
            Assert.IsNotNull(((UiElement[])Get("spellbarTabLists"))[0].Scrolled, "spellbarTabLists");
        }

        [TestMethod]
        public void TimedConfirmation_RewritesItsMessageWithTheWholeSecondsLeft()
        {
            var hud = new HudController(loadRetailLayouts: false);
            var written = new System.Collections.Generic.List<int>();
            var accepted = true;
            hud.ShowLocalConfirmation("10", a => accepted = a, autoCancelSeconds: 10.0, timedText: seconds =>
            {
                written.Add(seconds);
                return seconds.ToString();
            });

            hud.Update(0.5);
            hud.Update(0.25);
            hud.Update(1.0);
            CollectionAssert.AreEqual(new[] { 9, 8 }, written);

            hud.Update(10.0);
            Assert.IsFalse(accepted);
        }

        [TestMethod]
        public void Tooltip_IsTheLayoutBoxGrownToItsTextAndStaysPut()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            UiFont font = null;
            UiFont GetFont(uint id) => font ??= UiFont.LoadFromDat(id, _ => (256, 256));
            var clip = new UiRect(0, 0, 800, 600);
            var tooltip = new RetailTooltip();
            var owner = UiElement.FromLayoutChild(HudController.LayoutMainHud, 0x1000049Au);
            void Draw(string text, int x, int y) => tooltip.Draw(new UiDrawList(), owner, text, x, y, 800, 600, _ => (32, 32), GetFont, clip);

            Draw("Tip", 100, 100);
            var text = tooltip.Root.FindById(tooltip.Root.TooltipTextId);
            var (width, height) = font.Measure("Tip");
            Assert.AreEqual(132, tooltip.Root.Bounds.X);
            Assert.AreEqual(132, tooltip.Root.Bounds.Y);
            Assert.AreEqual(width + text.MarginLeft + text.MarginRight, text.Bounds.Width);
            Assert.AreEqual(height + text.MarginTop + text.MarginBottom, text.Bounds.Height);
            Assert.AreEqual(text.Bounds.Width + 4, tooltip.Root.Bounds.Width);

            Draw("Tip", 200, 200);
            Assert.AreEqual(132, tooltip.Root.Bounds.X);

            Draw(string.Join(" ", System.Linq.Enumerable.Repeat("words", 40)), 790, 590);
            Assert.IsTrue(tooltip.Root.FindById(tooltip.Root.TooltipTextId).Bounds.Width <= 256);
            Assert.AreEqual(800, tooltip.Root.Bounds.Right);
            Assert.AreEqual(600, tooltip.Root.Bounds.Bottom);

            Draw(null, 0, 0);
            Assert.IsNull(tooltip.Root);
        }

        [TestMethod]
        public void UnreadArrowBlinksThenHides_AndSelectionFlashesItsFrame()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            void Step(double dt = 0.01)
            {
                hud.Update(dt);
                hud.BuildDrawList(new UiDrawList(), _ => (32, 32), _ => null);
            }

            var arrow = hud.FindElement(0x1000048Cu);
            Step();
            Assert.IsFalse(arrow.Visible);
            for (var i = 0; i < 30; i++)
                hud.Chat.AddMessage("line " + i);
            hud.Chat.ActiveTab.Scroll.Measure(480, 16, 80);
            hud.Chat.ActiveTab.Scroll.MoveTo(320);
            Step();
            Assert.IsFalse(arrow.Visible);
            hud.Chat.AddMessage("below");
            Step();
            Assert.IsTrue(arrow.Visible);
            for (var i = 0; i < 7; i++)
                Step(0.5);
            Assert.IsFalse(arrow.Visible);

            var frame = hud.FindElement(0x100001A0u);
            hud.TargetName = "Drudge";
            hud.SetSelectedItemDetails(0x80000001u, 1);
            Step();
            Assert.AreEqual(0x06001937u, frame.ImageTextureId);
            Step(0.3);
            Assert.AreEqual(0u, frame.ImageTextureId);
            hud.SetSelectedItemDetails(0x80000002u, 5);
            Step();
            Assert.AreEqual(0x06004CF4u, frame.ImageTextureId);
            Step(0.3);
            Assert.AreEqual(0u, frame.ImageTextureId);
        }

        [TestMethod]
        public void ChatMenuOpensUpwardInTwoColumns_AndClosesOnAClickElsewhere()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            hud.BuildDrawList(new UiDrawList(), _ => (32, 32), _ => null);
            var button = hud.FindElement(0x10000014u);
            hud.ToggleTalkFocusDropdown();
            var popup = hud.FindElement(0x1000001Cu);
            var rows = hud.FindElement(0x1000001Du).Children;
            Assert.AreEqual(382, popup.Bounds.Width);
            Assert.AreEqual(button.Bounds.Y, popup.Bounds.Bottom);
            var linesPerColumn = (rows.Count + 1) / 2;
            Assert.AreEqual(2 + 17 * linesPerColumn, popup.Bounds.Height);
            Assert.AreEqual(rows[0].Bounds.X + 191, rows[1].Bounds.X, "The rows fill from left to right.");
            Assert.AreEqual(rows[0].Bounds.Y + 17, rows[2].Bounds.Y);

            hud.HandleMouseDown(900, 100);
            Assert.IsFalse(hud.HasOpenDropdown);
            Assert.IsNull(hud.FindElement(0x1000001Cu));
        }
    }
}
