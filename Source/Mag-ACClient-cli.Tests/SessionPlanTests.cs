using System;
using System.Collections.Generic;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Core;

namespace Mag_ACClient.Cli.Tests
{
    /// <summary>
    /// What a run is to do, from the command line and the accounts file.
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
            var plan = Plan(null, "--host", "play.example", "--account", "bot", "--password", "secret", "--character", "Bob");

            Assert.AreEqual("play.example", plan.Host);
            Assert.AreEqual(9000, plan.Port);
            Assert.AreEqual(1, plan.Sessions.Count);
            Assert.AreEqual("bot", plan.Sessions[0].Account);
            Assert.AreEqual("secret", plan.Sessions[0].Password);
            Assert.AreEqual("Bob", plan.Sessions[0].Character);
            Assert.AreEqual(TimeSpan.FromSeconds(2), plan.LaunchDelay);

            var options = plan.CreateOptions(plan.Sessions[0]);
            Assert.AreEqual("play.example", options.Session.Connection.Host);
            Assert.AreEqual(9000, options.Session.Connection.Port);
            Assert.AreEqual("bot", options.Session.Connection.Account);
            Assert.AreEqual("secret", options.Session.Connection.Password);

            // The system picks the local port and address.
            Assert.AreEqual(0, options.Session.Connection.LocalPort);
            Assert.IsNull(options.Session.Connection.LocalAddress);

            // An idle session keeps track of nothing but its own character.
            Assert.IsNull(plan.Sessions[0].Script);
            Assert.AreEqual(ObjectTracking.OwnCharacter, options.ObjectTracking);
        }

        [TestMethod]
        public void ASessionsScript_ComesFromTheCommandLineOrItsLine()
        {
            // One with a script may ask about anything around it.
            var one = Plan(null, "-h", "a", "-a", "bot:pw", "-i", "0", "--script", "bot.lua");
            Assert.AreEqual("bot.lua", one.Sessions[0].Script);
            Assert.AreEqual(ObjectTracking.All, one.CreateOptions(one.Sessions[0]).ObjectTracking);

            // A line's own script comes before the command line's.
            var many = Plan(new[] { "one,pw,0,walk.lua", "two,pw,0", "three,pw,0," }, "-h", "a", "--accounts", "a.txt", "--script", "idle.lua");
            Assert.AreEqual("walk.lua", many.Sessions[0].Script);
            Assert.AreEqual("idle.lua", many.Sessions[1].Script);
            Assert.AreEqual("idle.lua", many.Sessions[2].Script);

            var some = Plan(new[] { "one,pw,0,walk.lua", "two,pw,0" }, "-h", "a", "--accounts", "a.txt");
            Assert.IsNull(some.Sessions[1].Script);
            Assert.AreEqual(ObjectTracking.OwnCharacter, some.CreateOptions(some.Sessions[1]).ObjectTracking);
        }

        [TestMethod]
        public void ManySessions_ComeFromTheAccountsFile()
        {
            // A line's own character comes before the command line's, and a number is a place in the list.
            var plan = Plan(accounts, "-h", "play.example", "-p", "9050", "--accounts", "a.txt", "--character-index", "0", "--launch-delay", "8");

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
            var two = Plan(accounts, "-h", "a", "--accounts", "a.txt", "-i", "0", "--clients", "2");
            Assert.AreEqual(2, two.Sessions.Count);
            Assert.AreEqual("load0002", two.Sessions[1].Account);
        }

        /// <summary>
        /// Without a character it is the script's business who enters the world.
        /// </summary>
        [TestMethod]
        public void AScriptWithoutACharacter_BeginsAtTheCharacterList()
        {
            Assert.IsTrue(Plan(null, "-h", "a", "-a", "bot:pw", "--script", "mules.lua").Sessions[0].BeginsAtCharacterList);
            Assert.IsFalse(Plan(null, "-h", "a", "-a", "bot:pw", "--script", "mules.lua", "-i", "0").Sessions[0].BeginsAtCharacterList);
            Assert.IsFalse(Plan(null, "-h", "a", "-a", "bot:pw", "--script", "mules.lua", "-c", "Bob").Sessions[0].BeginsAtCharacterList);
        }

        [TestMethod]
        public void WhatCantBeRun_SaysWhy()
        {
            Assert.AreEqual("Name the server with --host.", Fail(null, "-a", "bot", "-P", "pw", "-i", "0"));
            Assert.AreEqual("Give an account with --account and its password with --password, or a file of accounts with --accounts.", Fail(null, "-h", "a", "-i", "0"));
            Assert.AreEqual("Give an account with --account and its password with --password, or a file of accounts with --accounts.", Fail(null, "-h", "a", "-a", "bot", "-i", "0"));
            Assert.AreEqual("The account 'bot' has no character to enter the world as. Give one with --character or --character-index, or a script to run at the character list with --script.", Fail(null, "-h", "a", "-a", "bot:pw"));

            Assert.AreEqual("Give --account or --accounts, not both.", Fail(accounts, "-h", "a", "-a", "bot", "--accounts", "a.txt"));
            Assert.AreEqual("--clients 4: the accounts file has only 3 accounts.", Fail(accounts, "-h", "a", "--accounts", "a.txt", "-i", "0", "--clients", "4"));
            Assert.AreEqual("The account 'load0001' has no character to enter the world as. Give one with --character or --character-index, or a script to run at the character list with --script.", Fail(accounts, "-h", "a", "--accounts", "a.txt"));
        }

        [TestMethod]
        public void AnAccountsFileThatCantBeUsed_SaysWhy()
        {
            Assert.AreEqual("The accounts file has no accounts in it.", Fail(new[] { "# nothing", "  " }, "-h", "a", "--accounts", "a.txt"));
            Assert.AreEqual("Line 2 of the accounts file isn't account,password,character,script. The last two can be left out.",
                Fail(new[] { "one,pw", "two" }, "-h", "a", "--accounts", "a.txt", "-i", "0"));
            Assert.AreEqual("Line 1 of the accounts file isn't account,password,character,script. The last two can be left out.",
                Fail(new[] { "one,pw,0,,extra" }, "-h", "a", "--accounts", "a.txt"));
            Assert.AreEqual("Line 1 of the accounts file isn't account,password,character,script. The last two can be left out.",
                Fail(new[] { "one,,0" }, "-h", "a", "--accounts", "a.txt"));
            Assert.AreEqual("Line 3 of the accounts file has the account 'ONE', which line 1 has too. Every session needs an account of its own.",
                Fail(new[] { "one,pw", "two,pw", "ONE,pw" }, "-h", "a", "--accounts", "a.txt", "-i", "0"));
        }

        private static SessionPlan Plan(IEnumerable<string> accountLines, params string[] args)
        {
            Assert.IsTrue(ClientArguments.TryParse(args, ClientKind.Headless, out var arguments, out var error), error);
            Assert.IsTrue(SessionPlan.TryCreate(arguments, accountLines, out var plan, out error), error);
            return plan;
        }

        private static string Fail(IEnumerable<string> accountLines, params string[] args)
        {
            Assert.IsTrue(ClientArguments.TryParse(args, ClientKind.Headless, out var arguments, out var error), error);
            Assert.IsFalse(SessionPlan.TryCreate(arguments, accountLines, out var plan, out error));
            Assert.IsNull(plan);
            return error;
        }
    }
}
