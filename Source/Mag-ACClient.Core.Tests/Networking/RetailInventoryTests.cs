using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests.Networking
{
    /// <summary>
    /// Runs every inventory message in retail captures through its reader.
    /// What the client then does with them is checked where the object table is, in the Core tests.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailInventoryTests
    {
        private sealed class Totals
        {
            public int PutInContainers;
            public int Wielded;
            public int PutInWorld;
            public int Removed;
            public int Pickups;
            public int StackSizes;

            public int Sum => PutInContainers + Wielded + PutInWorld + Removed + Pickups + StackSizes;

            public void Add(Totals other)
            {
                PutInContainers += other.PutInContainers;
                Wielded += other.Wielded;
                PutInWorld += other.PutInWorld;
                Removed += other.Removed;
                Pickups += other.Pickups;
                StackSizes += other.StackSizes;
            }

            public override string ToString()
            {
                return $"{PutInContainers} items put in containers, {Wielded} wielded, {PutInWorld} put in the world, {Removed} removed, {Pickups} pickups, " +
                    $"{StackSizes} stack sizes";
            }
        }

        [TestMethod]
        [DataRow("02-01-2017/Asherons-Call-1/pkt_2017-1-29_1485716588_log.pcap")]
        [DataRow("02-01-2017/Asherons-Call-5/pkt_2017-1-31_1485861182_log.pcap")]
        [DataRow("02-01-2017/baron-of-colier-random-last-day/pkt_2017-1-30_1485816047_log.pcap")]
        public void EveryInventoryMessage_Parses(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            foreach (var message in CaptureMessages.Read(path))
                Check(totals, message);

            Console.WriteLine($"{capture}: {totals}");
            Assert.IsTrue(totals.Sum > 0);
        }

        /// <summary>
        /// A wider run, for when a reader changes: every capture under a folder of the capture collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void InventoryMessages_AcrossAFolderOfCaptures_Parse()
        {
            var folder = Environment.GetEnvironmentVariable("ACE_CAPTURE_SWEEP");
            if (string.IsNullOrEmpty(folder))
                Assert.Inconclusive("ACE_CAPTURE_SWEEP isn't set.");

            var path = CaptureMessages.Find(folder);
            if (path == null)
                Assert.Inconclusive($"Folder not found: {folder}");

            var limit = int.TryParse(Environment.GetEnvironmentVariable("ACE_CAPTURE_SWEEP_LIMIT"), out var parsed) ? parsed : int.MaxValue;
            var files = System.IO.Directory.EnumerateFiles(path, "*.pcap", System.IO.SearchOption.AllDirectories).OrderBy(file => file, StringComparer.Ordinal).Take(limit).ToList();

            var total = new Totals();
            var failures = new List<string>();

            foreach (var file in files)
            {
                var totals = new Totals();

                try
                {
                    foreach (var message in CaptureMessages.Read(file))
                        Check(totals, message);
                }
                catch (System.IO.InvalidDataException)
                {
                    // A capture that isn't a whole session, which the transport tests account for.
                }
                catch (AssertFailedException exception)
                {
                    failures.Add($"{System.IO.Path.GetFileName(file)}: {exception.Message}");
                }

                total.Add(totals);
            }

            Console.WriteLine($"{files.Count} captures: {total}");
            Assert.AreEqual(0, failures.Count, string.Join(Environment.NewLine, failures.Take(20)));
        }

        private static void Check(Totals totals, CapturedMessage message)
        {
            var data = message.Data;
            if (!message.FromServer || data.Length < 8)
                return;

            var where = $"packet {message.Packet}: {Convert.ToHexString(data.AsSpan(0, Math.Min(data.Length, 40)))}";

            switch ((GameMessageOpcode)message.Opcode)
            {
                case GameMessageOpcode.GameEvent:
                    switch (message.ToInbound().EventType())
                    {
                        case GameEventType.InventoryPutObjInContainer:
                            Assert.IsTrue(WholeMessage.TryReadEvent<GameEventInventoryPutObjInContainer>(data, out _), where);
                            break;

                        case GameEventType.WieldObject:
                            Assert.IsTrue(WholeMessage.TryReadEvent<GameEventWieldObject>(data, out _), where);
                            break;

                        case GameEventType.InventoryPutObjectIn3D:
                            Assert.IsTrue(WholeMessage.TryReadEvent<GameEventInventoryPutObjectIn3D>(data, out _), where);
                            break;

                        default:
                            return;
                    }

                    Assert.IsTrue(ItemMove.TryRead(message.ToInbound(), out var move), where);
                    Assert.AreEqual(GameMessageGroup.UIQueue, message.Queue, where);

                    if (move.IsWielded)
                        totals.Wielded++;
                    else if (move.ContainerId != 0)
                        totals.PutInContainers++;
                    else
                        totals.PutInWorld++;

                    break;

                case GameMessageOpcode.InventoryRemoveObject:
                    Assert.IsTrue(WholeMessage.TryRead<GameMessageInventoryRemoveObject>(data, out _), where);
                    totals.Removed++;
                    break;

                case GameMessageOpcode.PickupEvent:
                    Assert.IsTrue(WholeMessage.TryRead<GameMessagePickupEvent>(data, out _), where);
                    Assert.AreEqual(GameMessageGroup.SmartboxQueue, message.Queue, where);
                    totals.Pickups++;
                    break;

                case GameMessageOpcode.SetStackSize:
                    Assert.IsTrue(WholeMessage.TryRead<GameMessageSetStackSize>(data, out _), where);
                    totals.StackSizes++;
                    break;

            }
        }
    }
}
