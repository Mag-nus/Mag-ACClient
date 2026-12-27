using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Asks the client about the melee attacks in retail captures, and about the uses of one thing on another, among them the casts of a wand's own spell.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailMeleeTests
    {
        private sealed class Totals
        {
            public int Captures;
            public int Attacks;
            public int GoneTargets;

            /// <summary>
            /// How much longer than its bar takes the attack went out after the character had stopped for it, in seconds.
            /// A full bar is left out: many attacks with one go out sooner after a stop, evenly spread, so that stop wasn't made for them.
            /// </summary>
            public readonly List<double> Waits = new List<double>();

            public int Uses;
            public int WandCasts;
            public int Unknown;
            public readonly List<string> OtherUses = new List<string>();
            public readonly List<string> Failures = new List<string>();

            public int EarlyAttacks => Waits.Count(wait => wait < -0.05);

            public void Print()
            {
                Waits.Sort();
                Console.WriteLine($"  {Captures} captures: {Attacks} melee attacks the client would send, {GoneTargets} on something gone");
                Console.WriteLine($"  {Waits.Count} right after a stop, {EarlyAttacks} of them before the bar had filled" +
                    (Waits.Count == 0 ? string.Empty : $", half within {Waits[Waits.Count / 2]:0.00} s of it"));
                Console.WriteLine($"  {Uses} uses on a target and {WandCasts} casts from a wand the client would ask for, {Unknown} with something unknown, {OtherUses.Count} it wouldn't");
                Console.WriteLine($"  {Failures.Count} failures");

                foreach (var other in OtherUses.Take(20))
                    Console.WriteLine("  otherwise: " + other);

                foreach (var failure in Failures.Take(20))
                    Console.WriteLine("  failure: " + failure);
            }
        }

        [TestMethod]
        [DataRow("02-02-2017/Asherons-Call-20170203024646/pkt_2017-1-21_1484980661_log.pcap", 7, 0, DisplayName = "Unarmed")]
        [DataRow("02-02-2017/Dr_Doom_Random_Running_Around/pkt_2017-1-28_1485651034_log.pcap", 0, 1, DisplayName = "A stein with a spell in it")]
        public void WhatThePlayerDid_IsWhatTheClientWouldDo(string capture, int waits, int casts)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            Run(path, totals);

            Console.WriteLine(capture);
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
            Assert.AreEqual(0, totals.EarlyAttacks);
            Assert.AreEqual(waits, totals.Waits.Count);
            Assert.AreEqual(casts, totals.WandCasts);
        }

        /// <summary>
        /// A wider run, for when the object table or the rules for attacking or using things change: every capture under a folder of the collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void WhatPlayersDid_AcrossAFolderOfCaptures_IsWhatTheClientWouldDo()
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
            var mode = CombatMode.NonCombat;
            var hasEntered = false;
            var isMoving = false;

            // When the character last stopped, if the client has asked for nothing since.
            double? stoppedAt = null;

            foreach (var message in CaptureMessages.Read(path))
            {
                var data = message.Data;

                if (message.FromServer)
                {
                    ArrivedMessage arrived = message.ToInbound();
                    objects.Process(arrived, message.Time);

                    if (arrived.TryRead(out GameMessagePrivateUpdatePropertyInt update) && update.Property == PropertyInt.CombatMode)
                        mode = (CombatMode)update.Value;

                    continue;
                }

                if (message.Opcode == (uint)GameMessageOpcode.CharacterEnterWorld && data.Length >= 8)
                {
                    objects.Reset(BitConverter.ToUInt32(data, 4));
                    mode = CombatMode.NonCombat;
                    hasEntered = true;
                    isMoving = false;
                    stoppedAt = null;
                    continue;
                }

                // A capture begun in the middle lacks the character's description.
                if (message.Opcode != (uint)GameMessageOpcode.GameAction || data.Length < 16 || !hasEntered)
                    continue;

                var where = $"{Path.GetFileName(path)}, packet {message.Packet}";
                var action = (GameActionType)BitConverter.ToUInt32(data, 8);

                switch (action)
                {
                    case GameActionType.AutonomousPosition:
                        continue;

                    case GameActionType.MoveToState:
                        var reader = new MessageReader(data.AsSpan(MessageHeader.GameActionSize));
                        if (!GameActionMoveToState.TryRead(ref reader, out var movement))
                            break;

                        var stops = isMoving && !movement.State.HasMovement;
                        isMoving = movement.State.HasMovement;
                        stoppedAt = stops ? message.Time : null;
                        continue;

                    case GameActionType.ChangeCombatMode:
                        mode = (CombatMode)BitConverter.ToUInt32(data, 12);
                        break;

                    case GameActionType.TargetedMeleeAttack:
                        CheckAttack(objects, data, message.Time - stoppedAt, where, totals);
                        break;

                    case GameActionType.UseWithTarget:
                        CheckUse(objects, mode, data, where, totals);
                        break;
                }

                stoppedAt = null;
            }
        }

        private static void CheckAttack(ObjectTable objects, byte[] data, double? sinceStop, string where, Totals totals)
        {
            var targetId = BitConverter.ToUInt32(data, 12);
            var power = BitConverter.ToSingle(data, 20);
            var written = RecordingSender.WriteAction(BitConverter.ToUInt32(data, 4), new GameActionTargetedMeleeAttack(targetId, (AttackHeight)BitConverter.ToUInt32(data, 16), power));

            if (!written.AsSpan().SequenceEqual(data))
                totals.Failures.Add($"{where}: retail sent {Convert.ToHexString(data)} and the client would send {Convert.ToHexString(written)}");
            else if (!objects.Contains(targetId))
                totals.GoneTargets++;
            else if (!CombatRules.IsAttackable(objects, targetId))
                totals.Failures.Add($"{where}: retail attacked {targetId:X8}, and the client wouldn't");
            else
                totals.Attacks++;

            // A stop from long before wasn't made for the attack.
            if (sinceStop < 3 && power < 1)
                totals.Waits.Add(sinceStop.Value - CombatRules.GetBarFillTime(objects.Player?.Motion?.CurrentStyle ?? MotionStance.Invalid).TotalSeconds * power);
        }

        private static void CheckUse(ObjectTable objects, CombatMode mode, byte[] data, string where, Totals totals)
        {
            if (!objects.TryGet(BitConverter.ToUInt32(data, 12), out var item) || !objects.TryGet(BitConverter.ToUInt32(data, 16), out var target))
            {
                totals.Unknown++;
                return;
            }

            var problem = UseRules.WhyNotUsedOn(objects, item, target, Array.Empty<uint>());
            var castsSpell = UseRules.CastsSpell(item);

            if (castsSpell && (mode != CombatMode.Magic || (item.WieldLocation & EquipMask.Held) == 0))
                totals.Failures.Add($"{where}: retail cast from the {item.Name} in {mode} mode, at {item.WieldLocation}");
            else if (problem != null)
                totals.OtherUses.Add($"{where}: {problem}");
            else if (castsSpell)
                totals.WandCasts++;
            else
                totals.Uses++;
        }
    }
}
