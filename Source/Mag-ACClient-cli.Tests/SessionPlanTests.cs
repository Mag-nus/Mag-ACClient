using System;
using System.Collections.Generic;
using System.Net;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client;
using Mag_ACClient.Core;

namespace Mag_ACClient.Cli.Tests
{
    /// <summary>
    /// What a run is to do, from the command line, acclient's preferences and the accounts file.
    /// </summary>
    [TestClass]
    public class SessionPlanTests
    {
        private static readonly string[] accounts =
        {
            "# load test accounts",
            "",
            "load0001,pw1",
            "load0002 , pw2 , Bob the Tester",
            "load0003,pw3,2,",
        };

        [TestMethod]
        public void OneSession_ComesFromTheCommandLine()
        {
            var plan = Plan(null, "-host", "play.example", "-account", "bot", "-password", "secret", "-character", "Bob");

            Assert.AreEqual("play.example", plan.Host);
            Assert.AreEqual(9000, plan.Port);
            Assert.AreEqual(1, plan.Sessions.Count);
            Assert.AreEqual("bot", plan.Sessions[0].Account);
            Assert.AreEqual("secret", plan.Sessions[0].Password);
            Assert.AreEqual("Bob", plan.Sessions[0].Character);
            Assert.AreEqual(0, plan.Sessions[0].LocalPort);
            Assert.AreEqual(TimeSpan.FromSeconds(2), plan.LaunchDelay);
            Assert.AreEqual(0, plan.Warnings.Count);

            var options = plan.CreateOptions(plan.Sessions[0]);
            Assert.AreEqual("play.example", options.Session.Connection.Host);
            Assert.AreEqual(9000, options.Session.Connection.Port);
            Assert.AreEqual("bot", options.Session.Connection.Account);
            Assert.AreEqual("secret", options.Session.Connection.Password);
            Assert.IsNull(options.Session.Connection.LocalAddress);

            // An idle session keeps track of nothing but its own character.
            Assert.IsNull(plan.Sessions[0].Script);
            Assert.AreEqual(ObjectTracking.OwnCharacter, options.ObjectTracking);
        }

        [TestMethod]
        public void SessionsThatOnlyLogIn_NeedNoCharacter_AndRunNoScript()
        {
            var plan = Plan(new[] { "one,pw", "two,pw,Bob" }, "-h", "a", "-accounts", "a.txt", "-login-only", "-launch-delay", "0.1");
            Assert.IsTrue(plan.Sessions.TrueForAll(session => session.LoginOnly));
            Assert.AreEqual(TimeSpan.FromSeconds(0.1), plan.LaunchDelay);

            Assert.AreEqual("-login-only: the account 'bot' has a script, and a script runs only in the world.",
                Fail(null, "-h", "a", "-a", "bot:pw", "-login-only", "-script", "bot.lua"));
            Assert.AreEqual("-login-only: the account 'one' has a script, and a script runs only in the world.",
                Fail(new[] { "one,pw,0,walk.lua" }, "-h", "a", "-accounts", "a.txt", "-login-only"));
        }

        [TestMethod]
        public void ASessionsScript_ComesFromTheCommandLineOrItsLine()
        {
            // One with a script may ask about anything around it.
            var one = Plan(null, "-h", "a", "-a", "bot:pw", "-i", "0", "-script", "bot.lua");
            Assert.AreEqual("bot.lua", one.Sessions[0].Script);
            Assert.AreEqual(ObjectTracking.All, one.CreateOptions(one.Sessions[0]).ObjectTracking);

            // A line's own script comes before the command line's.
            var many = Plan(new[] { "one,pw,0,walk.lua", "two,pw,0", "three,pw,0," }, "-h", "a", "-accounts", "a.txt", "-script", "idle.lua");
            Assert.AreEqual("walk.lua", many.Sessions[0].Script);
            Assert.AreEqual("idle.lua", many.Sessions[1].Script);
            Assert.AreEqual("idle.lua", many.Sessions[2].Script);

            var some = Plan(new[] { "one,pw,0,walk.lua", "two,pw,0" }, "-h", "a", "-accounts", "a.txt");
            Assert.IsNull(some.Sessions[1].Script);
            Assert.AreEqual(ObjectTracking.OwnCharacter, some.CreateOptions(some.Sessions[1]).ObjectTracking);
        }

