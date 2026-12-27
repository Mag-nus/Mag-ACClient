using System;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;
using Mag_ACClient.Tui.Drawing;
using Mag_ACClient.Tui.Layout;

namespace Mag_ACClient.Tui.Tests
{
    /// <summary>
    /// The whole terminal client, with keys typed at it and a screen that is read back, over real sockets against the network tests' scripted
    /// server.
    /// </summary>
    [TestClass]
    public class TuiAppTests
    {
        private static readonly TimeSpan timeout = WorldScript.Timeout;

        [TestMethod]
        public async Task ThePlayer_PicksACharacter_Talks_AndLeaves()
        {
            using (var server = new ScriptedServer())
            {
                var terminal = new MemoryTerminal();
                var app = NewApp(server, terminal);
                var running = app.RunAsync();

                await terminal.WaitForAsync("Logging in to 127.0.0.1 as testaccount...");
                await WorldScript.ServeLoginAsync(server);

                // The account's characters by name, as the retail client lists them, with the cursor on the first the server sent.
                await terminal.WaitForAsync(" Character Dashboard ");
                StringAssert.Contains(terminal.Text, "   1. +Second");
                StringAssert.Contains(terminal.Text, "»  2. First");

                Press(app, ConsoleKey.UpArrow);
                await terminal.WaitForAsync("»  1. +Second");

                Press(app, ConsoleKey.Enter);
                Assert.AreEqual(WorldScript.Second, await WorldScript.ServeWorldEntryAsync(server));

                // The windows, the dashboard with the keyboard.
                await terminal.WaitForAsync(" World Chat ");
                await terminal.WaitForAsync("testaccount:+Second on ");
                StringAssert.Contains(terminal.Text, "╔ [1] Near | [2] Inv | [3] Char ");
                StringAssert.Contains(terminal.Text, " Input ([ENTER] to focus) ");
                Assert.IsNull(terminal.Cursor);

                // Something said nearby.
                await server.SendAsync(Convert.FromHexString("BB020000" + "0C00556E6465722061747461636B0000" + "0C004D616C6172205A686176696B0000" + "06D51850" + "02000000"));
                await terminal.WaitForAsync("Malar Zhavik says, \"Under attack\"");

                // Enter goes to the input line, where the cursor then is; what is typed goes out as the retail client sends it.
                Press(app, ConsoleKey.Enter);
                Type(app, "hello");
                await terminal.WaitForAsync("║hello");
                Assert.IsNotNull(terminal.Cursor);

                Press(app, ConsoleKey.Enter);
                var said = await server.ReceiveActionAsync(GameActionType.Talk).WaitAsync(timeout);
                Assert.AreEqual("050068656C6C6F00", Convert.ToHexString(said.Data.AsSpan(12)));

                // A command the retail client has and this one doesn't yet: nothing is sent, and the player is told.
                Type(app, "/friends");
                Press(app, ConsoleKey.Enter);
                await terminal.WaitForAsync("This client doesn't do the retail client's \"friends\" command yet.");

                // /logout goes back to the characters, and from there the client can be left.
                Type(app, "/logout");
                Press(app, ConsoleKey.Enter);
                Assert.AreEqual(WorldScript.Second, await WorldScript.ServeLogoutAsync(server));
                await terminal.WaitForAsync(" Character Dashboard ");

                Press(app, ConsoleKey.Q, '\u0011', ConsoleModifiers.Control);
                await terminal.WaitForAsync(" Exit Mag-ACClient? ");
                StringAssert.Contains(terminal.Text, "[Enter] Exit    [Esc] Cancel");

                Press(app, ConsoleKey.Enter);
                Assert.AreEqual(0, await running.WaitAsync(timeout));
            }
        }

