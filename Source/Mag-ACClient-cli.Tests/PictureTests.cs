using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Common.Logging;

using Mag_ACClient.Core;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Cli.Tests
{
    /// <summary>
    /// The site's picture of the headless client: its log while two characters run scripts/testing/look-around.lua in a made-up world.
    /// It runs only when MAG_ACCLIENT_PICTURES names a folder, and tools/terminal-picture.py makes the picture of the file it leaves there.
    /// Run it by itself: it starts the logging, which can't be taken out again.
    /// </summary>
    [TestClass]
    public class PictureTests
    {
        [TestMethod]
        public async Task TheHeadlessClient_HasItsPictureTaken()
        {
            var folder = PictureWorld.FindFolder();
            var script = RepoScripts.Find("testing/look-around.lua");

            // The client's own settings, with the colors kept although this isn't a terminal.
            const string Theme = "\"theme\":";
            var settings = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, Logging.ConfigFileName));
            StringAssert.Contains(settings, Theme);
            File.WriteAllText(Path.Combine(folder, Logging.ConfigFileName), settings.Replace(Theme, "\"applyThemeToRedirectedOutput\": true, " + Theme));

            var screen = new StringWriter();
            var before = Console.Out;
            Console.SetOut(screen);

            try
            {
                using (Logging.Start(null, folder, AppContext.BaseDirectory, out var problem))
                {
                    Assert.IsNull(problem);
                    await RunAsync(script);
                }
            }
            finally
            {
                Console.SetOut(before);
                File.Delete(Path.Combine(folder, Logging.ConfigFileName));
            }

            File.WriteAllText(Path.Combine(folder, "headless-client.ansi"), screen.ToString());
        }

        private static async Task RunAsync(string script)
        {
            using (var first = new ScriptedServer())
            using (var second = new ScriptedServer())
            {
                var servers = new Dictionary<string, ScriptedServer> { ["first"] = first, ["second"] = second };
                var manager = new SessionManager(new[]
                {
                    new SessionSettings { Account = "first", CharacterIndex = 0, Script = script },
                    new SessionSettings { Account = "second", CharacterIndex = 0, Script = script },
                }, session => new GameClientOptions { Session = ServerScript.Options(servers[session.Account]).Session }, TimeSpan.FromSeconds(2), LogManager.GetLogger);

                var running = manager.RunAsync();
                await ServeAsync(first, PictureWorld.Alice, "Alice", 26, 142, 178, 96);
                await ServeAsync(second, PictureWorld.Bob, "Bob the Mule", 9, 80, 95, 60);

                Assert.AreEqual(0, await running.WaitAsync(WorldScript.Timeout));
            }
        }

        private static async Task ServeAsync(ScriptedServer server, uint characterId, string name, int level, uint health, uint stamina, uint mana)
        {
            await PictureWorld.ServeEntryAsync(server, characterId, name, level, health, stamina, mana);
            await PictureWorld.ServeExaminationAsync(server, characterId, 2);
            await PictureWorld.ServeLogoutAsync(server, characterId, name);
        }
    }
}
