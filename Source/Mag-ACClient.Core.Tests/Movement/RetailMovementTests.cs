using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests.Movement
{
    /// <summary>
    /// Checks how the character moves against retail clients in captures: ours is given the same keys at the same times, and has to be where they were.
    /// The captures and the dat files aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive
    /// without them.
    /// </summary>
    [TestClass]
    public class RetailMovementTests
    {
        [TestMethod]
        [DataRow("02-01-2017/Asherons-Call-1/pkt_2017-1-29_1485716588_log.pcap")]
        [DataRow("02-01-2017/Asherons-Call-5/pkt_2017-1-31_1485861182_log.pcap")]
        [DataRow("02-01-2017/baron-of-colier-random-last-day/pkt_2017-1-30_1485816047_log.pcap")]
        public void TheCharacter_IsWhereTheRetailClientHadIt(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var replay = new MovementReplay(DatFiles.Physics);
            replay.Play(path);

            Console.WriteLine(capture);
            Print(new[] { replay });

            Assert.AreEqual(0, replay.Log.Entries.Count, string.Join(Environment.NewLine, replay.Log.Entries));
            Assert.IsTrue(replay.Arrivals > 0);
            Assert.AreEqual(replay.Arrivals, replay.ArrivalsRebuilt, "movement states on arriving");
            Assert.AreEqual(replay.Jumps, replay.JumpsAsFast, "jumps");

            var moving = replay.Reports.Where(report => report.IsMoving).Select(report => report.Distance).Order().ToList();
            Assert.IsTrue(moving[moving.Count / 2] < 0.35f, "Half the steps are within a frame or so of the retail client's.");
        }

        /// <summary>
        /// A wider run: every capture under a folder of the capture collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void TheCharacter_IsWhereTheRetailClientHadIt_InAFolderOfCaptures()
        {
            var folder = Environment.GetEnvironmentVariable("ACE_CAPTURE_SWEEP");
            if (string.IsNullOrEmpty(folder))
                Assert.Inconclusive("ACE_CAPTURE_SWEEP isn't set.");

            var path = CaptureMessages.Find(folder);
            if (path == null)
                Assert.Inconclusive($"Folder not found: {folder}");

            var limit = int.TryParse(Environment.GetEnvironmentVariable("ACE_CAPTURE_SWEEP_LIMIT"), out var parsed) ? parsed : int.MaxValue;
            var files = Directory.EnumerateFiles(path, "*.pcap", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Take(limit).ToList();

            var replays = new List<MovementReplay>();
            var problems = new List<string>();

            foreach (var file in files)
            {
                // Said first, because a stack overflow in the physics would end the run without another word.
                Console.Error.WriteLine(file);

                var replay = new MovementReplay(DatFiles.Physics);

                try
                {
                    replay.Play(file);
                }
                catch (InvalidDataException)
                {
                    // A capture that isn't a whole session, which the transport tests account for.
                }

                replays.Add(replay);
                problems.AddRange(replay.Log.Entries.Select(entry => $"{Path.GetFileName(file)}: {entry}"));

                foreach (var report in replay.Reports.Where(report => report.IsMoving && report.Distance > 5).Take(3))
                    Console.WriteLine($"  {Path.GetFileName(file)} at {report.Time:F2}: {report}");
            }

            Console.WriteLine($"{files.Count} captures");
            Print(replays);

            Assert.AreEqual(0, problems.Count, string.Join(Environment.NewLine, problems.Take(20)));
        }

        private static void Print(IReadOnlyCollection<MovementReplay> replays)
        {
            var reports = replays.SelectMany(replay => replay.Reports).ToList();

            Console.WriteLine($"  movement states on arriving: {replays.Sum(replay => replay.ArrivalsRebuilt)} of {replays.Sum(replay => replay.Arrivals)} rebuilt byte for byte, " +
                $"{replays.Sum(replay => replay.ArrivalsRounded)} but for the rounding of a coordinate, {replays.Sum(replay => replay.ArrivalsWithOtherKeys)} with other keys held");
            Console.WriteLine($"  jumps: {replays.Sum(replay => replay.JumpsAsFast)} of {replays.Sum(replay => replay.Jumps)} as fast as the retail client's");
            Print("standing", reports.Where(report => !report.IsMoving && !report.IsInTheAir));
            Print("moving", reports.Where(report => report.IsMoving && !report.IsInTheAir));
            Print("in the air", reports.Where(report => report.IsInTheAir));
        }

        private static void Print(string what, IEnumerable<MovementReport> reports)
        {
            var off = reports.Select(report => report.Distance).Order().ToList();

            if (off.Count > 0)
                Console.WriteLine($"  {what}: {off.Count} places, off by {off[off.Count / 2]:F3} m at the median, {off[off.Count * 9 / 10]:F3} m in 9 of 10, {off[off.Count * 99 / 100]:F3} m in 99 of 100");
        }
    }
}
