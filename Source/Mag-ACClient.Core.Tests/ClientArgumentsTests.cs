using System;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// The clients' command line.
    /// </summary>
    [TestClass]
    public class ClientArgumentsTests
    {
        private static readonly ClientKind[] everyClient = { ClientKind.Headless, ClientKind.Terminal, ClientKind.Graphical };

        // The long names that aren't acclient's.
        private static readonly string[] ownNames =
        {
            "password", "character", "character-index", "script", "dats", "log-level", "accounts", "clients", "launch-delay", "help", "version",
        };

        [TestMethod]
        public void LongAndShortForms_ReadTheSame()
        {
            var longForms = Parse("--host", "play.example", "--port", "9050", "--account", "bot", "--password", "secret", "--character", "Bob the Tester");
            var shortForms = Parse("-h", "play.example", "-p", "9050", "-a", "bot", "-P", "secret", "-c", "Bob the Tester");

            // acclient's own short form for a password, as a launcher written for it passes one.
            var retailForms = Parse("-h", "play.example", "-p", "9050", "-a", "bot", "-v", "secret", "-c", "Bob the Tester");

            foreach (var arguments in new[] { longForms, shortForms, retailForms })
            {
                Assert.AreEqual("play.example", arguments.Host);
                Assert.AreEqual(9050, arguments.Port);
                Assert.AreEqual("bot", arguments.Account);
                Assert.AreEqual("secret", arguments.Password);
                Assert.AreEqual("Bob the Tester", arguments.Character);
                Assert.IsNull(arguments.CharacterIndex);
            }
        }

        [TestMethod]
        public void ALongName_TakesTwoDashes_InAnyCase()
        {
            var arguments = Parse("--HOST", "a", "--Port", "1", "--account", "b", "--Character-Index", "3");

            Assert.AreEqual("a", arguments.Host);
            Assert.AreEqual(1, arguments.Port);
            Assert.AreEqual("b", arguments.Account);
            Assert.AreEqual(3, arguments.CharacterIndex);
        }

        [TestMethod]
        public void ALongNameOfAcclients_TakesOneDashToo()
        {
            // As a launcher written for acclient passes them.
            var arguments = Parse("-host", "a", "-PORT", "1", "-account", "b", "-rodat", "off");
            Assert.AreEqual("a", arguments.Host);
            Assert.AreEqual(1, arguments.Port);
            Assert.AreEqual("b", arguments.Account);

            // The graphical client has two more of them.
            var graphical = Parse(ClientKind.Graphical, "-outport", "5000", "-prefs", "/etc/prefs.ini");
            Assert.AreEqual(5000, graphical.LocalPort);
            Assert.AreEqual("/etc/prefs.ini", graphical.PreferencesPath);

            // The clients' own names don't, and the message says how to write one.
            foreach (var name in ownNames)
                Assert.AreEqual($"-{name} isn't an argument of this client. Write --{name}.", Fail($"-{name}", "1"));

            Assert.AreEqual("-Script isn't an argument of this client. Write --script.", Fail(ClientKind.Terminal, "-Script", "bot.lua"));
        }

        [TestMethod]
        public void ASlash_IsNoPrefix()
        {
            // acclient takes one, and these clients don't.
            foreach (var written in new[] { "/host", "/h", "//account" })
                Assert.AreEqual($"'{written}' isn't an argument. An argument starts with --, or with - for a short form.", Fail(written, "a"));
        }

        [TestMethod]
        public void AShortForm_TakesOneDash_AndIsMatchedExactly()
        {
            // -p is the port and -P the password.
            var arguments = Parse("-p", "9000", "-P", "9001");
            Assert.AreEqual(9000, arguments.Port);
            Assert.AreEqual("9001", arguments.Password);

            Assert.AreEqual("-A isn't an argument of this client.", Fail("-A", "bot"));
            Assert.AreEqual("-V isn't an argument of this client.", Fail("-V", "secret"));
            Assert.AreEqual("--a isn't an argument of this client.", Fail("--a", "bot"));
            Assert.AreEqual("-- isn't an argument of this client.", Fail("--"));
        }

        [TestMethod]
        public void AValue_IsTakenAsItComes()
        {
            // A path on Linux starts with a slash, and a password may start with a dash.
            var arguments = Parse("--accounts", "/home/user/accounts.txt", "--password", "-secret");
            Assert.AreEqual("/home/user/accounts.txt", arguments.AccountsFile);
            Assert.AreEqual("-secret", arguments.Password);
        }

        [TestMethod]
        public void APort_IsReadAsStrtolReadsIt()
        {
            Assert.AreEqual(9000, Parse("--port", "9000").Port);
            Assert.AreEqual(0x2328, Parse("--port", "0x2328").Port);
            Assert.AreEqual(8, Parse("--port", "010").Port);
            Assert.AreEqual(0, Parse(ClientKind.Graphical, "--outport", "0").LocalPort);

            Assert.AreEqual("--port: '0' isn't a port from 1 to 65535.", Fail("--port", "0"));
            Assert.AreEqual("-port: '65536' isn't a port from 1 to 65535.", Fail("-port", "65536"));
            Assert.AreEqual("-p: 'abc' isn't a port from 1 to 65535.", Fail("-p", "abc"));
            Assert.AreEqual("--outport: '-1' isn't a port from 0 to 65535.", Fail(ClientKind.Graphical, "--outport", "-1"));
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

            Assert.AreEqual("--host: '' isn't a port from 1 to 65535.", Fail("-h", "play.example:"));
            Assert.AreEqual("--host: 'abc' isn't a port from 1 to 65535.", Fail("-h", "play.example:abc"));
            Assert.AreEqual("--host: '70000' isn't a port from 1 to 65535.", Fail("-h", "play.example:70000"));
            Assert.AreEqual("--host: '0' isn't a port from 1 to 65535.", Fail("-h", "[::1]:0"));
        }

        [TestMethod]
        public void TheAccount_MayCarryItsPassword()
        {
            // As GDLE's launchers pass it.
            var both = Parse("-account", "bot:secret");
            Assert.AreEqual("bot", both.Account);
            Assert.AreEqual("secret", both.Password);

            var given = Parse("--account", "bot:secret", "--password", "other");
            Assert.AreEqual("bot", given.Account);
            Assert.AreEqual("other", given.Password);
        }

        [TestMethod]
        public void TheClientsOwnArguments_AreRead()
        {
            var arguments = Parse("--accounts", "a.txt", "--clients", "25", "--launch-delay", "7.5", "--log-level", "Debug", "-i", "0", "--script", "bot.lua", "--dats", "/games/ac");

            Assert.AreEqual("a.txt", arguments.AccountsFile);
            Assert.AreEqual(25, arguments.Clients);
            Assert.AreEqual(TimeSpan.FromSeconds(7.5), arguments.LaunchDelay);
            Assert.AreEqual(LogLevel.Debug, arguments.LogLevel);
            Assert.AreEqual(0, arguments.CharacterIndex);
            Assert.AreEqual("bot.lua", arguments.Script);
            Assert.AreEqual("/games/ac", arguments.DatsFolder);

            // What isn't given has its default.
            var defaults = Parse("--host", "a");
            Assert.AreEqual(TimeSpan.FromSeconds(2), defaults.LaunchDelay);
            Assert.IsNull(defaults.LogLevel);
            Assert.IsNull(defaults.Port);
            Assert.IsNull(defaults.LocalPort);
            Assert.IsNull(defaults.Clients);
            Assert.IsFalse(defaults.Help);
            Assert.IsFalse(defaults.Version);
        }

        [TestMethod]
        public void Rodat_TakesAValueOrNone()
        {
            // acclient's argument, which changes nothing here: with a value, with another argument after it, and at the end.
            Assert.AreEqual("a", Parse("-rodat", "1", "-host", "a").Host);
            Assert.AreEqual("a", Parse("-rodat", "-host", "a").Host);
            Assert.AreEqual("a", Parse("--rodat", "--host", "a").Host);
            Assert.AreEqual("a", Parse("-host", "a", "-rodat").Host);

            // A switch takes nothing after it, so what follows is the next argument, or a stray word.
            Assert.AreEqual("a", Parse("--help", "--host", "a").Host);
            Assert.AreEqual("'now' isn't an argument. An argument starts with --, or with - for a short form.", Fail("--help", "now"));
        }

        [TestMethod]
        public void HelpAndVersion_AreAskedFor_WithoutTheRest()
        {
            foreach (var client in everyClient)
            {
                Assert.IsTrue(Parse(client, "--help").Help);
                Assert.IsFalse(Parse(client, "--help").Version);
                Assert.IsTrue(Parse(client, "--version").Version);
                Assert.IsTrue(Parse(client, "--HELP", "--host", "a").Help);
            }

            // What the rest of the line would be refused for isn't looked at: someone asking for help hasn't got it right yet.
            Assert.IsTrue(Parse("--clients", "3", "--help").Help);
            Assert.IsTrue(Parse("-c", "Bob", "-i", "0", "--version").Version);

            // An argument that can't be read is refused all the same.
            Assert.AreEqual("--frobnicate isn't an argument of this client.", Fail("--help", "--frobnicate"));

            // Neither has a short form: -h is the host, and -v the password.
            Assert.AreEqual("-h needs a value.", Fail("-h"));
            Assert.AreEqual("-v needs a value.", Fail("-v"));
        }

        [TestMethod]
        public void WhatCantBeRead_SaysWhy()
        {
            Assert.AreEqual("'play.example' isn't an argument. An argument starts with --, or with - for a short form.", Fail("play.example"));
            Assert.AreEqual("--host needs a value.", Fail("--host"));
            Assert.AreEqual("--frobnicate isn't an argument of this client.", Fail("--frobnicate", "1"));
            Assert.AreEqual("-frobnicate isn't an argument of this client.", Fail("-frobnicate", "1"));

            // acclient's arguments that have other names here, and those that were left out.
            Assert.AreEqual("-user isn't an argument of this client. Its name here is --character.", Fail("-user", "Bob"));
            Assert.AreEqual("--vgpassword isn't an argument of this client. Its name here is --password.", Fail("--vgpassword", "secret"));
            Assert.AreEqual("-debug isn't an argument of this client.", Fail("-debug", "1"));
            Assert.AreEqual("-user isn't an argument of this client.", Fail(ClientKind.Graphical, "-user", "Bob"));

            Assert.AreEqual("A character is named both by --character and by --character-index. Give one.", Fail("-c", "Bob", "-i", "0"));
            Assert.AreEqual("--clients needs --accounts: every session needs an account of its own.", Fail("--clients", "3"));
            Assert.AreEqual("--clients: '0' isn't a number of sessions, 1 or more.", Fail("--accounts", "a.txt", "--clients", "0"));
            Assert.AreEqual("-i: 'first' isn't a place in the character list, counted from 0.", Fail("-i", "first"));
            Assert.AreEqual("--launch-delay: 'soon' isn't a number of seconds.", Fail("--launch-delay", "soon"));
            Assert.AreEqual("--log-level: 'loud' isn't a level. The levels are trace, debug, information, warning, error, critical and none.", Fail("--log-level", "loud"));
        }

        [TestMethod]
        public void EachClient_HasTheArgumentsItCarriesOut()
        {
            // Only the headless client runs many sessions.
            foreach (var client in new[] { ClientKind.Terminal, ClientKind.Graphical })
            {
                Assert.AreEqual("/games/ac", Parse(client, "--host", "a", "--dats", "/games/ac", "--log-level", "debug").DatsFolder);

                foreach (var argument in new[] { "--accounts", "--clients", "--launch-delay" })
                    Assert.AreEqual($"{argument} isn't an argument of this client.", Fail(client, argument, "1"));
            }

            // The graphical client picks its character on a screen of its own, and runs no script.
            var terminal = Parse(ClientKind.Terminal, "--character", "Bob", "--script", "bot.lua");
            Assert.AreEqual("Bob", terminal.Character);
            Assert.AreEqual("bot.lua", terminal.Script);
            Assert.AreEqual(2, Parse(ClientKind.Terminal, "-i", "2").CharacterIndex);

            foreach (var argument in new[] { "--character", "-c", "--character-index", "-i", "--script" })
                Assert.AreEqual($"{argument} isn't an argument of this client.", Fail(ClientKind.Graphical, argument, "1"));

            // Only the graphical client picks its local port and reads acclient's preferences file.
            var graphical = Parse(ClientKind.Graphical, "--outport", "5000", "--prefs", "/etc/prefs.ini");
            Assert.AreEqual(5000, graphical.LocalPort);
            Assert.AreEqual("/etc/prefs.ini", graphical.PreferencesPath);
            Assert.AreEqual(5001, Parse(ClientKind.Graphical, "-q", "5001").LocalPort);

            foreach (var client in new[] { ClientKind.Headless, ClientKind.Terminal })
            {
                foreach (var argument in new[] { "--outport", "-outport", "-q", "--prefs", "-prefs" })
                    Assert.AreEqual($"{argument} isn't an argument of this client.", Fail(client, argument, "1"));
            }
        }

        private static ClientArguments Parse(params string[] args)
        {
            return Parse(ClientKind.Headless, args);
        }

        private static ClientArguments Parse(ClientKind client, params string[] args)
        {
            Assert.IsTrue(ClientArguments.TryParse(args, client, out var arguments, out var error), error);
            Assert.IsNull(error);
            return arguments;
        }

        private static string Fail(params string[] args)
        {
            return Fail(ClientKind.Headless, args);
        }

        private static string Fail(ClientKind client, params string[] args)
        {
            Assert.IsFalse(ClientArguments.TryParse(args, client, out var arguments, out var error));
            Assert.IsNull(arguments);
            return error;
        }
    }
}
