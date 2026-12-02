using System;
using System.Collections;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Mag_ACClient.Cli.Tests
{
    /// <summary>
    /// The lines typed at the command input.
    /// </summary>
    [TestClass]
    public class ConsoleCommandTests
    {
        [TestMethod]
        public void TheFourCommands_AreRead()
        {
            Assert.AreEqual(ConsoleCommandKind.Scripts, Parse("/scripts").Kind);
            Assert.AreEqual(ConsoleCommandKind.Quit, Parse("  /QUIT  ").Kind);
            Assert.IsNull(Parse("/quit").Delay);
            Assert.AreEqual(TimeSpan.FromSeconds(0.2), Parse("/quit 0.2").Delay);
            Assert.AreEqual(TimeSpan.Zero, Parse("/quit 0").Delay);

            var everyone = Parse("/logout");
            Assert.AreEqual(ConsoleCommandKind.Logout, everyone.Kind);
            Assert.IsNull(everyone.Account);
            Assert.IsNull(everyone.Character);

            var stop = Parse("/script -STOP -account load0001");
            Assert.IsTrue(stop.Stop);
            Assert.AreEqual("load0001", stop.Account);
            Assert.AreEqual(0, stop.Arguments.Count);

            var script = Parse("/script scripts/bot.lua");
            Assert.AreEqual(ConsoleCommandKind.Script, script.Kind);
            Assert.IsFalse(script.Stop);
            CollectionAssert.AreEqual(new[] { "scripts/bot.lua" }, (ICollection)script.Arguments);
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
            CollectionAssert.AreEqual(new[] { "my scripts/bot.lua" }, (ICollection)script.Arguments);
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
            Assert.AreEqual("/quit: 'now' isn't a number of seconds.", Fail("/quit now"));
            Assert.AreEqual("/quit: '-1' isn't a number of seconds.", Fail("/quit -1"));
            Assert.AreEqual("/quit is for every session. It takes nothing after it but the seconds between one session's logout and the next.",
                Fail("/quit -account a"));
            Assert.AreEqual("/quit is for every session. It takes nothing after it but the seconds between one session's logout and the next.",
                Fail("/quit 1 2"));
            Assert.AreEqual("/scripts takes nothing after it.", Fail("/scripts -account a"));
            Assert.AreEqual("/script takes one file, or -stop. A name with spaces in it goes in double quotes.", Fail("/script"));
            Assert.AreEqual("/script takes one file, or -stop. A name with spaces in it goes in double quotes.", Fail("/script my scripts/bot.lua"));
            Assert.AreEqual("/script takes one file, or -stop. A name with spaces in it goes in double quotes.", Fail("/script -stop bot.lua"));
            Assert.AreEqual("'Bob' isn't something /logout takes. Name a session with -account or -character, or none for all of them.", Fail("/logout Bob"));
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
