using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;

using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Holds what the client takes for the end of a recall against the retail captures: a teleport, or one of the server's errors.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailTravelTests
    {
        // The slowest recall in the captures began its teleport after 18 s.
        private const double Patience = 25;

        private sealed class Totals
        {
            public readonly ConcurrentBag<double> Teleports = new ConcurrentBag<double>();
            public readonly ConcurrentBag<WeenieError> Refusals = new ConcurrentBag<WeenieError>();

            /// <summary>
            /// Recalls with neither. A player who logs off or recalls again leaves one.
            /// </summary>
            public readonly ConcurrentBag<string> Unanswered = new ConcurrentBag<string>();

            /// <summary>
            /// Recalls that the client takes to be refused, and that teleported the character all the same.
            /// </summary>
            public readonly ConcurrentBag<string> Failures = new ConcurrentBag<string>();

            public void Print()
            {
                Console.WriteLine($"  {Teleports.Count} recalls began a teleport after {Teleports.DefaultIfEmpty().Min():F1} to {Teleports.DefaultIfEmpty().Max():F1} s");
                Console.WriteLine("  refused: " + string.Join(", ", Refusals.GroupBy(error => error).Select(group => $"{group.Key} {group.Count()}")));
                Console.WriteLine($"  {Unanswered.Count} with neither: " + string.Join("; ", Unanswered.Take(10)));
            }
        }

        [TestMethod]
        [DataRow("02-02-2017/sc-random-stuff/pkt_2017-1-28_1485663896_log.pcap", 3, 1)]
        [DataRow("02-02-2017/Asherons-Call-20170203024646/pkt_2017-1-29_1485737389_log.pcap", 0, 1)]
        public void ARecall_EndsAsTheClientTakesItTo(string capture, int teleports, int refusals)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            Read(path, totals);
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures));
            Assert.AreEqual(teleports, totals.Teleports.Count);
            Assert.AreEqual(refusals, totals.Refusals.Count);
        }

        /// <summary>
        /// A wider run: every capture under a folder of the capture collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void Recalls_AcrossAFolderOfCaptures_EndAsTheClientTakesThemTo()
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

            Parallel.ForEach(files, file =>
            {
                try
                {
                    Read(file, totals);
                }
                catch (InvalidDataException)
                {
                    // A capture that isn't a whole session, which the transport tests account for.
                }
            });

            Console.WriteLine($"{files.Count} files");
            totals.Print();
            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
        }

        private static void Read(string path, Totals totals)
        {
            double? asked = null;
            double? refused = null;
            var isAnotherUnderWay = false;
            var where = string.Empty;

            foreach (var message in CaptureMessages.Read(path))
            {
                var data = message.Data;
                var opcode = (GameMessageOpcode)message.Opcode;

                if (asked is double since && message.Time - since > Patience)
                {
                    totals.Unanswered.Add(where);
                    asked = null;
                }

                if (!message.FromServer && opcode == GameMessageOpcode.GameAction && data.Length >= 12)
                {
                    switch ((GameActionType)BitConverter.ToUInt32(data, 8))
                    {
                        case GameActionType.TeleToLifestone:
                        case GameActionType.TeleToMarketPlace:
                        case GameActionType.TeleToHouse:
                        case GameActionType.TeleToMansion:
                        case GameActionType.TeleToPkArena:
                        case GameActionType.TeleToPklArena:
                        case GameActionType.RecallAllegianceHometown:
                            // One asked for while another is under way is refused, and then the other goes through. The client doesn't do that.
                            isAnotherUnderWay = asked != null;
                            asked = message.Time;
                            refused = null;
                            where = $"{Path.GetFileName(path)}, packet {message.Packet}";
                            break;
                    }
                }
                else if (message.FromServer && opcode == GameMessageOpcode.PlayerTeleport)
                {
                    if (asked is double began)
                        totals.Teleports.Add(message.Time - began);
                    else if (refused is double at && !isAnotherUnderWay && message.Time - at < 2)
                        totals.Failures.Add($"{where}: teleported {message.Time - at:F1} s after the refusal");

                    asked = null;
                    refused = null;
                }
                else if (message.FromServer && opcode == GameMessageOpcode.GameEvent && data.Length >= 20 && asked != null && !isAnotherUnderWay
                    && (GameEventType)BitConverter.ToUInt32(data, 12) == GameEventType.WeenieError)
                {
                    var error = (WeenieError)BitConverter.ToUInt32(data, 16);

                    if (Travel.IsAboutRecall(error))
                    {
                        totals.Refusals.Add(error);
                        asked = null;
                        refused = message.Time;
                    }
                }
            }
        }
    }
}
