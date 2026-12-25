using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Asks the client about every missile attack in retail captures, whether it would send it and with what message, and about every wielding of
    /// a weapon or ammunition.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailMissileTests
    {
        private sealed class Totals
        {
            public int Captures;
            public int Attacks;

            /// <summary>
            /// Attacks sent while the last the server had said of the character's motion was something else than standing ready.
            /// </summary>
            public int NotReady;

            /// <summary>
            /// Attacks on something the server had just taken away, which the client wouldn't have asked for.
            /// </summary>
            public int GoneTargets;

            /// <summary>
            /// How many attacks were made in each stance, which says with what kind of weapon.
            /// </summary>
            public readonly SortedDictionary<MotionStance, int> Stances = new SortedDictionary<MotionStance, int>();

            public int Shots;
            public int Reports;

            public int Wields;
            public int Merges;

            /// <summary>
            /// Wieldings the client would have gone about in another way, as when the player drags an item to its place.
            /// </summary>
            public readonly List<string> OtherWields = new List<string>();

            public readonly List<string> Failures = new List<string>();

            public void Print()
            {
                Console.WriteLine($"  {Captures} captures: {Attacks} missile attacks rebuilt byte for byte, {NotReady} of them sent before the character was ready, and {GoneTargets} on something gone");
                Console.WriteLine("  by stance: " + string.Join(", ", Stances.Select(entry => $"{entry.Key} {entry.Value}")));
                Console.WriteLine($"  {Shots} shots counted, {Reports} reported");
                Console.WriteLine($"  {Wields} weapons and stacks of ammunition wielded and {Merges} added to as the client would, {OtherWields.Count} otherwise");
                Console.WriteLine($"  {Failures.Count} failures");

                foreach (var other in OtherWields.Take(20))
                    Console.WriteLine("  otherwise: " + other);
            }
        }

        [TestMethod]
        [DataRow("02-05-2017/Asherons-Call-20170205070922/pkt_2017-1-30_1485752531_log.pcap", DisplayName = "A bow, and more arrows")]
        [DataRow("02-06-2017/tunziSC_-_pkt_2017-1-25_1485402901_/pkt_2017-1-25_1485402901_log.pcap", DisplayName = "Out of arrows")]
        public void EveryMissileAttack_IsOneTheClientWouldSend(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            Run(path, totals);

            Console.WriteLine(capture);
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
            Assert.IsTrue(totals.Attacks > 0 && totals.Wields > 0);
            Assert.AreEqual(0, totals.OtherWields.Count);
            Assert.AreEqual(totals.Shots, totals.Reports, totals.Shots * 0.05);
        }

        /// <summary>
        /// A wider run, for when the object table or the rules for attacking or wielding change: every capture under a folder of the collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void MissileAttacks_AcrossAFolderOfCaptures_AreOnesTheClientWouldSend()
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
            var hasEntered = false;
            var isShooting = false;

            foreach (var message in CaptureMessages.Read(path))
            {
                var data = message.Data;

                if (message.FromServer)
                {
                    ArrivedMessage arrived = message.ToInbound();

                    if (isShooting)
                        Count(arrived, objects.PlayerId, totals);

                    objects.Process(arrived, message.Time);
                    continue;
                }

                if (message.Opcode == (uint)GameMessageOpcode.CharacterEnterWorld && data.Length >= 8)
                {
                    objects.Reset(BitConverter.ToUInt32(data, 4));
                    hasEntered = true;
                    isShooting = false;
                    continue;
                }

                // A capture begun in the middle lacks the character's description.
                if (message.Opcode != (uint)GameMessageOpcode.GameAction || data.Length < 16 || !hasEntered)
                    continue;

                var where = $"{Path.GetFileName(path)}, packet {message.Packet}";

                switch ((GameActionType)BitConverter.ToUInt32(data, 8))
                {
                    case GameActionType.TargetedMissileAttack:
                        isShooting = true;
                        CheckAttack(objects, data, where, totals);
                        break;

                    case GameActionType.TargetedMeleeAttack:
                        isShooting = false;
                        break;

                    case GameActionType.GetAndWieldItem:
                        CheckWield(objects, BitConverter.ToUInt32(data, 12), (EquipMask)BitConverter.ToUInt32(data, 16), where, totals);
                        break;

                    case GameActionType.StackableMerge:
                        CheckMerge(objects, BitConverter.ToUInt32(data, 12), BitConverter.ToUInt32(data, 16), BitConverter.ToInt32(data, 20), where, totals);
                        break;
                }
            }
        }

        /// <summary>
        /// Counts shots and reports as <see cref="Combat"/> does.
        /// </summary>
        private static void Count(ArrivedMessage message, uint playerId, Totals totals)
        {
            if (message.TryRead(out GameMessageMovementEvent moved))
            {
                if (moved.ObjectId == playerId && moved.Movement.State.ForwardCommand is >= MotionCommand.AimLevel and <= MotionCommand.AimLow90)
                    totals.Shots++;
            }
            else if (message.TryRead(out GameMessageServerMessage line))
            {
                if (line.Text == "Your missile attack hit the environment.")
                    totals.Reports++;
            }
            else if (message.EventType() is GameEventType.AttackerNotification or GameEventType.EvasionAttackerNotification or GameEventType.KillerNotification)
            {
                totals.Reports++;
            }
        }

        private static void CheckAttack(ObjectTable objects, byte[] data, string where, Totals totals)
        {
            var targetId = BitConverter.ToUInt32(data, 12);
            var attack = new GameActionTargetedMissileAttack(targetId, (AttackHeight)BitConverter.ToUInt32(data, 16), BitConverter.ToSingle(data, 20));
            var written = RecordingSender.WriteAction(BitConverter.ToUInt32(data, 4), attack);

            if (!written.AsSpan().SequenceEqual(data))
                totals.Failures.Add($"{where}: retail sent {Convert.ToHexString(data)} and the client would send {Convert.ToHexString(written)}");
            else if (!objects.Contains(targetId))
                totals.GoneTargets++;
            else if (!CombatRules.IsAttackable(objects, targetId))
                totals.Failures.Add($"{where}: retail attacked {targetId:X8}, and the client wouldn't");
            else if (CombatRules.IsOutOfAmmunition(objects))
                totals.Failures.Add($"{where}: retail shot, and the client takes the character to be out of ammunition");
            else
                totals.Attacks++;

            if (objects.Player?.Motion is not { } motion)
                return;

            totals.Stances[motion.CurrentStyle] = totals.Stances.GetValueOrDefault(motion.CurrentStyle) + 1;

            if (!CombatRules.IsReadyToShoot(motion.CurrentStyle, motion.State.ForwardCommand ?? MotionCommand.Ready))
                totals.NotReady++;
        }

        private static void CheckWield(ObjectTable objects, uint itemId, EquipMask location, string where, Totals totals)
        {
            if ((location & (WieldRules.WeaponSlot | EquipMask.MissileAmmo)) == 0 || !objects.TryGet(itemId, out var item))
                return;

            var step = WieldRules.GetNextStep(item, objects.GetWielded(objects.PlayerId), Array.Empty<uint>(), false);

            if (step.Location == location)
                totals.Wields++;
            else
                totals.OtherWields.Add($"{where}: retail wielded {item.Name} at {location}, and the client: {Describe(step)}");
        }

        private static void CheckMerge(ObjectTable objects, uint itemId, uint stackId, int amount, string where, Totals totals)
        {
            if (!objects.TryGet(itemId, out var item) || !objects.TryGet(stackId, out var stack) || stack.WielderId != objects.PlayerId || item.WielderId == objects.PlayerId)
                return;

            var step = WieldRules.GetNextStep(item, objects.GetWielded(objects.PlayerId), Array.Empty<uint>(), false);

            if (step.Stack?.Id == stackId && StackRules.GetAmountToAdd(stack, item) == amount)
                totals.Merges++;
            else
                totals.OtherWields.Add($"{where}: retail added {amount} {item.Name} to the {stack.StackSize} worn, and the client: {Describe(step)}");
        }

        private static string Describe(WieldStep step)
        {
            if (step.Stack != null)
                return $"adds to {step.Stack.Name}";

            return step.Blocker != null ? $"puts away {step.Blocker.Name}" : step.Problem ?? $"wields at {step.Location}";
        }
    }
}
