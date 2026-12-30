using System;

using ACE.Entity.Enum;

using Mag_ACClient.Core;
using Mag_ACClient.UI;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class ChatLineTests
    {
        private const uint Player = 0x50000002;

        private static (string, ChatMessageType) Channelled(Channel channel, string sender)
        {
            return ChatLineFormatter.Format(ChatKind.Channel, "x", sender, 0, false, channel);
        }

        [TestMethod]
        public void ChannelLines_NameTheSpeakerAndCarryRetailsKind()
        {
            Assert.AreEqual(("[Fellowship] <Tell:IIDString:0:Bryn>Bryn<\\Tell> says, \"x\"", ChatMessageType.Fellowship), Channelled(Channel.Fellow, "Bryn"));
            Assert.AreEqual(("[Fellowship] You say, \"x\"", ChatMessageType.Fellowship), Channelled(Channel.Fellow, ""));
            Assert.AreEqual(("Your patron <Tell:IIDString:0:Bryn>Bryn<\\Tell> says to you, \"x\"", ChatMessageType.Social), Channelled(Channel.Vassals, "Bryn"));
            Assert.AreEqual(("Your vassal <Tell:IIDString:0:Bryn>Bryn<\\Tell> says to you, \"x\"", ChatMessageType.Social), Channelled(Channel.Patron, "Bryn"));
            Assert.AreEqual(("You say to your Monarch, \"x\"", ChatMessageType.SocialSend), Channelled(Channel.Monarch, null));
            Assert.AreEqual(("You say on the Help channel, \"x\"", ChatMessageType.Help), Channelled(Channel.Help, null));
            Assert.AreEqual(("<Tell:IIDString:0:Bryn>Bryn<\\Tell> says on the FellowBroadcast channel, \"x", ChatMessageType.Channel), Channelled(Channel.FellowBroadcast, "Bryn"));
        }

        [TestMethod]
        public void SpeechTellsAndEmotes_AreWordedAsRetails()
        {
            Assert.AreEqual("You say, \"hi\"", ChatLineFormatter.Format(ChatKind.Speech, "hi", "Me", Player, own: true).Line);
            Assert.AreEqual("You think, \"hi\"", ChatLineFormatter.Format(ChatKind.Tell, "hi", "Me", Player, own: true).Line);
            Assert.AreEqual("<Tell:IIDString:1342177282:Bryn>Bryn<\\Tell> tells you, \"hi\"", ChatLineFormatter.Format(ChatKind.Tell, "hi", "Bryn", Player, own: false).Line);
            Assert.AreEqual("Town Crier says, \"hi\"", ChatLineFormatter.Format(ChatKind.Speech, "hi", "Town Crier", 0x7A9B4000, own: false).Line);
            Assert.AreEqual("Bob's sword breaks", ChatLineFormatter.Format(ChatKind.Emote, "'s sword breaks", "Bob", Player, own: false).Line);
            Assert.AreEqual((ChatMessageType)18, ChatLineFormatter.Format(ChatKind.Room, "hi", "Bob", Player, own: false, roomType: ChatType.Olthoi).Type);
        }

        [TestMethod]
        public void Help_GivesRetailsTextForEveryNameOfACommand()
        {
            const string More = "For more information, type @help <command>.\n";

            Assert.IsTrue(HelpTexts.TryGet("/w", out var tell));
            Assert.IsTrue(HelpTexts.TryGet("@Tell", out var sameTell));
            Assert.AreEqual(tell, sameTell);
            StringAssert.StartsWith(tell, More + "@tell <name>, <text>");
            Assert.IsTrue(HelpTexts.TryGet("party", out var party));
            Assert.AreEqual(More + "@party - Sends a broadcast to your Fellowship.\n", party);
            Assert.IsTrue(HelpTexts.TryGet("allegiances", out var allegiances));
            StringAssert.Contains(allegiances, "@allegiance motd");
            Assert.IsFalse(HelpTexts.TryGet("help", out _));

            // Without chat rooms their words are unknown, but "a" is still the allegiance channel.
            Assert.IsFalse(HelpTexts.TryGet("cg", out _, usesRooms: false));
            Assert.IsFalse(HelpTexts.TryGet("olthoi", out _, usesRooms: false));
            Assert.IsTrue(HelpTexts.TryGet("a", out var channel, usesRooms: false));
            StringAssert.EndsWith(channel, "@a - Sends a broadcast to your Allegiance.\n");
        }

        [TestMethod]
        public void OlthoiAndHumans_DoNotUnderstandEachOther()
        {
            var olthoi = "Zzk&";
            var garbled = OlthoiSpeech.Garble(ref olthoi, listenerIsOlthoi: false, listenerUnderstandsAll: false);
            Assert.AreEqual("Zzk", olthoi);
            StringAssert.StartsWith(garbled, "Zzk ");

            var understood = "Zzk^";
            Assert.IsNull(OlthoiSpeech.Garble(ref understood, listenerIsOlthoi: false, listenerUnderstandsAll: false));
            Assert.AreEqual("Zzk", understood);

            var human = "Bryn";
            Assert.IsNull(OlthoiSpeech.Garble(ref human, listenerIsOlthoi: false, listenerUnderstandsAll: false));
            StringAssert.StartsWith(OlthoiSpeech.Garble(ref human, listenerIsOlthoi: true, listenerUnderstandsAll: false), "Bryn ");
        }

        [TestMethod]
        public void EachChatWindow_HasItsOwnEntryAndHistory()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: true);
            hud.Layout(1280, 720);
            var sent = (Line: string.Empty, Window: -1, Plain: false);
            hud.ChatSubmitted = line => sent = (line, hud.Chat.CommandSourceTab, hud.SubmittingPlainSpeech);
            void Type(string text)
            {
                foreach (var c in text)
                    hud.HandleChar(c);
                hud.HandleChatKey(ChatEditKey.Enter);
            }

            hud.ToggleFloatingChatWindow(1);
            hud.BuildDrawList(new UiDrawList(), id => (256, 256), null, _ => 1u);
            var floating = hud.FindElement(0x10000505u).FindById(0x10000016u);
            Assert.IsNotNull(floating, "The floating window has an entry.");

            hud.HandleMouseDown(floating.Bounds.X + 4, floating.Bounds.Y + 4);
            hud.HandleMouseUp();
            Assert.IsTrue(hud.ChatFocused);
            Type("in the window");
            Assert.AreEqual(("in the window", 1, true), sent);

            hud.ChatFocused = true;
            hud.HandleChatKey(ChatEditKey.Up);
            Assert.AreEqual(string.Empty, hud.ChatInputText, "The main entry has its own history.");
            Type("in the main one");
            Assert.AreEqual(("in the main one", 0, false), sent);

            hud.ChatFocused = true;
            foreach (var c in "dropped")
                hud.HandleChar(c);
            hud.HandleChatKey(ChatEditKey.SelectAll);
            Type("kept");
            Assert.AreEqual("kept", sent.Line, "Typing replaces what Ctrl+A selected.");
        }

        [TestMethod]
        public void SquelchMasks_AreBitsOverTheKindsOfText()
        {
            var combat = new uint[] { 1u << (int)ChatMessageType.Combat };
            Assert.IsTrue(Chat.MaskCovers(combat, ChatMessageType.Combat));
            Assert.IsFalse(Chat.MaskCovers(combat, ChatMessageType.Magic));
            Assert.IsFalse(Chat.MaskCovers(combat, ChatMessageType.AllChannels));
            Assert.IsTrue(Chat.MaskCovers(new uint[] { uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue }, ChatMessageType.AllChannels));
        }
    }
}
