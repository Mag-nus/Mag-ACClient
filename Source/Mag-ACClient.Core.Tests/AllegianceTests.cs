using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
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
    /// The character's allegiance, against the network tests' scripted server.
    /// The server's answers, and their order, are the ones in the retail captures or in ACE.
    /// </summary>
    [TestClass]
    public class AllegianceTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Bob = 0x50000022;
        private const uint Carol = 0x50000033;
        private const uint Mona = 0x50000044;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private static readonly AllegianceData self = NewMember(Character, "First", 1);
        private static readonly AllegianceData bob = NewMember(Bob, "Bob the Brave", 2);
        private static readonly AllegianceData carol = NewMember(Carol, "Carol", 1);
        private static readonly AllegianceData mona = NewMember(Mona, "Mona", 3) with { Flags = AllegianceIndex.Undefined, Level = null };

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
        public async Task AScript_SwearsAndBreaks()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    local function show()
                        for _, one in ipairs(allegiance.members()) do
                            print(one.id, one.name, one.level, one.rank, one.online, one.monarch, one.patron, one.vassal, one.distance)
                        end
                    end
                    print(allegiance.current(), #allegiance.members())
                    print(allegiance.break_patron())
                    print(allegiance.break_vassal('Carol'))
                    print(allegiance.swear('Crier'))
                    print(allegiance.swear(world.find('Crier')))
                    print(allegiance.swear(character.id()))
                    print(allegiance.swear('Bob*'))
                    print(allegiance.swear('Bob*'))
                    local now = allegiance.current()
                    print(now.name, now.size, now.locked, now.monarch, now.monarch_id, now.patron, now.patron_id, now.rank, now.vassals, now.followers)
                    show()
                    print(allegiance.swear('Carol'))
                    print(allegiance.break_patron({ timeout = 5 }))
                    now = allegiance.current()
                    print(now.monarch, now.patron, now.patron_id, now.vassals, now.followers)
                    show()
                    print(allegiance.swear('Carol'))
                    print(allegiance.break_vassal(0x50000099))
                    print(allegiance.break_vassal('*'))
                    print(allegiance.refresh())
                    print(allegiance.refresh())
                    print(allegiance.break_vassal('carol'))
                    print(allegiance.break_vassal(0x50000055))
                    print(allegiance.current())");

                Assert.AreEqual("22000050", await ReceiveAsync(server, GameActionType.SwearAllegiance));

                // As in the captures: the question is answered, the server says who the patron and the monarch are, the client asks anew for each,
                // and the allegiance comes. Here the character has two vassals of its own.
                await SendAsync(server, GameEventType.CharacterConfirmationDone, writer =>
                {
                    writer.Write((uint)ConfirmationType.SwearAllegiance);
                    writer.Write(0x212u);
                });
                await PatronAsync(server, 1, Bob);
                await SayAsync(server, "Bob the Brave has accepted your oath of Allegiance!");
                await MonarchAsync(server, 1, Mona);
                Assert.AreEqual("01000000", await ReceiveAsync(server, GameActionType.AllegianceUpdateRequest));
                Assert.AreEqual("01000000", await ReceiveAsync(server, GameActionType.AllegianceUpdateRequest));
                var dave = NewMember(0x50000055, "dave", 1);
                await UpdateAsync(server, 1, 3218, 2, mona, (Mona, bob), (Bob, self), (Character, dave), (Character, carol));

                Assert.AreEqual("22000050", await ReceiveAsync(server, GameActionType.BreakAllegiance));
                await SayAsync(server, "You have broken your Allegiance to Bob the Brave!");
                await ErrorAsync(server, WeenieError.None);
                await UpdateAsync(server, 1, 3, 2, self, (Character, dave), (Character, carol));

                // The first opens the panel, and the second closes it and opens it again. ACE answers the closing too.
                Assert.AreEqual("01000000", await ReceiveAsync(server, GameActionType.AllegianceUpdateRequest));
                await UpdateAsync(server, 1, 3, 2, self, (Character, dave), (Character, carol));
                Assert.AreEqual("00000000", await ReceiveAsync(server, GameActionType.AllegianceUpdateRequest));
                Assert.AreEqual("01000000", await ReceiveAsync(server, GameActionType.AllegianceUpdateRequest));
                await UpdateAsync(server, 1, 3, 2, self, (Character, dave), (Character, carol));

                Assert.AreEqual("33000050", await ReceiveAsync(server, GameActionType.BreakAllegiance));
                await UpdateAsync(server, 1, 2, 1, self, (Character, dave));
                Assert.AreEqual("55000050", await ReceiveAsync(server, GameActionType.BreakAllegiance));
                await UpdateAsync(server, 0, 0, 0, null);

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                var printed = Printed(log);
                CollectionAssert.AreEqual(new[]
                {
                    "nil\t0",
                    "false\tYou have no patron",
                    "false\tno vassal is called 'Carol'",
                    "false\tno player nearby is called 'Crier'",
                    "false\tCrier isn't a player",
                    "false\tYou can't swear allegiance to yourself",
                    "true",
                    "false\tYou have already sworn allegiance to Bob the Brave",
                    "The good people\t3218\ttrue\tMona\t1342177348\tBob the Brave\t1342177314\t1\t2\t2",
                    "1342177348\tMona\tnil\t3\tfalse\ttrue\tfalse\tfalse\tnil",
                    "1342177314\tBob the Brave\t30\t2\ttrue\tfalse\ttrue\tfalse\t1",
                    "1342177281\tFirst\t30\t1\ttrue\tfalse\tfalse\tfalse\t0",
                    "1342177331\tCarol\t30\t1\ttrue\tfalse\tfalse\ttrue\t1",
                    "1342177365\tdave\t30\t1\ttrue\tfalse\tfalse\ttrue\tnil",
                    "false\tYou have already sworn allegiance to Bob the Brave",
                    "true",
                    "First\tnil\tnil\t2\t2",
                    "1342177281\tFirst\t30\t1\ttrue\ttrue\tfalse\tfalse\t0",
                    "1342177331\tCarol\t30\t1\ttrue\tfalse\tfalse\ttrue\t1",
                    "1342177365\tdave\t30\t1\ttrue\tfalse\tfalse\ttrue\tnil",
                    "false\tCarol is already in your allegiance",
                    "false\tThat person is not your vassal",
                    "false\t2 vassals are called '*'",
                    "true",
                    "true",
                    "true",
                    "true",
                    "nil",
                }, printed, string.Join("\n", printed));

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// The ways to say no, with lines and errors that say nothing about the offer before them.
        /// </summary>
        [TestMethod]
        public async Task AnOffer_ComesToNothing_WhenTheServerSaysSo()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                foreach (var line in new[]
                {
                    "Bob the Brave is busy.",
                    "Bob the Brave has declined your offer of allegiance.",
                    "Bob the Brave did not respond to your offer of allegiance.",
                    "Bob the Brave is not accepting allegiance requests.",
                    "Bob the Brave already has the maximum # of vassals",
                    "You cannot swear allegiance to Bob the Brave.",
                    "You are banned from joining Bob the Brave's allegiance.",
                    "The Olthoi have loyalty only to their Olthoi Queen!",
                })
                {
                    var offer = client.Allegiance.SwearAsync(Bob);
                    await ReceiveAsync(server, GameActionType.SwearAllegiance);
                    await SayAsync(server, "Carol has declined your offer of allegiance.");
                    await SayAsync(server, "Bob the Brave is recalling to the Allegiance housing.");
                    await ErrorAsync(server, WeenieError.YouAreNotInAllegiance);
                    await SayAsync(server, line);
                    Assert.AreEqual(UseResult.Refused(line), await offer.WaitAsync(timeout));
                }

                foreach (var error in new[] { WeenieError.YoureTooBusy, WeenieError.CantGetThere, WeenieError.YourOfferOfAllegianceWasIgnored })
                {
                    var offer = client.Allegiance.SwearAsync(Bob);
                    await ReceiveAsync(server, GameActionType.SwearAllegiance);
                    await ErrorAsync(server, error);
                    Assert.AreEqual(new UseResult(true, error, null), await offer.WaitAsync(timeout));
                }

                var full = client.Allegiance.SwearAsync(Bob);
                await ReceiveAsync(server, GameActionType.SwearAllegiance);
                await SendAsync(server, GameEventType.WeenieErrorWithString, writer =>
                {
                    writer.Write((uint)WeenieErrorWithString._CannotHaveAnyMoreVassals);
                    writer.WriteString16L("Bob the Brave");
                });
                Assert.AreEqual(new UseResult(true, (WeenieError)WeenieErrorWithString._CannotHaveAnyMoreVassals, null), await full.WaitAsync(timeout));

                // A break has errors of its own, and those of an offer aren't its answer.
                await UpdateAsync(server, 1, 2, 0, bob, (Bob, self));
                await WorldScript.WaitForAsync(() => client.Allegiance.Patron != null, "the patron");
                var breaking = client.Allegiance.BreakFromPatronAsync();
                await ReceiveAsync(server, GameActionType.BreakAllegiance);
                await ErrorAsync(server, WeenieError.YoureTooBusy);
                await ErrorAsync(server, WeenieError.CantBreakFromPatronNotInAllegiance);
                Assert.AreEqual(new UseResult(true, WeenieError.CantBreakFromPatronNotInAllegiance, null), await breaking.WaitAsync(timeout));

                // A stay in the world that is over takes its allegiance with it, and what was asked for.
                var last = client.Allegiance.BreakFromPatronAsync();
                client.Allegiance.Reset();
                await Assert.ThrowsAsync<TaskCanceledException>(() => last.WaitAsync(timeout));
                Assert.IsNull(client.Allegiance.Current);
                Assert.IsNull(client.Allegiance.Patron);
                Assert.AreEqual(0, client.Allegiance.Vassals.Count);
                Assert.AreEqual(0, client.Allegiance.Members.Count);

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// Any client asks for the allegiance anew when the server says who the character's patron or monarch is, even one that nobody uses.
        /// </summary>
        [TestMethod]
        public async Task APatronOrMonarchThatChanges_IsAskedAbout()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                await PatronAsync(server, 5, Bob);
                Assert.AreEqual("01000000", await ReceiveAsync(server, GameActionType.AllegianceUpdateRequest));

                // Even if it is who it was, but not when the word on it is older than the last, is about somebody else or something else.
                await PatronAsync(server, 6, Bob);
                Assert.AreEqual("01000000", await ReceiveAsync(server, GameActionType.AllegianceUpdateRequest));
                await PatronAsync(server, 4, Carol);
                await server.SendAsync(RecordingSender.Write(new GameMessagePublicUpdateInstanceId(1, Bob, PropertyInstanceId.Monarch, Mona)));
                await server.SendAsync(RecordingSender.Write(new GameMessagePrivateUpdatePropertyInstanceID(1, PropertyInstanceId.CurrentCombatTarget, Mona)));

                await MonarchAsync(server, 1, 0);
                await server.SendAsync(RecordingSender.Write(new GameMessagePrivateRemovePropertyInstanceID(7, PropertyInstanceId.Patron)));
                Assert.AreEqual("01000000", await ReceiveAsync(server, GameActionType.AllegianceUpdateRequest));
                Assert.AreEqual("01000000", await ReceiveAsync(server, GameActionType.AllegianceUpdateRequest));

                // No others were sent: the next one is this panel's closing.
                var opening = client.Allegiance.RefreshAsync();
                Assert.AreEqual("01000000", await ReceiveAsync(server, GameActionType.AllegianceUpdateRequest));
                await UpdateAsync(server, 0, 0, 0, null);
                Assert.IsTrue((await opening.WaitAsync(timeout)).Succeeded);
                _ = client.Allegiance.RefreshAsync();
                Assert.AreEqual("00000000", await ReceiveAsync(server, GameActionType.AllegianceUpdateRequest));

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// Enters the world with two players and a crier nearby.
        /// </summary>
        private static async Task EnterAsync(ScriptedServer server, GameClient client)
        {
            await TestWorld.EnterAsync(server, client);
            await TestWorld.SettleAsync(server, client);

            await server.SendAsync(Around(Bob, "Bob the Brave", ObjectDescriptionFlag.Player | ObjectDescriptionFlag.Stuck), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(Around(Carol, "Carol", ObjectDescriptionFlag.Player | ObjectDescriptionFlag.Stuck), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(Around(0x70000061, "Crier", ObjectDescriptionFlag.Stuck), GameMessageGroup.SmartboxQueue);
            await WorldScript.WaitForAsync(() => client.Objects.Contains(0x70000061), "who is around");
        }

        private static byte[] Around(uint id, string name, ObjectDescriptionFlag flags)
        {
            return RecordingSender.Write(TestWorld.Describe(id, name, new Vector3(2, 1, 1), flags, instance: 1));
        }

        private static AllegianceData NewMember(uint id, string name, ushort rank)
        {
            return new AllegianceData(id, 0, 1234, AllegianceIndex.LoggedIn, Gender.Male, HeritageGroup.Aluvian, rank, Level: 30, Loyalty: 10, Leadership: 5,
                TimeOnline: 445, AllegianceAge: 456, name);
        }

        private Task UpdateAsync(ScriptedServer server, uint rank, uint members, uint followers, AllegianceData? monarch, params (uint Parent, AllegianceData Data)[] records)
        {
            var hierarchy = new AllegianceHierarchy
            {
                Officers = [],
                OfficerTitles = [],
                Motd = string.Empty,
                MotdSetBy = string.Empty,
                AllegianceName = monarch == null ? string.Empty : "The good people",
                IsLocked = monarch != null,
                Monarch = monarch,
                Records = records.Select(record => new AllegianceRecord(record.Parent, record.Data)).ToArray(),
            };

            return server.SendAsync(RecordingSender.WriteEvent(Character, stamp++,
                new GameEventAllegianceUpdate(rank, new AllegianceProfile(members, followers, hierarchy))));
        }

        private static Task PatronAsync(ScriptedServer server, byte sequence, uint patron)
        {
            return server.SendAsync(RecordingSender.Write(new GameMessagePrivateUpdatePropertyInstanceID(sequence, PropertyInstanceId.Patron, patron)));
        }

        private static Task MonarchAsync(ScriptedServer server, byte sequence, uint monarch)
        {
            return server.SendAsync(RecordingSender.Write(new GameMessagePublicUpdateInstanceId(sequence, Character, PropertyInstanceId.Monarch, monarch)));
        }

        private Task ErrorAsync(ScriptedServer server, WeenieError error)
        {
            return SendAsync(server, GameEventType.WeenieError, writer => writer.Write((uint)error));
        }

        private static Task SayAsync(ScriptedServer server, string text)
        {
            return server.SendAsync(RecordingSender.Write(new GameMessageServerMessage(text, ChatMessageType.Broadcast)));
        }

        /// <summary>
        /// Sends one of the character's events, the next in order.
        /// </summary>
        private Task SendAsync(ScriptedServer server, GameEventType type, Action<BinaryWriter> write = null)
        {
            return server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, type, write));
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
            var path = Path.Combine(directory, "allegiance.lua");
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
        /// What a script printed, without what the engine logs when it starts and ends.
        /// </summary>
        private static string[] Printed(NamedLog log)
        {
            return log.Entries.Where(entry => !entry.Contains(": Script ")).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToArray();
        }
    }
}
