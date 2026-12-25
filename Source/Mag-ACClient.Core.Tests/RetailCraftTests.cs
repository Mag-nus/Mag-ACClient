using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Checks against retail captures what <see cref="CraftAttempt"/> makes of a craft: the chance in the server's question, whether it knows what
    /// came of it, and whether that agrees with what became of the things.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailCraftTests
    {
        private sealed class Totals
        {
            public int Captures;
            public int Asked;
            public int Declined;
            public int Made;
            public int Spoiled;
            public int Refused;
            public int Uncertain;
            public double Slowest;
            public double Latest;

            public readonly List<string> Failures = new List<string>();

            public void Print()
            {
                Console.WriteLine($"  {Captures} captures: {Asked} crafts with a question, {Declined} of them declined; {Made} came off, {Spoiled} failed, {Refused} were refused");
                Console.WriteLine($"  {Uncertain} of those that came off had less than 100 percent");
                Console.WriteLine($"  answered at most {Slowest:F2} s after the yes, and known at most {Latest:F2} s after that");
                Console.WriteLine($"  {Failures.Count} failures");

                foreach (var failure in Failures.Take(20))
                    Console.WriteLine("  failure: " + failure);
            }
        }

        /// <summary>
        /// A use of one thing on another, until the next.
        /// </summary>
        private sealed class Use
        {
            public string Where;
            public uint ToolId;
            public uint TargetId;
            public CraftAttempt Attempt;
            public double Accepted = double.NaN;
            public double Answered = double.NaN;
            public double Known = double.NaN;
            public bool? PlayerAccepted;

            // From the player's yes until a second after the answer.
            public bool IsTargetGone;
            public bool IsTargetChanged;
            public bool IsSomethingMade;
        }

        [TestMethod]
        [DataRow("02-02-2017/Callaway-1-28-2017-LotsofQuestsVR/pkt_2017-1-28_1485610775_log.pcap", DisplayName = "Tinkers that come off and that fail")]
        public void WhatCameOfACraft_IsToldRight(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            Run(path, totals);

            Console.WriteLine(capture);
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
            Assert.IsTrue(totals.Made > 0 && totals.Spoiled > 0);
        }

        /// <summary>
        /// A wider run, for when that changes: every capture under a folder of the collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void WhatCameOfCrafts_AcrossAFolderOfCaptures_IsToldRight()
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

            Console.WriteLine(folder);
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
        }

        private static void Run(string path, Totals totals)
        {
            totals.Captures++;

            var objects = new ObjectTable(ObjectTracking.All);
            Use current = null;

            foreach (var message in CaptureMessages.Read(path))
            {
                var data = message.Data;

                if (!message.FromServer)
                {
                    if (message.Opcode == (uint)GameMessageOpcode.CharacterEnterWorld && data.Length >= 8)
                    {
                        Finish(current, totals);
                        current = null;
                        objects.Reset(BitConverter.ToUInt32(data, 4));
                    }

                    if (message.Opcode != (uint)GameMessageOpcode.GameAction || data.Length < 20)
                        continue;

                    var action = (GameActionType)BitConverter.ToUInt32(data, 8);

                    if (action == GameActionType.UseWithTarget)
                    {
                        // A key pressed twice: the answers are to the first.
                        if (current != null && double.IsNaN(current.Answered) && message.Time - (double.IsNaN(current.Accepted) ? message.Time - 1 : current.Accepted) < 5)
                            continue;

                        Finish(current, totals);
                        current = new Use
                        {
                            Where = $"{Path.GetFileName(path)}, packet {message.Packet}",
                            ToolId = BitConverter.ToUInt32(data, 12),
                            TargetId = BitConverter.ToUInt32(data, 16),
                            Attempt = new CraftAttempt(objects.Player?.Name ?? "", 0),
                        };
                    }
                    else if (action == GameActionType.ConfirmationResponse && current != null && data.Length >= 24
                        && (ConfirmationType)BitConverter.ToUInt32(data, 12) == ConfirmationType.CraftInteraction)
                    {
                        current.PlayerAccepted = BitConverter.ToUInt32(data, 20) != 0;
                        current.Accepted = message.Time;
                    }

                    continue;
                }

                ArrivedMessage arrived = message.ToInbound();
                objects.Process(arrived, message.Time);

                if (current == null)
                    continue;

                // The client takes no more of it once it has waited for the things to change.
                if (double.IsNaN(current.Known) || message.Time - current.Known < 0.2)
                    current.Attempt.Process(arrived);

                if (double.IsNaN(current.Answered) && arrived.TryReadEvent(out GameEventUseDone done))
                {
                    current.Answered = message.Time;
                    current.Attempt.Answer(done.Error);
                }

                if (double.IsNaN(current.Known) && current.Attempt.IsOver)
                    current.Known = message.Time;

                if (double.IsNaN(current.Accepted) || message.Time - current.Answered > 1 || data.Length < 8)
                    continue;

                var id = BitConverter.ToUInt32(data, 4);

                switch ((GameMessageOpcode)message.Opcode)
                {
                    case GameMessageOpcode.InventoryRemoveObject:
                    case GameMessageOpcode.ObjectDelete:
                        current.IsTargetGone |= id == current.TargetId;
                        break;

                    case GameMessageOpcode.UpdateObject:
                        current.IsTargetChanged |= id == current.TargetId;
                        break;

                    case GameMessageOpcode.ObjectCreate:
                        current.IsSomethingMade |= objects.TryGet(id, out var made) && made.ContainerId != 0;
                        break;
                }
            }

            Finish(current, totals);
        }

        private static void Finish(Use use, Totals totals)
        {
            // Most uses of one thing on another aren't crafts.
            if (use == null || use.Attempt.Chance == null && use.Attempt.IsAccepted == null)
                return;

            totals.Asked++;

            if (use.Attempt.Chance == null)
                totals.Failures.Add($"{use.Where}: the question gives no chance");

            // The capture ends before the player does anything.
            if (use.PlayerAccepted == null || double.IsNaN(use.Answered))
                return;

            var result = use.Attempt.GetResult();

            if (use.PlayerAccepted == false)
            {
                totals.Declined++;

                if (result.Answer.Error != WeenieError.YouChickenOut)
                    totals.Failures.Add($"{use.Where}: declined, and the server says {result}");

                return;
            }

            if (!use.Attempt.IsOver)
            {
                totals.Failures.Add($"{use.Where}: nothing is known of it");
                return;
            }

            totals.Slowest = Math.Max(totals.Slowest, use.Answered - use.Accepted);
            totals.Latest = Math.Max(totals.Latest, use.Known - use.Answered);

            if (result.Answer.Error != WeenieError.None)
            {
                totals.Refused++;

                if (use.IsTargetGone || use.IsTargetChanged || use.IsSomethingMade)
                    totals.Failures.Add($"{use.Where}: refused with {result.Answer.Error}, and something came of it");
            }
            else if (result.Succeeded)
            {
                totals.Made++;
                totals.Uncertain += result.Chance < 100 ? 1 : 0;

                if (!use.IsTargetChanged && !use.IsSomethingMade)
                    totals.Failures.Add($"{use.Where}: '{result.Text}' is taken for a craft that came off, and nothing was made or changed");
            }
            else
            {
                totals.Spoiled++;

                if (use.IsTargetChanged)
                    totals.Failures.Add($"{use.Where}: '{result.Text}' is taken for a craft that failed, and it changed the target");
            }
        }
    }
}