        [TestMethod]
        public void ManySessions_ComeFromTheAccountsFile()
        {
            // A line's own character comes before the command line's, and a number is a place in the list.
            var plan = Plan(accounts, "-h", "play.example", "-p", "9050", "-accounts", "a.txt", "-character-index", "0", "-launch-delay", "8");

            Assert.AreEqual(9050, plan.Port);
            Assert.AreEqual(TimeSpan.FromSeconds(8), plan.LaunchDelay);
            Assert.AreEqual(3, plan.Sessions.Count);

            Assert.AreEqual("load0001", plan.Sessions[0].Account);
            Assert.AreEqual("pw1", plan.Sessions[0].Password);
            Assert.AreEqual(0, plan.Sessions[0].CharacterIndex);
            Assert.IsNull(plan.Sessions[0].Character);

            Assert.AreEqual("load0002", plan.Sessions[1].Account);
            Assert.AreEqual("pw2", plan.Sessions[1].Password);
            Assert.AreEqual("Bob the Tester", plan.Sessions[1].Character);
            Assert.IsNull(plan.Sessions[1].CharacterIndex);

            Assert.AreEqual(2, plan.Sessions[2].CharacterIndex);

            // The first so many of them.
            var two = Plan(accounts, "-h", "a", "-accounts", "a.txt", "-i", "0", "-clients", "2");
            Assert.AreEqual(2, two.Sessions.Count);
            Assert.AreEqual("load0002", two.Sessions[1].Account);
        }

        [TestMethod]
        public void LocalPorts_CountUpFromTheFirst()
        {
            var fromCommandLine = Plan(accounts, UserPreferences.Parse(new[] { "[Net]", "UserSpecifiedPort=6000" }), "-h", "a", "-accounts", "a.txt", "-i", "0", "-outport", "5000");
            CollectionAssert.AreEqual(new[] { 5000, 5001, 5002 }, fromCommandLine.Sessions.ConvertAll(session => session.LocalPort));

            // retail: the preference is used when the command line gives no port.
            var fromPreferences = Plan(accounts, UserPreferences.Parse(new[] { "[Net]", "UserSpecifiedPort=6000" }), "-h", "a", "-accounts", "a.txt", "-i", "0");
            CollectionAssert.AreEqual(new[] { 6000, 6001, 6002 }, fromPreferences.Sessions.ConvertAll(session => session.LocalPort));

            Assert.AreEqual("3 local ports from 65534 up don't fit under 65535.", Fail(accounts, "-h", "a", "-accounts", "a.txt", "-i", "0", "-outport", "65534"));
        }

        [TestMethod]
        public void ThePreferencesFile_PicksTheLocalAddress()
        {
            var addresses = new[] { IPAddress.Loopback, IPAddress.Parse("10.1.7.4") };

            Assert.IsTrue(ClientArguments.TryParse(new[] { "-h", "a", "-a", "bot", "-P", "pw", "-i", "0" }, true, out var arguments, out _));

            Assert.IsTrue(SessionPlan.TryCreate(arguments, UserPreferences.Parse(new[] { "[Net]", "BindInterface=10.1.0.0/16" }), null, addresses, out var plan, out _));
            Assert.AreEqual(IPAddress.Parse("10.1.7.4"), plan.LocalAddress);
            Assert.AreEqual(IPAddress.Parse("10.1.7.4"), plan.CreateOptions(plan.Sessions[0]).Session.Connection.LocalAddress);
            Assert.AreEqual(0, plan.Warnings.Count);

            // A network this machine isn't on, and the preference these clients don't carry out.
            Assert.IsTrue(SessionPlan.TryCreate(arguments, UserPreferences.Parse(new[] { "[Net]", "BindInterface=172.16.0.0/12", "ComputeUniquePort=True" }), null, addresses, out plan, out _));
            Assert.IsNull(plan.LocalAddress);
            Assert.AreEqual(2, plan.Warnings.Count);
            StringAssert.Contains(plan.Warnings[0], "Net.ComputeUniquePort");
            StringAssert.Contains(plan.Warnings[1], "172.16.0.0/12");
        }

