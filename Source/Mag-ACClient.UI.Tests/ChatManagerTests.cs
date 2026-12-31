using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class ChatManagerTests
    {
        [TestMethod]
        public void Logging_WritesTheMarkUpAndCountsIt()
        {
            var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            var chat = new ChatManager();
            Assert.IsTrue(chat.StartLogging(path));
            try
            {
                var name = new string('n', 1100);
                chat.AddMessage($@"<Tell:IIDString:1:{name}>{name}<\Tell> says, ""hi""", ChatMessageType.Speech);
                chat.StopLogging();

                // Short on screen, but too long with its mark-up: the log has the line, the screen only the notice, which is logged too.
                Assert.AreEqual(1, chat.Tabs[0].Lines.Count);
                StringAssert.StartsWith(chat.Tabs[0].Lines[0].Text, "Wrote long string (");
                var logged = File.ReadAllLines(path);
                Assert.AreEqual(2, logged.Length);
                StringAssert.StartsWith(logged[0], "<Tell:IIDString:1:");
                Assert.AreEqual(chat.Tabs[0].Lines[0].Text, logged[1]);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [TestMethod]
        public void GetChannelColor_MatchesRetailEor34EntryPalette()
        {
            Assert.AreEqual(new UiColor(0x80, 0xFF, 0x7F, 0xFF), ChatManager.GetChannelColor(ChatMessageType.Broadcast));
            Assert.AreEqual(new UiColor(0xFF, 0xFF, 0xFF, 0xFF), ChatManager.GetChannelColor(ChatMessageType.Speech));
            Assert.AreEqual(new UiColor(0xFF, 0xFF, 0x3F, 0xFF), ChatManager.GetChannelColor(ChatMessageType.Tell));
            Assert.AreEqual(new UiColor(0xD2, 0xD2, 0x64, 0xFF), ChatManager.GetChannelColor(ChatMessageType.OutgoingTell));
            Assert.AreEqual(new UiColor(0xFF, 0x7F, 0xFF, 0xFF), ChatManager.GetChannelColor(ChatMessageType.System));
            Assert.AreEqual(new UiColor(0xFF, 0x3F, 0x3F, 0xFF), ChatManager.GetChannelColor(ChatMessageType.Combat));
            Assert.AreEqual(new UiColor(0x3F, 0xBF, 0xFF, 0xFF), ChatManager.GetChannelColor(ChatMessageType.Magic));
            Assert.AreEqual(new UiColor(0xD2, 0xD2, 0xC8, 0xFF), ChatManager.GetChannelColor(ChatMessageType.Emote));
            Assert.AreEqual(new UiColor(0x3F, 0xDC, 0xDC, 0xFF), ChatManager.GetChannelColor(ChatMessageType.Advancement));
            Assert.AreEqual(new UiColor(0xEE, 0x92, 0x1E, 0xFF), ChatManager.GetChannelColor(ChatMessageType.Allegiance));
            Assert.AreEqual(new UiColor(0xF5, 0x75, 0x72, 0xFF), ChatManager.GetChannelColor(ChatMessageType.CombatSelf));
            Assert.AreEqual(new UiColor(0xFF, 0x00, 0x00, 0xFF), ChatManager.GetChannelColor(ChatManager.TransientNoticeChannel));
        }

        [TestMethod]
        public void ParseMarkup_StripsTellAndExamineTagsAndExtractsTarget()
        {
            var (display, target) = ChatManager.ParseMarkup(@"<Tell:IIDString:50001234:Aldric>Aldric<\Tell> tells you, ""Meet at Holtburg""");
            Assert.AreEqual(@"Aldric tells you, ""Meet at Holtburg""", display);
            Assert.AreEqual("Aldric", target);

            var (examText, examTarget) = ChatManager.ParseMarkup(@"You picked up <Examine:IIDString:80000010:Pyreal>Pyreal<\Examine>.");
            Assert.AreEqual("You picked up Pyreal.", examText);
            Assert.IsNull(examTarget);
        }

        [TestMethod]
        public void MultiTabFiltering_RoutesChannelsAndDropsTransient26()
        {
            var chat = new ChatManager();
            chat.AddMessage("Allegiance hello!", ChatMessageType.Allegiance);
            chat.AddMessage(@"<Tell:IIDString:1:Bryn>Bryn<\Tell> tells you, ""hi""", ChatMessageType.Tell);
            chat.AddMessage("Overhead notice", (ChatMessageType)ChatManager.TransientNoticeChannel);

            // Main receives Allegiance + Tell, drops transient 26.
            Assert.AreEqual(2, chat.Tabs[0].Lines.Count);
            // Floaty 1 (default Area Speech + Tells) received Tell.
            Assert.AreEqual(1, chat.Tabs[1].Lines.Count);
            // Floaty 2 (default Allegiance) received Allegiance.
            Assert.AreEqual(1, chat.Tabs[2].Lines.Count);
        }

        [TestMethod]
        public void InputEditor_SupportsCaretMovementHistory255CapAndReplyExpansion()
        {
            var chat = new ChatManager();
            chat.LastTellSender = "Cassia";

            foreach (var c in "abde")
                chat.InsertChar(c);
            chat.Input.MoveLeft();
            chat.Input.MoveLeft();
            chat.InsertChar('c');
            Assert.AreEqual("abcde", chat.InputText);
            Assert.AreEqual("abc|de", chat.FormatInputWithCaret(focused: true));

            chat.Input.Delete();
            Assert.AreEqual("abce", chat.InputText);
            chat.Input.MoveCaret(0);
            chat.InsertChar('X');
            chat.Input.MoveCaret(int.MaxValue);
            chat.Input.Backspace();
            Assert.AreEqual("Xabc", chat.InputText);

            Assert.AreEqual("Xabc", chat.Submit());
            Assert.AreEqual(string.Empty, chat.InputText);

            // @r reply expands live on spacebar using LastTellSender.
            foreach (var c in "@r on my way")
                chat.InsertChar(c);
            Assert.AreEqual("@tell Cassia, on my way", chat.Submit());

            // Up/Down history recall.
            chat.HistoryUp();
            Assert.AreEqual("@tell Cassia, on my way", chat.InputText);
            chat.HistoryUp();
            Assert.AreEqual("Xabc", chat.InputText);
            chat.HistoryDown();
            Assert.AreEqual("@tell Cassia, on my way", chat.InputText);
            chat.HistoryDown();
            Assert.AreEqual(string.Empty, chat.InputText);

            // a space typed anywhere expands the command at the start of the line, and the rest stays
            foreach (var c in "hello")
                chat.InsertChar(c);
            chat.Input.MoveCaret(0);
            foreach (var c in " /reply ")
                chat.InsertChar(c);
            Assert.AreEqual("@tell Cassia, hello", chat.InputText);
            Assert.AreEqual("@tell Cassia, |hello", chat.FormatInputWithCaret(focused: true));
            chat.ClearInput();

            // 255-char hard cap.
            for (var i = 0; i < 270; i++)
                chat.InsertChar('z');
            Assert.AreEqual(ChatManager.MaxInputLength, chat.InputText.Length);
        }

        [TestMethod]
        public void HudController_Transient26RoutesToScreenNoticeAndTimestampsFormat()
        {
            var hud = new HudController(loadRetailLayouts: false);
            hud.Chat.ShowTimestamps = true;

            hud.AddChatMessage("Portal recall!", type: (ChatMessageType)ChatManager.TransientNoticeChannel);
            Assert.AreEqual(1, hud.ScreenNotices.Count);
            Assert.AreEqual("Portal recall!", hud.ScreenNotices[0].Text);
            Assert.AreEqual(0, hud.Chat.Tabs[0].Lines.Count);

            hud.Chat.AddMessage("Hello Dereth", ChatMessageType.Speech, timestamp: new DateTime(2026, 12, 18, 9, 5, 3));
            Assert.AreEqual("9:05:03 Hello Dereth", hud.Chat.Tabs[0].Lines[0].Text);

            // A message of several lines is stamped once.
            hud.Chat.AddMessage("First\nSecond", ChatMessageType.Speech, timestamp: new DateTime(2026, 12, 18, 9, 5, 4));
            Assert.AreEqual("9:05:04 First", hud.Chat.Tabs[0].Lines[1].Text);
            Assert.AreEqual("Second", hud.Chat.Tabs[0].Lines[2].Text);
        }

        [TestMethod]
        public void CensorWords_StarsEveryBannedWord()
        {
            var taboo = new ACE.DatLoader.FileTypes.TabooTable();
            var entry = new ACE.DatLoader.Entity.TabooTableEntry();
            entry.BannedPatterns.Add(1, new List<string> { "drat*" });
            taboo.TabooTableEntries.Add(1, entry);

            Assert.AreEqual("You say, \"oh **** it, ****\"", HudController.CensorWords("You say, \"oh Drats it, Drats\"", taboo));
            Assert.AreEqual("You say, \"**** happens\" \"", HudController.CensorWords("You say, \"Drats happens\" \"", taboo));
        }

        [TestMethod]
        public void Notices_AreListedByErrorWindowsAndWhereTheCommandWasTyped()
        {
            var hud = new HudController(loadRetailLayouts: false);
            var notice = (ChatMessageType)ChatManager.TransientNoticeChannel;
            hud.Chat.Tabs[2].ChannelMask |= 1ul << ChatManager.TransientNoticeChannel;

            hud.LocalEchoSubmittedChat = false;
            hud.ChatSubmitted = _ => hud.AddChatMessage("Someone must @tell you first!", type: notice);
            hud.ChatFocused = true;
            hud.Chat.Input.SetText("@r hi");
            hud.HandleChatKey(ChatEditKey.Enter);
            hud.AddChatMessage("Portal recall!", type: notice);

            Assert.AreEqual(1, hud.Chat.Tabs[0].Lines.Count);
            Assert.AreEqual(2, hud.Chat.Tabs[2].Lines.Count);
            Assert.AreEqual(0, hud.Chat.Tabs[1].Lines.Count);
        }

        [TestMethod]
        public void ChatClearAndLogFile_ClearsActiveOrAllTabsAndAppendsLines()
        {
            var chat = new ChatManager();
            chat.AddMessage("Combat line", ChatMessageType.Combat);
            chat.AddMessage("Speech line", ChatMessageType.Speech);
            Assert.AreEqual(2, chat.Tabs[0].Lines.Count);
            Assert.AreEqual(1, chat.Tabs[1].Lines.Count);

            chat.SelectTab(1);
            chat.Clear(allTabs: false);
            Assert.AreEqual(0, chat.Tabs[1].Lines.Count);
            Assert.AreEqual(2, chat.Tabs[0].Lines.Count);

            chat.Clear(allTabs: true);
            Assert.AreEqual(0, chat.Tabs[0].Lines.Count);

            var tmpFile = Path.Combine(Path.GetTempPath(), $"mag-acclient-chatlog-{Guid.NewGuid():N}.txt");
            try
            {
                Assert.IsTrue(chat.StartLogging(tmpFile));
                chat.AddMessage("Logged greeting", ChatMessageType.Speech);
                chat.AddMessage("Unlogged notice", (ChatMessageType)ChatManager.TransientNoticeChannel);
                Assert.IsTrue(chat.StopLogging());
                Assert.IsFalse(chat.StopLogging());
                var text = File.ReadAllText(tmpFile);
                StringAssert.Contains(text, "Logged greeting");
                Assert.IsFalse(text.Contains("Unlogged notice"));
            }
            finally
            {
                if (File.Exists(tmpFile))
                    File.Delete(tmpFile);
            }
        }

        [TestMethod]
        public void ScreenLayout_ResolvesRetailPathsAndRoundTripsPanelRects()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var prefsPath = Path.Combine("C:\\Temp", "UserPreferences.ini");
            Assert.AreEqual(
                Path.Combine("C:\\Temp", "UI-Default.txt"),
                HudController.ResolveScreenLayoutPath(prefsPath, string.Empty, "Frostfell", "Aldric", 1280, 720));
            Assert.AreEqual(
                Path.Combine("C:\\Temp", "UI-Frostfell-Aldric-1280-720.txt"),
                HudController.ResolveScreenLayoutPath(prefsPath, "#auto", "Frostfell", "Aldric", 1280, 720));
            Assert.AreEqual(
                Path.Combine("C:\\Temp", "raid.txt"),
                HudController.ResolveScreenLayoutPath(prefsPath, "raid", "Frostfell", "Aldric", 1280, 720));

            var hud = new HudController();
            hud.Layout(1280, 720);
            var applied = hud.ApplyScreenLayout("<CHAT> X:40 Y: 500 W: 420 H: 150\n<VITS> X:520 Y: 12 W: 240 H: 54\n");
            Assert.AreEqual(2, applied);

            var exported = hud.FormatScreenLayout();
            StringAssert.Contains(exported, "<CHAT> X:40 Y: 500 W: 420 H: 150");
            // the dat fixes the height of the vitals window
            StringAssert.Contains(exported, "<VITS> X:520 Y: 12 W: ");
        }

        [TestMethod]
        public void FramerateDisplay_AveragesTheLastTwentyFrames()
        {
            var hud = new HudController();
            hud.ShowFramerateDisplay = true;
            for (var i = 0; i < 25; i++)
                hud.Update(1.0 / 60.0);
            Assert.IsTrue(hud.CurrentFps >= 55f && hud.CurrentFps <= 65f, $"Expected ~60 FPS, got {hud.CurrentFps:F2}");
        }

        [TestMethod]
        public void ChatSelectionAndClipboard_SupportsSelectAllShiftArrowsCopyCutAndPaste()
        {
            var chat = new ChatManager();
            chat.Input.InsertText("Hello Dereth");
            chat.Input.MoveLeft(extendSelection: true);
            chat.Input.MoveLeft(extendSelection: true);
            chat.Input.MoveLeft(extendSelection: true);
            chat.Input.MoveLeft(extendSelection: true);
            chat.Input.MoveLeft(extendSelection: true);
            chat.Input.MoveLeft(extendSelection: true);
            Assert.IsTrue(chat.Input.HasSelection);
            Assert.AreEqual("Dereth", chat.Input.SelectedText);

            var cut = chat.Input.CutSelection();
            Assert.AreEqual("Dereth", cut);
            Assert.AreEqual("Hello ", chat.InputText);
            Assert.IsFalse(chat.Input.HasSelection);

            chat.Input.InsertText("Holtburg\r\n");
            Assert.AreEqual("Hello Holtburg", chat.InputText);

            chat.Input.SelectAll();
            Assert.AreEqual("Hello Holtburg", chat.Input.SelectedText);
            chat.InsertChar('!');
            Assert.AreEqual("!", chat.InputText);
        }

        [TestMethod]
        public void FloatingChatWindows_TogglePersistAndRoundTripInScreenLayout()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var hud = new HudController();
            hud.Layout(1280, 720);
            Assert.IsFalse(hud.IsFloatingChatWindowOpen(1));

            hud.ToggleFloatingChatWindow(1);
            Assert.IsTrue(hud.IsFloatingChatWindowOpen(1));

            var exported = hud.FormatScreenLayout();
            StringAssert.Contains(exported, "<FCH1>");
            StringAssert.Contains(exported, "<FCH4>");
            Assert.AreEqual(1, hud.ApplyScreenLayout("<FCH1> X:50 Y: 200 W: 360 H: 120\n"));
            StringAssert.Contains(hud.FormatScreenLayout(), "<FCH1> X:50 Y: 200 W: 360 H: 120");
        }
    }
}
