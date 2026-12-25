using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// What a script keeps for its next run.
    /// </summary>
    [TestClass]
    public class SavedValuesTests
    {
        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private string directory;

        // The server in these tests says no name.
        private string SavedFile => Path.Combine(directory, "saved", "unnamed", $"First {TestWorld.Character:X8}.json");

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
        public async Task WhatAScriptSaves_IsThereForTheNext()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                CollectionAssert.AreEqual(new[] { "nil", "0", "true", "true", "true", "true", "true", "2" }, await RunAsync(client, @"
                    print(saved.get('kills'))
                    print(saved.get('kills', 0))
                    print(saved.set('kills', 12))
                    print(saved.set('ratio', 0.25))
                    print(saved.set('spot', { name = ""Al'Arqas"", place = { north = -30.5, east = 13 }, seen = { 'Drudge', 'Mite' }, done = false }))
                    print(saved.set(5, 'by number'))
                    print(saved.set('gone', 1))
                    local spot = saved.get('spot')
                    spot.seen[3] = 'Rat'
                    print(#saved.get('spot').seen)"));

                // For people to read, and to change.
                Assert.AreEqual(@"{
  ""5"": ""by number"",
  ""gone"": 1,
  ""kills"": 12,
  ""ratio"": 0.25,
  ""spot"": {
    ""name"": ""Al'Arqas"",
    ""place"": {
      ""north"": -30.5,
      ""east"": 13
    },
    ""seen"": [
      ""Drudge"",
      ""Mite""
    ],
    ""done"": false
  }
}".ReplaceLineEndings(), File.ReadAllText(SavedFile).ReplaceLineEndings());
                Assert.AreEqual(1, Directory.GetFiles(Path.GetDirectoryName(SavedFile)).Length);

                File.WriteAllText(SavedFile, File.ReadAllText(SavedFile).Replace("12,", "13, // counted by hand"));

                CollectionAssert.AreEqual(new[] { "13", "-30.5\tMite\tfalse", "true\tnil", "5,kills,ratio,spot", "true" }, await RunAsync(client, @"
                    print(saved.get('kills', 0))
                    local spot = saved.get('spot')
                    print(spot.place.north, spot.seen[2], spot.done)
                    print(saved.set('gone', nil), saved.get('gone'))
                    local names = {}
                    for name in pairs(saved.all()) do names[#names + 1] = name end
                    table.sort(names)
                    print(table.concat(names, ','))
                    print(saved.set('never there', nil))"));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task WhatCannotBeSaved_FailsTheScript_AndSaysWhy()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var printed = await RunAsync(client, @"
                    local round = {}
                    round.itself = round
                    for _, value in ipairs({ print, 1 / 0, { 1, 2, name = 'x' }, { [5000] = true }, round, { on = { on = print } } }) do
                        print(select(2, pcall(saved.set, 'x', value)))
                    end
                    print(saved.get('x'))
                    print(pcall(function() saved.kills = 5 end))
                    print(pcall(function() team.leader = 'me' end))
                    print(saved.set('empty', {}), next(saved.get('empty')))");

                var expected = new[]
                {
                    "got a function)", "got a number that is infinite, or isn't one)", "got a table that is neither a list without gaps nor has only names)",
                    "got a table that is neither a list without gaps nor has only names)", "got a table with itself in it, or with tables 20 deep)", "got a function)",
                };

                for (var i = 0; i < expected.Length; i++)
                    StringAssert.EndsWith(printed[i], expected[i]);

                var rest = printed.Skip(expected.Length).ToArray();
                CollectionAssert.AreEqual(new[] { "nil", "true\tnil" }, new[] { rest[0], rest[3] });

                // What looks as if it saved something says how to do it.
                StringAssert.Contains(rest[1], "write saved.set(\"kills\", value)");
                StringAssert.Contains(rest[2], "write team.set(\"leader\", value)");

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AFileThatCannotBeRead_IsLeftAsItIs()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                Directory.CreateDirectory(Path.GetDirectoryName(SavedFile));

                foreach (var broken in new[] { "{ \"kills\": 12", "[ 12 ]" })
                {
                    File.WriteAllText(SavedFile, broken);

                    var log = new NamedLog();
                    var script = await FinishAsync(client, log, "saved.set('kills', 1)");
                    Assert.AreEqual(ScriptStatus.Failed, script.Status);
                    StringAssert.Contains(script.Error, SavedFile);
                    Assert.AreEqual(broken, File.ReadAllText(SavedFile));
                }

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task WhenNothingCanBeWritten_TheScriptGoesOn()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                // A file is in the way of the folder.
                File.WriteAllText(Path.Combine(directory, "saved"), string.Empty);

                var log = new NamedLog();
                var script = await FinishAsync(client, log, "local ok, why = saved.set('kills', 1)\nprint(ok, why ~= nil, saved.get('kills'))");
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                Assert.IsTrue(log.Has("[script] Information: false\ttrue\t1"));
                Assert.IsTrue(log.Entries.Any(entry => entry.StartsWith("[script] Warning: kills wasn't saved: ")));

                await client.DisposeAsync();
            }
        }

        private async Task<string[]> RunAsync(GameClient client, string source)
        {
            const string Printed = "[script] Information: ";

            var log = new NamedLog();
            var script = await FinishAsync(client, log, source);
            Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

            return log.Entries.Where(entry => entry.StartsWith(Printed) && !entry.StartsWith(Printed + "Script ")).Select(entry => entry.Substring(Printed.Length)).ToArray();
        }

        private async Task<Script> FinishAsync(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "main.lua");
            File.WriteAllText(path, source);

            var script = new Script(client, path, log.Create("script"), savedFolder: Path.Combine(directory, "saved"));
            script.Start();
            await script.Completion.WaitAsync(timeout);
            return script;
        }
    }
}
