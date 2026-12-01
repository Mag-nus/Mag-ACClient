using System;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Client.Messages;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// The chat readers and writers against messages taken from retail captures.
    /// </summary>
    [TestClass]
    public class ChatMessageTests
    {
        [TestMethod]
        public void HeardSpeech_ReadsARetailMessage()
        {
            var message = Convert.FromHexString("BB020000" + "0C00556E6465722061747461636B0000" + "0C004D616C6172205A686176696B0000" + "06D51850" + "11000000");

            Assert.IsTrue(HeardSpeech.TryParse(message, out var speech, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(new HeardSpeech("Under attack", "Malar Zhavik", 0x5018D506, false, 0, ChatMessageType.Spellcasting), speech);
        }

        [TestMethod]
        public void HeardSpeech_ReadsARetailRangedMessage()
        {
            var message = Convert.FromHexString("BC020000" + "1F00492062652061207069726174652C2049207361792E20412070697261746521000000" + "03004C7567000000" +
                "59A23FD8" + "0000A041" + "0C000000");

            Assert.IsTrue(HeardSpeech.TryParse(message, out var speech, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(new HeardSpeech("I be a pirate, I say. A pirate!", "Lug", 0xD83FA259, true, 20f, ChatMessageType.Emote), speech);
        }

        [TestMethod]
        public void HeardEmote_ReadsRetailMessages()
        {
            var plain = Convert.FromHexString("E0010000" + "E1B21250" + "0D00496D204261746D616E206C6F6C00" + "01004400");
            Assert.IsTrue(HeardEmote.TryParse(plain, out var emote, out var length));
            Assert.AreEqual(plain.Length, length);
            Assert.AreEqual(new HeardEmote(0x5012B2E1, "Im Batman lol", "D", false), emote);

            var soul = Convert.FromHexString("E2010000" + "06D51850" + "0C00556E6465722061747461636B0000" + "0F006368656572732C2022594D43412122000000");
            Assert.IsTrue(HeardEmote.TryParse(soul, out emote, out length));
            Assert.AreEqual(soul.Length, length);
            Assert.AreEqual(new HeardEmote(0x5018D506, "Under attack", "cheers, \"YMCA!\"", true), emote);
        }

        [TestMethod]
        public void HeardTell_ReadsARetailMessage()
        {
            var message = Convert.FromHexString("B0F70000" + "06D51850" + "E0010000" + "BD020000" +
                "14006265656E2068657265206261636B20696E2039390000" + "070057616E2053686F000000" + "5C7B1E50" + "06D51850" + "03000000" + "00000000");

            Assert.IsTrue(HeardTell.TryParse(message, out var tell, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(new HeardTell("been here back in 99", "Wan Sho", 0x501E7B5C, 0x5018D506, ChatMessageType.Tell, 0), tell);
        }

        [TestMethod]
        public void ChannelBroadcast_ReadsARetailMessage()
        {
            var message = Convert.FromHexString("B0F70000" + "00D21850" + "F0050000" + "47010000" + "00000002" +
                "11005369676874206F662054686520476F647300" + "1900373A30333A3037204D61696E74656E616E636520706169642E00");

            Assert.IsTrue(ChannelBroadcast.TryParse(message, out var broadcast, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(new ChannelBroadcast(Channel.AllegianceBroadcast, "Sight of The Gods", "7:03:07 Maintenance paid."), broadcast);
        }

        [TestMethod]
        public void ServerText_ReadsARetailMessage()
        {
            var message = Convert.FromHexString("E0F70000" + "1900223137206461797322202D2D204B6F75205061727479626F7900" + "00000000");

            Assert.IsTrue(ServerText.TryParse(message, out var text, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(new ServerText("\"17 days\" -- Kou Partyboy", ChatMessageType.Broadcast), text);
        }

        [TestMethod]
        public void PopupText_ReadsWindows1252()
        {
            // The start of a retail server's welcome, with the apostrophe that is 0x92 in Windows-1252 and a control character in Latin-1.
            var message = Convert.FromHexString("B0F70000" + "A4161450" + "05000000" + "04000000" + "1A0057656C636F6D6520746F2041736865726F6E92732043616C6C21");

            Assert.IsTrue(PopupText.TryParse(message, out var popup, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual("Welcome to Asheron\u2019s Call!", popup.Text);
        }

        [TestMethod]
        public void TransientText_ReadsAMessage()
        {
            var message = Convert.FromHexString("B0F70000" + "06D51850" + "6A000000" + "EB020000" + "0500427573792E00");

            Assert.IsTrue(TransientText.TryParse(message, out var text, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual("Busy.", text.Text);
        }

        [TestMethod]
        public void ErrorNotice_ReadsRetailMessages()
        {
            var plain = Convert.FromHexString("B0F70000" + "06D51850" + "2D000000" + "8A020000" + "1D000000");
            Assert.IsTrue(ErrorNotice.TryParse(plain, out var notice, out var length));
            Assert.AreEqual(plain.Length, length);
            Assert.AreEqual((WeenieError)0x1D, notice.Error);
            Assert.IsFalse(notice.HasText);

            var withText = Convert.FromHexString("B0F70000" + "06D51850" + "6B000000" + "8B020000" + "0A050000" +
                "1E00426C61636B205370656172206F66204D756B6B697220537472656E677468");
            Assert.IsTrue(ErrorNotice.TryParse(withText, out notice, out length));
            Assert.AreEqual(withText.Length, length);
            Assert.AreEqual((WeenieErrorWithString)0x50A, notice.ErrorWithText);
            Assert.AreEqual("Black Spear of Mukkir Strength", notice.Text);
        }

        [TestMethod]
        public void ChatRoomList_ReadsARetailMessage()
        {
            var message = Convert.FromHexString("B0F70000" + "FFBA0950" + "0F000000" + "95020000" +
                "00050000" + "BD300000" + "BE300000" + "BF300000" + "C0300000" + "C4300000" + "00000000" + "C1300000" + "C2300000" + "C3300000");

            Assert.IsTrue(ChatRoomList.TryParse(message, out var rooms, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(new ChatRoomList(0x500, 0x30BD, 0x30BE, 0x30BF, 0x30C0, 0x30C4, 0, 0x30C1, 0x30C2, 0x30C3), rooms);
            Assert.AreEqual(0x30BEu, rooms.GetRoom(ChatType.Trade));
            Assert.AreEqual(0x30C4u, rooms.GetRoom(ChatType.Olthoi));
            Assert.AreEqual(0u, rooms.GetRoom(ChatType.Society));
        }

        [TestMethod]
        public void TurbineChat_ReadsARetailEvent()
        {
            var message = Convert.FromHexString("DEF70000" + "7E000000" + "01000000" + "01000000" + "01000000" + "1E000B00" + "01000000" + "1E000B00" + "00000000" +
                "5E000000" + "BD300000" + "0444006F0074006100" +
                "20630061006E00200069002000670065007400200061002000730075006200770061007900200070006F00720074002000660072006F006D0020006D0070003F00" +
                "0C000000" + "D60F1450" + "00000000" + "02000000");

            Assert.IsTrue(TurbineChat.TryParse(message, out var chat, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(ChatNetworkBlobType.NETBLOB_EVENT_BINARY, chat.BlobType);
            Assert.AreEqual(0x30BDu, chat.RoomId);
            Assert.AreEqual("Dota", chat.SenderName);
            Assert.AreEqual("can i get a subway port from mp?", chat.Text);
            Assert.AreEqual(0x50140FD6u, chat.SenderId);
            Assert.AreEqual(ChatType.General, chat.ChatType);
        }

        [TestMethod]
        public void TurbineChat_ReadsARetailResponse()
        {
            var message = Convert.FromHexString("DEF70000" + "30000000" + "05000000" + "02000000" + "01000000" + "1E000B00" + "01000000" + "1E000B00" + "00000000" +
                "10000000" + "03000000" + "02000000" + "02000000" + "00000000");

            Assert.IsTrue(TurbineChat.TryParse(message, out var chat, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(ChatNetworkBlobType.NETBLOB_RESPONSE_BINARY, chat.BlobType);
            Assert.AreEqual(3u, chat.ContextId);
            Assert.AreEqual(0, chat.Result);
        }

        [TestMethod]
        public void TurbineChat_WritesTheRetailClientsRequest()
        {
            var expected = "DEF70000" + "4F000000" + "03000000" + "02000000" + "01000000" + "00000000" + "00000000" + "00000000" + "00000000" +
                "2F000000" + "03000000" + "02000000" + "02000000" + "BD300000" + "076F006800200073006E0061007000" +
                "0C000000" + "FFBA0950" + "00000000" + "02000000";

            var message = TurbineChat.WriteRequest(3, 0x30BD, "oh snap", 0x5009BAFF, ChatType.General);
            Assert.AreEqual(expected, Convert.ToHexString(message));

            Assert.IsTrue(TurbineChat.TryParse(message, out var chat, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(ChatNetworkBlobType.NETBLOB_REQUEST_BINARY, chat.BlobType);
            Assert.AreEqual(3u, chat.ContextId);
            Assert.AreEqual("oh snap", chat.Text);
        }

        [TestMethod]
        public void TurbineChat_RoundTripsLongText()
        {
            // 128 characters and more take a second byte for the count.
            foreach (var count in new[] { 127, 128, 255, 256, 1000 })
            {
                var text = new string('x', count - 1) + "\u00E9";
                var message = TurbineChat.WriteRequest(1, 2, text, 3, ChatType.Trade);

                Assert.IsTrue(TurbineChat.TryParse(message, out var chat, out var length), $"{count} characters");
                Assert.AreEqual(message.Length, length);
                Assert.AreEqual(text, chat.Text);
                Assert.AreEqual(ChatType.Trade, chat.ChatType);
            }
        }

        [TestMethod]
        public void TurbineChat_ReadsAnEventAsAceWritesIt()
        {
            // ACE's GameMessageTurbineChat writes both sizes 8 larger than the retail servers did, and one ID for every message.
            // The message is 70 bytes: a retail server would have written 62 and 30 for the sizes.
            var message = Convert.FromHexString("DEF70000" + "46000000" + "01000000" + "01000000" + "01000000" + "B5000B00" + "01000000" + "B5000B00" + "00000000" +
                "26000000" + "02000000" + "024D006500" + "0268006900" + "0C000000" + "01000050" + "00000000" + "02000000");
            Assert.AreEqual(70, message.Length);

            Assert.IsTrue(TurbineChat.TryParse(message, out var chat, out var length));
            Assert.AreEqual(message.Length, length);
            Assert.AreEqual(ChatNetworkBlobType.NETBLOB_EVENT_BINARY, chat.BlobType);
            Assert.AreEqual(2u, chat.RoomId);
            Assert.AreEqual("Me", chat.SenderName);
            Assert.AreEqual("hi", chat.Text);
            Assert.AreEqual(0x50000001u, chat.SenderId);
            Assert.AreEqual(ChatType.General, chat.ChatType);
        }

        [TestMethod]
        public void TurbineChat_RefusesACutMessage()
        {
            var message = TurbineChat.WriteRequest(1, 2, "hello", 3, ChatType.Trade);

            for (var length = 0; length < message.Length; length++)
                Assert.IsFalse(TurbineChat.TryParse(message.AsSpan(0, length), out _), $"{length} bytes");
        }

        [TestMethod]
        public void Writers_MatchTheRetailClients()
        {
            // Each is the arguments of a game action a retail client sent, after the opcode, the sequence and the action.
            Assert.AreEqual("1F007768617420666F723F2067616D652069732061626F7574206F20636C6F7365000000",
                Convert.ToHexString(ChatMessages.Text("what for? game is about o close")));

            Assert.AreEqual("02006866" + "070057616E2053686F000000", Convert.ToHexString(ChatMessages.Tell("hf", "Wan Sho")));
            Assert.AreEqual("02007870" + "E3251150", Convert.ToHexString(ChatMessages.TalkDirect("xp", 0x501125E3)));

            Assert.AreEqual("00080000" + "2100746865206E657874207061727420686173207365766572616C20706F7274616C7300",
                Convert.ToHexString(ChatMessages.ChatChannel(Channel.Fellow, "the next part has several portals")));
        }

        [TestMethod]
        public void Text_IsWindows1252BothWays()
        {
            // The apostrophe, the ellipsis and the euro sign are in Windows-1252 and not in Latin-1.
            var arguments = ChatMessages.Text("It\u2019s caf\u00E9\u2026 \u20AC5");
            Assert.AreEqual("0D00" + "4974927320636166E985208035" + "00", Convert.ToHexString(arguments));

            var reader = new MessageReader(arguments);
            Assert.AreEqual("It\u2019s caf\u00E9\u2026 \u20AC5", reader.ReadString16());

            // A character the code page doesn't have becomes a question mark, and the count is of bytes.
            Assert.AreEqual("0300" + "613F62" + "000000", Convert.ToHexString(ChatMessages.Text("a\u4E2Db")));
        }

        [TestMethod]
        public void Readers_RefuseOtherMessages_AndCutOnes()
        {
            var tell = Convert.FromHexString("B0F70000" + "06D51850" + "E0010000" + "BD020000" +
                "14006265656E2068657265206261636B20696E2039390000" + "070057616E2053686F000000" + "5C7B1E50" + "06D51850" + "03000000" + "00000000");

            Assert.IsFalse(ChannelBroadcast.TryParse(tell, out _));
            Assert.IsFalse(HeardSpeech.TryParse(tell, out _));
            Assert.IsFalse(TransientText.TryParse(tell, out _));
            Assert.IsFalse(ErrorNotice.TryParse(tell, out _));
            Assert.IsFalse(TurbineChat.TryParse(tell, out _));

            for (var length = 0; length < tell.Length; length++)
                Assert.IsFalse(HeardTell.TryParse(tell.AsSpan(0, length), out _), $"{length} bytes");
        }
    }
}
