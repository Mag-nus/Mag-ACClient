using System;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// There is one script engine, Core's, and every client runs it.
    /// A script then does the same in each, and what is added for one is there for all.
    /// </summary>
    [TestClass]
    public class ScriptEngineTests
    {
        [TestMethod]
        public void OnlyCore_HasALuaInterpreter()
        {
            var source = Path.Combine(Path.GetDirectoryName(RepoScripts.Find(".")), "..", "Source");
            var projects = Directory.GetDirectories(source).Where(folder => Path.GetFileName(folder) != "Mag-ACClient.Core").ToArray();
            Assert.IsTrue(projects.Length > 5, source);

            var withLua = projects.SelectMany(Directory.GetFiles).Where(file => Path.GetExtension(file) == ".csproj")
                .Where(file => new[] { "LuaCSharp", "MoonSharp", "NLua", "KeraLua" }.Any(File.ReadAllText(file).Contains)).Select(Path.GetFileName).ToArray();

            Assert.AreEqual(0, withLua.Length, $"Scripts run in Mag-ACClient.Core/Scripting only, not in {string.Join(", ", withLua)}");
        }
    }
}
