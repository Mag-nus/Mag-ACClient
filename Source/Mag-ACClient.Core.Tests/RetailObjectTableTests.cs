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
            public readonly CharacterState Character = new CharacterState();

            public int Creates;
            public int MovesApplied;
            public int MovesOutOfDate;
            public int MovesForUnknown;
            public int DeletesApplied;
            public int DeletesIgnored;
            public int DeletesForUnknown;
            public int DeletedOnArrival;
            public int MostObjects;

            public int ItemMoves;
            public int ItemMovesForUnknown;
            public int ItemsRemoved;
            public int Pickups;
            public int PickupsOutOfDate;
            public int PickupsForUnknown;
            public int StackUpdates;
            public int StackUpdatesStale;
            public int StackUpdatesOverMax;
            public int StackUpdatesForUnknown;
            public int HolderUpdates;
            public int HolderUpdatesIgnored;

            /// <summary>
            /// Objects the server described again, with the holder and the stack size the table had followed them to, or with another.
            /// </summary>
            public int HoldersConfirmed;
            public int HoldersDiffered;
            public int HoldersDifferedForThePlayer;
            public int StacksConfirmed;
            public int StacksDiffered;
            public readonly List<string> Differences = new List<string>();

            public int Descriptions;
            public long CharacterUpdates;
            public long CharacterStaleUpdates;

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

                ItemMoves += other.ItemMoves;
                ItemMovesForUnknown += other.ItemMovesForUnknown;
                ItemsRemoved += other.ItemsRemoved;
                Pickups += other.Pickups;
                PickupsOutOfDate += other.PickupsOutOfDate;
                PickupsForUnknown += other.PickupsForUnknown;
                StackUpdates += other.StackUpdates;
                StackUpdatesStale += other.StackUpdatesStale;
                StackUpdatesOverMax += other.StackUpdatesOverMax;
                StackUpdatesForUnknown += other.StackUpdatesForUnknown;
                HolderUpdates += other.HolderUpdates;
                HolderUpdatesIgnored += other.HolderUpdatesIgnored;
                HoldersConfirmed += other.HoldersConfirmed;
                HoldersDiffered += other.HoldersDiffered;
                HoldersDifferedForThePlayer += other.HoldersDifferedForThePlayer;
                StacksConfirmed += other.StacksConfirmed;
                StacksDiffered += other.StacksDiffered;
                Differences.AddRange(other.Differences);
                Descriptions += other.Descriptions;
                CharacterUpdates += other.CharacterUpdates;
                CharacterStaleUpdates += other.CharacterStaleUpdates;
            }

            public string Inventory()
            {
                return $"item moves {ItemMoves} applied, {ItemMovesForUnknown} for items not known; {ItemsRemoved} items removed; " +
                    $"pickups {Pickups} applied, {PickupsOutOfDate} out of date, {PickupsForUnknown} for objects not known; " +
                    $"stack sizes {StackUpdates} applied, {StackUpdatesStale} stale, {StackUpdatesOverMax} over the stack's limit, {StackUpdatesForUnknown} for items not known; " +
                    $"holder updates {HolderUpdates} applied, {HolderUpdatesIgnored} left alone; " +
                    $"described again: holder as followed {HoldersConfirmed}, another {HoldersDiffered} ({HoldersDifferedForThePlayer} of them with the player " +
                    $"as a holder before or after); stack as followed {StacksConfirmed}, another {StacksDiffered}";
            }

            public string CharacterSummary()
            {
                return $"{Descriptions} descriptions, {CharacterUpdates} changes to the character applied, {CharacterStaleUpdates} stale";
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
            Console.WriteLine($"  {tally.Inventory()}");
            Console.WriteLine($"  {tally.CharacterSummary()}");

            // The character was described, and has its three vitals.
            Assert.IsTrue(tally.Descriptions > 0);
            Assert.IsNotNull(tally.Character.Health);
            Assert.IsNotNull(tally.Character.Stamina);
            Assert.IsNotNull(tally.Character.Mana);
            Assert.IsNotNull(tally.Character.GetInt(ACE.Entity.Enum.Properties.PropertyInt.Level));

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
            Console.WriteLine($"  {total.Inventory()}");
            Console.WriteLine($"  {total.CharacterSummary()}");
            foreach (var difference in total.Differences.OrderByDescending(difference => difference.StartsWith("PLAYER")).Take(12))
                Console.WriteLine($"  differed: {difference}");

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
                        tally.Character.Reset(BitConverter.ToUInt32(message.Data, 4));
                        tally.EarlyDeletes.Clear();
                    }

                    continue;
                }

                Track(tally, message);
                TrackCharacter(tally, message);
            }

            return tally;
        }

        private static void TrackCharacter(Tally tally, CapturedMessage message)
        {
            var described = tally.Character.Description;
            var version = tally.Character.Version;
            var stale = tally.Character.StaleUpdates;

            tally.Character.Process(new InboundMessage(message.Queue, message.Data));

            if (!ReferenceEquals(described, tally.Character.Description))
                tally.Descriptions++;
            else
                tally.CharacterUpdates += tally.Character.Version - version;

            tally.CharacterStaleUpdates += tally.Character.StaleUpdates - stale;
        }

        /// <summary>
        /// Gives the table one of the messages about who holds an item, and counts what it did with it.
        /// Returns false for any other message.
        /// </summary>
        private static bool TrackInventory(Tally tally, CapturedMessage message)
        {
            var opcode = (GameMessageOpcode)message.Opcode;
            var data = message.Data;
            uint objectId;

            if (opcode == GameMessageOpcode.GameEvent)
            {
                if (data.Length < 20 || !ItemMove.IsItemMove((ACE.Networking.Common.GameEvent.GameEventType)BitConverter.ToUInt32(data, 12)))
                    return false;

                objectId = BitConverter.ToUInt32(data, 16);
            }
            else if (opcode == GameMessageOpcode.PublicUpdateInstanceId)
            {
                objectId = BitConverter.ToUInt32(data, 5);
            }
            else if (opcode == GameMessageOpcode.SetStackSize)
            {
                objectId = BitConverter.ToUInt32(data, 5);
            }
            else if (opcode == GameMessageOpcode.PickupEvent || opcode == GameMessageOpcode.InventoryRemoveObject)
            {
                objectId = BitConverter.ToUInt32(data, 4);
            }
            else
            {
                return false;
            }

            var known = tally.Table.TryGet(objectId, out var before);
            tally.Table.Process(new InboundMessage(message.Queue, data), message.Time);
            var still = tally.Table.TryGet(objectId, out var after);
            var changed = !ReferenceEquals(before, after);

            switch (opcode)
            {
                case GameMessageOpcode.GameEvent:
                    if (known)
                        tally.ItemMoves++;
                    else
                        tally.ItemMovesForUnknown++;
                    break;

                case GameMessageOpcode.InventoryRemoveObject:
                    tally.ItemsRemoved += known && !still ? 1 : 0;
                    break;

                case GameMessageOpcode.PickupEvent:
                    if (!known)
                        tally.PickupsForUnknown++;
                    else if (changed)
                        tally.Pickups++;
                    else
                        tally.PickupsOutOfDate++;
                    break;

                case GameMessageOpcode.SetStackSize:
                    if (!known)
                        tally.StackUpdatesForUnknown++;
                    else if (!changed)
                        tally.StackUpdatesStale++;
                    else if (StackSizeUpdate.TryParse(data, out var stack) && stack.Amount > before.Weenie.MaxStackSize)
                        tally.StackUpdatesOverMax++;
                    else
                        tally.StackUpdates++;
                    break;

                case GameMessageOpcode.PublicUpdateInstanceId:
                    if (known && changed && (before.ContainerId != after.ContainerId || before.WielderId != after.WielderId))
                        tally.HolderUpdates++;
                    else if (known && changed)
                        tally.HolderUpdatesIgnored++;
                    break;
            }

            return true;
        }

        /// <summary>
        /// Gives the table a server message, and counts what it did with it.
        /// </summary>
        private static void Track(Tally tally, CapturedMessage message)
        {
            if (TrackInventory(tally, message))
                return;

            var opcode = (GameMessageOpcode)message.Opcode;
            if (opcode != GameMessageOpcode.PlayerCreate && opcode != GameMessageOpcode.ObjectCreate && opcode != GameMessageOpcode.ObjectDelete &&
                opcode != GameMessageOpcode.UpdatePosition)
                return;

            var where = $"packet {message.Packet} at {message.Time:F3}";
            var objectId = BitConverter.ToUInt32(message.Data, 4);
            var known = tally.Table.TryGet(objectId, out var before);

            // The server describing an object again says where the object is, which checks where the table had followed it to.
            if (opcode == GameMessageOpcode.ObjectCreate && known && ObjectCreate.TryParse(message.Data, out var again) &&
                again.Physics.Sequences.Instance == before.InstanceSequence)
            {
                if (again.Weenie.ContainerId == before.ContainerId && again.Weenie.WielderId == before.WielderId)
                {
                    tally.HoldersConfirmed++;
                }
                else
                {
                    tally.HoldersDiffered++;

                    var player = tally.Table.PlayerId;
                    // A capture that starts in the middle of a session doesn't say which object is the player's.
                    var forPlayer = player != 0 &&
                        (before.ContainerId == player || before.WielderId == player || again.Weenie.ContainerId == player || again.Weenie.WielderId == player);
                    tally.HoldersDifferedForThePlayer += forPlayer ? 1 : 0;

                    tally.Differences.Add((forPlayer ? "PLAYER " : "") + $"{where}: {again.Weenie.Name} 0x{objectId:X8} followed to container 0x{before.ContainerId:X8} wielder 0x{before.WielderId:X8}, " +
                        $"described in container 0x{again.Weenie.ContainerId:X8} wielder 0x{again.Weenie.WielderId:X8}");
                }

                if (again.Weenie.StackSize == before.StackSize)
                    tally.StacksConfirmed++;
                else
                    tally.StacksDiffered++;
            }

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
