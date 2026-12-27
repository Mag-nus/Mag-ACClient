using System;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// What the character hears, read from retail messages, and what it says, sent over real sockets to the network tests' scripted server.
    /// </summary>
    [TestClass]
    public class ChatTests
    {
        private const uint Character = 0x50000001;
        private const uint Here = 0xA9B40019;

        private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);

        // retail: ClientCommunicationSystem::HandleFailureEvent puts its sentence around the name the server sends
        [TestMethod]
        [DataRow(0x4F7u, "Bob fails to affect you because you are not a player killer!")]
        [DataRow(0x4F8u, "Bob fails to affect you because you are not the same sort of player killer as Bob!")]
        [DataRow(0x4F9u, "Bob fails to affect you across a house boundary!")]
        [DataRow(0x50Bu, "Bob is now an open fellowship; anyone may recruit new members.")]
        [DataRow(0x50Cu, "Bob is now a closed fellowship.")]
        [DataRow(0x50Du, "Bob is now the leader of this fellowship.")]
        [DataRow(0x517u, "Bob is not close enough to your level.")]
        [DataRow(0x518u, "This fellowship is locked; Bob cannot be recruited into the fellowship.")]
        public void AFailureWithAName_ReadsAsRetailsSentence(uint code, string expected)
        {
            Assert.IsTrue(FailureMessages.TryGet(code, "Bob", out _, out var text));
            Assert.AreEqual(expected, text);
        }

        [TestMethod]
        public void EveryKindOfText_ReadsAsAChatMessage()
        {
            var speech = Read(GameMessageGroup.UIQueue, "BB020000" + "0C00556E6465722061747461636B0000" + "0C004D616C6172205A686176696B0000" + "06D51850" + "11000000");
            Assert.AreEqual(ChatKind.Speech, speech.Kind);
            Assert.AreEqual("Under attack", speech.Text);
            Assert.AreEqual("Malar Zhavik", speech.SenderName);
            Assert.AreEqual(0x5018D506u, speech.SenderId);
            Assert.AreEqual(ChatMessageType.Spellcasting, speech.Type);

            var ranged = Read(GameMessageGroup.UIQueue, "BC020000" + "1F00492062652061207069726174652C2049207361792E20412070697261746521000000" +
                "03004C7567000000" + "59A23FD8" + "0000A041" + "0C000000");
            Assert.AreEqual(ChatKind.Speech, ranged.Kind);
            Assert.AreEqual(20f, ranged.Range);

            var emote = Read(GameMessageGroup.UIQueue, "E0010000" + "E1B21250" + "0D00496D204261746D616E206C6F6C00" + "01004400");
            Assert.AreEqual(ChatKind.Emote, emote.Kind);
            Assert.AreEqual("Im Batman lol", emote.SenderName);
            Assert.AreEqual("D", emote.Text);
            Assert.AreEqual(ChatMessageType.Emote, emote.Type);

            var tell = Read(GameMessageGroup.UIQueue, "B0F70000" + "06D51850" + "E0010000" + "BD020000" +
                "14006265656E2068657265206261636B20696E2039390000" + "070057616E2053686F000000" + "5C7B1E50" + "06D51850" + "03000000" + "00000000");
            Assert.AreEqual(ChatKind.Tell, tell.Kind);
            Assert.AreEqual("Wan Sho", tell.SenderName);
            Assert.AreEqual(ChatMessageType.Tell, tell.Type);

            var channel = Read(GameMessageGroup.UIQueue, "B0F70000" + "00D21850" + "F0050000" + "47010000" + "00000002" +
                "11005369676874206F662054686520476F647300" + "1900373A30333A3037204D61696E74656E616E636520706169642E00");
            Assert.AreEqual(ChatKind.Channel, channel.Kind);
            Assert.AreEqual(Channel.AllegianceBroadcast, channel.Channel);
            Assert.AreEqual("7:03:07 Maintenance paid.", channel.Text);
            Assert.IsNull(channel.Type);

            var room = Read(GameMessageGroup.LoginQueue, "DEF70000" + "7E000000" + "01000000" + "01000000" + "01000000" + "1E000B00" + "01000000" + "1E000B00" +
                "00000000" + "5E000000" + "BD300000" + "0444006F0074006100" +
                "20630061006E00200069002000670065007400200061002000730075006200770061007900200070006F00720074002000660072006F006D0020006D0070003F00" +
                "0C000000" + "D60F1450" + "00000000" + "02000000");
            Assert.AreEqual(ChatKind.Room, room.Kind);
            Assert.AreEqual("Dota", room.SenderName);
            Assert.AreEqual(0x30BDu, room.RoomId);
            Assert.AreEqual(ChatType.General, room.RoomType);

            var server = Read(GameMessageGroup.UIQueue, "E0F70000" + "1900223137206461797322202D2D204B6F75205061727479626F7900" + "00000000");
            Assert.AreEqual(ChatKind.ServerText, server.Kind);
            Assert.IsNull(server.SenderName);
            Assert.AreEqual(ChatMessageType.Broadcast, server.Type);

            var popup = Read(GameMessageGroup.UIQueue, "B0F70000" + "A4161450" + "05000000" + "04000000" + "1A0057656C636F6D6520746F2041736865726F6E92732043616C6C21");
            Assert.AreEqual(ChatKind.Popup, popup.Kind);
            Assert.AreEqual("Welcome to Asheron\u2019s Call!", popup.Text);

            var transient = Read(GameMessageGroup.UIQueue, "B0F70000" + "06D51850" + "6A000000" + "EB020000" + "0500427573792E00");
            Assert.AreEqual(ChatKind.Transient, transient.Kind);

            var error = Read(GameMessageGroup.UIQueue, "B0F70000" + "06D51850" + "6B000000" + "8B020000" + "0A050000" +
                "1E00426C61636B205370656172206F66204D756B6B697220537472656E677468");
            Assert.AreEqual(ChatKind.Error, error.Kind);
            Assert.AreEqual((WeenieErrorWithString)0x50A, error.Error.ErrorWithText);
            Assert.AreEqual("Black Spear of Mukkir Strength", error.Text);
        }

        /// <summary>
        /// The retail messages of the two older kinds, with the numbers of the two that the last retail client added. No capture has one.
        /// </summary>
        [TestMethod]
        public void TheTwoKindsOfTheLastRetailClient_ReadAsTheKindsBeforeThem()
        {
            const string Busy = "0500427573792E00";
            const string Welcome = "1A0057656C636F6D6520746F2041736865726F6E92732043616C6C21";

            foreach (var header in new[] { "B0F70000" + "06D51850" + "6A000000", "" })
            {
                var transient = Read(GameMessageGroup.UIQueue, header + "17030000" + Busy);
                Assert.AreEqual(ChatKind.Transient, transient.Kind);
                Assert.AreEqual("Busy.", transient.Text);

                var popup = Read(GameMessageGroup.UIQueue, header + "18030000" + Welcome);
                Assert.AreEqual(ChatKind.Popup, popup.Kind);
                Assert.AreEqual("Welcome to Asheron\u2019s Call!", popup.Text);

                // Cut short, it is no text at all.
                Assert.IsFalse(ChatMessage.TryRead(new InboundMessage(GameMessageGroup.UIQueue, Convert.FromHexString(header + "17030000" + "0500")), out _));
            }
        }

        [TestMethod]
        public void OtherMessages_ArentChat()
        {
            // An object create, another game event, the answer to a chat room request, and a message cut short.
            Assert.IsFalse(ChatMessage.TryRead(new InboundMessage(GameMessageGroup.SmartboxQueue, TestMessages.ObjectCreate(Character)), out _));
            Assert.IsFalse(ChatMessage.TryRead(new InboundMessage(GameMessageGroup.UIQueue, TestMessages.GameEvent(Character, 2)), out _));
            Assert.IsFalse(ChatMessage.TryRead(new InboundMessage(GameMessageGroup.UIQueue, Convert.FromHexString("BB0200000C00556E")), out _));

            var response = Convert.FromHexString("DEF70000" + "30000000" + "05000000" + "02000000" + "01000000" + "1E000B00" + "01000000" + "1E000B00" + "00000000" +
                "10000000" + "03000000" + "02000000" + "02000000" + "00000000");
            Assert.IsFalse(ChatMessage.TryRead(new InboundMessage(GameMessageGroup.LoginQueue, response), out _));
        }

        [TestMethod]
        public async Task TheCharacter_SaysWhatTheRetailClientWouldSend()
        {
            using (var server = new ScriptedServer())
            {
                var client = NewClient(server);

                var loggingIn = client.LogInAsync();
                await server.AcceptAsync();
                await server.SendAsync(TestMessages.CharacterList("testaccount", 11, (Character, "First")));
                await loggingIn.WaitAsync(timeout);

                var entering = client.EnterWorldAsync(Character);
                await server.ReceiveAsync();
                await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterEnterWorldServerReady));
                await server.ReceiveAsync();

                await server.SendAsync(TestMessages.PlayerCreate(Character), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ObjectCreate(Character, Here, Vector3.One, Quaternion.Identity, firstSequence: 1), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.PlayerDescription(Character));
                await server.ReceiveActionAsync(GameActionType.LoginComplete);
                await entering.WaitAsync(timeout);

                // The game's own chat goes out as game actions.
                client.Chat.Say("hi");
                Assert.AreEqual("02006869", Arguments(await server.ReceiveActionAsync(GameActionType.Talk)));

                client.Chat.Tell("Wan Sho", "hf");
                Assert.AreEqual("02006866" + "070057616E2053686F000000", Arguments(await server.ReceiveActionAsync(GameActionType.Tell)));

                client.Chat.Tell(0x501125E3, "xp");
                Assert.AreEqual("02007870" + "E3251150", Arguments(await server.ReceiveActionAsync(GameActionType.TalkDirect)));

                client.Chat.Emote("waves");
                Assert.AreEqual("05007761766573" + "00", Arguments(await server.ReceiveActionAsync(GameActionType.Emote)));

                client.Chat.SoulEmote("bows");
                Assert.AreEqual("0400626F7773" + "0000", Arguments(await server.ReceiveActionAsync(GameActionType.SoulEmote)));

                client.Chat.SendToChannel(Channel.Fellow, "go");
                Assert.AreEqual("00080000" + "0200676F", Arguments(await server.ReceiveActionAsync(GameActionType.ChatChannel)));

                // A chat room needs the server's list of rooms first.
                Assert.AreEqual(0u, client.Chat.Rooms.General);
                Assert.IsFalse(client.Chat.SendToRoom(ChatType.General, "too early"));

                await server.SendAsync(TestMessages.Build(GameMessageOpcode.GameEvent, writer =>
                {
                    writer.Write(Character);
                    writer.Write(2u);
                    writer.Write(0x0295u);
                    foreach (var room in new uint[] { 0, 0x30BD, 0x30BE, 0, 0, 0, 0, 0, 0, 0 })
                        writer.Write(room);
                }));

                for (var i = 0; i < 200 && client.Chat.Rooms.General == 0; i++)
                    await Task.Delay(10);

                Assert.AreEqual(0x30BDu, client.Chat.Rooms.General);
                Assert.IsFalse(client.Chat.SendToRoom(ChatType.Roleplay, "no such room"));

                // The requests are numbered from 1, and go on the login queue.
                Assert.IsTrue(client.Chat.SendToRoom(ChatType.General, "oh snap"));
                Assert.IsTrue(client.Chat.SendToRoom(ChatType.Trade, "wts"));

                var first = await ReceiveRoomRequestAsync(server);
                Assert.AreEqual("DEF70000" + "4F000000" + "03000000" + "02000000" + "01000000" + "00000000" + "00000000" + "00000000" + "00000000" +
                    "2F000000" + "01000000" + "02000000" + "02000000" + "BD300000" + "076F006800200073006E0061007000" +
                    "0C000000" + "01000050" + "00000000" + "02000000", Convert.ToHexString(first.Data));
                Assert.AreEqual(GameMessageGroup.LoginQueue, first.Queue);

                var second = await ReceiveRoomRequestAsync(server);
                Assert.IsTrue(WholeMessage.TryRead(second.Data, out GameMessageTurbineChatRequest request));
                Assert.AreEqual(2u, request.ContextId);
                Assert.AreEqual(0x30BEu, request.RoomId);
                Assert.AreEqual("wts", request.Text);
                Assert.AreEqual(ChatType.Trade, request.ChatType);

                await client.DisposeAsync();
            }
        }

        private static async Task<ReceivedMessage> ReceiveRoomRequestAsync(ScriptedServer server)
        {
            while (true)
            {
                var message = await server.ReceiveAsync();
                if (message.Data.Length >= 4 && BitConverter.ToUInt32(message.Data, 0) == (uint)GameMessageOpcode.TurbineChat)
                    return message;
            }
        }

        /// <summary>
        /// What follows a game action's opcode, sequence and action.
        /// </summary>
        private static string Arguments(ReceivedMessage action)
        {
            return Convert.ToHexString(action.Data.AsSpan(12));
        }

        private static ChatMessage Read(GameMessageGroup queue, string hex)
        {
            Assert.IsTrue(ChatMessage.TryRead(new InboundMessage(queue, Convert.FromHexString(hex)), out var chat), hex);
            return chat;
        }

        private static GameClient NewClient(ScriptedServer server)
        {
            return new GameClient(new GameClientOptions
            {
                Session = new ClientSessionOptions
                {
                    Connection = new ClientConnectionOptions
                    {
                        Host = "127.0.0.1",
                        Port = server.Port,
                        Account = ScriptedServer.Account,
                        Password = ScriptedServer.Password,
                    },
                    LoginCompleteDelay = TimeSpan.Zero,
                },
            });
        }
    }
}
