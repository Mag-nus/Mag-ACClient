using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client;

using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Tui.Layout;

namespace Mag_ACClient.Tui.Tests
{
    /// <summary>
    /// The terminal client against a real server, for when someone wants to see it with real data.
    /// It runs only when told where: MAG_ACCLIENT_LIVE_SERVER is the server as host:port, and MAG_ACCLIENT_LIVE_ACCOUNTS a file whose first
    /// account line, in the CLI's format, is the account to use.
    /// It logs in, looks at each tab, examines the nearest object and logs out, printing the screen as it goes.
    /// </summary>
    [TestClass]
    public class LiveTests
    {
        [TestMethod]
        public async Task TheClient_ShowsARealWorld()
        {
            var server = Environment.GetEnvironmentVariable("MAG_ACCLIENT_LIVE_SERVER");
            var accounts = Environment.GetEnvironmentVariable("MAG_ACCLIENT_LIVE_ACCOUNTS");
            if (string.IsNullOrEmpty(server) || string.IsNullOrEmpty(accounts))
                Assert.Inconclusive("MAG_ACCLIENT_LIVE_SERVER and MAG_ACCLIENT_LIVE_ACCOUNTS aren't set.");

            var host = server.Split(':')[0];
            var port = int.Parse(server.Split(':')[1]);
            var fields = File.ReadLines(accounts).Select(line => line.Trim()).First(line => line.Length > 0 && line[0] != '#').Split(',');

            var terminal = new MemoryTerminal { Width = 160, Height = 44 };
            var app = new TuiApp(new TuiOptions
            {
                Account = fields[0],
                Host = host,
                CharacterIndex = fields.Length > 2 && fields[2].Length > 0 ? int.Parse(fields[2]) : 0,
                CreateClientOptions = () => new GameClientOptions
                {
                    Session = new ClientSessionOptions { Connection = new ClientConnectionOptions { Host = host, Port = port, Account = fields[0], Password = fields[1] } },
                },
            }, TuiSettings.Default, terminal);

            var running = app.RunAsync();

            await terminal.WaitForAsync(" World Chat ");
            await Task.Delay(3000);
            Show("In the world", terminal.Text);

            // The nearest object, if there is one.
            if (!terminal.Text.Contains("Nothing nearby."))
            {
                app.PostKey(new ConsoleKeyInfo('e', ConsoleKey.E, false, false, false));
                await terminal.WaitForAsync(screen => screen.Contains(" Object Appraisal ") && !screen.Contains("Awaiting appraisal details..."), "an appraisal");
                Show("The nearest object, examined", terminal.Text);
            }

            foreach (var (key, tab) in new[] { (ConsoleKey.D2, "Inventory"), (ConsoleKey.D3, "Character"), (ConsoleKey.D4, "Spells"), (ConsoleKey.D5, "Equipment") })
            {
                app.PostKey(new ConsoleKeyInfo((char)('0' + (key - ConsoleKey.D0)), key, false, false, false));
                await Task.Delay(600);

                // The dashboard is the left quarter of a screen this wide.
                Show(tab, string.Join("\n", terminal.Text.Split('\n').Skip(3).Take(34).Select(line => line.Length > 40 ? line.Substring(0, 40) : line)));
            }

            app.PostKey(new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false));
            foreach (var character in "/quit")
                app.PostKey(new ConsoleKeyInfo(character, 0, false, false, false));
            app.PostKey(new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false));

            Assert.AreEqual(0, await running.WaitAsync(TimeSpan.FromSeconds(30)));
        }

        private static void Show(string what, string screen)
        {
            Console.WriteLine($"=== {what}");
            Console.WriteLine(screen);
        }
    }
}
