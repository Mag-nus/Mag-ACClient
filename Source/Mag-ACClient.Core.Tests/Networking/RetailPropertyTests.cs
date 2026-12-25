using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests.Networking
{
    /// <summary>
    /// Runs every property update in retail captures through its reader.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailPropertyTests
    {
        private sealed class Totals
        {
            public int Updates;
            public int Stale;

            /// <summary>
            /// How many of each kind, split into private and public, updates and removals.
            /// </summary>
            public readonly SortedDictionary<string, int> ByKind = new SortedDictionary<string, int>();

            /// <summary>
            /// Which vitals the two vital updates name.
            /// </summary>
            public readonly SortedDictionary<string, int> VitalKeys = new SortedDictionary<string, int>();

            /// <summary>
            /// The last sequence applied to each property of each object, as the retail client keeps it.
            /// </summary>
            public readonly Dictionary<(uint ObjectId, int Group, uint Property), byte> Sequences = new Dictionary<(uint, int, uint), byte>();

            public void Add(Totals other)
            {
                Updates += other.Updates;
                Stale += other.Stale;

                foreach (var pair in other.ByKind)
                    ByKind[pair.Key] = ByKind.GetValueOrDefault(pair.Key) + pair.Value;

                foreach (var pair in other.VitalKeys)
                    VitalKeys[pair.Key] = VitalKeys.GetValueOrDefault(pair.Key) + pair.Value;
            }

            public void Print()
            {
                Console.WriteLine($"  {Updates} property updates, {Stale} of them older than one already applied");
                Console.WriteLine($"  by kind: {string.Join(", ", ByKind.Select(pair => $"{pair.Key} {pair.Value}"))}");
                Console.WriteLine($"  vitals named: {string.Join(", ", VitalKeys.Select(pair => $"{pair.Key} x{pair.Value}"))}");
            }
        }

        [TestMethod]
        [DataRow("02-01-2017/Asherons-Call-1/pkt_2017-1-29_1485716588_log.pcap")]
        [DataRow("02-01-2017/Asherons-Call-5/pkt_2017-1-31_1485861182_log.pcap")]
        [DataRow("02-01-2017/baron-of-colier-random-last-day/pkt_2017-1-30_1485816047_log.pcap")]
        public void EveryPropertyUpdate_Parses(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            foreach (var message in CaptureMessages.Read(path))
                Check(totals, message);

            Console.WriteLine(capture);
            totals.Print();

            Assert.IsTrue(totals.Updates > 0);
        }

        /// <summary>
        /// A wider run, for when the reader changes: every capture under a folder of the capture collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void PropertyUpdates_AcrossAFolderOfCaptures_Parse()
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

            Console.WriteLine($"{files.Count} captures");
            total.Print();

            Assert.AreEqual(0, failures.Count, string.Join(Environment.NewLine, failures.Take(20)));
        }

        private static void Check(Totals totals, CapturedMessage message)
        {
            if (message.Data.Length < 8)
                return;

            // The retail client keeps the sequences with the object, so they go when it does, and all of them go with the world session.
            if (!message.FromServer)
            {
                if (message.Opcode == (uint)GameMessageOpcode.CharacterEnterWorld)
                    totals.Sequences.Clear();

                return;
            }

            if (message.Opcode == (uint)GameMessageOpcode.ObjectCreate || message.Opcode == (uint)GameMessageOpcode.ObjectDelete)
            {
                var gone = BitConverter.ToUInt32(message.Data, 4);
                foreach (var key in totals.Sequences.Keys.Where(key => key.ObjectId == gone).ToList())
                    totals.Sequences.Remove(key);

                return;
            }

            if (!PropertyUpdate.IsPropertyUpdate(message.Opcode))
                return;

            var where = $"packet {message.Packet}, opcode 0x{message.Opcode:X4}";

            Assert.IsTrue(PropertyUpdate.TryRead(message.ToInbound(), out var update, out var unread), $"{where}: {Convert.ToHexString(message.Data)}");
            Assert.AreEqual(0, unread, $"{where}: {Convert.ToHexString(message.Data)}");

            totals.Updates++;

            var name = $"{(update.IsPrivate ? "private" : "public")} {(update.IsRemoval ? "remove " : "")}{update.Kind}";
            totals.ByKind[name] = totals.ByKind.GetValueOrDefault(name) + 1;

            if (update.Kind == PropertyUpdateKind.Vital || update.Kind == PropertyUpdateKind.VitalLevel)
            {
                var key = $"{update.Kind} {update.Property}";
                totals.VitalKeys[key] = totals.VitalKeys.GetValueOrDefault(key) + 1;
            }

            // The kinds that change parts of one thing share its sequence.
            var group = update.Kind switch
            {
                PropertyUpdateKind.SkillLevel or PropertyUpdateKind.SkillAdvancementClass => (int)PropertyUpdateKind.Skill,
                PropertyUpdateKind.AttributeLevel => (int)PropertyUpdateKind.Attribute,
                PropertyUpdateKind.VitalLevel => (int)PropertyUpdateKind.Vital,
                _ => (int)update.Kind,
            };

            var slot = (update.ObjectId, group, update.Property);
            if (totals.Sequences.TryGetValue(slot, out var last) && PropertyUpdate.IsStale(last, update.Sequence))
                totals.Stale++;
            else
                totals.Sequences[slot] = update.Sequence;
        }
    }
}