        [TestMethod]
        public void WhatCantBeRun_SaysWhy()
        {
            Assert.AreEqual("Name the server with -host.", Fail(null, "-a", "bot", "-P", "pw", "-i", "0"));
            Assert.AreEqual("Give an account with -account and its password with -password, or a file of accounts with -accounts.", Fail(null, "-h", "a", "-i", "0"));
            Assert.AreEqual("Give an account with -account and its password with -password, or a file of accounts with -accounts.", Fail(null, "-h", "a", "-a", "bot", "-i", "0"));
            Assert.AreEqual("The account 'bot' has no character to enter the world as. Give one with -character or -character-index.", Fail(null, "-h", "a", "-a", "bot:pw"));

            Assert.AreEqual("Give -account or -accounts, not both.", Fail(accounts, "-h", "a", "-a", "bot", "-accounts", "a.txt"));
            Assert.AreEqual("-clients 4: the accounts file has only 3 accounts.", Fail(accounts, "-h", "a", "-accounts", "a.txt", "-i", "0", "-clients", "4"));
            Assert.AreEqual("The account 'load0001' has no character to enter the world as. Give one with -character or -character-index.", Fail(accounts, "-h", "a", "-accounts", "a.txt"));
        }

        [TestMethod]
        public void AnAccountsFileThatCantBeUsed_SaysWhy()
        {
            Assert.AreEqual("The accounts file has no accounts in it.", Fail(new[] { "# nothing", "  " }, "-h", "a", "-accounts", "a.txt"));
            Assert.AreEqual("Line 2 of the accounts file isn't account,password,character,script. The last two can be left out.",
                Fail(new[] { "one,pw", "two" }, "-h", "a", "-accounts", "a.txt", "-i", "0"));
            Assert.AreEqual("Line 1 of the accounts file isn't account,password,character,script. The last two can be left out.",
                Fail(new[] { "one,pw,0,,extra" }, "-h", "a", "-accounts", "a.txt"));
            Assert.AreEqual("Line 1 of the accounts file isn't account,password,character,script. The last two can be left out.",
                Fail(new[] { "one,,0" }, "-h", "a", "-accounts", "a.txt"));
            Assert.AreEqual("Line 3 of the accounts file has the account 'ONE', which line 1 has too. Every session needs an account of its own.",
                Fail(new[] { "one,pw", "two,pw", "ONE,pw" }, "-h", "a", "-accounts", "a.txt", "-i", "0"));
        }

        private static SessionPlan Plan(IEnumerable<string> accountLines, params string[] args)
        {
            return Plan(accountLines, UserPreferences.Empty, args);
        }

        private static SessionPlan Plan(IEnumerable<string> accountLines, UserPreferences preferences, params string[] args)
        {
            Assert.IsTrue(ClientArguments.TryParse(args, true, out var arguments, out var error), error);
            Assert.IsTrue(SessionPlan.TryCreate(arguments, preferences, accountLines, Array.Empty<IPAddress>(), out var plan, out error), error);
            return plan;
        }

        private static string Fail(IEnumerable<string> accountLines, params string[] args)
        {
            Assert.IsTrue(ClientArguments.TryParse(args, true, out var arguments, out var error), error);
            Assert.IsFalse(SessionPlan.TryCreate(arguments, UserPreferences.Empty, accountLines, Array.Empty<IPAddress>(), out var plan, out error));
            Assert.IsNull(plan);
            return error;
        }
    }
}
