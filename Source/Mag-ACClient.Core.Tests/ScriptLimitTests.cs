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
    /// What a script may use before it is stopped.
    /// </summary>
    [TestClass]
    public class ScriptLimitTests
    {
        private static readonly TimeSpan timeout = TimeSpan.FromSeconds(20);

        private string directory;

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
        [DataRow("while true do x = 1 end", 1, DisplayName = "in the main part")]
        [DataRow("local function spin()\n  while true do end\nend\nwhile true do pcall(spin) end", 2, DisplayName = "in a pcall")]
        [DataRow("on('chat', print)\nevery(0.05, function()\n  while true do end\nend)", 3, DisplayName = "in a timer")]
        [DataRow("coroutine.wrap(function()\n  while true do end\nend)()", 2, DisplayName = "in a coroutine")]
        public async Task AScriptThatNeverWaits_IsStopped(string source, int line)
        {
            var script = await RunAsync(source, new ScriptLimits(100_000_000, TimeSpan.FromSeconds(0.5)));

            Assert.AreEqual(ScriptStatus.Failed, script.Status);
            Assert.AreEqual($"script.lua:{line}: the script ran for {0.5} seconds without a wait, such as a sleep, and was stopped", script.Error);
        }

        [TestMethod]
        public async Task AScriptThatWaits_GoesOnForAsLongAsItLikes()
        {
            var script = await RunAsync("local till = now() + 1.5\nwhile now() < till do sleep(0) end", new ScriptLimits(100_000_000, TimeSpan.FromSeconds(0.5)));

            Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
        }

        [TestMethod]
        [DataRow("t = {}\nwhile true do table.insert(t, { 1, 2 }) end", DisplayName = "in a table")]
        [DataRow("local t, n = {}, 0\nlocal function grow()\n  n = n + 1\n  table.insert(t, 'number ' .. n)\nend\nwhile true do pcall(grow) end", DisplayName = "in a local, with pcall")]
        [DataRow("local s = 'abc'\nwhile true do s = s .. s end", DisplayName = "in one string")]
        [DataRow("local t = {}\non('chat', print)\nevery(0.01, function() for i = 1, 20000 do table.insert(t, { i }) end end)", DisplayName = "bit by bit in a timer")]
        [DataRow("local co = coroutine.wrap(function() local t = {} while true do for i = 1, 1000 do table.insert(t, { i }) end coroutine.yield() end end)\nwhile true do co() end",
            DisplayName = "in a coroutine")]
        public async Task AScriptThatHoldsTooMuch_IsStopped(string source)
        {
            var script = await RunAsync(source, new ScriptLimits(30_000_000, TimeSpan.FromSeconds(15)));

            Assert.AreEqual(ScriptStatus.Failed, script.Status);
            StringAssert.EndsWith(script.Error, "the script holds more than 30 MB, and was stopped");
        }

        [TestMethod]
        public async Task AScriptThatThrowsAwayWhatItMade_GoesOn()
        {
            // About 300 MB in all.
            var script = await RunAsync("for i = 1, 2000000 do local t = { i, i } end", new ScriptLimits(30_000_000, TimeSpan.FromSeconds(15)));

            Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
        }

        [TestMethod]
        public async Task RepeatingAString_IsRefusedWhenItWouldBeTooLarge()
        {
            var log = new NamedLog();
            var script = await RunAsync(@"
                print(string.rep('ab', 3), ('x'):rep(2, ', '), string.rep('x', 0))
                print(pcall(string.rep, 'x', 1e9))
                print(pcall(string.rep))", ScriptLimits.Default, log);

            Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

            const string prefix = "[script] Information: ";
            var printed = log.Entries.Where(entry => entry.StartsWith(prefix) && !entry.Contains(": Script ")).Select(entry => entry.Substring(prefix.Length)).ToArray();
            Assert.AreEqual("ababab\tx, x\t", printed[0]);
            StringAssert.EndsWith(printed[1], "resulting string too large");
            StringAssert.Contains(printed[2], "bad argument #1 to 'string.rep'");
        }

        [TestMethod]
        public async Task CoroutineWrap_DoesWhatLuasDoes()
        {
            var log = new NamedLog();
            var script = await RunAsync(@"
                local next = coroutine.wrap(function(a, b) local c = coroutine.yield(a + b) error('at ' .. c) end)
                print(next(1, 2))
                print(pcall(next, 'five'))
                print(pcall(next))
                for n in coroutine.wrap(function() for i = 1, 3 do coroutine.yield(i) end end) do print(n) end
                print(pcall(coroutine.wrap(function() error({ code = 7 }) end)))
                print(coroutine.wrap(function() sleep(0.05) return 'slept', nil, 3 end)())", ScriptLimits.Default, log);

            Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

            const string prefix = "[script] Information: ";
            var printed = log.Entries.Where(entry => entry.StartsWith(prefix) && !entry.Contains(": Script ")).Select(entry => entry.Substring(prefix.Length)).ToArray();
            Assert.AreEqual("3", printed[0]);
            Assert.AreEqual("false\tscript.lua:2: at five", printed[1]);
            StringAssert.Contains(printed[2], "cannot resume");
            CollectionAssert.AreEqual(new[] { "1", "2", "3" }, printed.Skip(3).Take(3).ToArray());
            StringAssert.StartsWith(printed[6], "false\ttable: ");
            Assert.AreEqual("slept\tnil\t3", printed[7]);
        }

        private async Task<Script> RunAsync(string source, ScriptLimits limits, NamedLog log = null)
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                var path = Path.Combine(directory, "script.lua");
                File.WriteAllText(path, source);

                var script = new Script(client, path, log?.Create("script"), limits: limits);
                script.Start();
                await script.Completion.WaitAsync(timeout);
                await client.DisposeAsync();
                return script;
            }
        }
    }
}
