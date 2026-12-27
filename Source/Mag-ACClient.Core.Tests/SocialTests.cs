using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// The friends list, the squelch list and the titles, against the network tests' scripted server.
    /// The server's answers, and their order, are the ones in the retail captures or in ACE.
    /// </summary>
    [TestClass]
    public class SocialTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Spammer = 0x50000022;
        private const uint Futality = 0x5016EA8F;
        private const uint Chien = 0x50000044;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        // Each of the 128 bits, as retail's servers sent it for somebody squelched altogether.
        private static readonly uint[] everything = [uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue];

        private string directory;
        private uint stamp = 2;

        [TestInitialize]
        public void MakeADirectory()
        {
            directory = Directory.CreateTempSubdirectory("mag-acclient-").FullName;
        }

        [TestCleanup]
        public void RemoveTheDirectory()
        {
            Directory.Delete(directory, true);
        }

        [TestMethod]
        public async Task Friends_AreAddedAndRemoved_AndComeAndGo()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await SendAsync(server, new GameEventFriendsListUpdate([NewFriend(Chien, "+Chien", true)], FriendsUpdateType.FullList));
                await WorldScript.WaitForAsync(() => client.Friends.All.Count == 1, "the list");

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    local heard = 0
                    local unlisten = on('friend', function(e) print('event', e.kind, e.name, e.id, e.online) heard = heard + 1 end)
                    local function show() for _, one in ipairs(friend.list()) do print(one.id, one.name, one.online) end end
                    show()
                    print(friend.add('Fuality'))
                    print(friend.add(' futality '))
                    show()
                    print(friend.remove('nobody'))
                    print(friend.remove('chien'))
                    repeat sleep(0.02) until heard == 3
                    print(friend.clear(), #friend.list())
                    unlisten()");

                // The lengths and the padding are the captures': "Fuality" came to 07004675616C697479000000.
                Assert.AreEqual("07004675616C697479000000", await ReceiveAsync(server, GameActionType.AddFriend));
                await SendAsync(server, new GameEventCommunicationTransientString("That character does not exist."));
                Assert.AreEqual("0800667574616C6974790000", await ReceiveAsync(server, GameActionType.AddFriend));
                await SayAsync(server, "Futality has been added to your friends list.");
                await SendAsync(server, new GameEventFriendsListUpdate([NewFriend(Futality, "Futality", false)], FriendsUpdateType.FriendAdded));

                Assert.AreEqual("44000050", await ReceiveAsync(server, GameActionType.RemoveFriend));
                await SendAsync(server, new GameEventFriendsListUpdate([NewFriend(Chien, "+Chien", true)], FriendsUpdateType.FriendRemoved));
                await Task.Delay(200);
                await SendAsync(server, new GameEventFriendsListUpdate([NewFriend(Futality, "Futality", true)], FriendsUpdateType.FriendStatusChanged));
                Assert.AreEqual(string.Empty, await ReceiveAsync(server, GameActionType.RemoveAllFriends));

                await FinishAsync(script, log,
                    "1342177348\t+Chien\ttrue",
                    "false\tThat character does not exist.",
                    "event\tadded\tFutality\t1343679119\tfalse",
                    "true",
                    "1342177348\t+Chien\ttrue",
                    "1343679119\tFutality\tfalse",
                    "false\tThat character is not on your friends list",
                    "event\tremoved\t+Chien\t1342177348\ttrue",
                    "true",
                    "event\tonline\tFutality\t1343679119\ttrue",
                    "true\t0");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task TheSquelched_ArentHeard()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    local heard = 0
                    local unlisten = on('chat', function(e) if e.sender or e.type == 'Craft' then print('heard', e.text) heard = heard + 1 end end)
                    print(squelch.add('nobody'))
                    print(squelch.add('spammer'))
                    local all = squelch.list()
                    print(#all, all[1].name, all[1].id, all[1].account, #all[1].types)
                    print(squelch.add('Spammer'))
                    print(squelch.remove('Spammer', { type = 'speech' }))
                    print(squelch.add('Spammer', { account = true }))
                    print(squelch.list()[1].account)
                    print(squelch.hide('craft'))
                    print(squelch.hide('Craft'))
                    print(table.concat(squelch.hidden(), ' '))
                    print(squelch.show('combat_enemy'))
                    print(pcall(squelch.hide, 'gossip'))
                    repeat sleep(0.02) until heard == 3
                    unlisten()");

                Assert.AreEqual("010000000000000006006E6F626F647901000000", await ReceiveAsync(server, GameActionType.ModifyCharacterSquelch));
                await SayAsync(server, "That person does not exist!");

                // As in the captures: the line, and then the list.
                Assert.AreEqual("0100000000000000070073" + "70616D6D657200000001000000", await ReceiveAsync(server, GameActionType.ModifyCharacterSquelch));
                await SayAsync(server, "You squelch Spammer.");
                await SquelchedAsync(server, everything, false);
                await SpeakAsync(server, "buy my things");

                // The script leaves the words out by the list as it is when they reach it.
                await Task.Delay(300);

                // ACE's words, and one sheet of 32 bits.
                await ReceiveAsync(server, GameActionType.ModifyCharacterSquelch);
                await SayAsync(server, "Spammer is already squelched.");
                await SquelchedAsync(server, everything, false);
                Assert.AreEqual("00000000000000000700537" + "0616D6D657200000002000000", await ReceiveAsync(server, GameActionType.ModifyCharacterSquelch));
                await SayAsync(server, "Spammer has been unsquelched on the Speech channel.");
                await SquelchedAsync(server, [uint.MaxValue & ~(1u << (int)ChatMessageType.Speech)], false);
                await SpeakAsync(server, "hello");
                await WorldScript.WaitForAsync(() => log.Has("[script] Information: heard\thello"), "the words, before the next list hides them");

                Assert.AreEqual("0100000007005370616D6D6572000000", await ReceiveAsync(server, GameActionType.ModifyAccountSquelch));
                await SayAsync(server, "Spammer's account has been squelched.");
                await SquelchedAsync(server, [uint.MaxValue], true);

                // Retail sent the list before the line.
                Assert.AreEqual("0100000018000000", await ReceiveAsync(server, GameActionType.ModifyGlobalSquelch));
                await SquelchedAsync(server, [uint.MaxValue], true, 1u << (int)ChatMessageType.Craft);
                await SayAsync(server, "You succeeded to add a global squelch.");
                await ReceiveAsync(server, GameActionType.ModifyGlobalSquelch);
                await SayAsync(server, "The Craft channel is already squelched.");
                await ReceiveAsync(server, GameActionType.ModifyGlobalSquelch);
                await SquelchedAsync(server, [uint.MaxValue], true, 1u << (int)ChatMessageType.Craft);

                await Task.Delay(300);
                await SpeakAsync(server, "buy more");
                await server.SendAsync(RecordingSender.Write(new GameMessageServerMessage("You make a pie.", ChatMessageType.Craft)));
                await server.SendAsync(TestMessages.Speech("hi", "Somebody", 0x50000077));

                // The server has left out the tells that aren't to be heard.
                await SendAsync(server, new GameEventTell("psst", "Spammer", Spammer, Character, ChatMessageType.Tell, 0));

                await FinishAsync(script, log,
                    "false\tThat person does not exist!",
                    "true",
                    "1\tSpammer\t1342177314\tfalse\t14",
                    "false\tSpammer is already squelched.",
                    "true",
                    "heard\thello",
                    "true",
                    "true",
                    "true",
                    "false\tThe Craft channel is already squelched.",
                    "Craft",
                    "true",
                    "false\tbad argument #1 to 'squelch.hide' (one of 'Speech', 'Tell', 'Combat', 'Magic', 'Emote', 'Appraisal', 'Spellcasting', 'Allegiance', 'Fellowship', 'CombatEnemy', 'CombatSelf', 'Recall', 'Craft', 'Salvaging' expected, got string)",
                    "heard\thi",
                    "heard\tpsst");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ATitle_IsShown_IfTheCharacterHasIt()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await TestWorld.EnterAsync(server, client);
                await SendAsync(server, new GameEventCharacterTitle(1, CharacterTitle.Adventurer, [(uint)CharacterTitle.Adventurer, (uint)CharacterTitle.BaneoftheRemoran]));
                await WorldScript.WaitForAsync(() => client.Titles.All.Count == 2, "the titles");

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    local heard = 0
                    local unlisten = on('title', function(e) print('event', e.name, e.id, e.new, e.shown) heard = heard + 1 end)
                    for _, one in ipairs(title.list()) do print(one.id, one.name, one.shown) end
                    print(title.show('Warrior'))
                    print(title.show(8))
                    print(title.show('adventurer'))
                    print(title.show('bane*'))
                    repeat sleep(0.02) until heard == 2
                    for _, one in ipairs(title.list()) do print(one.name, one.shown) end
                    unlisten()");

                var bane = (uint)CharacterTitle.BaneoftheRemoran;
                Assert.AreEqual(Convert.ToHexString(BitConverter.GetBytes(bane)), await ReceiveAsync(server, GameActionType.TitleSet));
                await SendAsync(server, new GameEventUpdateTitle(bane, true));
                await Task.Delay(200);
                await SendAsync(server, new GameEventUpdateTitle((uint)CharacterTitle.Warrior, false));

                await FinishAsync(script, log,
                    "1\tAdventurer\ttrue",
                    $"{bane}\tBane of the Remoran\tfalse",
                    "false\tthe character has no title 'Warrior'",
                    "false\tThe character doesn't have that title",
                    "true",
                    $"event\tBane of the Remoran\t{bane}\tfalse\ttrue",
                    "true",
                    "event\tWarrior\t8\ttrue\tfalse",
                    "Adventurer\tfalse",
                    "Bane of the Remoran\ttrue",
                    "Warrior\tfalse");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public void ATitlesName_WithoutTheDatFiles_IsAcesInWords()
        {
            Assert.AreEqual("Life Mage", TitleNames.GetName(null, (uint)CharacterTitle.LifeMage));
            Assert.AreEqual("99999", TitleNames.GetName(null, 99999));

            // With them every title that ACE knows has one.
            foreach (var title in Enum.GetValues<CharacterTitle>())
            {
                if (title is not CharacterTitle.Invalid and not CharacterTitle.NullTitle)
                    Assert.IsFalse(string.IsNullOrWhiteSpace(TitleNames.GetName(DatFiles.Physics.Titles, (uint)title)), title.ToString());
            }
        }

        private Task SquelchedAsync(ScriptedServer server, uint[] filters, bool isAccount, params uint[] everyone)
        {
            return SendAsync(server, new GameEventSetSquelchDB(new SquelchList([],
                [new SquelchedCharacter(Spammer, new SquelchInfo(filters, "Spammer", isAccount))], new SquelchInfo(everyone, string.Empty, false))));
        }

        private static Task SpeakAsync(ScriptedServer server, string text)
        {
            return server.SendAsync(TestMessages.Speech(text, "Spammer", Spammer));
        }

        private static FriendData NewFriend(uint id, string name, bool isOnline)
        {
            return new FriendData(id, isOnline, false, name, [], []);
        }

        private Task SendAsync<T>(ScriptedServer server, T message) where T : IGameEvent<T>
        {
            return server.SendAsync(RecordingSender.WriteEvent(Character, stamp++, message));
        }

        private static Task SayAsync(ScriptedServer server, string text)
        {
            return server.SendAsync(RecordingSender.Write(new GameMessageServerMessage(text, ChatMessageType.Broadcast)));
        }

        private static async Task<string> ReceiveAsync(ScriptedServer server, GameActionType action)
        {
            return TestWorld.Arguments(await server.ReceiveActionAsync(action).WaitAsync(timeout));
        }

        /// <summary>
        /// Starts a script, and gives it the server's messages as whoever runs a script does.
        /// </summary>
        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "script.lua");
            File.WriteAllText(path, source);

            var script = new Script(client, path, log.Create("script"));

            _ = Task.Run(async () =>
            {
                await foreach (var message in client.Messages.ReadAllAsync())
                    script.OnMessage(message);
            });

            script.Start();
            return script;
        }

        /// <summary>
        /// Checks what a script printed. Whether an event comes before or after the answer to the call that brought it isn't said, so events are
        /// compared among themselves.
        /// </summary>
        private static async Task FinishAsync(Script script, NamedLog log, params string[] expected)
        {
            await script.Completion.WaitAsync(timeout);
            Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

            var printed = log.Entries.Where(entry => !entry.Contains(": Script "))
                .Select(entry => entry.Replace("[script] Information: ", string.Empty)).OrderBy(IsEvent).ToArray();
            expected = expected.OrderBy(IsEvent).ToArray();
            CollectionAssert.AreEqual(expected, printed, string.Join(Environment.NewLine, printed));
        }

        private static bool IsEvent(string line)
        {
            return line.StartsWith("event", StringComparison.Ordinal);
        }
    }
}