        [TestMethod]
        public async Task TheServersQuestions_AreAskedAndAnswered()
        {
            using (var server = new ScriptedServer())
            {
                var terminal = new MemoryTerminal();
                var app = NewApp(server, terminal, characterIndex: 1);
                var running = app.RunAsync();

                // A character given on the command line is entered as without asking.
                Assert.AreEqual(WorldScript.First, await WorldScript.ServeEntryAsync(server));
                await terminal.WaitForAsync(" World Chat ");

                await server.SendAsync(Question(2, ConfirmationType.Yes_No, 0x1571, "Would you like to start a Carenzi Race?"));
                await terminal.WaitForAsync("Would you like to start a Carenzi Race?");
                StringAssert.Contains(terminal.Text, " Confirmation ");
                StringAssert.Contains(terminal.Text, "[Enter] Accept    [Esc] Decline");

                // While a box is up, other keys do nothing.
                Type(app, "x");
                Press(app, ConsoleKey.Tab);

                Press(app, ConsoleKey.Escape);
                var declined = await server.ReceiveActionAsync(GameActionType.ConfirmationResponse).WaitAsync(timeout);
                Assert.AreEqual("07000000" + "71150000" + "00000000", Convert.ToHexString(declined.Data.AsSpan(12)));
                await terminal.WaitForAsync(screen => !screen.Contains(" Confirmation "), "the box gone");

                // An invitation carries only a name; and a second question waits behind the first.
                await server.SendAsync(Question(3, ConfirmationType.Fellowship, 0x2C3, "Brota"));
                await server.SendAsync(Question(4, ConfirmationType.CraftInteraction, 0x177, "You determine that you have a 100 percent chance to succeed."));
                await terminal.WaitForAsync("Brota invites you to join a fellowship.");

                Press(app, ConsoleKey.Enter);
                var accepted = await server.ReceiveActionAsync(GameActionType.ConfirmationResponse).WaitAsync(timeout);
                Assert.AreEqual("04000000" + "C3020000" + "01000000", Convert.ToHexString(accepted.Data.AsSpan(12)));

                await terminal.WaitForAsync(" Craft Confirmation ");
                StringAssert.Contains(terminal.Text, "100 percent chance");

                // The server takes its question back, and the box goes with it.
                await server.SendAsync(TestMessages.CharacterEvent(WorldScript.First, 5, GameEventType.CharacterConfirmationDone, writer =>
                {
                    writer.Write((uint)ConfirmationType.CraftInteraction);
                    writer.Write(0x177u);
                }));
                await terminal.WaitForAsync(screen => !screen.Contains("Confirmation"), "the box gone");

                await QuitAsync(app, server, running);
            }
        }

        [TestMethod]
        public async Task TheDashboard_ListsWhatIsNearby_AndExaminesIt()
        {
            using (var server = new ScriptedServer())
            {
                const uint Drudge = 0x80000040;

                var terminal = new MemoryTerminal();
                var app = NewApp(server, terminal, characterName: "second");
                var running = app.RunAsync();

                Assert.AreEqual(WorldScript.Second, await WorldScript.ServeEntryAsync(server));
                await terminal.WaitForAsync("Nothing nearby.");

                // Something three meters east and four north of the character: five meters off.
                var sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1);
                await server.SendAsync(TestMessages.ObjectCreate(Drudge, WorldScript.Here, new Vector3(4, 5, 1), Quaternion.Identity, sequences, name: "Drudge Skulker"), GameMessageGroup.SmartboxQueue);
                await terminal.WaitForAsync("> [P] Drudge Skulker  [5.0m]");
                StringAssert.Contains(terminal.Text, "[E]xamine");
                StringAssert.Contains(terminal.Text, "Nothing examined.");

                // Where the character stands, in the status window.
                StringAssert.Contains(terminal.Text, "42.1N, 33.3E > 000° N");

                Type(app, "e");
                var asked = await server.ReceiveActionAsync(GameActionType.IdentifyObject).WaitAsync(timeout);
                Assert.AreEqual("40000080", Convert.ToHexString(asked.Data.AsSpan(12)));
                await terminal.WaitForAsync("Awaiting appraisal details...");

                await server.SendAsync(TestMessages.CharacterEvent(WorldScript.Second, 2, GameEventType.IdentifyObjectResponse, writer =>
                {
                    writer.Write(Drudge);
                    writer.Write((uint)(IdentifyResponseFlags.IntStatsTable | IdentifyResponseFlags.CreatureProfile));
                    writer.Write(1u);

                    writer.Write((ushort)1);
                    writer.Write((ushort)16);
                    writer.Write((uint)PropertyInt.Level);
                    writer.Write(12);

                    writer.Write(0u);
                    writer.Write(30u);
                    writer.Write(60u);
                }));

                await terminal.WaitForAsync(" Object Appraisal ");
                await terminal.WaitForAsync("Health        30/60");
                StringAssert.Contains(terminal.Text, "Level: 12");

                // The bar under the dashboard names it, with half its health left.
                StringAssert.Contains(terminal.Text, "Drudge Skulker (80000040) [     50%    ]");

                // The other tabs.
                Type(app, "2");
                await terminal.WaitForAsync("Nothing carried.");
                Type(app, "5");
                await terminal.WaitForAsync("Nothing worn or wielded.");

                // Esc forgets what was examined, and the context window lists the keys again.
                Press(app, ConsoleKey.Escape);
                await terminal.WaitForAsync(" Context Information ");

                await QuitAsync(app, server, running);
            }
        }

