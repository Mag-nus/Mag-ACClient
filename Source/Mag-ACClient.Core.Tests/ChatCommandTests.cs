using System;
using System.Numerics;
using System.Text;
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
    /// What the client does with a typed line, by the retail client's rules, over real sockets to the network tests' scripted server.
    /// </summary>
    [TestClass]
    public class ChatCommandTests
    {
        private const uint Character = 0x50000001;
        private const uint Friend = 0x50000002;
        private const uint Here = 0xA9B40019;

        private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);

        [TestMethod]
        public void TheTable_HasTheRetailClientsWords()
        {
            // 116 words in all: 107 that run something, and nine that are only topics of its help.
            Assert.AreEqual(107, ChatCommandTable.CommandCount);

            Assert.IsTrue(ChatCommandTable.TryGetCommand("TELL", out var command));
            Assert.AreEqual(ChatCommand.Tell, command);
            Assert.IsTrue(ChatCommandTable.TryGetCommand("ls", out command));
            Assert.AreEqual(ChatCommand.Lifestone, command);
            Assert.IsTrue(ChatCommandTable.TryGetCommand("framerate", out command));
            Assert.AreEqual(ChatCommand.NotSupported, command);

            foreach (var topic in new[] { "commands", "allegiances", "channels", "chatting", "mr", "pr", "death", "status", "text", "bug", "quit" })
                Assert.IsFalse(ChatCommandTable.TryGetCommand(topic, out _), topic);

            Assert.IsTrue(ChatCommandTable.TryGetRoom("cg", out var room));
            Assert.AreEqual(ChatType.General, room);
            Assert.IsTrue(ChatCommandTable.TryGetRoom("a", out room));
            Assert.AreEqual(ChatType.Allegiance, room);
            Assert.IsFalse(ChatCommandTable.TryGetRoom("f", out _));

            Assert.AreEqual(Channel.Fellow, ChatCommandTable.GetChannel("Party"));
            Assert.AreEqual(Channel.AllegianceBroadcast, ChatCommandTable.GetChannel("a"));
            Assert.AreEqual(Channel.CoVassals, ChatCommandTable.GetChannel("co-vassals"));
            Assert.AreEqual(Channel.Olthoi, ChatCommandTable.GetChannel("ol"));
            Assert.AreEqual(Channel.Undef, ChatCommandTable.GetChannel("general"));
        }

        [TestMethod]
        public async Task ATypedLine_DoesWhatTheRetailClientDoesWithIt()
        {
            using (var server = new ScriptedServer())
            {
                var client = await EnterWorldAsync(server);
                var chat = client.Chat;

                // Plain text is said aloud, trimmed, and nothing at all sends nothing.
                Assert.AreEqual(ChatInputOutcome.Nothing, chat.Submit("   ").Outcome);
                Assert.AreEqual(ChatInputOutcome.Sent, chat.Submit("  hello  there  ").Outcome);
                Assert.AreEqual("hello  there", Text(await server.ReceiveActionAsync(GameActionType.Talk)));

                // A command's words are put back together with one space between them.
                Assert.AreEqual(ChatInputOutcome.Sent, chat.Submit("/say hello   there").Outcome);
                Assert.AreEqual("hello there", Text(await server.ReceiveActionAsync(GameActionType.Talk)));
                Assert.AreEqual(new ChatInputResult(ChatInputOutcome.Refused, "You must specify the text you wish to say!"), chat.Submit("@S"));

                // A colon or a semicolon is an emote.
                chat.Submit(":waves");
                Assert.AreEqual("waves", Text(await server.ReceiveActionAsync(GameActionType.Emote)));
                chat.Submit("/me bows low");
                Assert.AreEqual("bows low", Text(await server.ReceiveActionAsync(GameActionType.Emote)));
                Assert.AreEqual(ChatInputOutcome.Nothing, chat.Submit("/e").Outcome);

                // A tell is a name, a comma and the text, and a retell goes to the same name.
                Assert.AreEqual("Use comma after the name for targeted chat.", chat.Submit("/tell Wan Sho hf").Message);
                Assert.AreEqual("You must first provide a name using @tell", chat.Submit("/rt again").Message);

                chat.Submit("/tell +Wan Sho, hf");
                Assert.AreEqual("02006866" + "070057616E2053686F000000", Arguments(await server.ReceiveActionAsync(GameActionType.Tell)));
                chat.Submit("/rt more");
                Assert.AreEqual("04006D6F72650000" + "070057616E2053686F000000", Arguments(await server.ReceiveActionAsync(GameActionType.Tell)));

                // A reply goes to the player who last sent a tell, by ID.
                Assert.AreEqual("Someone must @tell you first!", chat.Submit("/r thanks").Message);

                await server.SendAsync(TestMessages.Build(GameMessageOpcode.GameEvent, writer =>
                {
                    writer.Write(Character);
                    writer.Write(2u);
                    writer.Write(0x02BDu);
                    writer.WriteString16L("hi");
                    writer.WriteString16L("Friend");
                    writer.Write(Friend);
                    writer.Write(Character);
                    writer.Write((uint)ChatMessageType.Tell);
                    writer.Write(0u);
                }));

                for (var i = 0; i < 200 && chat.LastTeller == 0; i++)
                    await Task.Delay(10);

                Assert.AreEqual(Friend, chat.LastTeller);
                chat.Submit("/reply thanks");
                Assert.AreEqual("06007468616E6B73" + "02000050", Arguments(await server.ReceiveActionAsync(GameActionType.TalkDirect)));

                // The game's own channels, by the command word.
                chat.Submit("/f the next  part");
                Assert.AreEqual("00080000" + "0D00746865206E657874207061727400", Arguments(await server.ReceiveActionAsync(GameActionType.ChatChannel)));
                Assert.AreEqual("You must specify the text you wish to broadcast!", chat.Submit("/fellowship").Message);

                chat.Submit("/ab hear me");
                Assert.AreEqual("00000002", Arguments(await server.ReceiveActionAsync(GameActionType.ChatChannel)).Substring(0, 8));
                Assert.AreEqual(ChatInputResult.NotValid, chat.Submit("/ab"));

                // A channel that has no command of its own still works by its name.
                chat.Submit("/celhan for the hand");
                Assert.AreEqual("00000008", Arguments(await server.ReceiveActionAsync(GameActionType.ChatChannel)).Substring(0, 8));

                // What the retail client doesn't know goes to the server as speech, with a slash turned into an at sign.
                chat.Submit("/acehelp me  please");
                Assert.AreEqual("@acehelp me  please", Text(await server.ReceiveActionAsync(GameActionType.Talk)));
                chat.Submit("@commands");
                Assert.AreEqual("@commands", Text(await server.ReceiveActionAsync(GameActionType.Talk)));

                // What it does know and this client doesn't do is not sent.
                var unsupported = chat.Submit("/framerate");
                Assert.AreEqual(ChatInputOutcome.NotSupported, unsupported.Outcome);

                // The recalls, and the two questions.
                chat.Submit("/ls");
                Assert.AreEqual(12, (await server.ReceiveActionAsync(GameActionType.TeleToLifestone)).Data.Length);
                chat.Submit("/mp");
                await server.ReceiveActionAsync(GameActionType.TeleToMarketPlace);
                Assert.AreEqual(ChatInputOutcome.Refused, chat.Submit("/lifestone now").Outcome);

                chat.Submit("/age");
                Assert.AreEqual("00000000", Arguments(await server.ReceiveActionAsync(GameActionType.QueryAge)));
                chat.Submit("/birth");
                Assert.AreEqual("00000000", Arguments(await server.ReceiveActionAsync(GameActionType.QueryBirth)));

                // Away from the keyboard, and its message, which ends with a line break.
                chat.Submit("/afk");
                Assert.AreEqual("01000000", Arguments(await server.ReceiveActionAsync(GameActionType.SetAfkMode)));
                Assert.AreEqual(ChatInputOutcome.Nothing, chat.Submit("/afk off").Outcome);
                chat.Submit("/afk msg gone  fishing");
                Assert.AreEqual("gone fishing\n", Text(await server.ReceiveActionAsync(GameActionType.SetAfkMessage)));
                StringAssert.StartsWith(chat.Submit("/afk maybe").Message, "@afk");

                await client.DisposeAsync();
            }
        }

        // A line that came in a room, whose sender called it Allegiance.
        private static ChatMessage RoomLine(uint roomId)
        {
            var id = Convert.ToHexString(BitConverter.GetBytes(roomId));
            var data = Convert.FromHexString("DEF70000" + "3A000000" + "01000000" + "01000000" + "01000000" + "1E000B00" + "01000000" + "1E000B00" +
                "00000000" + "1A000000" + id + "014100" + "014100" + "0C000000" + "D60F1450" + "00000000" + "01000000");
            Assert.IsTrue(ChatMessage.TryRead(new InboundMessage(GameMessageGroup.LoginQueue, data), out var line));
            return line;
        }

        [TestMethod]
        public async Task ChatRoomCommands_NeedTheRoom_AndAreHeldToOneASecond()
        {
            using (var server = new ScriptedServer())
            {
                var client = await EnterWorldAsync(server);
                var chat = client.Chat;

                Assert.AreEqual("Turbine chat is not available.", chat.Submit("/general hello").Message);
                Assert.AreEqual(ChatInputResult.NotValid with { AlsoNotValid = true }, chat.Submit("/general"));

                await server.SendAsync(TestMessages.Build(GameMessageOpcode.GameEvent, writer =>
                {
                    writer.Write(Character);
                    writer.Write(2u);
                    writer.Write(0x0295u);
                    foreach (var room in new uint[] { 0, 0x30BD, 0x30BE, 0, 0, 0x30C4, 0, 0, 0, 0 })
                        writer.Write(room);
                }));

                for (var i = 0; i < 200 && chat.Rooms.General == 0; i++)
                    await Task.Delay(10);

                // The room a line came in says what it is, whatever kind its sender put on it.
                var general = RoomLine(0x30BD);
                Assert.IsTrue(chat.TryMatchRoom(general));
                Assert.AreEqual(ChatType.General, general.RoomType);
                Assert.IsFalse(chat.TryMatchRoom(RoomLine(0x1234)));

                Assert.AreEqual(ChatInputOutcome.Sent, chat.Submit("/cg oh  snap").Outcome);

                var request = await server.ReceiveOpcodeAsync(GameMessageOpcode.TurbineChat);
                Assert.IsTrue(WholeMessage.TryRead(request.Data, out GameMessageTurbineChatRequest sent));
                Assert.AreEqual(1u, sent.ContextId);
                Assert.AreEqual(0x30BDu, sent.RoomId);
                Assert.AreEqual("oh snap", sent.Text);
                Assert.AreEqual(ChatType.General, sent.ChatType);
                Assert.AreEqual(Character, sent.SenderId);

                // A second message in the same second is refused, as the retail client refuses it.
                Assert.AreEqual("You must wait 0s before communicating again!", chat.Submit("/trade wts").Message);

                // The allegiance has no room, the character is no Olthoi, and a link's mark-up isn't sent.
                Assert.AreEqual("You are not in an allegiance!", chat.Submit("/a hello").Message);
                Assert.AreEqual("You are not listening to the Olthoi channel!", chat.Submit("/o hiss").Message);
                Assert.AreEqual(ChatInputResult.NotValid, chat.Submit("/ct <Tell:IIDString:1:x>x<\\Tell>"));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task LeavingTheWorld_ForgetsTheWorld()
        {
            using (var server = new ScriptedServer())
            {
                var client = await EnterWorldAsync(server);
                Assert.AreEqual(1, client.Objects.Count);
                Assert.IsNotNull(client.Character.Description);

                var leaving = client.LeaveWorldAsync();
                await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterLogOff);
                await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterLogOff));
                await server.SendAsync(TestMessages.CharacterList("testaccount", 11, (Character, "First")));

                var list = await leaving.WaitAsync(timeout);
                Assert.AreEqual(1, list.Characters.Count);
                Assert.AreEqual(ClientSessionState.CharacterSelect, client.Session.State);
                Assert.AreEqual(0, client.Objects.Count);
                Assert.IsNull(client.Character.Description);

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// A client in the world, with its position report and login complete already sent, so that what follows is only what the test sets off.
        /// </summary>
        private static async Task<GameClient> EnterWorldAsync(ScriptedServer server)
        {
            var client = new GameClient(new GameClientOptions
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
                    LoginCompleteDelay = TimeSpan.FromMilliseconds(120),
                    PositionReportDelay = TimeSpan.FromMilliseconds(20),
                },
            });

            var loggingIn = client.LogInAsync();
            await server.AcceptAsync();
            await server.SendAsync(TestMessages.CharacterList("testaccount", 11, (Character, "First")));
            await loggingIn.WaitAsync(timeout);

            var entering = client.EnterWorldAsync(Character);
            await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterEnterWorldRequest);
            await server.SendAsync(TestMessages.Opcode(GameMessageOpcode.CharacterEnterWorldServerReady));
            await server.ReceiveOpcodeAsync(GameMessageOpcode.CharacterEnterWorld);

            await server.SendAsync(TestMessages.PlayerCreate(Character), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ObjectCreate(Character, Here, Vector3.One, Quaternion.Identity, firstSequence: 1), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.PlayerDescription(Character));

            await server.ReceiveActionAsync(GameActionType.AutonomousPosition);
            await server.ReceiveActionAsync(GameActionType.LoginComplete);
            await entering.WaitAsync(timeout);

            // The description reaches the client's state before the test goes on.
            for (var i = 0; i < 200 && client.Character.Description == null; i++)
                await Task.Delay(10);

            return client;
        }

        /// <summary>
        /// What follows a game action's opcode, sequence and action.
        /// </summary>
        private static string Arguments(ReceivedMessage action)
        {
            return Convert.ToHexString(action.Data.AsSpan(12));
        }

        /// <summary>
        /// The text that is a game action's first argument.
        /// </summary>
        private static string Text(ReceivedMessage action)
        {
            var length = BitConverter.ToUInt16(action.Data, 12);
            return Encoding.Latin1.GetString(action.Data, 14, length);
        }
    }
}
