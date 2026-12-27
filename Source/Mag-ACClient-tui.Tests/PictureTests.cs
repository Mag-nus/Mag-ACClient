using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;
using Mag_ACClient.Tui.Layout;
using Mag_ACClient.Tui.Terminal;

namespace Mag_ACClient.Tui.Tests
{
    /// <summary>
    /// The site's picture of the terminal client: what it writes to its terminal, in a made-up world.
    /// It runs only when MAG_ACCLIENT_PICTURES names a folder, and tools/terminal-picture.py makes the picture of the file it leaves there.
    /// </summary>
    [TestClass]
    public class PictureTests
    {
        [TestMethod]
        public async Task TheTerminalClient_HasItsPictureTaken()
        {
            var folder = PictureWorld.FindFolder();

            using (var server = new ScriptedServer())
            {
                var terminal = new MemoryTerminal { Width = 124, Height = 34 };
                var app = new TuiApp(new TuiOptions
                {
                    Account = "myaccount",
                    Host = "127.0.0.1",
                    CharacterIndex = 0,
                    CreateClientOptions = () => new GameClientOptions
                    {
                        Session = new ClientSessionOptions
                        {
                            Connection = new ClientConnectionOptions { Host = "127.0.0.1", Port = server.Port, Account = ScriptedServer.Account, Password = ScriptedServer.Password },
                            LoginCompleteDelay = TimeSpan.Zero,
                        },
                    },
                }, TuiSettings.Default, terminal);

                var running = app.RunAsync();
                await PictureWorld.ServeEntryAsync(server, PictureWorld.Alice, "Alice", 26, 142, 178, 96);
                await terminal.WaitForAsync("Drudge Skulker");

                Type(app, "e");
                await PictureWorld.ServeExaminationAsync(server, PictureWorld.Alice, 2);
                await terminal.WaitForAsync(" Object Appraisal ");

                await ServeChatAsync(server);
                await terminal.WaitForAsync("sold the lot");

                Type(app, "\r/f on my way");
                await terminal.WaitForAsync("/f on my way");
                File.WriteAllText(Path.Combine(folder, "terminal-client.ansi"), AnsiWriter.Write(null, terminal.Frame, terminal.Cursor));

                Type(app, string.Concat(Enumerable.Repeat('\b', 12)) + "/quit\r");
                await PictureWorld.ServeLogoutAsync(server, PictureWorld.Alice, "Alice");
                Assert.AreEqual(0, await running.WaitAsync(WorldScript.Timeout));
            }
        }

        private static async Task ServeChatAsync(ScriptedServer server)
        {
            await SayAsync(server, "Welcome to the example server.", ChatMessageType.Broadcast);
            await server.SendAsync(TestMessages.Speech("The Drudges are out in force tonight. Mind the south road.", "Town Crier", 0x70000A37));
            await server.SendAsync(TestMessages.Speech("Anyone heading to the drudge camp?", "Bob the Mule", PictureWorld.Bob));
            await SayAsync(server, "You cast Strength Self IV on yourself", ChatMessageType.Magic);
            await SayAsync(server, "You have entered the Drudge Camp.", ChatMessageType.Broadcast);
            await SayAsync(server, "Your base Sword skill is now 211!", ChatMessageType.Advancement);

            await server.SendAsync(TestMessages.CharacterEvent(PictureWorld.Alice, 3, GameEventType.Tell, writer =>
            {
                writer.WriteString16L("sold the lot, coming back with arrows");
                writer.WriteString16L("Bob the Mule");
                writer.Write(PictureWorld.Bob);
                writer.Write(PictureWorld.Alice);
                writer.Write((uint)ChatMessageType.Tell);
                writer.Write(0u);
            }));
        }

        private static Task SayAsync(ScriptedServer server, string text, ChatMessageType type)
        {
            return server.SendAsync(RecordingSender.Write(new GameMessageServerMessage(text, type)));
        }

        /// <summary>
        /// Types text, in which \r is Enter and \b Backspace.
        /// </summary>
        private static void Type(TuiApp app, string text)
        {
            foreach (var character in text)
            {
                var key = character == '\r' ? ConsoleKey.Enter : character == '\b' ? ConsoleKey.Backspace
                    : char.IsAsciiLetter(character) ? ConsoleKey.A + (char.ToUpperInvariant(character) - 'A') : 0;
                app.PostKey(new ConsoleKeyInfo(character, key, false, false, false));
            }
        }
    }
}