        [TestMethod]
        public async Task ALostConnection_OffersToLogInAgain()
        {
            using (var first = new ScriptedServer())
            using (var second = new ScriptedServer())
            {
                var servers = new[] { first, second };
                var logins = 0;

                var terminal = new MemoryTerminal();
                var app = new TuiApp(new TuiOptions
                {
                    Account = ScriptedServer.Account,
                    Host = "127.0.0.1",
                    CharacterIndex = 1,
                    CreateClientOptions = () => ClientOptions(servers[logins++]),
                }, TuiSettings.Default, terminal);

                var running = app.RunAsync();
                await WorldScript.ServeEntryAsync(first);
                await terminal.WaitForAsync(" World Chat ");

                await first.DisconnectAsync();
                await terminal.WaitForAsync(" Connection lost ");
                StringAssert.Contains(terminal.Text, "The connection to the server closed: ServerDisconnected.");
                StringAssert.Contains(terminal.Text, "[Enter] Log in again    [Esc] Quit");

                // Logging in again brings back the characters: the one on the command line was for the first time.
                Press(app, ConsoleKey.Enter);
                await WorldScript.ServeLoginAsync(second);
                await terminal.WaitForAsync(" Character Dashboard ");

                await second.DisconnectAsync();
                await terminal.WaitForAsync(" Connection lost ");

                Press(app, ConsoleKey.Escape);
                Assert.AreEqual(1, await running.WaitAsync(timeout));
            }
        }

        [TestMethod]
        public async Task TheLog_HasATabOfItsOwn_AndTheScreenFollowsItsSize()
        {
            using (var server = new ScriptedServer())
            {
                var terminal = new MemoryTerminal { Width = 100, Height = 34 };
                var app = NewApp(server, terminal, characterIndex: 1);
                var running = app.RunAsync();

                await WorldScript.ServeEntryAsync(server);
                await terminal.WaitForAsync(" World Chat ");

                app.PostLog(Microsoft.Extensions.Logging.LogLevel.Warning, "testaccount", "Connection closed, TimedOut");
                await terminal.WaitForAsync("[testaccount] Connection closed, TimedOut");

                // Tab moves the keyboard to the chat window, whose border then doubles, and 2 leaves the log out.
                Press(app, ConsoleKey.Tab);
                await terminal.WaitForAsync("╔ World Chat ");
                Type(app, "2");
                await terminal.WaitForAsync(screen => !screen.Contains("[testaccount] Connection closed"), "the chat view");
                Type(app, "3");
                await terminal.WaitForAsync("[testaccount] Connection closed, TimedOut");

                // Less than three times as wide as tall is the tall arrangement, with chat across the bottom; wider than that, chat is in the middle.
                Assert.AreEqual(100, terminal.Frame.Width);
                StringAssert.Matches(terminal.Text, new System.Text.RegularExpressions.Regex("\n╔ World Chat ═+╗\n"));

                terminal.Width = 160;
                await terminal.WaitForAsync(screen => terminal.Frame.Width == 160, "a frame of the new width");
                StringAssert.Matches(terminal.Text, new System.Text.RegularExpressions.Regex("┐╔ World Chat ═+╗┌"));

                await QuitAsync(app, server, running);
            }
        }

