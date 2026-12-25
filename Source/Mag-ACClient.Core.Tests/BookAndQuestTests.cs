using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Reading books, contracts, and the list of quests, against the network tests' scripted server.
    /// The order of a book's messages and the contracts' numbers are from the retail captures, and the lines of the quest list are ACE's.
    /// </summary>
    [TestClass]
    public class BookAndQuestTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Note = 0x80000060;
        private const uint Sword = 0x80000061;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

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
        public async Task AScript_ReadsABook()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await server.SendAsync(TestMessages.ItemCreate(Note, "Tattered Note", Character, type: ItemType.Writable, usable: Usable.Contained), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Sword, "Sword", Character, usable: Usable.Contained), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Sword), "the note and the sword");

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    local note = book.read('Tattered Note')
                    print(note.id, note.name, note.inscription, note.scribe, note.max_pages, #note.pages)
                    for _, page in ipairs(note.pages) do print(page.author, page.text) end
                    print(book.read('Sword'))
                    print(book.read('Letter'))
                    print(book.read(note, { timeout = 0.2 }))");

                // The list of the pages has no text, and comes before the answer to the use.
                await server.ReceiveActionAsync(GameActionType.Use).WaitAsync(timeout);
                await SendAsync(server, new GameEventBookDataResponse(Note, 8, 8, 1000,
                    new[] { new PageData(5, "Asheron", "", false, null), new PageData(6, "Bob", "", true, null), new PageData(6, "Bob", "", true, "Sent along.") }, "My Diary", 5, "Bob"));
                await SendAsync(server, new GameEventUseDone(WeenieError.None));

                // One page is asked for at a time. An answer about another one isn't it.
                Assert.AreEqual("60000080" + "00000000", await ReceiveAsync(server, GameActionType.BookPageData));
                await SendAsync(server, new GameEventBookPageDataResponse(Note, 1, new PageData(5, "Asheron", "", false, "Not this one.")));
                await SendAsync(server, new GameEventBookPageDataResponse(Note, 0, new PageData(5, "Asheron", "", false, "I have done all I can for now.")));
                Assert.AreEqual("60000080" + "01000000", await ReceiveAsync(server, GameActionType.BookPageData));
                await SendAsync(server, new GameEventBookPageDataResponse(Note, 1, new PageData(6, "Bob", "", true, "")));

                await server.ReceiveActionAsync(GameActionType.Use).WaitAsync(timeout);
                await SendAsync(server, new GameEventUseDone(WeenieError.None));

                await server.ReceiveActionAsync(GameActionType.Use).WaitAsync(timeout);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                Assert.AreEqual(string.Join("\n",
                    $"{Note}\tTattered Note\tMy Diary\tBob\t8\t3",
                    "Asheron\tI have done all I can for now.",
                    "Bob\t",
                    "Bob\tSent along.",
                    "nil\tThe server didn't show anything to read in the Sword",
                    "nil\tnothing carried or nearby is called 'Letter'",
                    "nil\ttimed out"), string.Join("\n", Printed(log)));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_ListsAndAbandonsContracts()
        {
            using (var server = new ScriptedServer())
            {
                // The names and the numbers to do are in the dat files.
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await TestWorld.EnterAsync(server, client);

                // As a retail server listed them: one to be taken, one under way, one done for now, one that is counted and has no place.
                await SendAsync(server, new GameEventSendClientContractTrackerTable(new[]
                {
                    Entry(5, ContractStage.InProgress, 600, 0),
                    Entry(20, ContractStage.DoneOrPendingRepeat, 0, 69075),
                    Entry(33, ContractStage.Available, 0, 0),
                    Entry(61, ContractStage.ProgressCounter + 7, 0, 0),
                }));
                await SendAsync(server, new GameEventSendClientContractTracker(Entry(102, ContractStage.DoneOrPendingRepeat, 0, 0).Tracker, false, false));
                await WorldScript.WaitForAsync(() => client.Contracts.GetAll().Count == 5, "the contracts");

                var contracts = client.Contracts.GetAll();
                Assert.IsNotNull(contracts[3].Contract);
                Assert.AreEqual(7u, contracts[3].Count);
                StringAssert.StartsWith(contracts[3].Progress, "7");

                // It can be done again, and there is nothing to wait for.
                Assert.AreEqual(ContractStage.Available, contracts[4].Stage);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    for _, one in ipairs(contract.list()) do
                        print(one.id, one.status, one.count, one.ends_in and one.ends_in > 590 and one.ends_in <= 600, one.repeats_in and one.repeats_in > 69000, one.name ~= nil, one.area_position ~= nil)
                    end
                    print(contract.abandon(20))
                    print(contract.abandon(20))
                    print(contract.abandon('No Such Contract'))
                    print(contract.abandon('*'))
                    print(contract.abandon(contract.list()[1], { timeout = 0.2 }))
                    print(#contract.list())");

                Assert.AreEqual("14000000", await ReceiveAsync(server, GameActionType.AbandonContract));
                await SendAsync(server, new GameEventSendClientContractTracker(Entry(20, ContractStage.DoneOrPendingRepeat, 0, 69070).Tracker, true, false));
                Assert.AreEqual("05000000", await ReceiveAsync(server, GameActionType.AbandonContract));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                Assert.AreEqual(string.Join("\n",
                    "5\tin_progress\tnil\ttrue\tnil\ttrue\ttrue",
                    "20\tdone\tnil\tnil\ttrue\ttrue\ttrue",
                    "33\tavailable\tnil\tnil\tnil\ttrue\ttrue",
                    "61\tin_progress\t7\tnil\tnil\ttrue\tfalse",
                    "102\tavailable\tnil\tnil\tnil\ttrue\ttrue",
                    "true",
                    "false\tThe character has no such contract",
                    "false\tno contract is called 'No Such Contract'",
                    "false\t4 contracts are called '*'",
                    "false\ttimed out",
                    "4"), string.Join("\n", Printed(log)));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_TellsWhichQuestsAreReady()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    for _, one in ipairs(quest.list()) do
                        print(one.name, one.message, one.solves, one.max_solves, one.ready, one.ready_in and math.floor(one.ready_in / 100), math.floor(one.solved_ago / 100))
                    end
                    print(#quest.list())
                    print(quest.list())
                    print(quest.list({ timeout = 0.2 }))");

                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

                Assert.AreEqual("@myquests", await HearAsync(server));
                await SayAsync(server, $"pathwardencomplete - 1 solves ({now - 350})\"You have done \"this\".\" 1 0");
                await SayAsync(server, "Bob - 2 solves (of a riddle)");
                await SayAsync(server, $"stipendtimer_monthly - 3 solves ({now - 1000})\"\" -1 72000");
                await SayAsync(server, $"blankaugmentation - 2 solves ({now - 90000})\"\" -1 72000");

                Assert.AreEqual("@myquests", await HearAsync(server));
                await SayAsync(server, "Quest list is empty.");

                Assert.AreEqual("@myquests", await HearAsync(server));
                await SayAsync(server, "The command \"myquests\" is not currently enabled on this server.");

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                Assert.AreEqual(string.Join("\n",
                    "pathwardencomplete\tYou have done \"this\".\t1\t1\tfalse\tnil\t3",
                    "stipendtimer_monthly\t\t3\tnil\tfalse\t709\t10",
                    "blankaugmentation\t\t2\tnil\ttrue\t0\t900",
                    "0",
                    "nil\tThe command \"myquests\" is not currently enabled on this server.",
                    "nil\ttimed out"), string.Join("\n", Printed(log)));

                await client.DisposeAsync();
            }
        }

        private static ContractTrackerEntry Entry(uint id, ContractStage stage, double done, double repeats)
        {
            return new ContractTrackerEntry(id, new ContractTracker(1, id, stage, done, repeats));
        }

        private static async Task<string> ReceiveAsync(ScriptedServer server, GameActionType action)
        {
            return TestWorld.Arguments(await server.ReceiveActionAsync(action).WaitAsync(timeout));
        }

        /// <summary>
        /// What the character says next.
        /// </summary>
        private static async Task<string> HearAsync(ScriptedServer server)
        {
            var said = await server.ReceiveActionAsync(GameActionType.Talk).WaitAsync(timeout);
            var length = BitConverter.ToUInt16(said.Data, 12);
            return System.Text.Encoding.ASCII.GetString(said.Data, 14, length);
        }

        private static Task SayAsync(ScriptedServer server, string text)
        {
            return server.SendAsync(RecordingSender.Write(new GameMessageServerMessage(text, ChatMessageType.Broadcast)));
        }

        private Task SendAsync<T>(ScriptedServer server, T gameEvent) where T : IGameEvent<T>
        {
            return server.SendAsync(RecordingSender.WriteEvent(Character, stamp++, gameEvent));
        }

        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "quests.lua");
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

        private static string[] Printed(NamedLog log)
        {
            return log.Entries.Where(entry => !entry.Contains(": Script ")).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToArray();
        }
    }
}
