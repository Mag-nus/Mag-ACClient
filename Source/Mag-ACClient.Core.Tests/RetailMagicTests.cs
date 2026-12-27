using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader.Entity;
using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Holds what the client makes of a cast against retail captures: whether it knows what the spell did when the answer comes, and whether as many
    /// spells fizzled as it would have expected.
    /// Only casts with nothing else on the way count. Players press the key again and again, and then nothing says which cast an answer is about.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailMagicTests
    {
        private sealed class Totals
        {
            public int Captures;

            /// <summary>
            /// Casts that came off, by the kind of spell, and what the client knew of each when it was answered.
            /// </summary>
            public readonly SortedDictionary<string, Dictionary<CastOutcome, int>> Outcomes = new SortedDictionary<string, Dictionary<CastOutcome, int>>(StringComparer.Ordinal);

            // Of the spells that might have fizzled: how many there were, how many did, and how many should have.
            public int Doubtful;
            public int Fizzled;
            public double Expected;
            public double Variance;

            /// <summary>
            /// Spells that fizzled though the client would have given them no chance to.
            /// </summary>
            public int Surprises;

            public int Count(Func<string, bool> kind, Func<CastOutcome, bool> outcome)
            {
                return Outcomes.Where(one => kind(one.Key)).Sum(one => one.Value.Where(count => outcome(count.Key)).Sum(count => count.Value));
            }

            public void Print()
            {
                Console.WriteLine($"  {Captures} captures");

                foreach (var (kind, outcomes) in Outcomes)
                    Console.WriteLine($"  {kind}: {string.Join(", ", outcomes.OrderBy(one => one.Key).Select(one => $"{one.Value} {one.Key}"))}");

                Console.WriteLine($"  {Doubtful} casts might have fizzled; {Fizzled} did, of {Expected:F1} expected, with a deviation of {Math.Sqrt(Variance):F1}; {Surprises} surprises");
            }
        }

        [TestMethod]
        [DataRow("02-05-2017/The-Scuba-Squad-02-05-2017-Random-Logs/pkt_2017-1-27_1485528236_log.pcap")]
        public void WhatASpellDid_IsKnownWithTheAnswer(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            Run(path, totals);
            totals.Print();
            Check(totals);
        }

        /// <summary>
        /// A wider run, for when what is read from the server's lines or how a skill is worked out changes: every capture under a folder of the
        /// capture collection. Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number
        /// of files to read.
        /// </summary>
        [TestMethod]
        public void WhatSpellsDid_AcrossAFolderOfCaptures_IsKnownWithTheAnswer()
        {
            var folder = Environment.GetEnvironmentVariable("ACE_CAPTURE_SWEEP");
            if (string.IsNullOrEmpty(folder))
                Assert.Inconclusive("ACE_CAPTURE_SWEEP isn't set.");

            var path = CaptureMessages.Find(folder);
            if (path == null)
                Assert.Inconclusive($"Folder not found: {folder}");

            var limit = int.TryParse(Environment.GetEnvironmentVariable("ACE_CAPTURE_SWEEP_LIMIT"), out var parsed) ? parsed : int.MaxValue;
            var files = Directory.EnumerateFiles(path, "*.pcap", SearchOption.AllDirectories).OrderBy(file => file, StringComparer.Ordinal).Take(limit).ToList();

            var totals = new Totals();

            foreach (var file in files)
            {
                try
                {
                    Run(file, totals);
                }
                catch (InvalidDataException)
                {
                    // A capture that isn't a whole session, which the transport tests account for.
                }
            }

            totals.Print();
            Check(totals);
        }

        private static void Check(Totals totals)
        {
            // Of these the server says what they did, and it does so before it answers.
            static bool IsTold(string kind) => kind == nameof(SpellType.Enchantment) || kind == nameof(SpellType.Boost) || kind == nameof(SpellType.Transfer);

            var known = totals.Count(IsTold, outcome => outcome != CastOutcome.Unknown);
            var unknown = totals.Count(IsTold, outcome => outcome == CastOutcome.Unknown);

            Assert.IsTrue(known > 0 && known >= 20 * unknown, $"The client knew of {known} what they did, and not of {unknown}.");
            Assert.AreEqual(0, totals.Surprises);

            // One character in the captures did better than its skill: 1 of its 119 spells fizzled, where 12 should have. That alone is 3 deviations.
            Assert.IsTrue(Math.Abs(totals.Fizzled - totals.Expected) <= 4 * Math.Sqrt(totals.Variance) + 1, "Too many or too few spells fizzled.");
        }

        private static void Run(string path, Totals totals)
        {
            totals.Captures++;

            var objects = new ObjectTable(ObjectTracking.All);
            var character = new CharacterState();
            var spells = DatFiles.Physics.Spells;
            var rules = new SpellRules(spells, DatFiles.Physics.Skills, objects, character);
            var effects = new SpellEffects(spells, TimeProvider.System);

            // What the server has yet to answer, and the cast that is alone among them.
            var unanswered = 0;
            SpellEffects.Cast cast = null;
            SpellBase spell = null;
            var chance = 0.0;
            var error = WeenieError.None;

            foreach (var message in CaptureMessages.Read(path))
            {
                var data = message.Data;

                if (message.FromServer)
                {
                    ArrivedMessage arrived = message.ToInbound();
                    objects.Process(arrived, message.Time);
                    character.Process(arrived);
                    effects.Process(arrived);

                    if (arrived.TryReadEvent(out GameEventWeenieError reported))
                    {
                        error = reported.Error;
                    }
                    else if (arrived.TryReadEvent(out GameEventUseDone _) && unanswered > 0)
                    {
                        unanswered--;

                        if (cast != null)
                            Count(totals, spell, chance, effects.End(cast), error);

                        cast = null;
                    }

                    continue;
                }

                if (message.Opcode == (uint)GameMessageOpcode.CharacterEnterWorld && data.Length >= 8)
                {
                    var playerId = BitConverter.ToUInt32(data, 4);
                    objects.Reset(playerId);
                    character.Reset(playerId);
                    effects.Reset();
                    unanswered = 0;
                    cast = null;
                    continue;
                }

                if (message.Opcode != (uint)GameMessageOpcode.GameAction || data.Length < 16 || character.Description == null)
                    continue;

                var action = (GameActionType)BitConverter.ToUInt32(data, 8);
                if (action != GameActionType.CastTargetedSpell && action != GameActionType.CastUntargetedSpell && action != GameActionType.Use && action != GameActionType.UseWithTarget)
                    continue;

                if (cast != null)
                    effects.End(cast);

                cast = null;

                if (unanswered++ > 0 || action == GameActionType.Use || action == GameActionType.UseWithTarget)
                    continue;

                var targetId = action == GameActionType.CastTargetedSpell ? BitConverter.ToUInt32(data, 12) : 0;
                if (!spells.TryGet(BitConverter.ToUInt32(data, action == GameActionType.CastTargetedSpell ? 16 : 12), out spell))
                    continue;

                cast = effects.Begin(spell, targetId, objects.TryGet(targetId, out var target) ? target.Name : null);
                chance = rules.GetChance(spell);
                error = WeenieError.None;
            }
        }

        private static void Count(Totals totals, SpellBase spell, double chance, CastOutcome outcome, WeenieError error)
        {
            // Anything else went wrong before the spell could fizzle.
            if (error != WeenieError.None && error != WeenieError.YourSpellFizzled)
                return;

            if (chance < 0.999)
            {
                totals.Doubtful++;
                totals.Expected += 1 - chance;
                totals.Variance += chance * (1 - chance);

                if (error == WeenieError.YourSpellFizzled)
                    totals.Fizzled++;
            }
            else if (error == WeenieError.YourSpellFizzled)
            {
                totals.Surprises++;
            }

            if (error == WeenieError.YourSpellFizzled)
                return;

            var kind = spell.MetaSpellType.ToString();
            if (!totals.Outcomes.TryGetValue(kind, out var outcomes))
                totals.Outcomes[kind] = outcomes = new Dictionary<CastOutcome, int>();

            outcomes[outcome] = outcomes.GetValueOrDefault(outcome) + 1;
        }
    }
}
