using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Checks against retail captures how <see cref="Locks"/> tells whether a lock opened, and where <see cref="WieldRules"/> has a weapon for the left
    /// hand go.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailLockTests
    {
        private sealed class Totals
        {
            public int Captures;
            public int Uses;
            public int Opened;
            public int Failed;
            public int Refused;
            public int Silent;
            public double Latest;
            public int Locked;
            public int Unlocked;
            public int WithoutALock;
            public int LeftHands;

            public readonly Dictionary<WeenieError, int> Errors = new Dictionary<WeenieError, int>();
            public readonly List<string> Failures = new List<string>();

            public void Print()
            {
                Console.WriteLine($"  {Captures} captures: {Uses} uses of a key or a lockpick; {Opened} opened the lock, {Failed} failed, {Refused} were refused, {Silent} had no answer");
                Console.WriteLine($"  the lock was open at most {Latest:F2} s after the answer; refused with {string.Join(", ", Errors.Select(error => $"{error.Key} {error.Value}"))}");
                Console.WriteLine($"  doors and chests examined: {Locked} locked, {Unlocked} unlocked, {WithoutALock} with no such property");
                Console.WriteLine($"  {LeftHands} weapons for the left hand");
                Console.WriteLine($"  {Failures.Count} failures");

                foreach (var failure in Failures.Take(20))
                    Console.WriteLine("  failure: " + failure);
            }
        }

        private sealed class Try
        {
            public uint TargetId;
            public string Where;
            public double Answered = double.NaN;
            public WeenieError Error;
            public bool? Told;
            public bool? Outcome;
            public double OutcomeAt;
        }

        [TestMethod]
        [DataRow("02-02-2017/Asherons-Call-20170203024646/pkt_2017-1-28_1485612211_log.pcap", DisplayName = "A key that fits, and one that doesn't")]
        public void WhetherALockOpened_IsToldRight(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            Run(path, totals);

            Console.WriteLine(capture);
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
            Assert.IsTrue(totals.Opened > 0 && totals.Refused > 0);
        }

        /// <summary>
        /// A wider run, for when that changes: every capture under a folder of the collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void WhetherALockOpened_AcrossAFolderOfCaptures_IsToldRight()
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
            var lockedSince = new Dictionary<uint, double>();
            Try current = null;

            foreach (var message in CaptureMessages.Read(path))
            {
                var data = message.Data;
                var where = $"{Path.GetFileName(path)}, packet {message.Packet}";

                if (!message.FromServer)
                {
                    if (message.Opcode == (uint)GameMessageOpcode.CharacterEnterWorld && data.Length >= 8)
                    {
                        objects.Reset(BitConverter.ToUInt32(data, 4));
                        lockedSince.Clear();
                    }

                    if (message.Opcode != (uint)GameMessageOpcode.GameAction || data.Length < 20)
                        continue;

                    var action = (GameActionType)BitConverter.ToUInt32(data, 8);

                    if (action == GameActionType.UseWithTarget && objects.TryGet(BitConverter.ToUInt32(data, 12), out var tool) && tool.Weenie.Type == ItemType.Key
                        && objects.TryGet(BitConverter.ToUInt32(data, 16), out var target) && Locks.CanBeLocked(target))
                    {
                        Finish(current, totals);
                        current = new Try { TargetId = target.Id, Where = $"{where}: {tool.Name} on {target.Name}" };
                    }
                    else if (action == GameActionType.GetAndWieldItem && (EquipMask)BitConverter.ToUInt32(data, 16) == EquipMask.Shield
                        && objects.TryGet(BitConverter.ToUInt32(data, 12), out var held) && (held.Weenie.ValidLocations & EquipMask.Shield) == 0)
                    {
                        // Its player dropped a weapon on the place of the shield, and that was free or had been cleared first.
                        totals.LeftHands++;

                        var step = WieldRules.GetNextStep(held, objects.GetWielded(objects.PlayerId), [], isInCombat: false, inLeftHand: true);
                        if (step.Location != EquipMask.Shield)
                            totals.Failures.Add($"{where}: {held.Name} for the left hand: {step}");
                    }

                    continue;
                }

                ArrivedMessage arrived = message.ToInbound();
                objects.Process(arrived, message.Time);

                if (arrived.TryRead(out GameMessageSound heard) && heard.Sound == Sound.OpenFailDueToLock)
                    lockedSince[heard.ObjectId] = message.Time;

                if (Locks.TryReadOutcome(arrived, out var id, out var isOpen))
                {
                    if (isOpen)
                        lockedSince.Remove(id);

                    if (current != null && current.TargetId == id && current.Outcome == null)
                    {
                        current.Outcome = isOpen;
                        current.OutcomeAt = message.Time;
                    }
                }

                if (arrived.TryReadEvent(out GameEventIdentifyObjectResponse appraisal) && objects.TryGet(appraisal.ObjectId, out var known) && Locks.CanBeLocked(known))
                {
                    var isLocked = new AppraisedItem(appraisal).GetBool(PropertyBool.Locked);

                    if (isLocked == true)
                        totals.Locked++;
                    else if (isLocked == false)
                        totals.Unlocked++;
                    else
                        totals.WithoutALock++;

                    // A door may be locked again at any time, but nobody unlocks one unseen.
                    if (isLocked != true && lockedSince.TryGetValue(known.Id, out var since) && message.Time - since < 30)
                        totals.Failures.Add($"{where}: {known.Name} was locked {message.Time - since:F1} s ago, and its appraisal ({appraisal.Success}) says {isLocked?.ToString() ?? "nothing"}");
                }

                if (current == null)
                    continue;

                if (double.IsNaN(current.Answered) && arrived.TryReadEvent(out GameEventUseDone done))
                {
                    current.Answered = message.Time;
                    current.Error = done.Error;
                }
                else if (arrived.Opcode == (uint)GameMessageOpcode.ServerMessage && current.Told == null)
                {
                    var text = Encoding.Latin1.GetString(data);

                    if (text.Contains("has been unlocked") || text.Contains("It is now unlocked"))
                        current.Told = true;
                    else if (text.Contains("failed to pick the lock"))
                        current.Told = false;
                }

                if (message.Time > current.Answered + 1)
                {
                    Finish(current, totals);
                    current = null;
                }
            }

            Finish(current, totals);
        }

        private static void Finish(Try tried, Totals totals)
        {
            if (tried == null)
                return;

            totals.Uses++;

            if (double.IsNaN(tried.Answered))
                totals.Silent++;
            else if (tried.Error != WeenieError.None)
            {
                totals.Refused++;
                totals.Errors[tried.Error] = totals.Errors.GetValueOrDefault(tried.Error) + 1;
            }
            else if (tried.Told != null)
            {
                if (tried.Told.Value)
                    totals.Opened++;
                else
                    totals.Failed++;

                if (tried.Outcome != null)
                    totals.Latest = Math.Max(totals.Latest, tried.OutcomeAt - tried.Answered);

                // That a lockpick failed may be told by nothing but the lock not opening.
                if ((tried.Outcome ?? false) != tried.Told.Value)
                    totals.Failures.Add($"{tried.Where}: told {tried.Told}, read {tried.Outcome?.ToString() ?? "nothing"}");
            }
        }
    }
}
