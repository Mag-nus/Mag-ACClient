using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// The macros in the repo's scripts/macros folder, each run for a character in the world of the network tests' scripted server.
    /// scripts/loadtest.lua is run too, because it loads one of them.
    /// A test runs a copy of the file, with a last line that says when it has loaded, and with other settings where the file's own would make
    /// the test slow or do nothing.
    /// They are inconclusive when the folder isn't found.
    /// </summary>
    [TestClass]
    public class MacroScriptTests
    {
        private const uint Character = TestWorld.Character;
        private const string Loaded = "[script] Information: macro loaded";

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private string directory;

        [TestInitialize]
        public void MakeADirectory()
        {
            directory = Path.Combine(Path.GetTempPath(), "Mag-ACClient.Core.Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
        }

        [TestCleanup]
        public void RemoveTheDirectory()
        {
            Directory.Delete(directory, true);
        }

        [TestMethod]
        public async Task AutoPercentConfirmation_SaysYesOnlyToACraftThatIsCertain()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var left = new ConcurrentQueue<GameEventCharacterConfirmationRequest>();
                var script = Start(client, log, Macro("AutoPercentConfirmation"), left.Enqueue);
                await WorldScript.WaitForAsync(() => log.Has(Loaded), "the macro to load");

                // The first and the last are certain. Between them: a chance short of certain, the longer wording that Mag-Tools doesn't match
                // either, and a question that isn't about a craft.
                const string Certain = "You determine that you have a 100 percent chance to succeed.";
                await server.SendAsync(TestMessages.ConfirmationRequest(Character, 2, ConfirmationType.CraftInteraction, 0x10, Certain));
                await server.SendAsync(TestMessages.ConfirmationRequest(Character, 3, ConfirmationType.CraftInteraction, 0x11,
                    "You determine that you have a 99 percent chance to succeed."));
                await server.SendAsync(TestMessages.ConfirmationRequest(Character, 4, ConfirmationType.CraftInteraction, 0x12,
                    "You determine that you have a 100 percent chance to succeed. 5 percent is due to your augmentation."));
                await server.SendAsync(TestMessages.ConfirmationRequest(Character, 5, ConfirmationType.Fellowship, 0x13, "Brota"));
                await server.SendAsync(TestMessages.ConfirmationRequest(Character, 6, ConfirmationType.CraftInteraction, 0x14, Certain));

                // Only the two get an answer from the script. The rest go to whoever runs it.
                Assert.AreEqual("ConfirmationResponse 05000000" + "10000000" + "01000000", await NextActionAsync(server));
                Assert.AreEqual("ConfirmationResponse 05000000" + "14000000" + "01000000", await NextActionAsync(server));
                CollectionAssert.AreEqual(new uint[] { 0x11, 0x12, 0x13 }, left.Select(request => request.ContextId).ToArray());

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task LogOutOnDeath_AsksForTheCharacterToLeaveTheWorld()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, Macro("LogOutOnDeath"));
                await WorldScript.WaitForAsync(() => log.Has(Loaded), "the macro to load");
                Assert.AreEqual(ScriptStatus.Running, script.Status);

                await server.SendAsync(TestMessages.CharacterEvent(Character, 2, GameEventType.VictimNotification,
                    writer => writer.WriteString16L("Frozen Wight Sorcerer's attack stops you cold!")));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                Assert.IsTrue(script.HasLoggedOut);
                Assert.IsTrue(log.Has("[script] Warning: Tester died: Frozen Wight Sorcerer's attack stops you cold! Logging out."), string.Join("\n", log.Entries));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AutoTradeAccept_AcceptsOnceAListedPlayerHas()
        {
            const uint Bob = 0x50000060;
            const uint Eve = 0x50000061;
            const uint Robot = 0x50000062;
            const uint Stranger = 0x50000099;

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1);
                foreach (var (id, name) in new[] { (Bob, "Bob the Mule"), (Eve, "Eve"), (Robot, "Mr. T-1000 (new)") })
                {
                    await server.SendAsync(TestMessages.ObjectCreate(id, TestWorld.Here, new Vector3(2, 1, 1), Quaternion.Identity, sequences, name),
                        GameMessageGroup.SmartboxQueue);
                }

                await WorldScript.WaitForAsync(() => client.Objects.Contains(Robot), "the players");

                // A name with a * in it, and one in which every other character means something in a Lua pattern.
                var log = new NamedLog();
                var script = Start(client, log, Macro("AutoTradeAccept",
                    ("local WHITELIST = {", "local WHITELIST = { \"Bob *\", \"Mr. T-1000 (new)\","),
                    ("local SECONDS_BETWEEN = 2 ", "local SECONDS_BETWEEN = 0.5 ")));
                await WorldScript.WaitForAsync(() => log.Has(Loaded), "the macro to load");

                var apart = TimeSpan.FromSeconds(0.7);
                await server.SendAsync(TestMessages.CharacterEvent(Character, 2, GameEventType.RegisterTrade, writer =>
                {
                    writer.Write(Bob);
                    writer.Write(Bob);
                    writer.Write(2.5);
                }));

                // Bob offers something and accepts, and so does the macro: the trade as it stands, with Bob's acceptance in it.
                await server.SendAsync(Offered(3));
                await server.SendAsync(Accepted(4, Bob));
                Assert.AreEqual("AcceptTrade 60000050" + "0000000000000440" + "02000000" + "00000000" + "01000000" + "01000000" + "00000000" +
                    "01000000" + "400D039000000000", await NextActionAsync(server));

                // A second acceptance straight after is let pass. So is one when the character has accepted already, the character's own, one from
                // a player who isn't listed, and one from a player the client doesn't know.
                await server.SendAsync(Accepted(5, Bob));
                await Task.Delay(apart);
                await server.SendAsync(Accepted(6, Bob));
                await Task.Delay(apart);
                await server.SendAsync(Accepted(7, Character));
                await Task.Delay(apart);
                await server.SendAsync(Accepted(8, Eve));
                await Task.Delay(apart);
                await server.SendAsync(Accepted(9, Stranger));
                await Task.Delay(apart);

                // The trade goes through and another is offered. The next thing the macro sends is its answer to the listed player whose name is
                // all punctuation.
                await server.SendAsync(TestMessages.CharacterEvent(Character, 10, GameEventType.ResetTrade, writer => writer.Write(0u)));
                await server.SendAsync(Offered(11));
                await server.SendAsync(Accepted(12, Robot));
                Assert.AreEqual("AcceptTrade 60000050" + "0000000000000440" + "02000000" + "00000000" + "01000000" + "01000000" + "00000000" +
                    "01000000" + "400D039000000000", await NextActionAsync(server));

                await WorldScript.WaitForAsync(() => log.Has("[script] Information: Accepted the trade with Mr. T-1000 (new)"), "the second acceptance to be logged");
                CollectionAssert.AreEqual(new[]
                {
                    "[script] Information: Script AutoTradeAccept.lua started",
                    Loaded,
                    "[script] Information: Accepted the trade with Bob the Mule",
                    "[script] Information: Eve accepted a trade, and isn't on the list",
                    "[script] Information: Accepted the trade with Mr. T-1000 (new)",
                }, log.Entries);

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AutoRecharge_UsesAStoneThatHasMana_AndThenACharge()
        {
            const uint Bag = 0x80000020;
            const uint Greater = 0x80000021;
            const uint Lesser = 0x80000022;
            const uint Charge = 0x80000023;

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                // A script is given what the character carries by name. The bag has the words in its name and isn't a mana stone.
                await server.SendAsync(TestMessages.ItemCreate(Bag, "Empty Mana Stone Bag", Character), GameMessageGroup.SmartboxQueue);

                foreach (var (id, name) in new[] { (Greater, "Greater Mana Stone"), (Lesser, "Lesser Mana Stone"), (Charge, "Massive Mana Charge") })
                {
                    await server.SendAsync(TestMessages.ItemCreate(id, name, Character, type: ItemType.ManaStone,
                        usable: Usable.SourceContainedTargetSelfOrContained, targetType: ItemType.Creature | ItemType.Jewelry), GameMessageGroup.SmartboxQueue);
                }

                await WorldScript.WaitForAsync(() => client.Objects.Contains(Charge), "the items");

                var log = new NamedLog();
                var script = Start(client, log, Macro("AutoRecharge", ("local WAIT_BEFORE_ANOTHER = 5 ", "local WAIT_BEFORE_ANOTHER = 0.5 ")));
                await WorldScript.WaitForAsync(() => log.Has(Loaded), "the macro to load");

                // What a player says doesn't set it off. The server's own line does.
                await server.SendAsync(TestMessages.Speech("Your Leather Boots is low on Mana.", "Bob", 0x50000060));
                await server.SendAsync(ServerText("Your Leather Boots is low on Mana."));

                // It examines the stones in turn until one has mana, and uses that one on the character.
                Assert.AreEqual("IdentifyObject 21000080", await NextActionAsync(server));
                await server.SendAsync(ManaIn(2, Greater, 0));
                Assert.AreEqual("IdentifyObject 22000080", await NextActionAsync(server));
                await server.SendAsync(ManaIn(3, Lesser, 250));
                Assert.AreEqual("UseWithTarget 22000080" + "01000050", await NextActionAsync(server));

                var sinceTheStone = Stopwatch.StartNew();
                await server.SendAsync(ServerText("The Mana Stone gives 250 points of mana to the following items: Leather Boots."));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 4, GameEventType.UseDone, writer => writer.Write(0u)));
                await WorldScript.WaitForAsync(() => log.Entries.Any(entry => entry.StartsWith("[script] Information: Recharged: ")), "the recharge to end");

                // The next thing it sends is for the next warning, so it had stopped. It takes nothing it learned from the last recharge.
                // With both stones empty it uses the charge, once the stone it used last has had its time to work.
                await server.SendAsync(ServerText("Your Leather Boots is low on Mana."));
                Assert.AreEqual("IdentifyObject 21000080", await NextActionAsync(server));
                await server.SendAsync(ManaIn(5, Greater, 0));
                Assert.AreEqual("IdentifyObject 22000080", await NextActionAsync(server));
                await server.SendAsync(ManaIn(6, Lesser, 0));
                Assert.AreEqual("UseWithTarget 23000080" + "01000050", await NextActionAsync(server));
                Assert.IsTrue(sinceTheStone.Elapsed >= TimeSpan.FromSeconds(0.45), $"The charge was used {sinceTheStone.Elapsed.TotalSeconds:F3} s after the stone.");

                await server.SendAsync(ServerText("The Mana Stone gives 5,000 points of mana to the following items: Leather Boots."));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 7, GameEventType.UseDone, writer => writer.Write(0u)));
                await WorldScript.WaitForAsync(() => log.Entries.Count(entry => entry.StartsWith("[script] Information: Recharged: ")) == 2, "the second recharge to end");

                Assert.AreEqual(2, log.Entries.Count(entry => entry == "[script] Information: Recharging: Your Leather Boots is low on Mana."));
                Assert.AreEqual(ScriptStatus.Running, script.Status, script.Error);

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AutoRecharge_UsesAnInfiniteStoneBeforeAnyOther()
        {
            const uint Eternal = 0x80000020;
            const uint Greater = 0x80000021;

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                // The infinite stone is known by its weenie class, which the macro's own list has. Its name doesn't make it a Mana Stone.
                await server.SendAsync(TestMessages.ItemCreate(Greater, "Greater Mana Stone", Character, type: ItemType.ManaStone,
                    usable: Usable.SourceContainedTargetSelfOrContained, targetType: ItemType.Creature | ItemType.Jewelry), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Eternal, "Eternal Mana Charge", Character, type: ItemType.ManaStone,
                    usable: Usable.SourceContainedTargetSelfOrContained, targetType: ItemType.Creature | ItemType.Jewelry, classId: 30254), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Eternal) && client.Objects.Contains(Greater), "the items");

                var log = new NamedLog();
                var script = Start(client, log, Macro("AutoRecharge"));
                await WorldScript.WaitForAsync(() => log.Has(Loaded), "the macro to load");

                // It is used at once, with no stone examined, and again until it works: here the server is busy the first time.
                await server.SendAsync(ServerText("Your Leather Boots is low on Mana."));
                Assert.AreEqual("UseWithTarget 20000080" + "01000050", await NextActionAsync(server));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 2, GameEventType.UseDone, writer => writer.Write((uint)WeenieError.YoureTooBusy)));

                Assert.AreEqual("UseWithTarget 20000080" + "01000050", await NextActionAsync(server));
                await server.SendAsync(ServerText("The Mana Stone gives 1,200 points of mana to the following items: Leather Boots."));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 3, GameEventType.UseDone, writer => writer.Write(0u)));
                await WorldScript.WaitForAsync(() => log.Entries.Any(entry => entry.StartsWith("[script] Information: Recharged: ")), "the recharge to end");

                // The other stone was never touched: the next thing sent is the infinite stone again, for the next warning.
                await server.SendAsync(ServerText("Your Leather Boots is low on Mana."));
                Assert.AreEqual("UseWithTarget 20000080" + "01000050", await NextActionAsync(server));

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AutoRecharge_GivesUp_WhenNothingInThePackHelps()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, Macro("AutoRecharge", ("local GIVE_UP_AFTER = 60 ", "local GIVE_UP_AFTER = 0.4 ")));
                await WorldScript.WaitForAsync(() => log.Has(Loaded), "the macro to load");

                await server.SendAsync(ServerText("Your Leather Boots is low on Mana."));
                await WorldScript.WaitForAsync(() => log.Has("[script] Warning: Gave up recharging after 0.4 s: nothing in the pack filled the items"), "the macro to give up");

                // It is still there for the next warning.
                Assert.AreEqual(ScriptStatus.Running, script.Status, script.Error);
                await server.SendAsync(ServerText("Your Leather Boots is low on Mana."));
                await WorldScript.WaitForAsync(() => log.Entries.Count(entry => entry.StartsWith("[script] Warning: Gave up")) == 2, "the macro to give up again");

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task TheMacros_LoadTogether_FromAScriptOfOnesOwn()
        {
            const uint Eve = 0x50000061;

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                await server.SendAsync(TestMessages.ObjectCreate(Eve, TestWorld.Here, new Vector3(2, 1, 1), Quaternion.Identity,
                    new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1), "Eve"), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Eve), "the player");

                // As each file's first lines say to: a script with the macros in a folder beside it, here the files as they are.
                var macros = Path.Combine(directory, "macros");
                Directory.CreateDirectory(macros);
                var names = Directory.GetFiles(MacrosFolder(), "*.lua").Select(Path.GetFileNameWithoutExtension).OrderBy(name => name, StringComparer.Ordinal).ToList();
                CollectionAssert.AreEqual(new[] { "AutoPercentConfirmation", "AutoRecharge", "AutoTradeAccept", "LogOutOnDeath" }, names);

                foreach (var name in names)
                    File.Copy(Path.Combine(MacrosFolder(), name + ".lua"), Path.Combine(macros, name + ".lua"));

                var path = Path.Combine(directory, "mine.lua");
                File.WriteAllText(path, string.Concat(names.Select(name => $"require(\"macros.{name}\")\n")) + "print('macro loaded')\n");

                var log = new NamedLog();
                var script = Start(client, log, path);
                await WorldScript.WaitForAsync(() => log.Has(Loaded), "the macros to load");

                // Each hears its own event: a craft that is certain, an acceptance from a player nobody listed, a warning, and a death.
                await server.SendAsync(TestMessages.ConfirmationRequest(Character, 2, ConfirmationType.CraftInteraction, 0x10,
                    "You determine that you have a 100 percent chance to succeed."));
                Assert.AreEqual("ConfirmationResponse 05000000" + "10000000" + "01000000", await NextActionAsync(server));

                await server.SendAsync(Accepted(3, Eve));
                await WorldScript.WaitForAsync(() => log.Has("[script] Information: Eve accepted a trade, and isn't on the list"), "the trade macro");

                await server.SendAsync(ServerText("Your Leather Boots is low on Mana."));
                await WorldScript.WaitForAsync(() => log.Has("[script] Information: Recharging: Your Leather Boots is low on Mana."), "the recharge macro");

                await server.SendAsync(TestMessages.CharacterEvent(Character, 4, GameEventType.VictimNotification,
                    writer => writer.WriteString16L("Frozen Wight Sorcerer's attack stops you cold!")));
                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                Assert.IsTrue(script.HasLoggedOut);

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// scripts/loadtest.lua loads AutoRecharge.lua, and leaves the mana charge to it.
        /// With LOG_WHAT_IS_HEARD the load test has a chat handler of its own, which has to pass on what it hears.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task TheLoadTest_LeavesTheManaChargeToAutoRecharge(bool logsWhatIsHeard)
        {
            const uint Stone = 0x80000020;

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                // The character has its infinite stone already, so the load test doesn't ask the server for one.
                await server.SendAsync(TestMessages.ItemCreate(Stone, "Eternal Mana Charge", Character, type: ItemType.ManaStone,
                    usable: Usable.SourceContainedTargetSelfOrContained, targetType: ItemType.Creature | ItemType.Jewelry, classId: 30254), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Stone), "the stone");

                // The two files as they are, where the load test expects them, but for its waits, which are cut short.
                var macros = Path.Combine(directory, "macros");
                Directory.CreateDirectory(macros);
                File.Copy(Path.Combine(MacrosFolder(), "AutoRecharge.lua"), Path.Combine(macros, "AutoRecharge.lua"));

                var settings = new List<(string Old, string New)>
                {
                    ("command_delay(0.1)", "command_delay(0.01)"),
                    ("local WAIT_FOR_OPTIONS = 5 ", "local WAIT_FOR_OPTIONS = 0 "),
                    ("local WAIT_FOR_PORTAL = 5 ", "local WAIT_FOR_PORTAL = 0.25 "),
                };

                if (logsWhatIsHeard)
                    settings.Add(("local LOG_WHAT_IS_HEARD = false ", "local LOG_WHAT_IS_HEARD = true "));

                var path = Path.Combine(directory, "loadtest.lua");
                var source = File.ReadAllText(Path.Combine(MacrosFolder(), "..", "loadtest.lua"));
                File.WriteAllText(path, WithSettings("loadtest.lua", source, settings.ToArray()));

                var log = new NamedLog();
                var script = Start(client, log, path);

                // Setting up ends with the buff and the trip to the hunting ground, and nothing is used on the way.
                // A command typed with a / goes to the server with an @.
                var sent = new List<string>();
                try
                {
                    while (!sent.Contains(Said("@teletoolthoi")))
                        sent.Add(await NextActionAsync(server));
                }
                catch (TimeoutException)
                {
                    Assert.Fail($"Setting up stopped short: {script.Status} {script.Error}\n{string.Join("\n", log.Entries)}\n{string.Join("\n", sent)}");
                }

                CollectionAssert.Contains(sent, Said("@buff"));
                Assert.IsFalse(sent.Any(action => action.StartsWith("Use", StringComparison.Ordinal)), string.Join("\n", sent));

                // From then on the stone is used when the server warns, and that is the macro's doing.
                await server.SendAsync(ServerText("Your Leather Boots is low on Mana."));

                string next;
                do
                    next = await NextActionAsync(server);
                while (!next.StartsWith("Use", StringComparison.Ordinal));

                Assert.AreEqual("UseWithTarget 20000080" + "01000050", next);

                await server.SendAsync(ServerText("The Mana Stone gives 1,200 points of mana to the following items: Leather Boots."));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 2, GameEventType.UseDone, writer => writer.Write(0u)));
                await WorldScript.WaitForAsync(() => log.Entries.Any(entry => entry.StartsWith("[script] Information: Recharged: ")), "the recharge to end");

                Assert.AreEqual(logsWhatIsHeard, log.Has("[script] Debug: heard (servertext) Your Leather Boots is low on Mana."), string.Join("\n", log.Entries));
                Assert.AreEqual(ScriptStatus.Running, script.Status, script.Error);

                await script.DisposeAsync();
                await client.DisposeAsync();
            }
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>
        /// Copies one of the repo's macros to the test's folder, with settings written over its own, and returns the copy's path.
        /// </summary>
        private string Macro(string name, params (string Old, string New)[] settings)
        {
            var source = File.ReadAllText(Path.Combine(MacrosFolder(), name + ".lua"));

            source = WithSettings(name + ".lua", source, settings);

            // The line that says the file has run to its end is its last. A file that ends by giving require something has it before that.
            const string Marker = "print('macro loaded')\n";
            var last = source.LastIndexOf("\nreturn ", StringComparison.Ordinal);
            source = last < 0 ? source + "\n" + Marker : source.Insert(last + 1, Marker);

            var path = Path.Combine(directory, name + ".lua");
            File.WriteAllText(path, source);
            return path;
        }

        private static string WithSettings(string file, string source, (string Old, string New)[] settings)
        {
            foreach (var (old, replacement) in settings)
            {
                Assert.IsTrue(source.Contains(old, StringComparison.Ordinal), $"{file} no longer has the line '{old}'.");
                source = source.Replace(old, replacement, StringComparison.Ordinal);
            }

            return source;
        }

        private static string MacrosFolder()
        {
            for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
            {
                var macros = Path.Combine(folder.FullName, "scripts", "macros");
                if (Directory.Exists(macros))
                    return macros;
            }

            Assert.Inconclusive("The repo's scripts/macros folder wasn't found above the test's own folder.");
            return null;
        }

        /// <summary>
        /// Starts a script, and gives it the server's messages as whoever runs a script does.
        /// </summary>
        private static Script Start(GameClient client, NamedLog log, string path, Action<GameEventCharacterConfirmationRequest> questionLeft = null)
        {
            var script = new Script(client, path, log.Create("script"));
            script.QuestionLeft = questionLeft;

            _ = Task.Run(async () =>
            {
                await foreach (var message in client.Messages.ReadAllAsync())
                    script.OnMessage(message);
            });

            script.Start();
            return script;
        }

        /// <summary>
        /// The next game action a script has the client send, whatever it is: its name, and what follows its opcode, sequence and action.
        /// What the client sends by itself isn't one: where the character is, every second, and what it asks about the character's house and
        /// allegiance once it is in the world.
        /// </summary>
        private static async Task<string> NextActionAsync(ScriptedServer server)
        {
            while (true)
            {
                var message = await server.ReceiveAsync().WaitAsync(timeout);
                if (message.Data.Length < 12 || BitConverter.ToUInt32(message.Data, 0) != (uint)GameMessageOpcode.GameAction)
                    continue;

                var action = (GameActionType)BitConverter.ToUInt32(message.Data, 8);
                if (action != GameActionType.AutonomousPosition && action != GameActionType.HouseQuery && action != GameActionType.AllegianceUpdateRequest)
                    return action + " " + TestWorld.Arguments(message);
            }
        }

        /// <summary>
        /// A line of chat the client sent, as <see cref="NextActionAsync"/> gives it: the text with its length before it, padded to four bytes.
        /// </summary>
        private static string Said(string text)
        {
            var bytes = new byte[(2 + text.Length + 3) / 4 * 4];
            BitConverter.TryWriteBytes(bytes, (ushort)text.Length);
            Encoding.ASCII.GetBytes(text, 0, text.Length, bytes, 2);
            return "Talk " + Convert.ToHexString(bytes);
        }

        /// <summary>
        /// Something the other player offers.
        /// </summary>
        private static byte[] Offered(uint stamp)
        {
            return TestMessages.CharacterEvent(Character, stamp, GameEventType.AddToTrade, writer =>
            {
                writer.Write(0x90030D40);
                writer.Write((uint)TradeSide.Partner);
                writer.Write(0u);
            });
        }

        private static byte[] Accepted(uint stamp, uint who)
        {
            return TestMessages.CharacterEvent(Character, stamp, GameEventType.AcceptTrade, writer => writer.Write(who));
        }

        private static byte[] ServerText(string text)
        {
            return TestMessages.Build(GameMessageOpcode.ServerMessage, writer =>
            {
                writer.WriteString16L(text);
                writer.Write((uint)ChatMessageType.Magic);
            });
        }

        /// <summary>
        /// An appraisal of a mana stone: how much mana it holds.
        /// </summary>
        private static byte[] ManaIn(uint stamp, uint stone, int mana)
        {
            return TestMessages.CharacterEvent(Character, stamp, GameEventType.IdentifyObjectResponse, writer =>
            {
                writer.Write(stone);
                writer.Write((uint)IdentifyResponseFlags.IntStatsTable);
                writer.Write(1u);

                // A table is its count, a size the client ignores, and its entries.
                writer.Write((ushort)1);
                writer.Write((ushort)16);
                writer.Write((uint)PropertyInt.ItemCurMana);
                writer.Write(mana);
            });
        }
    }
}
