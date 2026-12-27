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
    /// Running an allegiance, against the network tests' scripted server, and the members who come and go.
    /// What the client sends is retail's. The answers are ACE's, because no capture has any.
    /// </summary>
    [TestClass]
    public class AllegianceCommandTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Bob = 0x50000022;
        private const uint Carol = 0x50000033;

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
        public async Task EachCommand_IsSent_AndItsAnswerTaken()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.SettleAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(allegiance.set_name('The good people'))
                    print(allegiance.clear('name'))
                    print(allegiance.set_motd('Be good'))
                    print(allegiance.motd())
                    print(allegiance.clear('motd'))
                    print(allegiance.motd())
                    for _, one in ipairs(allegiance.officers()) do print(one.name, one.title) end
                    print(allegiance.set_officer('bob', 2))
                    print(allegiance.set_officer('Nobody', 1))
                    print(allegiance.remove_officer('Bob'))
                    print(allegiance.clear('officers'))
                    print(table.concat(allegiance.officer_titles(), ', '))
                    print(allegiance.set_officer_title(1, 'Voice'))
                    print(allegiance.clear('officer_titles'))
                    print(allegiance.lock())
                    print(allegiance.lock())
                    print(allegiance.locked())
                    print(allegiance.unlock())
                    print(allegiance.locked())
                    print(#allegiance.approved())
                    print(allegiance.approve('+Bob'))
                    print(allegiance.approved()[1])
                    print(allegiance.clear('approved'))
                    print(#allegiance.bans())
                    print(allegiance.ban('Bob'))
                    print(allegiance.bans()[1])
                    print(allegiance.unban('Bob'))
                    print(allegiance.boot('Bob', { account = true }))
                    print(allegiance.chat_kick('Bob'))
                    print(allegiance.chat_gag('Bob'))
                    print(allegiance.chat_ungag('Bob'))
                    print(allegiance.boot('First'))
                    print(allegiance.bans())
                    print(allegiance.set_name('x'))
                    print(allegiance.approve(' '))
                    print(pcall(allegiance.set_officer, 'Bob', 4))
                    print(pcall(allegiance.clear, 'all'))");

                const string bob = "0300426F62000000";

                async Task AnswerAsync(GameActionType action, string arguments, string line)
                {
                    Assert.AreEqual(arguments, await ReceiveAsync(server, action), action.ToString());
                    await SayAsync(server, line);
                }

                await AnswerAsync(GameActionType.SetAllegianceName, "0F0054686520676F6F642070656F706C65000000", "Your allegiance name has been set.");
                await AnswerAsync(GameActionType.ClearAllegianceName, "", "Your allegiance name has been cleared.");
                await AnswerAsync(GameActionType.SetMotd, "0700426520676F6F64000000", "Your message of the day has been set.");
                await AnswerAsync(GameActionType.QueryMotd, "", "\"Be \"good\" -- or else\" -- First");
                await AnswerAsync(GameActionType.ClearMotd, "", "Your message of the day has been cleared.");
                await AnswerAsync(GameActionType.QueryMotd, "", "Your allegiance has not set a message of the day.");
                await AnswerAsync(GameActionType.ListAllegianceOfficers, "", "Allegiance Officers:\nFirst (Monarch)\nBob the Brave (Big (Bad) Boss)\n");
                await AnswerAsync(GameActionType.SetAllegianceOfficer, "0300626F6200000002000000", "Bob is now Seneschal.");
                await AnswerAsync(GameActionType.SetAllegianceOfficer, "06004E6F626F647901000000", "Nobody not found");
                await AnswerAsync(GameActionType.RemoveAllegianceOfficer, bob, "Bob has been removed from allegiance officers.");
                await AnswerAsync(GameActionType.ClearAllegianceOfficers, "", "The list of officers has been cleared.");
                await AnswerAsync(GameActionType.ListAllegianceOfficerTitles, "", "Allegiance Officer Titles:\n1. Speaker\n2. Seneschal\n3. Castellan\n");
                await AnswerAsync(GameActionType.SetAllegianceOfficerTitle, "010000000500566F69636500", "Your allegiance Speaker title has been set.");
                await AnswerAsync(GameActionType.ClearAllegianceOfficerTitles, "", "Your allegiance officer titles have been cleared.");
                await AnswerAsync(GameActionType.DoAllegianceLockAction, "02000000", "The allegiance is now locked.");
                await AnswerAsync(GameActionType.DoAllegianceLockAction, "02000000", "The allegiance is already locked.");
                await AnswerAsync(GameActionType.DoAllegianceLockAction, "04000000", "The allegiance is currently locked.");
                await AnswerAsync(GameActionType.DoAllegianceLockAction, "01000000", "The allegiance is now unlocked.");
                await AnswerAsync(GameActionType.DoAllegianceLockAction, "04000000", "The allegiance is currently unlocked.");
                await AnswerAsync(GameActionType.DoAllegianceLockAction, "05000000", "The approved vassals list is currently empty.");
                await AnswerAsync(GameActionType.SetAllegianceApprovedVassal, bob, "Bob is now an approved vassal.");
                await AnswerAsync(GameActionType.DoAllegianceLockAction, "05000000", "Approved vassals:\nBob");
                await AnswerAsync(GameActionType.DoAllegianceLockAction, "06000000", "The approved vassals list has been cleared.");
                await AnswerAsync(GameActionType.ListAllegianceBans, "", "The ban list is currently empty.");
                await AnswerAsync(GameActionType.AddAllegianceBan, bob, "Bob has been banned from the allegiance.");
                await AnswerAsync(GameActionType.ListAllegianceBans, "", "Allegiance ban list:\nBob");
                await AnswerAsync(GameActionType.RemoveAllegianceBan, bob, "Bob is no longer banned from the allegiance.");
                await AnswerAsync(GameActionType.BreakAllegianceBoot, bob + "01000000", "Bob has been removed from the allegiance.");
                await AnswerAsync(GameActionType.AllegianceChatBoot, bob + "10004E6F20726561736F6E20676976656E2E0000", "Bob has been booted from allegiance chat.");
                await AnswerAsync(GameActionType.AllegianceChatGag, bob + "01000000", "Bob has been gagged.");
                await AnswerAsync(GameActionType.AllegianceChatGag, bob + "00000000", "Bob has been ungagged.");
                await AnswerAsync(GameActionType.BreakAllegianceBoot, "050046697273740000000000", "You cannot boot yourself from the allegiance.");

                await ReceiveAsync(server, GameActionType.ListAllegianceBans);
                await SendAsync(server, new GameEventWeenieError(WeenieError.YouAreNotInAllegiance));
                await ReceiveAsync(server, GameActionType.SetAllegianceName);
                await SendAsync(server, new GameEventWeenieError(WeenieError.YouDoNotHaveAuthorityInAllegiance));

                await FinishAsync(script, log,
                    "true", "true", "true", "Be \"good\" -- or else\tFirst", "true", "\t",
                    "First\tMonarch", "Bob the Brave\tBig (Bad) Boss",
                    "true", "false\tNobody not found", "true", "true",
                    "Speaker, Seneschal, Castellan", "true", "true",
                    "true", "false\tThe allegiance is already locked.", "true", "true", "false",
                    "0", "true", "Bob", "true",
                    "0", "true", "Bob", "true",
                    "true", "true", "true", "true",
                    "false\tYou cannot boot yourself from the allegiance.",
                    "nil\tYouAreNotInAllegiance",
                    "false\tYouDoNotHaveAuthorityInAllegiance",
                    "false\tPlease specify an actual name.",
                    "false\tbad argument #2 to 'allegiance.set_officer' (an officer's level, 1, 2 or 3 expected, got number)",
                    "false\tbad argument #1 to 'allegiance.clear' ('name', 'motd', 'officers', 'officer_titles' or 'approved' expected, got string)");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AScript_HearsOfMembersWhoComeAndGo()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.SettleAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    local heard = 0
                    local unlisten = on('allegiance', function(e) print(e.kind, e.name, e.id) heard = heard + 1 end)
                    print('listening')
                    repeat sleep(0.02) until heard == 5
                    unlisten()");

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: listening"), "the script to listen");

                // The first word on the allegiance isn't news.
                await UpdateAsync(server, Bob);
                await SendAsync(server, new GameEventAllegianceLoginNotification(Bob, true));
                await SendAsync(server, new GameEventAllegianceLoginNotification(0x50000099, false));
                await UpdateAsync(server, Bob, Carol);
                await UpdateAsync(server, Bob, Carol);
                await UpdateAsync(server, Carol);
                await UpdateAsync(server);

                await FinishAsync(script, log,
                    "listening",
                    "online\tBob\t1342177314",
                    "offline\tnil\t1342177433",
                    "joined\tCarol\t1342177331",
                    "left\tBob\t1342177314",
                    "left\tCarol\t1342177331");

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// The character's own allegiance, with these vassals.
        /// </summary>
        private Task UpdateAsync(ScriptedServer server, params uint[] vassals)
        {
            var records = new List<AllegianceRecord>();

            foreach (var vassal in vassals)
                records.Add(new AllegianceRecord(Character, NewMember(vassal, vassal == Bob ? "Bob" : "Carol")));

            var hierarchy = new AllegianceHierarchy
            {
                Officers = [],
                OfficerTitles = [],
                Motd = string.Empty,
                MotdSetBy = string.Empty,
                AllegianceName = string.Empty,
                Monarch = NewMember(Character, "First"),
                Records = records,
            };

            return SendAsync(server, new GameEventAllegianceUpdate(1, new AllegianceProfile((uint)vassals.Length + 1, (uint)vassals.Length, hierarchy)));
        }

        private static AllegianceData NewMember(uint id, string name)
        {
            return new AllegianceData(id, 0, 0, AllegianceIndex.LoggedIn, Gender.Male, HeritageGroup.Aluvian, 1, Level: 30, Loyalty: 10, Leadership: 5,
                TimeOnline: 445, AllegianceAge: 456, name);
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

        private static async Task FinishAsync(Script script, NamedLog log, params string[] expected)
        {
            await script.Completion.WaitAsync(timeout);
            Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

            var printed = log.Entries.Where(entry => !entry.Contains(": Script "))
                .Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToArray();
            CollectionAssert.AreEqual(expected, printed, string.Join(Environment.NewLine, printed));
        }
    }
}
