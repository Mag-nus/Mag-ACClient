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
        }

        [TestMethod]
        public void HudController_ScreenNoticesStackAndExpire()
        {
            var hud = new HudController(loadRetailLayouts: false);
            for (var i = 1; i <= 7; i++)
                hud.AddScreenNotice($"Notice {i}", durationSeconds: 5.0);

            // Stack caps at 5 newest notices.
            Assert.AreEqual(5, hud.ScreenNotices.Count);
            Assert.AreEqual("Notice 3", hud.ScreenNotices[0].Text);
            Assert.AreEqual("Notice 7", hud.ScreenNotices[4].Text);

            hud.Update(4.5);
            Assert.AreEqual(5, hud.ScreenNotices.Count);
            hud.Update(0.6);
            Assert.AreEqual(0, hud.ScreenNotices.Count);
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
            Assert.IsTrue(hud.ContainsPoint(10, 10));

            // Enter accepts.
            Assert.IsTrue(hud.HandleChar('\r'));
            Assert.IsFalse(hud.HasActiveConfirmation);
            Assert.AreEqual(ConfirmationType.Fellowship, lastType);
            Assert.AreEqual(42u, lastContext);
            Assert.AreEqual(true, lastAccepted);

            // Escape declines.
            hud.ShowConfirmation(ConfirmationType.SwearAllegiance, 99u, "Swear allegiance?");
            Assert.IsTrue(hud.HandleChar('\x1B'));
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
            Assert.IsTrue(hud.HandleChar('\r'));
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
    }
}
