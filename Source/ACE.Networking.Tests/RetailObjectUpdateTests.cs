using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// Runs the messages that change an object after its creation through their readers: motion, parent, state and appearance, the spell and
    /// enchantment events, and appraisals.
    /// It also rebuilds the item actions a retail client sent.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailObjectUpdateTests
    {
        private sealed class Totals
        {
            public int Motions;
            public int CreatedWithMotion;
            public int StancesThatDiffer;
            public int Parents;
            public int States;
            public int Appearances;
            public int MagicUpdates;
            public int Appraisals;
            public int AppraisalsOfCreatures;
            public int AppraisalsOfWeapons;
            public int AppraisalsOfArmor;
            public int AppraisalsThatFailed;
            public int MoveFailures;
            public int Questions;
            public int QuestionsWithdrawn;
            public int Answers;

            public int ItemsPutInContainers;
            public int ItemsWielded;
            public int ItemsDropped;
            public int Uses;
            public int UsesOnATarget;
            public int UsesDone;
            public int UsesDoneWithAnError;
            public int AppraisalRequests;

            public int ModeChanges;
            public int MeleeAttacks;
            public int MeleeAttacksRightAfterAMovementState;
            public int MeleeAttacksAtHalfPower;
            public int AttackCancels;
            public int HealthQueries;
            public int AttacksDone;
            public int AttacksDoneWithAnError;
            public int HealthUpdates;
            public int BlowsLanded;
            public int BlowsEvaded;
            public int AttacksCommenced;
            public int BlowsLandedWithoutEightBytesOfConditions;

            // The action the client sent last, for what goes out just ahead of an attack. It belongs to one capture.
            public GameActionType LastAction;

            public readonly SortedDictionary<string, int> MotionTypes = new SortedDictionary<string, int>();
            public readonly SortedDictionary<string, int> MagicKinds = new SortedDictionary<string, int>();

            public void Add(Totals other)
            {
                foreach (var field in typeof(Totals).GetFields().Where(field => field.FieldType == typeof(int)))
                    field.SetValue(this, (int)field.GetValue(this) + (int)field.GetValue(other));

                foreach (var pair in other.MotionTypes)
                    MotionTypes[pair.Key] = MotionTypes.GetValueOrDefault(pair.Key) + pair.Value;

                foreach (var pair in other.MagicKinds)
                    MagicKinds[pair.Key] = MagicKinds.GetValueOrDefault(pair.Key) + pair.Value;
            }

            public void Print()
            {
                Console.WriteLine($"  {Motions} motion updates and {CreatedWithMotion} objects created with a motion: " +
                    $"{string.Join(", ", MotionTypes.Select(pair => $"{pair.Key} {pair.Value}"))}; " +
                    $"{StancesThatDiffer} whole states whose stance isn't the one sent ahead of them");
                Console.WriteLine($"  {Parents} parent updates, {States} state updates, {Appearances} appearance updates");
                Console.WriteLine($"  {MagicUpdates} spell and enchantment events: {string.Join(", ", MagicKinds.Select(pair => $"{pair.Key} {pair.Value}"))}");
                Console.WriteLine($"  {Appraisals} appraisals ({AppraisalsThatFailed} failed): {AppraisalsOfCreatures} of creatures, {AppraisalsOfWeapons} with a weapon, " +
                    $"{AppraisalsOfArmor} with armor; {MoveFailures} item moves refused");
                Console.WriteLine($"  sent, each rebuilt byte for byte: {ItemsPutInContainers} items put in containers, {ItemsWielded} wielded, {ItemsDropped} dropped; " +
                    $"{AppraisalRequests} appraisal requests, {Uses} uses and {UsesOnATarget} uses on a target; received: {UsesDone} uses done " +
                    $"({UsesDoneWithAnError} with an error)");
                Console.WriteLine($"  {Questions} yes-or-no questions and {QuestionsWithdrawn} withdrawn; {Answers} answers, each rebuilt byte for byte");
                Console.WriteLine($"  fighting, sent and rebuilt byte for byte: {ModeChanges} combat mode changes, {MeleeAttacks} melee attacks " +
                    $"({MeleeAttacksRightAfterAMovementState} right after a movement state, {MeleeAttacksAtHalfPower} at half power), {AttackCancels} cancels, " +
                    $"{HealthQueries} health queries; received: {AttacksDone} attacks done ({AttacksDoneWithAnError} with an error), {HealthUpdates} health updates, " +
                    $"{BlowsLanded} blows landed ({BlowsLandedWithoutEightBytesOfConditions} whose last field isn't 8 bytes), {BlowsEvaded} evaded, " +
                    $"{AttacksCommenced} blows begun");
            }
        }

        [TestMethod]
        [DataRow("02-01-2017/Asherons-Call-1/pkt_2017-1-29_1485716588_log.pcap")]
        [DataRow("02-01-2017/Asherons-Call-5/pkt_2017-1-31_1485861182_log.pcap")]
        [DataRow("02-01-2017/baron-of-colier-random-last-day/pkt_2017-1-30_1485816047_log.pcap")]
        public void EveryObjectUpdate_Parses(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            foreach (var message in CaptureMessages.Read(path))
                Check(totals, message);

            Console.WriteLine(capture);
            totals.Print();

            Assert.IsTrue(totals.Motions > 0);
            Assert.IsTrue(totals.States > 0);
        }

        /// <summary>
        /// A wider run, for when a reader changes: every capture under a folder of the capture collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void ObjectUpdates_AcrossAFolderOfCaptures_Parse()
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

            if (message.FromServer)
                CheckServerMessage(totals, message);
            else
                CheckClientMessage(totals, message);
        }

        private static void CheckServerMessage(Totals totals, CapturedMessage message)
        {
            var data = message.Data;
            var where = $"packet {message.Packet}: {Convert.ToHexString(data.AsSpan(0, Math.Min(data.Length, 72)))}";
            int length;

            switch ((GameMessageOpcode)message.Opcode)
            {
                case GameMessageOpcode.Motion:
                    Assert.IsTrue(MotionUpdate.TryParse(data, out var motion, out length), $"motion, {where}");
                    totals.Motions++;
                    Count(totals.MotionTypes, motion.Motion);
                    CheckStance(totals, motion.Motion, BitConverter.ToUInt16(data, 18));
                    break;

                // The movement data of a creation is the same structure, kept as bytes by the object's reader.
                case GameMessageOpcode.ObjectCreate:
                    if (!ObjectCreate.TryParse(data, out var created) || created.Physics.Movement.IsEmpty)
                        return;

                    var bytes = created.Physics.Movement.Span;
                    Assert.IsTrue(MotionData.TryParse(bytes, out var first, out var read), $"an object's first motion, {where}");
                    Assert.AreEqual(bytes.Length, read, $"an object's first motion, {where}");
                    totals.CreatedWithMotion++;
                    Count(totals.MotionTypes, first);
                    CheckStance(totals, first, BitConverter.ToUInt16(bytes.Slice(2)));
                    return;

                case GameMessageOpcode.ParentEvent:
                    Assert.IsTrue(ParentUpdate.TryParse(data, out _, out length), $"parent, {where}");
                    totals.Parents++;
                    break;

                case GameMessageOpcode.SetState:
                    Assert.IsTrue(StateUpdate.TryParse(data, out _, out length), $"state, {where}");
                    totals.States++;
                    break;

                case GameMessageOpcode.ObjDescEvent:
                    Assert.IsTrue(AppearanceUpdate.TryParse(data, out _, out length), $"appearance, {where}");
                    totals.Appearances++;
                    break;

                case GameMessageOpcode.GameEvent:
                    if (data.Length < 16)
                        return;

                    var type = (GameEventType)BitConverter.ToUInt32(data, 12);

                    if (MagicUpdate.IsMagicUpdate(type))
                    {
                        Assert.IsTrue(MagicUpdate.TryParse(data, out var magic, out length), $"{type}, {where}");
                        totals.MagicUpdates++;
                        totals.MagicKinds[magic.Kind.ToString()] = totals.MagicKinds.GetValueOrDefault(magic.Kind.ToString()) + 1;
                    }
                    else if (type == GameEventType.IdentifyObjectResponse)
                    {
                        Assert.IsTrue(Appraisal.TryParse(data, out var appraisal, out length), $"appraisal, {where}");
                        totals.Appraisals++;
                        totals.AppraisalsThatFailed += appraisal.Succeeded ? 0 : 1;
                        totals.AppraisalsOfCreatures += appraisal.Creature.HasValue ? 1 : 0;
                        totals.AppraisalsOfWeapons += appraisal.Weapon.HasValue ? 1 : 0;
                        totals.AppraisalsOfArmor += appraisal.Armor.HasValue ? 1 : 0;
                    }
                    else if (type == GameEventType.InventoryServerSaveFailed)
                    {
                        Assert.IsTrue(ItemMoveFailed.TryParse(data, out _, out length), $"item move refused, {where}");
                        totals.MoveFailures++;
                    }
                    else if (type == GameEventType.CharacterConfirmationRequest)
                    {
                        Assert.IsTrue(ConfirmationRequest.TryParse(data, out _, out length), $"question, {where}");
                        totals.Questions++;
                    }
                    else if (type == GameEventType.CharacterConfirmationDone)
                    {
                        Assert.IsTrue(ConfirmationDone.TryParse(data, out _, out length), $"question withdrawn, {where}");
                        totals.QuestionsWithdrawn++;
                    }
                    else if (type == GameEventType.AttackDone)
                    {
                        Assert.IsTrue(AttackDone.TryParse(data, out var done, out length), $"attack done, {where}");
                        totals.AttacksDone++;
                        totals.AttacksDoneWithAnError += done.Error != WeenieError.None ? 1 : 0;
                    }
                    else if (type == GameEventType.UseDone)
                    {
                        Assert.IsTrue(UseDone.TryParse(data, out var used, out length), $"use done, {where}");
                        totals.UsesDone++;
                        totals.UsesDoneWithAnError += used.Error != WeenieError.None ? 1 : 0;
                    }
                    else if (type == GameEventType.AttackerNotification)
                    {
                        // The creature's name, the kind of damage, the part of its health taken as a double, the damage, whether it was critical, and
                        // the conditions. Retail servers sent the conditions in eight bytes, as ACE does, and the retail client reads the first four.
                        // retail: UIQueueManager::ProcessNetBlobData, case 0x1B1
                        var blow = GameEventReader.Open(data, GameEventType.AttackerNotification);
                        blow.ReadString16();
                        blow.ReadUInt32();
                        blow.ReadDouble();
                        blow.ReadUInt32();
                        blow.ReadUInt32();
                        Assert.IsFalse(blow.Failed, $"blow landed, {where}");

                        totals.BlowsLanded++;
                        totals.BlowsLandedWithoutEightBytesOfConditions += data.Length - blow.Position != 8 ? 1 : 0;
                        return;
                    }
                    else if (type == GameEventType.EvasionAttackerNotification)
                    {
                        totals.BlowsEvaded++;
                        return;
                    }
                    else if (type == GameEventType.CombatCommenceAttack)
                    {
                        // Nothing after the event's own header.
                        Assert.AreEqual(16, data.Length, $"blow begun, {where}");
                        totals.AttacksCommenced++;
                        return;
                    }
                    else if (type == GameEventType.UpdateHealth)
                    {
                        Assert.IsTrue(HealthUpdate.TryParse(data, out var health, out length), $"health update, {where}");
                        Assert.IsTrue(health.Health >= 0 && health.Health <= 1, $"health {health.Health}, {where}");
                        totals.HealthUpdates++;
                    }
                    else
                    {
                        return;
                    }

                    break;

                default:
                    return;
            }

            Assert.AreEqual(data.Length, length, where);
        }

        /// <summary>
        /// A retail server sends the stance twice with an object's whole state: ahead of the state, and in it unless it is the peaceful one.
        /// The reader goes by the second, as the retail client ends up doing.
        /// </summary>
        private static void CheckStance(Totals totals, MotionData motion, ushort sentAhead)
        {
            if (motion.Type == MovementType.Invalid && (ushort)motion.Stance != sentAhead)
                totals.StancesThatDiffer++;
        }

        private static void Count(SortedDictionary<string, int> types, MotionData motion)
        {
            var name = motion.Type == MovementType.Invalid ? "whole states" : motion.Type.ToString();
            types[name] = types.GetValueOrDefault(name) + 1;
        }

        private static void CheckClientMessage(Totals totals, CapturedMessage message)
        {
            var data = message.Data;
            if (message.Opcode != (uint)GameMessageOpcode.GameAction || data.Length < 12)
                return;

            var where = $"packet {message.Packet}";
            var arguments = data.AsSpan(12);
            byte[] rebuilt;

            var action = (GameActionType)BitConverter.ToUInt32(data, 8);
            var actionBefore = totals.LastAction;
            totals.LastAction = action;

            switch (action)
            {
                case GameActionType.ChangeCombatMode:
                    Assert.AreEqual(4, arguments.Length, where);
                    rebuilt = CombatMessages.ChangeCombatMode((CombatMode)BitConverter.ToUInt32(arguments));
                    Assert.IsTrue(BitConverter.ToUInt32(arguments) is 1 or 2 or 4 or 8, $"combat mode {BitConverter.ToUInt32(arguments)}, {where}");
                    totals.ModeChanges++;
                    break;

                case GameActionType.TargetedMeleeAttack:
                    Assert.AreEqual(12, arguments.Length, where);
                    var power = BitConverter.ToSingle(arguments.Slice(8));
                    rebuilt = CombatMessages.TargetedMeleeAttack(BitConverter.ToUInt32(arguments), (AttackHeight)BitConverter.ToUInt32(arguments.Slice(4)), power);
                    Assert.IsTrue(BitConverter.ToUInt32(arguments.Slice(4)) is >= 1 and <= 3 && power >= 0 && power <= 1, $"height or power, {where}");
                    totals.MeleeAttacks++;
                    totals.MeleeAttacksRightAfterAMovementState += actionBefore == GameActionType.MoveToState ? 1 : 0;
                    totals.MeleeAttacksAtHalfPower += Math.Abs(power - 0.5f) < 0.011f ? 1 : 0;
                    break;

                case GameActionType.QueryHealth:
                    Assert.AreEqual(4, arguments.Length, where);
                    rebuilt = CombatMessages.QueryHealth(BitConverter.ToUInt32(arguments));
                    totals.HealthQueries++;
                    break;

                // Nothing after the action.
                case GameActionType.CancelAttack:
                    Assert.AreEqual(0, arguments.Length, where);
                    totals.AttackCancels++;
                    return;

                case GameActionType.PutItemInContainer:
                    Assert.AreEqual(12, arguments.Length, where);
                    rebuilt = InventoryMessages.PutItemInContainer(BitConverter.ToUInt32(arguments), BitConverter.ToUInt32(arguments.Slice(4)), BitConverter.ToUInt32(arguments.Slice(8)));
                    totals.ItemsPutInContainers++;
                    break;

                case GameActionType.GetAndWieldItem:
                    Assert.AreEqual(8, arguments.Length, where);
                    rebuilt = InventoryMessages.GetAndWieldItem(BitConverter.ToUInt32(arguments), (EquipMask)BitConverter.ToUInt32(arguments.Slice(4)));
                    totals.ItemsWielded++;
                    break;

                case GameActionType.DropItem:
                    Assert.AreEqual(4, arguments.Length, where);
                    rebuilt = InventoryMessages.DropItem(BitConverter.ToUInt32(arguments));
                    totals.ItemsDropped++;
                    break;

                case GameActionType.Use:
                    Assert.AreEqual(4, arguments.Length, where);
                    rebuilt = InventoryMessages.Use(BitConverter.ToUInt32(arguments));
                    totals.Uses++;
                    break;

                case GameActionType.UseWithTarget:
                    Assert.AreEqual(8, arguments.Length, where);
                    rebuilt = InventoryMessages.UseWithTarget(BitConverter.ToUInt32(arguments), BitConverter.ToUInt32(arguments.Slice(4)));
                    totals.UsesOnATarget++;
                    break;

                case GameActionType.ConfirmationResponse:
                    Assert.AreEqual(12, arguments.Length, where);
                    rebuilt = ConfirmationMessages.Response((ConfirmationType)BitConverter.ToUInt32(arguments), BitConverter.ToUInt32(arguments.Slice(4)), BitConverter.ToUInt32(arguments.Slice(8)) != 0);
                    totals.Answers++;
                    break;

                // One number: the object to examine.
                case GameActionType.IdentifyObject:
                    Assert.AreEqual(4, arguments.Length, where);
                    totals.AppraisalRequests++;
                    return;

                default:
                    return;
            }

            Assert.AreEqual(Convert.ToHexString(arguments), Convert.ToHexString(rebuilt), where);
        }
    }
}
