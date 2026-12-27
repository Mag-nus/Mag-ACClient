using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Works out what every rent paid in retail captures should have come to, tells every sign that was read from other things, and asks the client
    /// about everything put on a hook, whether it would send it.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailHousingTests
    {
        private sealed class Totals
        {
            public int Captures;
            public int Signs;
            public int Payments;
            public int Hooked;
            public int Lists;

            /// <summary>
            /// Requests about something that the client wasn't told of.
            /// </summary>
            public int Unknown;

            public readonly List<string> Failures = new List<string>();

            public void Print()
            {
                Console.WriteLine($"  {Captures} captures: {Signs} signs told, {Payments} payments worked out, {Hooked} things put on hooks, {Lists} guest lists read");
                Console.WriteLine($"  {Unknown} about something the client didn't know of");
                Console.WriteLine($"  {Failures.Count} failures");

                foreach (var failure in Failures.Take(20))
                    Console.WriteLine("  failure: " + failure);
            }
        }

        [TestMethod]
        [DataRow("02-02-2017/sc-random-stuff/pkt_2017-1-28_1485663784_log.pcap", DisplayName = "A villa's rent, in notes and writs")]
        [DataRow("02-05-2017/The-Scuba-Squad-02-05-2017-Random-Logs/pkt_2017-1-27_1485546932_log.pcap", DisplayName = "Things put on hooks")]
        public void WhatWasDoneWithAHouse_IsWhatTheClientExpects(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            Run(path, totals);

            Console.WriteLine(capture);
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
            Assert.IsTrue(totals.Payments + totals.Hooked > 0);
        }

        /// <summary>
        /// A wider run, for when the rent or the rules for hooks change: every capture under a folder of the collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void WhatWasDoneWithAHouse_AcrossAFolderOfCaptures_IsWhatTheClientExpects()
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

        private static void Run(string path, Totals totals)
        {
            totals.Captures++;

            var objects = new ObjectTable(ObjectTracking.All);
            var signs = new Dictionary<uint, HouseProfile>();
            var hasEntered = false;

            // What each cost should have been paid with, once the server answers the payment.
            int[] expected = null;

            foreach (var message in CaptureMessages.Read(path))
            {
                var data = message.Data;
                var where = $"{Path.GetFileName(path)}, packet {message.Packet}";

                if (message.FromServer)
                {
                    ArrivedMessage arrived = message.ToInbound();
                    objects.Process(arrived, message.Time);

                    if (arrived.EventType() == GameEventType.UpdateHAR)
                    {
                        if (arrived.TryReadEvent(out GameEventUpdateHAR _))
                            totals.Lists++;
                        else
                            totals.Failures.Add($"{where}: a guest list that can't be read");
                    }

                    if (arrived.EventType() != GameEventType.HouseProfile)
                        continue;

                    if (!arrived.TryReadEvent(out GameEventHouseProfile profile))
                    {
                        totals.Failures.Add($"{where}: a sign that can't be read");
                        continue;
                    }

                    signs[profile.SlumlordId] = profile.Profile;

                    if (!objects.TryGet(profile.SlumlordId, out var sign))
                        totals.Unknown++;
                    else if (Housing.IsSign(sign))
                        totals.Signs++;
                    else
                        totals.Failures.Add($"{where}: the {sign.Name} isn't taken for a sign");

                    if (expected != null)
                    {
                        var paid = profile.Profile.Rent.Select(cost => cost.Paid).ToArray();

                        if (paid.SequenceEqual(expected))
                            totals.Payments++;
                        else
                            totals.Failures.Add($"{where}: {string.Join(", ", paid)} are paid, and not {string.Join(", ", expected)}");

                        expected = null;
                    }

                    continue;
                }

                if (message.Opcode == (uint)GameMessageOpcode.CharacterEnterWorld && data.Length >= 8)
                {
                    objects.Reset(BitConverter.ToUInt32(data, 4));
                    hasEntered = true;
                    continue;
                }

                // A capture begun in the middle lacks the character's description.
                if (message.Opcode != (uint)GameMessageOpcode.GameAction || data.Length < 20 || !hasEntered)
                    continue;

                switch ((GameActionType)BitConverter.ToUInt32(data, 8))
                {
                    case GameActionType.PutItemInContainer:
                        CheckHook(objects, BitConverter.ToUInt32(data, 12), BitConverter.ToUInt32(data, 16), where, totals);
                        break;

                    case GameActionType.RentHouse:
                        expected = signs.TryGetValue(BitConverter.ToUInt32(data, 12), out var owed) ? GetPaid(objects, owed.Rent, data, totals) : null;
                        break;
                }
            }
        }

        private static void CheckHook(ObjectTable objects, uint itemId, uint containerId, string where, Totals totals)
        {
            if (!objects.TryGet(containerId, out var hook) || (hook.Weenie.HookType ?? HookType.Undef) == HookType.Undef || hook.Weenie.HookItemTypes == null)
                return;

            if (!objects.TryGet(itemId, out var item))
            {
                totals.Unknown++;
                return;
            }

            var problem = PackRules.WhyNotPlacedIn(objects, hook, item, objects.PlayerId, Array.Empty<uint>(), false);

            if (problem == null)
                totals.Hooked++;
            else
                totals.Failures.Add($"{where}: the {item.Name} on the {hook.Name}: {problem}");
        }

        /// <summary>
        /// How much of each cost is paid once what was sent has been taken, or null when the client doesn't know all of it.
        /// </summary>
        private static int[] GetPaid(ObjectTable objects, IReadOnlyList<HousePayment> costs, byte[] data, Totals totals)
        {
            var sent = new List<KnownObject>();

            for (var i = 0; i < BitConverter.ToInt32(data, 16); i++)
            {
                if (!objects.TryGet(BitConverter.ToUInt32(data, 20 + 4 * i), out var thing))
                {
                    totals.Unknown++;
                    return null;
                }

                sent.Add(thing);
            }

            var paid = costs.Select(cost => cost.Paid).ToArray();

            for (var i = 0; i < paid.Length; i++)
            {
                foreach (var (stack, amount) in RentPayment.Choose(new[] { costs[i] }, sent, out _))
                    paid[i] += stack.Weenie.ClassId == costs[i].ClassId ? amount : amount * (int)(stack.Value / StackRules.GetSize(stack));
            }

            return paid;
        }
    }
}
