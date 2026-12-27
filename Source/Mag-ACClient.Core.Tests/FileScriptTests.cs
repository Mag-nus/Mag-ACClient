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
    /// The files that scripts read and write, all of them in one folder.
    /// </summary>
    [TestClass]
    public class FileScriptTests
    {
        private static readonly TimeSpan timeout = TestWorld.Timeout;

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
        public async Task AScript_WritesAndReadsFiles()
        {
            File.WriteAllText(Path.Combine(directory, "secret.txt"), "not for scripts");

            var (script, log) = await RunAsync(@"
                print(file.read('none.txt'))
                print(#file.list())
                print(file.write('lists/mules.txt', 'First\r\nSecond\n'))
                print(file.append('lists/mules.txt', 'Third'))
                local lines = file.lines('lists/mules.txt')
                print(#lines, lines[1], lines[2], lines[3])
                print(file.exists('lists/mules.txt'), file.exists('lists/none.txt'), file.exists('lists'))
                print(file.write('a.txt', 12), file.read('a.txt'))
                print(table.concat(file.list('lists'), ','), table.concat(file.list(), ','), #file.list('none'))
                print(file.delete('a.txt'))
                print(file.delete('a.txt'))
                print(type(os.time()), type(os.clock()), os.date('!%Y-%m-%d', 0), os.difftime(5, 2), io, os.remove, os.rename)");

            Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
            CollectionAssert.AreEqual(new[]
            {
                "nil\tthere is no file 'none.txt'",
                "0",
                "true",
                "true",
                "3\tFirst\tSecond\tThird",
                "true\tfalse\tfalse",
                "true\t12",
                "lists/mules.txt\ta.txt\t0",
                "true",
                "false\tthere is no file 'a.txt'",
                "number\tnumber\t1970-01-01\t3\tnil\tnil\tnil",
            }, log.Entries.Where(entry => entry.StartsWith("[script] Information: ", StringComparison.Ordinal) && !entry.Contains("Script files.lua")).Select(entry => entry.Substring(22)).ToArray(),
                string.Join("\n", log.Entries));

            Assert.AreEqual("First\r\nSecond\nThird", File.ReadAllText(Path.Combine(directory, "files", "lists", "mules.txt")));
        }

        /// <summary>
        /// A script reaches nothing outside the folder.
        /// The accounts file, for one, has passwords and may be beside the scripts.
        /// </summary>
        [TestMethod]
        [DataRow("../secret.txt")]
        [DataRow("lists/../../secret.txt")]
        [DataRow("..\\secret.txt")]
        [DataRow("/etc/hostname")]
        [DataRow("C:/secret.txt")]
        [DataRow("secret.txt:stream")]
        [DataRow("./secret.txt")]
        [DataRow("lists//a.txt")]
        [DataRow("nul.txt")]
        [DataRow("a\nb")]
        [DataRow("")]
        public async Task ANameThatLeadsOut_IsAMistake(string name)
        {
            File.WriteAllText(Path.Combine(directory, "secret.txt"), "not for scripts");

            foreach (var call in new[] { "file.read(name)", "file.write(name, 'x')", "file.append(name, 'x')", "file.delete(name)", "file.exists(name)", "file.list(name)", "loot.load(name)" })
            {
                var (script, log) = await RunAsync($"local name = '{name.Replace("\\", "\\\\").Replace("\n", "\\n")}'\nprint({call})");

                Assert.AreEqual(ScriptStatus.Failed, script.Status, string.Join("\n", log.Entries));
                StringAssert.Contains(script.Error, "a file's name inside the files folder", call);
            }

            Assert.AreEqual("not for scripts", File.ReadAllText(Path.Combine(directory, "secret.txt")));
        }

        /// <summary>
        /// Runs a script to its end. It takes no server: the script does nothing with the world.
        /// </summary>
        private async Task<(Script Script, NamedLog Log)> RunAsync(string source)
        {
            var path = Path.Combine(directory, "files.lua");
            File.WriteAllText(path, source);

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                var log = new NamedLog();
                var script = new Script(client, path, log.Create("script"), savedFolder: Path.Combine(directory, "saved"), filesFolder: Path.Combine(directory, "files"));

                script.Start();
                await script.Completion.WaitAsync(timeout);
                await client.DisposeAsync();
                return (script, log);
            }
        }
    }
}
