using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// Runs the messages a retail server sent on entering the world through their readers.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailWorldMessageTests
    {
        /// <summary>
        /// What one capture showed.
        /// </summary>
        private sealed class World
        {
            public CharacterList Characters;
            public uint EnteredAs;
            public uint PlayerId;
            public PlayerDescription Description;
            public readonly Dictionary<uint, ObjectCreate> Objects = new Dictionary<uint, ObjectCreate>();

            public int ObjectCreates;
            public int ObjectDeletes;
            public int PlayerCreates;
            public int PositionUpdates;
            public int Descriptions;
            public int OwnObjects;
            public int Houses;
            public int WithMovement;
            public int ContentLists;

            /// <summary>
            /// Follows what the character carries, from the client entering the world until it first reports that it has.
            /// </summary>
            public readonly CarriedObjectTracker Carried = new CarriedObjectTracker();

            public bool EnteringWorld;
            public bool PlayerDeleted;
            public double? CarriedArrivedAt;
            public int LoginCompletes;

            /// <summary>
            /// World entries during which the server sent a delete of the player's own object, which the retail client ignores.
            /// </summary>
            public int PlayerDeletes;

            /// <summary>
            /// Follows every object in the capture.
            /// </summary>
            public readonly ObjectTable Table = new ObjectTable(ObjectTracking.All);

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

            // What the retail client sent of its own accord while entering the world.
            public bool MovementStateSeen;
            public bool DescriptionSeen;
            public int MovementStates;
            public int HouseQueries;
            public int AllegianceRequests;
            public double ShortestWait = double.MaxValue;
            public double LongestWait;
        }

        [TestMethod]
        [DataRow("02-01-2017/Asherons-Call-1/pkt_2017-1-29_1485716588_log.pcap")]
        [DataRow("02-01-2017/Asherons-Call-5/pkt_2017-1-31_1485861182_log.pcap")]
        [DataRow("02-01-2017/baron-of-colier-random-last-day/pkt_2017-1-30_1485816047_log.pcap")]
        public void EveryWorldEntryMessage_Parses(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var world = new World();

            foreach (var message in CaptureMessages.Read(path))
            {
                if (message.FromServer)
                    CheckServerMessage(world, message, strict: true);
                else
                    CheckClientMessage(world, message);
            }

            Console.WriteLine($"{capture}: {world.ObjectCreates} object creates ({world.WithMovement} with movement, {world.Houses} with house restrictions), " +
                $"{world.ObjectDeletes} deletes, {world.PositionUpdates} position updates, {world.PlayerCreates} player creates, {world.Descriptions} descriptions, " +
                $"{world.ContentLists} lists of contents");

            Console.WriteLine($"  login complete: {world.LoginCompletes} world entries, each reported with everything the character carried there, " +
                $"{world.ShortestWait:F1} to {world.LongestWait:F1} s after the last of it arrived; {world.PlayerDeletes} had a delete of the player's own object");

            Console.WriteLine($"  sent while entering: {world.MovementStates} movement states, each rebuilt byte for byte from the character's object create, " +
                $"{world.HouseQueries} house queries, {world.AllegianceRequests} allegiance requests");

            Console.WriteLine($"  object table: {world.Table.Count} objects at the end, {world.MostObjects} at most; position updates {world.MovesApplied} applied, " +
                $"{world.MovesOutOfDate} out of date, {world.MovesForUnknown} for objects not known; deletes {world.DeletesApplied} applied, {world.DeletesIgnored} ignored, " +
                $"{world.DeletesForUnknown} for objects not known; {world.DeletedOnArrival} objects deleted as they were created; " +
                $"{world.Table.WaitingCount} messages still waiting for their object");

            Assert.IsTrue(world.LoginCompletes > 0);
            Assert.IsTrue(world.ContentLists > 0);

            // Every world entry has one movement state and one house query, and an allegiance request before and after the description.
            Assert.AreEqual(world.LoginCompletes, world.MovementStates);
            Assert.AreEqual(world.LoginCompletes, world.HouseQueries);
            Assert.IsTrue(world.AllegianceRequests >= world.LoginCompletes * 2);

            Assert.IsTrue(world.ObjectCreates > 500);
            Assert.IsTrue(world.PositionUpdates > 100);
            Assert.IsTrue(world.PlayerCreates > 0);
            Assert.AreEqual(world.PlayerCreates, world.Descriptions);
            Assert.AreEqual(world.PlayerCreates, world.OwnObjects, "Each world session creates the player's own object.");
        }

        /// <summary>
        /// A wider run, for when a reader changes: every capture under a folder of the capture collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void WorldEntryMessages_AcrossAFolderOfCaptures_Parse()
        {
            var folder = Environment.GetEnvironmentVariable("ACE_CAPTURE_SWEEP");
            if (string.IsNullOrEmpty(folder))
                Assert.Inconclusive("ACE_CAPTURE_SWEEP isn't set.");

            var path = CaptureMessages.Find(folder);
            if (path == null)
                Assert.Inconclusive($"Folder not found: {folder}");

            var limit = int.TryParse(Environment.GetEnvironmentVariable("ACE_CAPTURE_SWEEP_LIMIT"), out var parsed) ? parsed : int.MaxValue;
            var files = System.IO.Directory.EnumerateFiles(path, "*.pcap", System.IO.SearchOption.AllDirectories).OrderBy(file => file, StringComparer.Ordinal).Take(limit).ToList();

            var total = new World();
            var failures = new List<string>();

            foreach (var file in files)
            {
                var world = new World();
                try
                {
                    foreach (var message in CaptureMessages.Read(file))
                    {
                        if (message.FromServer)
                            CheckServerMessage(world, message, strict: false);
                        else
                            CheckClientMessage(world, message);
                    }
                }
                catch (AssertFailedException failure)
                {
                    failures.Add($"{file.Substring(path.Length)}: {failure.Message.Replace("\r", "").Replace("\n", " | ")}");
                }
                catch (System.IO.InvalidDataException)
                {
                    // Not a capture this reader knows.
                    continue;
                }

                total.ObjectCreates += world.ObjectCreates;
                total.ObjectDeletes += world.ObjectDeletes;
                total.PositionUpdates += world.PositionUpdates;
                total.PlayerCreates += world.PlayerCreates;
                total.Descriptions += world.Descriptions;
                total.Houses += world.Houses;
                total.WithMovement += world.WithMovement;
                total.ContentLists += world.ContentLists;
                total.LoginCompletes += world.LoginCompletes;
                total.PlayerDeletes += world.PlayerDeletes;
                total.MovesApplied += world.MovesApplied;
                total.MovesOutOfDate += world.MovesOutOfDate;
                total.MovesForUnknown += world.MovesForUnknown;
                total.DeletesApplied += world.DeletesApplied;
                total.DeletesIgnored += world.DeletesIgnored;
                total.DeletesForUnknown += world.DeletesForUnknown;
                total.DeletedOnArrival += world.DeletedOnArrival;
                total.MostObjects = Math.Max(total.MostObjects, world.MostObjects);
                total.MovementStates += world.MovementStates;
                total.HouseQueries += world.HouseQueries;
                total.AllegianceRequests += world.AllegianceRequests;
                total.ShortestWait = Math.Min(total.ShortestWait, world.ShortestWait);
                total.LongestWait = Math.Max(total.LongestWait, world.LongestWait);
            }

            Console.WriteLine($"{files.Count} captures: {total.ObjectCreates} object creates ({total.WithMovement} with movement, {total.Houses} with house restrictions), " +
                $"{total.ObjectDeletes} deletes, {total.PositionUpdates} position updates, {total.PlayerCreates} player creates, {total.Descriptions} descriptions, " +
                $"{total.ContentLists} lists of contents");

            Console.WriteLine($"  login complete: {total.LoginCompletes} world entries, each reported with everything the character carried there, " +
                $"{total.ShortestWait:F1} to {total.LongestWait:F1} s after the last of it arrived; {total.PlayerDeletes} had a delete of the player's own object");

            Console.WriteLine($"  sent while entering: {total.MovementStates} movement states, each rebuilt byte for byte from the character's object create, " +
                $"{total.HouseQueries} house queries, {total.AllegianceRequests} allegiance requests");

            Console.WriteLine($"  object table: at most {total.MostObjects} objects in one capture; position updates {total.MovesApplied} applied, " +
                $"{total.MovesOutOfDate} out of date, {total.MovesForUnknown} for objects not known; deletes {total.DeletesApplied} applied, {total.DeletesIgnored} ignored, " +
                $"{total.DeletesForUnknown} for objects not known; {total.DeletedOnArrival} objects deleted as they were created");

            foreach (var failure in failures.Take(40))
                Console.WriteLine(failure);

            Assert.AreEqual(0, failures.Count, "Some captures have messages the readers refuse.");
        }

        private static void CheckClientMessage(World world, CapturedMessage message)
        {
            if (message.Opcode == (uint)GameMessageOpcode.CharacterEnterWorld && message.Data.Length >= 8)
            {
                world.EnteredAs = BitConverter.ToUInt32(message.Data, 4);
                world.PlayerId = 0;

                world.Carried.Start(world.EnteredAs);
                world.Table.Reset(world.EnteredAs);
                world.EnteringWorld = true;
                world.PlayerDeleted = false;
                world.CarriedArrivedAt = null;
                world.MovementStateSeen = false;
                world.DescriptionSeen = false;
                world.Objects.Remove(world.EnteredAs);
                return;
            }

            if (world.EnteringWorld && message.Opcode == (uint)GameMessageOpcode.GameAction && message.Data.Length >= 12)
                CheckWorldEntryAction(world, message);

            // The retail client's first login complete of a world session.
            // It sends more, one after each portal, when what the character carries has changed in ways the tracker doesn't follow.
            var loginComplete = message.Opcode == (uint)GameMessageOpcode.GameAction && message.Data.Length >= 12 &&
                BitConverter.ToUInt32(message.Data, 8) == (uint)GameActionType.LoginComplete;

            if (!loginComplete || !world.EnteringWorld)
                return;

            var where = $"packet {message.Packet} at {message.Time:F3}";
            Assert.IsTrue(world.Carried.WhenAllArrivedAsync().IsCompletedSuccessfully,
                $"{where}: the retail client reported in while {world.Carried.CountMissing()} objects the tracker waits for hadn't arrived.");

            var wait = message.Time - world.CarriedArrivedAt.Value;
            world.ShortestWait = Math.Min(world.ShortestWait, wait);
            world.LongestWait = Math.Max(world.LongestWait, wait);
            world.LoginCompletes++;

            world.Carried.Stop();
            world.EnteringWorld = false;
        }

        /// <summary>
        /// Gives the object table a server message, and counts what it did with it.
        /// </summary>
        private static void TrackObjects(World world, CapturedMessage message, string where)
        {
            var opcode = (GameMessageOpcode)message.Opcode;
            if (message.Data.Length < 8 || (opcode != GameMessageOpcode.PlayerCreate && opcode != GameMessageOpcode.ObjectCreate &&
                opcode != GameMessageOpcode.ObjectDelete && opcode != GameMessageOpcode.UpdatePosition))
                return;

            var objectId = BitConverter.ToUInt32(message.Data, 4);
            var known = world.Table.TryGet(objectId, out var before);

            world.Table.Process(new InboundMessage(message.Queue, message.Data), message.Time);

            var still = world.Table.TryGet(objectId, out var after);
            world.MostObjects = Math.Max(world.MostObjects, world.Table.Count);

            if (opcode == GameMessageOpcode.UpdatePosition)
            {
                if (!known)
                    world.MovesForUnknown++;
                else if (ReferenceEquals(before, after))
                    world.MovesOutOfDate++;
                else
                {
                    Assert.IsTrue(PositionUpdate.TryParse(message.Data, out var update), where);
                    Assert.AreEqual(update.Position, after.Position, $"{where}: the table has another position than the update gave.");
                    world.MovesApplied++;
                }
            }
            else if (opcode == GameMessageOpcode.ObjectDelete)
            {
                // A delete that removed nothing may be waiting for a creation that hasn't arrived.
                if (!known || still)
                    world.EarlyDeletes[objectId] = message.Time;

                if (!known)
                    world.DeletesForUnknown++;
                else if (still)
                    world.DeletesIgnored++;
                else
                    world.DeletesApplied++;
            }
            else if (opcode == GameMessageOpcode.ObjectCreate && !still)
            {
                // Retail servers send the delete of a short-lived object, such as an arrow that hits at once, just ahead of its create.
                // The delete waits for the object and removes it as soon as it is created, as it does in the retail client.
                Assert.IsTrue(world.EarlyDeletes.TryGetValue(objectId, out var deletedAt) && message.Time - deletedAt <= 25,
                    $"{where}: an object create left no object in the table, and no delete had come for it.");
                world.DeletedOnArrival++;
            }
        }

        /// <summary>
        /// What the retail client sends of its own accord between entering the world and reporting in.
        /// The writers must reproduce it from what the server had sent by then.
        /// </summary>
        private static void CheckWorldEntryAction(World world, CapturedMessage message)
        {
            var where = $"packet {message.Packet} at {message.Time:F3}";
            var sequence = BitConverter.ToUInt32(message.Data, 4);

            switch ((GameActionType)BitConverter.ToUInt32(message.Data, 8))
            {
                // The first movement state: standing still, at the place and with the sequences of the character's own object create.
                case GameActionType.MoveToState:
                    if (world.MovementStateSeen)
                        break;

                    world.MovementStateSeen = true;
                    Assert.IsTrue(world.Objects.TryGetValue(world.EnteredAs, out var self), $"{where}: a movement state before the character's own object had arrived.");

                    var buffer = new byte[MovementMessages.MoveToStateLength];
                    var length = MovementMessages.WriteStandingStill(buffer, sequence, self.Physics.Position, self.Physics.Sequences, isGrounded: false);
                    Assert.IsTrue(message.Data.AsSpan().SequenceEqual(buffer.AsSpan(0, length)), $"{where}: the writer's movement state differs from the retail client's.");
                    world.MovementStates++;
                    break;

                case GameActionType.HouseQuery:
                    Assert.AreEqual(12, message.Data.Length, where);
                    Assert.IsTrue(world.DescriptionSeen && world.Objects.ContainsKey(world.EnteredAs), $"{where}: a house query before the description could be handled.");
                    world.HouseQueries++;
                    break;

                // The ones the client sends by itself ask for updates.
                // One that turns them off is the player closing the allegiance panel.
                case GameActionType.AllegianceUpdateRequest:
                    Assert.AreEqual(16, message.Data.Length, where);
                    if (BitConverter.ToUInt32(message.Data, 12) == 1)
                        world.AllegianceRequests++;
                    break;
            }
        }

        /// <summary>
        /// Gives the tracker a server message, and notes when everything the character carries had first arrived.
        /// </summary>
        private static void TrackCarried(World world, CapturedMessage message, string where)
        {
            if (!world.EnteringWorld)
                return;

            Assert.IsTrue(world.Carried.Process(new InboundMessage(message.Queue, message.Data)), $"{where}: the tracker couldn't read a list of what is carried.");

            if (!world.CarriedArrivedAt.HasValue && world.Carried.WhenAllArrivedAsync().IsCompletedSuccessfully)
                world.CarriedArrivedAt = message.Time;
        }

        /// <param name="strict">Whether the capture is known to hold whole sessions, so that what a session must have can be checked too.</param>
        private static void CheckServerMessage(World world, CapturedMessage message, bool strict)
        {
            var data = message.Data.AsSpan();
            var where = $"packet {message.Packet} at {message.Time:F3}";

            TrackCarried(world, message, where);
            TrackObjects(world, message, where);

            switch ((GameMessageOpcode)message.Opcode)
            {
                case GameMessageOpcode.CharacterList:
                    CharacterList.TryParse(data, out world.Characters);
                    break;

                case GameMessageOpcode.PlayerCreate:
                    Assert.IsTrue(PlayerCreate.TryParse(data, out var player), $"{where}: the player create doesn't parse.");
                    Assert.AreEqual(8, data.Length, where);
                    world.PlayerCreates++;
                    world.PlayerId = player.ObjectId;

                    if (strict)
                        Assert.AreEqual(world.EnteredAs, player.ObjectId, $"{where}: the player isn't the character the client entered as.");
                    break;

                case GameMessageOpcode.ObjectCreate:
                    CheckObjectCreate(world, data, where, strict);
                    break;

                case GameMessageOpcode.ObjectDelete:
                    Assert.IsTrue(ObjectDelete.TryParse(data, out var deleted), $"{where}: the object delete doesn't parse.");
                    Assert.AreEqual(12, data.Length, where);
                    world.ObjectDeletes++;

                    // retail: a delete of the player's own object is ignored (SmartBox::HandleDeleteObject).
                    if (deleted.ObjectId != world.EnteredAs)
                        world.Objects.Remove(deleted.ObjectId);

                    if (world.EnteringWorld && deleted.ObjectId == world.EnteredAs && !world.PlayerDeleted)
                    {
                        world.PlayerDeleted = true;
                        world.PlayerDeletes++;
                    }
                    break;

                case GameMessageOpcode.UpdatePosition:
                    Assert.IsTrue(PositionUpdate.TryParse(data, out var update, out var length), $"{where}: the position update doesn't parse.");
                    Assert.AreEqual(data.Length, length, $"{where}: the position update has bytes left over.");
                    Assert.AreEqual(1.0, update.Position.Orientation.Length(), 0.01, $"{where}: the orientation isn't a rotation.");
                    world.PositionUpdates++;
                    break;

                case GameMessageOpcode.GameEvent:
                    if (data.Length < 16)
                        break;

                    var type = (GameEventType)BitConverter.ToUInt32(message.Data, 12);
                    if (type == GameEventType.PlayerDescription)
                        CheckDescription(world, data, where, strict);

                    if (type == GameEventType.ViewContents)
                    {
                        Assert.IsTrue(ContainerContents.TryParse(data, out var contents, out var read), $"{where}: the list of contents doesn't parse.");
                        Assert.AreEqual(data.Length, read, $"{where}: the list of contents has bytes left over.");
                        Assert.AreNotEqual(0u, contents.ContainerId, where);
                        world.ContentLists++;
                    }
                    break;
            }
        }

        private static void CheckObjectCreate(World world, ReadOnlySpan<byte> data, string where, bool strict)
        {
            Assert.IsTrue(ObjectCreate.TryParse(data, out var created, out var length), $"{where}: the object create doesn't parse.");
            Assert.AreEqual(data.Length, length, $"{where}: the object create of {created.Weenie.Name} has bytes left over.");
            world.ObjectCreates++;
            world.Objects[created.ObjectId] = created;

            Assert.AreNotEqual(0u, created.ObjectId, where);
            Assert.IsNotNull(created.Weenie.Name, where);
            Assert.AreNotEqual(0u, created.Weenie.ClassId, where);
            Assert.AreEqual(0x06000000u, created.Weenie.IconId & 0xFF000000, where);

            var physics = created.Physics;
            if ((physics.Flags & PhysicsDescriptionFlag.CSetup) != 0)
                Assert.AreEqual(0x02000000u, physics.SetupId & 0xFF000000, where);

            if ((physics.Flags & PhysicsDescriptionFlag.Position) != 0)
            {
                Assert.AreNotEqual(0u, physics.Position.Cell, where);
                Assert.AreEqual(1.0, physics.Position.Orientation.Length(), 0.01, $"{where}: the orientation isn't a rotation.");
            }

            foreach (var change in created.Appearance.SubPalettes)
                Assert.AreEqual(0x04000000u, change.PaletteId & 0xFF000000, where);

            foreach (var change in created.Appearance.TextureChanges)
                Assert.AreEqual(0x05000000u, change.NewTextureId & 0xFF000000, where);

            foreach (var change in created.Appearance.AnimPartChanges)
                Assert.AreEqual(0x01000000u, change.PartId & 0xFF000000, where);

            if (!physics.Movement.IsEmpty)
                world.WithMovement++;

            if (created.Weenie.HouseRestrictions != null)
                world.Houses++;

            if (created.ObjectId != world.PlayerId || world.PlayerId == 0)
                return;

            world.OwnObjects++;
            Assert.IsTrue((created.Weenie.ObjectFlags & ObjectDescriptionFlag.Player) != 0, $"{where}: the player's own object isn't marked as a player.");

            if (!strict || world.Characters == null)
                return;

            var name = world.Characters.Characters.Single(character => character.Id == created.ObjectId).Name;
            Assert.AreEqual(name, created.Weenie.Name.TrimStart('+'), $"{where}: the player's object has another name than the character list gave.");
        }

        private static void CheckDescription(World world, ReadOnlySpan<byte> data, string where, bool strict)
        {
            world.DescriptionSeen = true;
            Assert.IsTrue(PlayerDescription.TryParse(data, out var description, out var length), $"{where}: the player description doesn't parse.");
            Assert.AreEqual(data.Length, length, $"{where}: the player description has bytes left over.");
            world.Descriptions++;
            world.Description = description;

            Assert.AreEqual(WeenieType.Creature, description.WeenieType, where);
            Assert.IsTrue(description.Ints.ContainsKey(ACE.Entity.Enum.Properties.PropertyInt.Level), where);
            Assert.IsTrue(description.Strength.HasValue && description.Self.HasValue && description.Health.HasValue && description.Mana.HasValue, where);
            Assert.IsTrue(description.Health.Value.Current > 0, where);
            Assert.IsTrue(description.Skills.Count >= 10 && description.Skills.Count <= 60, $"{where}: {description.Skills.Count} skills.");
            Assert.IsTrue(description.Skills.ContainsKey(Skill.MeleeDefense), where);

            foreach (var skill in description.Skills.Values)
                Assert.IsTrue(skill.Advancement >= SkillAdvancementClass.Inactive && skill.Advancement <= SkillAdvancementClass.Specialized, where);

            var bars = description.Options.SpellBars.Count;
            Assert.IsTrue(bars == 1 || bars == 5 || bars == 7 || bars == 8, where);

            foreach (var entry in description.Inventory)
                Assert.IsTrue(entry.Kind >= ContainerType.NonContainer && entry.Kind <= ContainerType.Foci, where);

            foreach (var entry in description.Equipped)
                Assert.AreNotEqual(EquipMask.None, entry.Location, where);

            if (strict)
                Assert.AreEqual(world.EnteredAs, description.ObjectId, where);

            Console.WriteLine($"  description: level {description.Ints[ACE.Entity.Enum.Properties.PropertyInt.Level]}, {description.Ints.Count} ints, {description.Skills.Count} skills, " +
                $"{description.Spells.Count} spells, {(description.Enchantments == null ? 0 : description.Enchantments.Multiplicative.Count + description.Enchantments.Additive.Count)} enchantments, " +
                $"{description.Options.Shortcuts.Count} shortcuts, {bars} spell bars, {description.Options.GameplayOptions.Length} bytes of gameplay options, " +
                $"{description.Inventory.Count} carried, {description.Equipped.Count} worn");
        }
    }
}
