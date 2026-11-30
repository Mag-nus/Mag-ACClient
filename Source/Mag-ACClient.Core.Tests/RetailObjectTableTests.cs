using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common.GameMessages;
using ACE.Networking.Tests;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Runs every create, delete and position update a retail server sent through an <see cref="ObjectTable"/>.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailObjectTableTests
    {
        /// <summary>
        /// What the table did with one capture's messages.
        /// </summary>
        private sealed class Tally
        {
            public readonly ObjectTable Table = new ObjectTable(ObjectTracking.All);

            public int Creates;
            public int MovesApplied;
            public int MovesOutOfDate;
            public int MovesForUnknown;
            public int DeletesApplied;
            public int DeletesIgnored;
            public int DeletesForUnknown;
            public int DeletedOnArrival;
            public int MostObjects;

            /// <summary>
            /// When a delete last arrived that removed nothing: for an object the table didn't have, or another creation of one it had.
            /// </summary>
            public readonly Dictionary<uint, double> EarlyDeletes = new Dictionary<uint, double>();

            public void Add(Tally other)
            {
                Creates += other.Creates;
                MovesApplied += other.MovesApplied;
                MovesOutOfDate += other.MovesOutOfDate;
                MovesForUnknown += other.MovesForUnknown;
                DeletesApplied += other.DeletesApplied;
                DeletesIgnored += other.DeletesIgnored;
                DeletesForUnknown += other.DeletesForUnknown;
                DeletedOnArrival += other.DeletedOnArrival;
                MostObjects = Math.Max(MostObjects, other.MostObjects);
            }

            public override string ToString()
            {
                return $"{Creates} creates, at most {MostObjects} objects at once; position updates {MovesApplied} applied, {MovesOutOfDate} out of date, " +
                    $"{MovesForUnknown} for objects not known; deletes {DeletesApplied} applied, {DeletesIgnored} ignored, {DeletesForUnknown} for objects not known; " +
                    $"{DeletedOnArrival} objects deleted as they were created";
            }
        }

        [TestMethod]
        [DataRow("02-01-2017/Asherons-Call-1/pkt_2017-1-29_1485716588_log.pcap")]
        [DataRow("02-01-2017/Asherons-Call-5/pkt_2017-1-31_1485861182_log.pcap")]
        [DataRow("02-01-2017/baron-of-colier-random-last-day/pkt_2017-1-30_1485816047_log.pcap")]
        public void TheTable_FollowsACapture(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var tally = Follow(path);
            Console.WriteLine($"{capture}: {tally}; {tally.Table.Count} objects at the end, {tally.Table.WaitingCount} messages still waiting for their object");

            Assert.IsTrue(tally.Creates > 500);
            Assert.IsTrue(tally.MovesApplied > 50);

            // Nearly every update for an object the table has is newer than the last.
            Assert.IsTrue(tally.MovesApplied > tally.MovesOutOfDate * 10);

            // The capture ends with its character in the world.
            Assert.IsNotNull(tally.Table.Player);
            Assert.IsTrue(tally.Table.Player.Position.IsInWorld);
        }

        /// <summary>
        /// A wider run, for when the table changes: every capture under a folder of the capture collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void TheTable_FollowsAFolderOfCaptures()
        {
            var folder = Environment.GetEnvironmentVariable("ACE_CAPTURE_SWEEP");
            if (string.IsNullOrEmpty(folder))
                Assert.Inconclusive("ACE_CAPTURE_SWEEP isn't set.");

            var path = CaptureMessages.Find(folder);
            if (path == null)
                Assert.Inconclusive($"Folder not found: {folder}");

            var limit = int.TryParse(Environment.GetEnvironmentVariable("ACE_CAPTURE_SWEEP_LIMIT"), out var parsed) ? parsed : int.MaxValue;
            var files = Directory.EnumerateFiles(path, "*.pcap", SearchOption.AllDirectories).OrderBy(file => file, StringComparer.Ordinal).Take(limit).ToList();

            var total = new Tally();
            var failures = new List<string>();

            foreach (var file in files)
            {
                try
                {
                    total.Add(Follow(file));
                }
                catch (AssertFailedException failure)
                {
                    failures.Add($"{file.Substring(path.Length)}: {failure.Message.Replace("\r", "").Replace("\n", " | ")}");
                }
                catch (InvalidDataException)
                {
                    // Not a capture the reader knows.
                }
            }

            Console.WriteLine($"{files.Count} captures: {total}");
            foreach (var failure in failures.Take(40))
                Console.WriteLine(failure);

            Assert.AreEqual(0, failures.Count, "The table did something unexpected with some captures.");
        }

        private static Tally Follow(string path)
        {
            var tally = new Tally();

            foreach (var message in CaptureMessages.Read(path))
            {
                if (message.Data.Length < 8)
                    continue;

                // The client entering the world starts a new world session, as it does in a GameClient.
                if (!message.FromServer)
                {
                    if (message.Opcode == (uint)GameMessageOpcode.CharacterEnterWorld)
                    {
                        tally.Table.Reset(BitConverter.ToUInt32(message.Data, 4));
                        tally.EarlyDeletes.Clear();
                    }

                    continue;
                }

                Track(tally, message);
            }

            return tally;
        }

        /// <summary>
        /// Gives the table a server message, and counts what it did with it.
        /// </summary>
        private static void Track(Tally tally, CapturedMessage message)
        {
            var opcode = (GameMessageOpcode)message.Opcode;
            if (opcode != GameMessageOpcode.PlayerCreate && opcode != GameMessageOpcode.ObjectCreate && opcode != GameMessageOpcode.ObjectDelete &&
                opcode != GameMessageOpcode.UpdatePosition)
                return;

            var where = $"packet {message.Packet} at {message.Time:F3}";
            var objectId = BitConverter.ToUInt32(message.Data, 4);
            var known = tally.Table.TryGet(objectId, out var before);

            tally.Table.Process(new InboundMessage(message.Queue, message.Data), message.Time);

            var still = tally.Table.TryGet(objectId, out var after);
            tally.MostObjects = Math.Max(tally.MostObjects, tally.Table.Count);

            if (opcode == GameMessageOpcode.UpdatePosition)
            {
                if (!known)
                    tally.MovesForUnknown++;
                else if (ReferenceEquals(before, after))
                    tally.MovesOutOfDate++;
                else
                {
                    Assert.IsTrue(PositionUpdate.TryParse(message.Data, out var update), where);
                    Assert.AreEqual(update.Position, after.Position, $"{where}: the table has another position than the update gave.");
                    tally.MovesApplied++;
                }
            }
            else if (opcode == GameMessageOpcode.ObjectDelete)
            {
                // A delete that removed nothing may be waiting for a creation that hasn't arrived.
                if (!known || still)
                    tally.EarlyDeletes[objectId] = message.Time;

                if (!known)
                    tally.DeletesForUnknown++;
                else if (still)
                    tally.DeletesIgnored++;
                else
                    tally.DeletesApplied++;
            }
            else if (opcode == GameMessageOpcode.ObjectCreate)
            {
                tally.Creates++;
                if (still)
                    return;

                // Retail servers send the delete of a short-lived object, such as an arrow that hits at once, just ahead of its create.
                // The delete waits for the object and removes it as soon as it is created, as it does in the retail client.
                Assert.IsTrue(tally.EarlyDeletes.TryGetValue(objectId, out var deletedAt) && message.Time - deletedAt <= 25,
                    $"{where}: an object create left no object in the table, and no delete had come for it.");
                tally.DeletedOnArrival++;
            }
        }
    }
}
