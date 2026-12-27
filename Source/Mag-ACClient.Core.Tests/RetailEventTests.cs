using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Common.Messages;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Checks against retail captures what the client tells its listeners of: what is around the character and what it carries, added up from the
    /// changes alone, must be what the object table has, and a hit must have cost the character the health it says.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailEventTests
    {
        private sealed class Totals
        {
            public int Captures;
            public long Messages;
            public int Appeared;
            public int AppearedAgain;
            public int Left;
            public int Carried;
            public int Vitals;
            public int Enchantments;
            public int Levels;
            public int Properties;
            public int Gains;
            public int Moved;
            public int Updated;
            public int HitsDealt;
            public int Avoided;
            public int Blows;
            public int Spells;
            public int HitsThatFit;
            public int Compared;
            public TimeSpan Silent;
            public TimeSpan Told;

            public readonly List<string> Failures = new List<string>();
            public readonly List<string> Misfits = new List<string>();

            public void Print()
            {
                Console.WriteLine($"  {Captures} captures, {Messages:N0} messages from servers");
                Console.WriteLine($"  {Appeared:N0} things appeared, {AppearedAgain:N0} of them while still known, and {Left:N0} left; {Carried:N0} changes to what was carried");
                Console.WriteLine($"  {Vitals:N0} changes of a vital, {Levels} of the level, {Enchantments:N0} enchantments begun or ended");
                Console.WriteLine($"  {Properties:N0} changes of a property, {Gains:N0} gains of experience, ranks, training or spells; things moved {Moved:N0} times and changed {Updated:N0} times");
                Console.WriteLine($"  {HitsDealt:N0} hits of the character's own, and {Avoided:N0} attacks that somebody avoided");
                Console.WriteLine($"  {Blows:N0} blows and {Spells:N0} spells hurt the character; {HitsThatFit:N0} came right after a loss of that much health");
                Console.WriteLine($"  what is around and carried was compared {Compared:N0} times");
                Console.WriteLine($"  the table and the character took {Silent.TotalMilliseconds:N0} ms with nobody listening, {Told.TotalMilliseconds:N0} ms with a listener");
                Console.WriteLine($"  {Failures.Count} failures");

                foreach (var failure in Failures.Take(20))
                    Console.WriteLine("  failure: " + failure);

                foreach (var misfit in Misfits.Take(12))
                    Console.WriteLine("  example of another hit: " + misfit);
            }
        }

        [TestMethod]
        [DataRow("02-02-2017/Callaway-1-28-2017-LotsofQuestsVR/pkt_2017-1-28_1485610775_log.pcap", DisplayName = "A long session with quests")]
        public void WhatTheListenersAreTold_AddsUpToWhatIsKnown(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            Run(path, totals);

            Console.WriteLine(capture);
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
            Assert.IsTrue(totals.Appeared > 0 && totals.Left > 0 && totals.Carried > 0 && totals.Vitals > 0);
        }

        /// <summary>
        /// A wider run, for when that changes: every capture under a folder of the collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void WhatTheListenersAreTold_AcrossAFolderOfCaptures_AddsUpToWhatIsKnown()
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

            var messages = CaptureMessages.Read(path).ToList();
            totals.Messages += messages.Count(message => message.FromServer);

            // Once first without the clock, so that neither of the two that are compared pays for reading the messages in.
            Follow(messages, new ObjectTable(ObjectTracking.All), new CharacterState(), null, null);
            totals.Silent += Follow(messages, new ObjectTable(ObjectTracking.All), new CharacterState(), null, null);

            var objects = new ObjectTable(ObjectTracking.All);
            var character = new CharacterState();
            var around = new HashSet<uint>();
            var carried = new Dictionary<uint, uint>();
            var lastLoss = 0L;
            var name = Path.GetFileName(path);

            objects.Changed += change =>
            {
                var id = change.Object.Id;

                switch (change.Kind)
                {
                    case ObjectChangeKind.Appeared:
                        totals.Appeared++;

                        if (!around.Add(id))
                            totals.AppearedAgain++;

                        break;

                    case ObjectChangeKind.Left:
                        totals.Left++;

                        if (!around.Remove(id))
                            totals.Failures.Add($"{name}: {change.Object.Name} left without having appeared");

                        break;

                    // Only what is around can move.
                    case ObjectChangeKind.Moved:
                        totals.Moved++;

                        if (!around.Contains(id))
                            totals.Failures.Add($"{name}: {change.Object.Name} moved without having appeared");

                        break;

                    case ObjectChangeKind.Updated:
                        totals.Updated++;
                        break;

                    case ObjectChangeKind.CarriedChanged:
                        totals.Carried++;

                        if (carried.GetValueOrDefault(id) != change.Before)
                            totals.Failures.Add($"{name}: {change.Object.Name} was {change.Before} before, and {carried.GetValueOrDefault(id)} by what was told");

                        if (change.Now == 0)
                            carried.Remove(id);
                        else
                            carried[id] = change.Now;

                        break;
                }
            };

            character.Changed += change =>
            {
                switch (change.Kind)
                {
                    case CharacterChangeKind.Health:
                    case CharacterChangeKind.Stamina:
                    case CharacterChangeKind.Mana:
                        totals.Vitals++;

                        if (change.Kind == CharacterChangeKind.Health)
                            lastLoss = change.Before - change.Now;

                        break;

                    case CharacterChangeKind.Level:
                        totals.Levels++;
                        break;

                    case CharacterChangeKind.EnchantmentBegun:
                    case CharacterChangeKind.EnchantmentEnded:
                        totals.Enchantments++;
                        break;

                    case CharacterChangeKind.Property:
                        totals.Properties++;

                        if (Equals(change.OldValue, change.NewValue))
                            totals.Failures.Add($"{name}: {change.Name} changed from {change.OldValue} to the same");

                        break;

                    default:
                        totals.Gains++;
                        break;
                }
            };

            void Compare()
            {
                totals.Compared++;

                var known = objects.ToArray();
                var there = known.Where(one => one.Id != objects.PlayerId && one.Position.IsInWorld && one.ContainerId == 0 && one.WielderId == 0 && one.ParentId == 0)
                    .Select(one => one.Id).ToHashSet();

                if (!there.SetEquals(around))
                    totals.Failures.Add($"{name}: {there.Count} things are around, and {around.Count} by what was told");

                foreach (var one in ObjectSearch.GetPacked(objects).Concat(ObjectSearch.GetWielded(objects)))
                {
                    if (carried.GetValueOrDefault(one.Id) != Math.Max(1, one.StackSize))
                        totals.Failures.Add($"{name}: the character has {one.StackSize} of {one.Name}, and {carried.GetValueOrDefault(one.Id)} by what was told");
                }
            }

            totals.Told += Follow(messages, objects, character, () =>
            {
                around.Clear();
                carried.Clear();
            }, (message, count) =>
            {
                if (HitDealt.TryRead(message, out _))
                    totals.HitsDealt++;

                if (AttackAvoided.TryRead(message, out _))
                    totals.Avoided++;

                if (HitTaken.TryRead(message, out var hit))
                {
                    if (hit.Spell == null)
                        totals.Blows++;
                    else
                        totals.Spells++;

                    if (lastLoss == hit.Damage)
                        totals.HitsThatFit++;
                    else
                        totals.Misfits.Add($"{name}: {hit.Attacker} {hit.Damage} {hit.Type} {hit.Spell}, after a loss of {lastLoss}");
                }

                if (count % 2000 == 0)
                    Compare();
            });

            Compare();
        }

        /// <summary>
        /// Gives a capture's messages to an object table and a character, and returns how long those two took.
        /// </summary>
        private static TimeSpan Follow(List<CapturedMessage> messages, ObjectTable objects, CharacterState character, Action starting, Action<ArrivedMessage, int> after)
        {
            var taken = new Stopwatch();
            var count = 0;

            foreach (var message in messages)
            {
                if (!message.FromServer)
                {
                    if (message.Opcode == (uint)GameMessageOpcode.CharacterEnterWorld && message.Data.Length >= 8)
                    {
                        var characterId = BitConverter.ToUInt32(message.Data, 4);
                        objects.Reset(characterId);
                        character.Reset(characterId);
                        starting?.Invoke();
                    }

                    continue;
                }

                var arrived = new ArrivedMessage(message.Queue, message.Data);

                taken.Start();
                objects.Process(arrived, message.Time);
                character.Process(arrived);
                taken.Stop();

                after?.Invoke(arrived, ++count);
            }

            return taken.Elapsed;
        }
    }
}
