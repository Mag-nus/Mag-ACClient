using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Asks the client about every point raised and every skill trained in retail captures: whether it would send it, and with what message.
    /// The captures and the dat files aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive
    /// without them.
    /// </summary>
    [TestClass]
    public class RetailAdvancementTests
    {
        private sealed class Totals
        {
            public int Captures;
            public int Attributes;
            public int Vitals;
            public int Skills;
            public int Tens;
            public int Trainings;

            /// <summary>
            /// Raises of a vital by ten points with only the experience for one.
            /// </summary>
            public int TooDear;

            /// <summary>
            /// How often the server's word for what a stat is now was what the client works out.
            /// </summary>
            public int Values;

            /// <summary>
            /// The most seconds from a request to the change it asked for.
            /// </summary>
            public double LongestAnswer;

            /// <summary>
            /// Requests after which the server sent the stat again as it was.
            /// </summary>
            public int Refused;

            /// <summary>
            /// Requests after which nothing was said of the stat, for 10 seconds or until the next one.
            /// </summary>
            public readonly List<string> Unanswered = new List<string>();

            public readonly List<string> Failures = new List<string>();

            public void Print()
            {
                Console.WriteLine($"  {Captures} captures: {Attributes} raises of attributes, {Vitals} of vitals and {Skills} of skills, {Tens} of them by ten");
                Console.WriteLine($"  {TooDear} raises of a vital by ten without the experience, {Trainings} skills trained, {Values} values as the server gave them");
                Console.WriteLine($"  {Refused} refused, {Unanswered.Count} unanswered, and the longest answer took {LongestAnswer:0.00} s");
                Console.WriteLine($"  {Failures.Count} failures");

                foreach (var request in Unanswered.Take(10))
                    Console.WriteLine("  unanswered: " + request);

                foreach (var failure in Failures.Take(20))
                    Console.WriteLine("  failure: " + failure);
            }
        }

        private static readonly Regex raisedText = new Regex(@"^Your base (.+?)(?: skill)? is now (\d+)");

        private static void Run(string path, Totals totals)
        {
            totals.Captures++;

            var portal = DatFiles.Physics.Data.PortalDat;
            var character = new CharacterState(TimeProvider.System);
            var advancement = new Advancement(null, character, portal.XpTable, portal.SkillTable);
            var hasEntered = false;

            // What the player asked for last, until the server does it.
            Func<bool> hasChanged = null;
            var askedFor = default(Stat);
            string asked = null;
            var askedAt = 0.0;

            foreach (var message in CaptureMessages.Read(path))
            {
                var data = message.Data;

                if (message.FromServer)
                {
                    ArrivedMessage arrived = message.ToInbound();
                    character.Process(arrived);

                    if (hasChanged != null && hasChanged())
                    {
                        totals.LongestAnswer = Math.Max(totals.LongestAnswer, message.Time - askedAt);
                        hasChanged = null;
                    }
                    else if (hasChanged != null && PropertyUpdate.TryRead(arrived, out var update) && IsAbout(update, askedFor))
                    {
                        totals.Refused++;
                        hasChanged = null;
                    }
                    else if (hasChanged != null && message.Time - askedAt > 10)
                    {
                        totals.Unanswered.Add(asked);
                        hasChanged = null;
                    }

                    if (hasEntered && arrived.TryRead(out GameMessageServerMessage said) && raisedText.Match(said.Text) is { Success: true } raised)
                        CheckValue(advancement, raised, $"{Path.GetFileName(path)}, packet {message.Packet}", totals);

                    continue;
                }

                if (message.Opcode == (uint)GameMessageOpcode.CharacterEnterWorld && data.Length >= 8)
                {
                    character.Reset(BitConverter.ToUInt32(data, 4));
                    hasEntered = true;
                    continue;
                }

                // A capture begun in the middle lacks the character's description.
                if (message.Opcode != (uint)GameMessageOpcode.GameAction || data.Length < 16 || !hasEntered)
                    continue;

                var where = $"{Path.GetFileName(path)}, packet {message.Packet}";
                var type = (GameActionType)BitConverter.ToUInt32(data, 8);
                var key = BitConverter.ToUInt32(data, 12);
                Stat stat;

                switch (type)
                {
                    case GameActionType.RaiseAttribute:
                        stat = new Stat((PropertyAttribute)key);
                        break;

                    case GameActionType.RaiseVital:
                        stat = new Stat((PropertyAttribute2nd)key);
                        break;

                    case GameActionType.RaiseSkill:
                    case GameActionType.TrainSkill:
                        stat = new Stat((Skill)key);
                        break;

                    default:
                        continue;
                }

                if (hasChanged != null)
                    totals.Unanswered.Add(asked);

                if (type == GameActionType.TrainSkill)
                {
                    CheckTraining(advancement, stat.Skill, data, where, totals);
                    hasChanged = () => character.GetSkill(stat.Skill)?.Advancement >= SkillAdvancementClass.Trained;
                }
                else
                {
                    CheckRaise(advancement, stat, data, where, totals);
                    var before = advancement.GetCost(stat);
                    hasChanged = () => advancement.GetCost(stat) != before;
                }

                askedFor = stat;
                asked = $"{where}: {type} {stat}";
                askedAt = message.Time;
            }
        }

        private static bool IsAbout(PropertyUpdate update, Stat stat)
        {
            return update.Kind == PropertyUpdateKind.Attribute && update.Property == (uint)stat.Attribute
                || update.Kind == PropertyUpdateKind.Vital && update.Property == (uint)stat.Vital
                || update.Kind == PropertyUpdateKind.Skill && update.Property == (uint)stat.Skill;
        }

        /// <summary>
        /// Compares what the server says a stat is, once it is raised, with what the client works out.
        /// </summary>
        private static void CheckValue(Advancement advancement, Match raised, string where, Totals totals)
        {
            var name = raised.Groups[1].Value.Replace(" ", string.Empty);
            var told = int.Parse(raised.Groups[2].Value, CultureInfo.InvariantCulture);

            // The client works a vital out only with its enchantments: see MaximumVitalsTests.
            if (!Stat.TryParse(name, out var stat))
                return;

            if (advancement.GetValue(stat)?.Base == told)
                totals.Values++;
            else
                totals.Failures.Add($"{where}: the server says that {stat} is {told}, and the client {advancement.GetValue(stat)?.Base}");
        }

        private static void CheckRaise(Advancement advancement, Stat stat, byte[] data, string where, Totals totals)
        {
            var spent = BitConverter.ToUInt32(data, 16);
            var one = advancement.GetCost(stat);

            // With fewer than ten points left, retail's button for ten raises by those.
            var many = 10;
            while (many > 1 && advancement.GetCost(stat, many) == null)
                many--;

            var ten = advancement.GetCost(stat, many);
            var problem = advancement.WhyNotRaised(stat, spent == ten ? many : 1);

            // retail: gmAttributeUI::DisplaySelectionFooter_Vital lights the button for ten when there is enough for one, and the server refuses.
            if (problem != null && spent == ten && stat.Vital != PropertyAttribute2nd.Undef && one <= advancement.UnspentExperience)
            {
                totals.TooDear++;
                return;
            }

            if (spent != one && spent != ten)
            {
                totals.Failures.Add($"{where}: retail spent {spent} on {stat}, and the client would spend {one} for one point or {ten} for ten");
                return;
            }

            if (problem != null)
            {
                totals.Failures.Add($"{where}: the client wouldn't raise {stat}: {problem}");
                return;
            }

            if (stat.Attribute != PropertyAttribute.Undef)
            {
                Compare(data, new GameActionRaiseAttribute(stat.Attribute, spent), where, totals);
                totals.Attributes++;
            }
            else if (stat.Vital != PropertyAttribute2nd.Undef)
            {
                Compare(data, new GameActionRaiseVital(stat.Vital, spent), where, totals);
                totals.Vitals++;
            }
            else
            {
                Compare(data, new GameActionRaiseSkill(stat.Skill, spent), where, totals);
                totals.Skills++;
            }

            if (spent == ten)
                totals.Tens++;
        }

        private static void CheckTraining(Advancement advancement, Skill skill, byte[] data, string where, Totals totals)
        {
            var problem = advancement.WhyNotTrained(skill);

            if (problem != null)
            {
                totals.Failures.Add($"{where}: the client wouldn't train {skill}: {problem}");
                return;
            }

            Compare(data, new GameActionTrainSkill(skill, advancement.GetTrainingCost(skill).GetValueOrDefault()), where, totals);
            totals.Trainings++;
        }

        private static void Compare<T>(byte[] data, in T action, string where, Totals totals) where T : IGameAction<T>
        {
            var written = RecordingSender.WriteAction(BitConverter.ToUInt32(data, 4), action);

            if (!written.AsSpan().SequenceEqual(data))
                totals.Failures.Add($"{where}: retail sent {Convert.ToHexString(data)} and the client would send {Convert.ToHexString(written)}");
        }

        /// <summary>
        /// A wider run, for when the character's state or the rules for raising and training change: every capture under a folder of the collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void WhatThePlayerRaised_AcrossAFolderOfCaptures_IsWhatTheClientWouldAskFor()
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

            Console.WriteLine($"{files.Count} files");
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
        }

        [TestMethod]
        [DataRow("02-03-2017/Tiderius-playthrough-early-level-pcap-2017-01/pkt_2017-1-3_1483504905_log.pcap", DisplayName = "A new character")]
        public void WhatThePlayerRaised_IsWhatTheClientWouldAskFor(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            Run(path, totals);

            Console.WriteLine(capture);
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
            Assert.IsTrue(totals.Attributes + totals.Skills > 0 && totals.Values > 0);
        }
    }
}