        [TestMethod]
        public async Task TheCharactersScript_RunsInTheWorld_AndIsChangedByTyping()
        {
            var directory = Path.Combine(Path.GetTempPath(), "Mag-ACClient-tui.Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            try
            {
                var hello = Path.Combine(directory, "hello.lua");
                var leave = Path.Combine(directory, "leave.lua");
                File.WriteAllText(hello, "chat.say('hi')\non('confirmation', function(q) if q.kind == 'Yes_No' then return true end end)\nprint('ready')");
                File.WriteAllText(leave, "print('leaving')\nlogout()");

                using (var server = new ScriptedServer())
                {
                    var log = new NamedLog();
                    var terminal = new MemoryTerminal();
                    var app = NewApp(server, terminal, characterIndex: 1, script: hello, scriptLogger: log.Create("script"));
                    var running = app.RunAsync();

                    // The command line's script starts once the character is in the world.
                    Assert.AreEqual(WorldScript.First, await WorldScript.ServeEntryAsync(server));
                    await server.ReceiveActionAsync(GameActionType.Talk).WaitAsync(timeout);
                    await WorldScript.WaitForAsync(() => log.Has("[script] Information: ready"), "the script to be listening");

                    // A question the script answers isn't put to the player as well.
                    await server.SendAsync(Question(2, ConfirmationType.Yes_No, 0x1571, "Would you like to start a Carenzi Race?"));
                    var answered = await server.ReceiveActionAsync(GameActionType.ConfirmationResponse).WaitAsync(timeout);
                    Assert.AreEqual("07000000" + "71150000" + "01000000", Convert.ToHexString(answered.Data.AsSpan(12)));
                    Assert.IsFalse(terminal.Text.Contains(" Confirmation "), terminal.Text);

                    // One its handler returns nothing for is put to the player after all.
                    await server.SendAsync(Question(3, ConfirmationType.Fellowship, 0x2C3, "Brota"));
                    await terminal.WaitForAsync("Brota invites you to join a fellowship.");
                    Press(app, ConsoleKey.Escape);
                    var declined = await server.ReceiveActionAsync(GameActionType.ConfirmationResponse).WaitAsync(timeout);
                    Assert.AreEqual("04000000" + "C3020000" + "00000000", Convert.ToHexString(declined.Data.AsSpan(12)));
                    await terminal.WaitForAsync(screen => !screen.Contains(" Confirmation "), "the box gone");

                    // /script alone says how it is doing, and with -stop ends it.
                    Press(app, ConsoleKey.Enter);
                    Type(app, "/script");
                    Press(app, ConsoleKey.Enter);
                    await terminal.WaitForAsync("hello.lua is running.");

                    Type(app, "/script -stop");
                    Press(app, ConsoleKey.Enter);
                    await terminal.WaitForAsync("Stopping hello.lua.");
                    await WorldScript.WaitForAsync(() => log.Has("[script] Information: Script hello.lua stopped"), "the script to stop");

                    Type(app, "/script nosuch.lua");
                    Press(app, ConsoleKey.Enter);
                    await terminal.WaitForAsync("There is no file 'nosuch.lua'.");

                    // Another is started by typing its file, and this one asks for what /logout does.
                    Type(app, "/script " + leave);
                    Press(app, ConsoleKey.Enter);
                    Assert.AreEqual(WorldScript.First, await WorldScript.ServeLogoutAsync(server));
                    await terminal.WaitForAsync(" Character Dashboard ");
                    Assert.IsTrue(log.Has("[script] Information: leaving"));

                    Press(app, ConsoleKey.Q, '\u0011', ConsoleModifiers.Control);
                    await terminal.WaitForAsync(" Exit Mag-ACClient? ");
                    Press(app, ConsoleKey.Enter);
                    Assert.AreEqual(0, await running.WaitAsync(timeout));
                }
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        /// <summary>
        /// A script that is typed in at the list of characters goes through them, with the screen following it.
        /// </summary>
        [TestMethod]
        public async Task AScriptAtTheList_ChangesTheCharacter()
        {
            var directory = Directory.CreateTempSubdirectory("mag-acclient-");

            try
            {
                var path = Path.Combine(directory.FullName, "all.lua");
                File.WriteAllText(path, @"
                    for _, one in ipairs(account.characters()) do
                        account.log_in(one)
                        chat.say('hi')
                        sleep(0.3)
                        account.log_out()
                    end
                    print('been everyone')
                    on('login', function(who) print('hello', who.name) end)");

                using (var server = new ScriptedServer())
                {
                    var log = new NamedLog();
                    var terminal = new MemoryTerminal();
                    var app = NewApp(server, terminal, scriptLogger: log.Create("script"));
                    var running = app.RunAsync();

                    await WorldScript.ServeLoginAsync(server);
                    await server.SendAsync(TestMessages.ServerName("Testing", 1, 100));
                    await terminal.WaitForAsync(" Character Dashboard ");

                    // Escape leaves the command, and with nothing typed Enter does the same.
                    Type(app, "/scr");
                    await terminal.WaitForAsync("/scr");
                    Assert.IsNotNull(terminal.Cursor);
                    Press(app, ConsoleKey.Escape);
                    await terminal.WaitForAsync(screen => !screen.Contains("/scr"), "the command to go");

                    Type(app, "/say hello");
                    Press(app, ConsoleKey.Enter);
                    await terminal.WaitForAsync("With no character in the world there are only");

                    Type(app, "/script " + path);
                    Press(app, ConsoleKey.Enter);

                    foreach (var (id, name) in new[] { (WorldScript.Second, "+Second"), (WorldScript.First, "First") })
                    {
                        Assert.AreEqual(id, await WorldScript.ServeWorldEntryAsync(server));
                        await server.ReceiveActionAsync(GameActionType.Talk).WaitAsync(timeout);
                        await terminal.WaitForAsync($"testaccount:{name} on ");
                        Assert.AreEqual(id, await WorldScript.ServeLogoutAsync(server));
                    }

                    await WorldScript.WaitForAsync(() => log.Has("[script] Information: been everyone"), "the script to be done");
                    await terminal.WaitForAsync(" Character Dashboard ");

                    // The player enters by hand: the script goes on, and isn't started again as the character's own.
                    Press(app, ConsoleKey.Enter);
                    var entered = await WorldScript.ServeWorldEntryAsync(server);
                    await terminal.WaitForAsync(" World Chat ");
                    await WorldScript.WaitForAsync(() => log.Has("[script] Information: hello\tFirst") || log.Has("[script] Information: hello\tSecond"), "the script to hear of it");
                    Assert.AreEqual(1, CountOf(log, "[script] Information: Script all.lua started"));

                    Press(app, ConsoleKey.Enter);
                    Type(app, "/logout");
                    Press(app, ConsoleKey.Enter);
                    Assert.AreEqual(entered, await WorldScript.ServeLogoutAsync(server));
                    await terminal.WaitForAsync(" Character Dashboard ");
                    Assert.IsFalse(log.Has("[script] Information: Script all.lua stopped"));

                    Type(app, "/script -stop");
                    Press(app, ConsoleKey.Enter);
                    await WorldScript.WaitForAsync(() => log.Has("[script] Information: Script all.lua stopped"), "the script to stop");

                    Type(app, "/quit");
                    Press(app, ConsoleKey.Enter);
                    Assert.AreEqual(0, await running.WaitAsync(timeout));
                }
            }
            finally
            {
                directory.Delete(true);
            }
        }

        private static int CountOf(NamedLog log, string line)
        {
            var count = 0;

            foreach (var entry in log.Entries)
            {
                if (entry == line)
                    count++;
            }

            return count;
        }

        private static TuiApp NewApp(ScriptedServer server, MemoryTerminal terminal, string characterName = null, int? characterIndex = null, string script = null,
            ILogger scriptLogger = null)
        {
            return new TuiApp(new TuiOptions
            {
                Account = ScriptedServer.Account,
                Host = "127.0.0.1",
                Character = characterName,
                CharacterIndex = characterIndex,
                Script = script,
                CreateClientOptions = () => ClientOptions(server),
            }, TuiSettings.Default, terminal, scriptLogger: scriptLogger);
        }

        private static GameClientOptions ClientOptions(ScriptedServer server)
        {
            return new GameClientOptions
            {
                Session = new ClientSessionOptions
                {
                    Connection = new ClientConnectionOptions { Host = "127.0.0.1", Port = server.Port, Account = ScriptedServer.Account, Password = ScriptedServer.Password },
                    LoginCompleteDelay = TimeSpan.Zero,
                },
            };
        }

        /// <summary>
        /// Leaves the client from the world: /quit, and the server sees the character out.
        /// </summary>
        private static async Task QuitAsync(TuiApp app, ScriptedServer server, Task<int> running)
        {
            Press(app, ConsoleKey.Enter);
            Type(app, "/quit");
            Press(app, ConsoleKey.Enter);

            await WorldScript.ServeLogoutAsync(server);
            Assert.AreEqual(0, await running.WaitAsync(timeout));
        }

        private static byte[] Question(uint stamp, ConfirmationType type, uint contextId, string text)
        {
            return TestMessages.ConfirmationRequest(WorldScript.First, stamp, type, contextId, text);
        }

        private static void Press(TuiApp app, ConsoleKey key, char character = '\0', ConsoleModifiers modifiers = 0)
        {
            app.PostKey(new ConsoleKeyInfo(character, key, (modifiers & ConsoleModifiers.Shift) != 0, (modifiers & ConsoleModifiers.Alt) != 0, (modifiers & ConsoleModifiers.Control) != 0));
        }

        /// <summary>
        /// Types text: each character with the key a keyboard would report for it, where the client goes by the key.
        /// </summary>
        private static void Type(TuiApp app, string text)
        {
            foreach (var character in text)
            {
                var key = character >= '0' && character <= '9' ? ConsoleKey.D0 + (character - '0') : char.IsAsciiLetter(character) ? ConsoleKey.A + (char.ToUpperInvariant(character) - 'A') : 0;
                app.PostKey(new ConsoleKeyInfo(character, key, false, false, false));
            }
        }
    }
}
