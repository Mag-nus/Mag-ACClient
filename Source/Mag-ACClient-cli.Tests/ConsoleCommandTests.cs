using System;
using System.IO;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Common.Logging;

namespace Mag_ACClient.Cli.Tests
{
    /// <summary>
    /// The lines typed at the command input, and what is written to the screen.
    /// </summary>
    [TestClass]
    public class ConsoleCommandTests
    {
        [TestMethod]
        public void TheFourCommands_AreRead()
        {
            Assert.AreEqual(ConsoleCommandKind.Scripts, Parse("/scripts").Kind);
            Assert.AreEqual(ConsoleCommandKind.Quit, Parse("  /QUIT  ").Kind);

            var everyone = Parse("/logout");
            Assert.AreEqual(ConsoleCommandKind.Logout, everyone.Kind);
            Assert.IsNull(everyone.Account);
            Assert.IsNull(everyone.Character);

            var script = Parse("/script scripts/bot.lua");
            Assert.AreEqual(ConsoleCommandKind.Script, script.Kind);
            CollectionAssert.AreEqual(new[] { "scripts/bot.lua" }, (System.Collections.ICollection)script.Arguments);
        }

        [TestMethod]
        public void OneSession_IsNamedByItsAccountOrItsCharacter()
        {
            Assert.AreEqual("load0001", Parse("/logout -account load0001").Account);

            // A name with spaces goes in double quotes, as on the command line.
            var byCharacter = Parse("/logout\t-Character \"Bob the Tester\"");
            Assert.AreEqual("Bob the Tester", byCharacter.Character);
            Assert.IsNull(byCharacter.Account);

            var script = Parse("/script -character \"Bob the Tester\" \"my scripts/bot.lua\"");
            Assert.AreEqual("Bob the Tester", script.Character);
            CollectionAssert.AreEqual(new[] { "my scripts/bot.lua" }, (System.Collections.ICollection)script.Arguments);
        }

        [TestMethod]
        public void WhatIsntACommand_SaysSo()
        {
            // Nothing typed here goes to a server: not speech, and none of acclient's commands.
            Assert.AreEqual("'hello' isn't a command here. The commands are /scripts, /script, /logout and /quit.", Fail("hello there"));
            Assert.AreEqual("'/say' isn't a command here. The commands are /scripts, /script, /logout and /quit.", Fail("/say hello"));
            Assert.AreEqual("'@tell' isn't a command here. The commands are /scripts, /script, /logout and /quit.", Fail("@tell Bob, hi"));

            Assert.AreEqual("Nothing was typed.", Fail("   "));
            Assert.AreEqual("-account needs a name.", Fail("/logout -account"));
            Assert.AreEqual("Name the session by -account or by -character, not both.", Fail("/logout -account a -character b"));
            Assert.AreEqual("/quit takes nothing after it.", Fail("/quit now"));
            Assert.AreEqual("/scripts takes nothing after it.", Fail("/scripts -account a"));
            Assert.AreEqual("'Bob' isn't something /logout takes. Name a session with -account or -character, or none for all of them.", Fail("/logout Bob"));
        }

        [TestMethod]
        public void TheScreen_HasEachLoggersNameInFrontOfItsMessage()
        {
            var screen = new StringWriter();
            var before = Console.Out;
            Console.SetOut(screen);

            try
            {
                using (Logging.Start(LogLevel.Debug))
                {
                    LogManager.GetLogger("cli").LogInformation("Starting session {Number} of {Count}: {Account}", 1, 2, "load0001");
                    LogManager.GetLogger("load0001").LogDebug("Answered the dat check");
                    LogManager.GetLogger("load0001").LogTrace("Sent 20 bytes");
                    LogManager.GetLogger("load0001").LogWarning("Lost the connection: {Reason}", "TimedOut");
                }
            }
            finally
            {
                Console.SetOut(before);
            }

            var lines = screen.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.AreEqual(3, lines.Length, screen.ToString());

            // The time, the level, the logger's name and the message.
            StringAssert.Matches(lines[0].TrimEnd(), new System.Text.RegularExpressions.Regex(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d,\d{3} INF \[cli\] Starting session 1 of 2: load0001$"));
            StringAssert.EndsWith(lines[1].TrimEnd(), " DBG [load0001] Answered the dat check");
            StringAssert.EndsWith(lines[2].TrimEnd(), " WRN [load0001] Lost the connection: TimedOut");
        }

        private static ConsoleCommand Parse(string line)
        {
            Assert.IsTrue(ConsoleCommand.TryParse(line, out var command, out var error), error);
            return command;
        }

        private static string Fail(string line)
        {
            Assert.IsFalse(ConsoleCommand.TryParse(line, out var command, out var error));
            Assert.IsNull(command);
            return error;
        }
    }
}
