using System;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// The clients' command line, in acclient's syntax.
    /// </summary>
    [TestClass]
    public class ClientArgumentsTests
    {
        [TestMethod]
        public void LongAndShortForms_ReadTheSame()
        {
            var longForms = Parse("-host", "play.example", "-port", "9050", "-account", "bot", "-password", "secret", "-character", "Bob the Tester", "-outport", "5000");
            var shortForms = Parse("-h", "play.example", "-p", "9050", "-a", "bot", "-P", "secret", "-c", "Bob the Tester", "-q", "5000");

            // acclient's own short form for a password, as a launcher written for it passes one.
            var retailForms = Parse("-h", "play.example", "-p", "9050", "-a", "bot", "-v", "secret", "-c", "Bob the Tester", "-q", "5000");

            foreach (var arguments in new[] { longForms, shortForms, retailForms })
            {
                Assert.AreEqual("play.example", arguments.Host);
                Assert.AreEqual(9050, arguments.Port);
                Assert.AreEqual("bot", arguments.Account);
                Assert.AreEqual("secret", arguments.Password);
                Assert.AreEqual("Bob the Tester", arguments.Character);
                Assert.IsNull(arguments.CharacterIndex);
                Assert.AreEqual(5000, arguments.LocalPort);
            }
        }

        [TestMethod]
        public void ThePrefix_IsADashOrASlash_DoubledOrNot()
        {
            // acclient takes them all, and a long name in any case.
            var arguments = Parse("--host", "a", "/PORT", "1", "//account", "b", "-Character-Index", "3");

            Assert.AreEqual("a", arguments.Host);
            Assert.AreEqual(1, arguments.Port);
            Assert.AreEqual("b", arguments.Account);
            Assert.AreEqual(3, arguments.CharacterIndex);
        }

        [TestMethod]
        public void AShortForm_IsMatchedExactly()
        {
            // -p is the port and -P the password.
            var arguments = Parse("-p", "9000", "-P", "9001");
            Assert.AreEqual(9000, arguments.Port);
            Assert.AreEqual("9001", arguments.Password);

            Assert.AreEqual("-A isn't an argument of this client.", Fail("-A", "bot"));
            Assert.AreEqual("-V isn't an argument of this client.", Fail("-V", "secret"));
        }

        [TestMethod]
        public void AValue_IsTakenAsItComes()
        {
            // A path on Linux starts with a slash, and a password may start with a dash.
            var arguments = Parse("-accounts", "/home/user/accounts.txt", "-password", "-secret", "-prefs", "/etc/prefs.ini");
            Assert.AreEqual("/home/user/accounts.txt", arguments.AccountsFile);
            Assert.AreEqual("-secret", arguments.Password);
            Assert.AreEqual("/etc/prefs.ini", arguments.PreferencesPath);
        }

        [TestMethod]
        public void APort_IsReadAsStrtolReadsIt()
        {
            Assert.AreEqual(9000, Parse("-port", "9000").Port);
            Assert.AreEqual(0x2328, Parse("-port", "0x2328").Port);
            Assert.AreEqual(8, Parse("-port", "010").Port);
            Assert.AreEqual(0, Parse("-outport", "0").LocalPort);

            Assert.AreEqual("-port: '0' isn't a port from 1 to 65535.", Fail("-port", "0"));
            Assert.AreEqual("-port: '65536' isn't a port from 1 to 65535.", Fail("-port", "65536"));
            Assert.AreEqual("-p: 'abc' isn't a port from 1 to 65535.", Fail("-p", "abc"));
            Assert.AreEqual("-outport: '-1' isn't a port from 0 to 65535.", Fail("-outport", "-1"));
        }

        [TestMethod]
        public void TheHost_MayCarryThePort()
        {
            // As servers are usually given to acclient.
            var together = Parse("-h", "127.0.0.1:9000");
            Assert.AreEqual("127.0.0.1", together.Host);
            Assert.AreEqual(9000, together.Port);

            // retail: the host's port comes before the port argument's, wherever each is on the line, and is read the same way.
            Assert.AreEqual(9000, Parse("-p", "9050", "-h", "play.example:9000").Port);
            Assert.AreEqual(9000, Parse("-h", "play.example:0x2328", "-p", "9050").Port);
            Assert.AreEqual("play.example", Parse("-h", "play.example:9000").Host);

            // Without one, the port argument's, or none.
            Assert.AreEqual(9050, Parse("-h", "play.example", "-p", "9050").Port);
            Assert.IsNull(Parse("-h", "play.example").Port);

            // An IPv6 address has colons of its own, and takes a port in brackets.
            var six = Parse("-h", "::1", "-p", "9050");
            Assert.AreEqual("::1", six.Host);
            Assert.AreEqual(9050, six.Port);

            var bracketed = Parse("-h", "[fe80::1]:9000");
            Assert.AreEqual("fe80::1", bracketed.Host);
            Assert.AreEqual(9000, bracketed.Port);
            Assert.AreEqual("::1", Parse("-h", "[::1]").Host);
            Assert.IsNull(Parse("-h", "[::1]").Port);

            Assert.AreEqual("-host: '' isn't a port from 1 to 65535.", Fail("-h", "play.example:"));
            Assert.AreEqual("-host: 'abc' isn't a port from 1 to 65535.", Fail("-h", "play.example:abc"));
            Assert.AreEqual("-host: '70000' isn't a port from 1 to 65535.", Fail("-h", "play.example:70000"));
            Assert.AreEqual("-host: '0' isn't a port from 1 to 65535.", Fail("-h", "[::1]:0"));
        }

        [TestMethod]
        public void TheAccount_MayCarryItsPassword()
        {
            // As GDLE's launchers pass it.
            var both = Parse("-account", "bot:secret");
            Assert.AreEqual("bot", both.Account);
            Assert.AreEqual("secret", both.Password);

            var given = Parse("-account", "bot:secret", "-password", "other");
            Assert.AreEqual("bot", given.Account);
            Assert.AreEqual("other", given.Password);
        }

        [TestMethod]
        public void TheClientsOwnArguments_AreRead()
        {
            var arguments = Parse("-accounts", "a.txt", "-clients", "25", "-launch-delay", "7.5", "-log-level", "Debug", "-i", "0", "-script", "bot.lua", "-rodat");

            Assert.AreEqual("a.txt", arguments.AccountsFile);
            Assert.AreEqual(25, arguments.Clients);
            Assert.AreEqual(TimeSpan.FromSeconds(7.5), arguments.LaunchDelay);
            Assert.AreEqual(LogLevel.Debug, arguments.LogLevel);
            Assert.AreEqual(0, arguments.CharacterIndex);
            Assert.AreEqual("bot.lua", arguments.Script);

            // What isn't given has its default.
            var defaults = Parse("-host", "a");
            Assert.AreEqual(TimeSpan.FromSeconds(2), defaults.LaunchDelay);
            Assert.IsNull(defaults.LogLevel);
            Assert.IsNull(defaults.Port);
            Assert.IsNull(defaults.LocalPort);
            Assert.IsNull(defaults.Clients);
        }

        [TestMethod]
        public void Rodat_TakesAValueOrNone()
        {
            // acclient's argument, which changes nothing here: with a value, with another argument after it, and at the end.
            Assert.AreEqual("a", Parse("-rodat", "1", "-host", "a").Host);
            Assert.AreEqual("a", Parse("-rodat", "-host", "a").Host);
            Assert.AreEqual("a", Parse("-host", "a", "-rodat").Host);

            // A switch takes nothing after it, so what follows is the next argument, or a stray word.
            Assert.IsTrue(Parse("-login-only", "-host", "a").LoginOnly);
            Assert.IsTrue(Parse("-host", "a", "--LOGIN-ONLY").LoginOnly);
            Assert.IsFalse(Parse("-host", "a").LoginOnly);
        }

        [TestMethod]
        public void WhatCantBeRead_SaysWhy()
        {
            Assert.AreEqual("'play.example' isn't an argument. Arguments start with - or /.", Fail("play.example"));
            Assert.AreEqual("-host needs a value.", Fail("-host"));
            Assert.AreEqual("-frobnicate isn't an argument of this client.", Fail("-frobnicate", "1"));

            // acclient's arguments that have other names here, and those that were left out.
            Assert.AreEqual("-user isn't an argument of this client. Its name here is -character.", Fail("-user", "Bob"));
            Assert.AreEqual("-vgpassword isn't an argument of this client. Its name here is -password.", Fail("-vgpassword", "secret"));
            Assert.AreEqual("-debug isn't an argument of this client.", Fail("-debug", "1"));

            Assert.AreEqual("A character is named both by -character and by -character-index. Give one.", Fail("-c", "Bob", "-i", "0"));
            Assert.AreEqual("-clients needs -accounts: every session needs an account of its own.", Fail("-clients", "3"));
            Assert.AreEqual("-clients: '0' isn't a number of sessions, 1 or more.", Fail("-accounts", "a.txt", "-clients", "0"));
            Assert.AreEqual("-i: 'first' isn't a place in the character list, counted from 0.", Fail("-i", "first"));
            Assert.AreEqual("-launch-delay: 'soon' isn't a number of seconds.", Fail("-launch-delay", "soon"));
            Assert.AreEqual("-log-level: 'loud' isn't a level. The levels are trace, debug, information, warning, error, critical and none.", Fail("-log-level", "loud"));
        }

        [TestMethod]
        public void AClientForOneCharacter_DoesntKnowTheArgumentsForMany()
        {
            Assert.IsTrue(ClientArguments.TryParse(new[] { "-host", "a", "-script", "bot.lua", "-dats", "/games/ac" }, false, out var arguments, out _));
            Assert.AreEqual("bot.lua", arguments.Script);
            Assert.AreEqual("/games/ac", arguments.DatsFolder);

            foreach (var argument in new[] { "-accounts", "-clients", "-launch-delay" })
            {
                Assert.IsFalse(ClientArguments.TryParse(new[] { argument, "1" }, false, out _, out var error));
                Assert.AreEqual($"{argument} isn't an argument of this client.", error);
            }
        }

        private static ClientArguments Parse(params string[] args)
        {
            Assert.IsTrue(ClientArguments.TryParse(args, true, out var arguments, out var error), error);
            return arguments;
        }

        private static string Fail(params string[] args)
        {
            Assert.IsFalse(ClientArguments.TryParse(args, true, out var arguments, out var error));
            Assert.IsNull(arguments);
            return error;
        }
    }
}
