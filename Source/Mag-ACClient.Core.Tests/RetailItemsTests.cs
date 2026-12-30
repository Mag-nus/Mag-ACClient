using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Asks the client about every stack merged or split and everything salvaged in retail captures, whether it would send it and with what message,
    /// and about where every piece of jewelry and every shield was put on.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailItemsTests
    {
        private sealed class Totals
        {
            public int Captures;
            public int Merges;
            public int Splits;
            public int Drops;
            public int Salvagings;
            public int SalvagedItems;
            public int Wields;

            /// <summary>
            /// Requests about something that the client wasn't told of, had just been told is gone, or had just used up.
            /// </summary>
            public int Unknown;

            /// <summary>
            /// Jewelry and shields that went elsewhere than a double-click puts them, as when the player drags one to its place.
            /// </summary>
            public readonly List<string> OtherWields = new List<string>();

            public readonly List<string> Failures = new List<string>();

            public void Print()
            {
                Console.WriteLine($"  {Captures} captures: {Merges} merges, {Splits} splits into a pack, {Drops} to the ground and {Salvagings} salvagings of {SalvagedItems} items as the client would send them");
                Console.WriteLine($"  {Wields} pieces of jewelry and shields put where the client would, {OtherWields.Count} elsewhere");
                Console.WriteLine($"  {Unknown} requests about something the client didn't know of");
                Console.WriteLine($"  {Failures.Count} failures");

                foreach (var other in OtherWields.Take(10))
                    Console.WriteLine("  elsewhere: " + other);

                foreach (var failure in Failures.Take(20))
                    Console.WriteLine("  failure: " + failure);
            }
        }

        [TestMethod]
        public void ADropOnOneSide_GoesToThatSide()
        {
            var ring = KnownObject.InShop(1, new WeenieDescription { Name = "Ring", ValidLocations = EquipMask.FingerWear }, 2);

            Assert.AreEqual(EquipMask.FingerWearLeft, WieldRules.GetJewelryStep(ring, [], EquipMask.FingerWearLeft).Location);
            Assert.AreEqual(EquipMask.FingerWearRight, WieldRules.GetJewelryStep(ring, [], EquipMask.FingerWearRight).Location);
            Assert.AreEqual(EquipMask.FingerWearRight, WieldRules.GetJewelryStep(ring, []).Location);
        }

        [TestMethod]
        [DataRow("02-03-2017/Tiderius-playthrough-early-level-pcap-2017-01/pkt_2017-1-3_1483504905_log.pcap", DisplayName = "A new character's loot")]
        [DataRow("02-06-2017/tunziSC_-_pkt_2017-1-25_1485397705_/pkt_2017-1-25_1485397705_log.pcap", DisplayName = "Parts of stacks dropped")]
        public void WhatBecameOfTheItems_IsWhatTheClientWouldAskFor(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            Run(path, totals);

            Console.WriteLine(capture);
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
            Assert.IsTrue(totals.Merges > 0 && totals.Splits + totals.Drops > 0);
        }

        /// <summary>
        /// A wider run, for when the object table or the rules for stacks, salvage or jewelry change: every capture under a folder of the collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void WhatBecameOfTheItems_AcrossAFolderOfCaptures_IsWhatTheClientWouldAskFor()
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
            var character = new CharacterState(TimeProvider.System);
            var hasEntered = false;

            foreach (var message in CaptureMessages.Read(path))
            {
                var data = message.Data;

                if (message.FromServer)
                {
                    ArrivedMessage arrived = message.ToInbound();
                    objects.Process(arrived, message.Time);
                    character.Process(arrived);
                    continue;
                }

                if (message.Opcode == (uint)GameMessageOpcode.CharacterEnterWorld && data.Length >= 8)
                {
                    objects.Reset(BitConverter.ToUInt32(data, 4));
                    character.Reset(BitConverter.ToUInt32(data, 4));
                    hasEntered = true;
                    continue;
                }

                // A capture begun in the middle lacks the character's description.
                if (message.Opcode != (uint)GameMessageOpcode.GameAction || data.Length < 16 || !hasEntered)
                    continue;

                var where = $"{Path.GetFileName(path)}, packet {message.Packet}";

                switch ((GameActionType)BitConverter.ToUInt32(data, 8))
                {
                    case GameActionType.StackableMerge:
                        CheckMerge(objects, data, where, totals);
                        break;

                    case GameActionType.StackableSplitToContainer:
                        CheckSplit(objects, data, where, totals);
                        break;

                    case GameActionType.StackableSplitTo3D:
                        CheckDrop(objects, data, where, totals);
                        break;

                    case GameActionType.CreateTinkeringTool:
                        CheckSalvage(objects, character, data, where, totals);
                        break;

                    case GameActionType.GetAndWieldItem:
                        CheckWield(objects, BitConverter.ToUInt32(data, 12), (EquipMask)BitConverter.ToUInt32(data, 16), where, totals);
                        break;
                }
            }
        }

        private static void CheckMerge(ObjectTable objects, byte[] data, string where, Totals totals)
        {
            var itemId = BitConverter.ToUInt32(data, 12);
            var stackId = BitConverter.ToUInt32(data, 16);
            var amount = BitConverter.ToInt32(data, 20);

            if (!objects.TryGet(itemId, out var item) || !objects.TryGet(stackId, out var stack))
            {
                totals.Unknown++;
                return;
            }

            var problem = StackRules.WhyNotMerged(stack, item, Array.Empty<uint>());

            if (problem == null && StackRules.GetAmountToAdd(stack, item, amount) != amount)
                problem = $"{amount} are too many for a stack of {stack.StackSize}";

            if (Judge(data, new GameActionStackableMerge(itemId, stackId, amount), problem, where, totals))
                totals.Merges++;
        }

        private static void CheckSplit(ObjectTable objects, byte[] data, string where, Totals totals)
        {
            var itemId = BitConverter.ToUInt32(data, 12);
            var containerId = BitConverter.ToUInt32(data, 16);
            var place = BitConverter.ToInt32(data, 20);
            var amount = BitConverter.ToInt32(data, 24);

            if (!objects.TryGet(itemId, out var item) || !objects.TryGet(containerId, out var container))
            {
                totals.Unknown++;
                return;
            }

            var problem = PackRules.WhyNotPlacedIn(objects, container, item, objects.PlayerId, Array.Empty<uint>(), true);

            if (problem == null && (amount < 1 || amount >= StackRules.GetSize(item)))
                problem = $"{amount} of a stack of {item.StackSize}";

            if (Judge(data, new GameActionStackableSplitToContainer(itemId, containerId, place, amount), problem, where, totals))
                totals.Splits++;
        }

        private static void CheckDrop(ObjectTable objects, byte[] data, string where, Totals totals)
        {
            var itemId = BitConverter.ToUInt32(data, 12);
            var amount = BitConverter.ToInt32(data, 16);

            if (!objects.TryGet(itemId, out var item))
            {
                totals.Unknown++;
                return;
            }

            var problem = amount < 1 || amount >= StackRules.GetSize(item) ? $"{amount} of a stack of {item.StackSize}" : null;

            if (Judge(data, new GameActionStackableSplitTo3D(itemId, amount), problem, where, totals))
                totals.Drops++;
        }

        private static void CheckSalvage(ObjectTable objects, CharacterState character, byte[] data, string where, Totals totals)
        {
            var toolId = BitConverter.ToUInt32(data, 12);
            var items = new List<uint>();

            for (var i = 0; i < BitConverter.ToInt32(data, 16); i++)
                items.Add(BitConverter.ToUInt32(data, 20 + i * 4));

            string problem = null;
            var material = MaterialType.Unknown;

            foreach (var id in items)
            {
                // The player asked again before the server had answered.
                if (!objects.TryGet(id, out var item))
                {
                    totals.Unknown++;
                    return;
                }

                if (!PackRules.IsCarried(objects, item, objects.PlayerId))
                    problem ??= $"{item.Name} isn't carried";
                else if (!Salvaging.IsSuitable(item))
                    problem ??= $"{item.Name} isn't suitable";
                else if (material != MaterialType.Unknown && item.Weenie.Material != material && !character.HasOption(CharacterOptions2.SalvageMultiple))
                    problem ??= $"{item.Name} isn't of the first one's material, and the option is off";
                else if (material == MaterialType.Unknown)
                    material = item.Weenie.Material.GetValueOrDefault();
            }

            if (!objects.TryGet(toolId, out var tool) || (tool.Weenie.Type & ItemType.TinkeringTool) == 0)
                problem ??= "the tool isn't one for salvaging";

            if (!Judge(data, new GameActionCreateTinkeringTool(toolId, items), problem, where, totals))
                return;

            totals.Salvagings++;
            totals.SalvagedItems += items.Count;
        }

        /// <summary>
        /// Whether the client's message is the one retail sent, and it would have sent it.
        /// </summary>
        private static bool Judge<T>(byte[] data, in T action, string problem, string where, Totals totals) where T : IGameAction<T>
        {
            var written = RecordingSender.WriteAction(BitConverter.ToUInt32(data, 4), action);

            if (!written.AsSpan().SequenceEqual(data))
                totals.Failures.Add($"{where}: retail sent {Convert.ToHexString(data)} and the client would send {Convert.ToHexString(written)}");
            else if (problem != null)
                totals.Failures.Add($"{where}: the client wouldn't send {T.ActionType}: {problem}");
            else
                return true;

            return false;
        }

        private static void CheckWield(ObjectTable objects, uint itemId, EquipMask location, string where, Totals totals)
        {
            const EquipMask Jewelry = EquipMask.NeckWear | EquipMask.TrinketOne | EquipMask.Sigil | EquipMask.WristWear | EquipMask.FingerWear;

            if ((location & (Jewelry | EquipMask.Shield)) == 0 || !objects.TryGet(itemId, out var item))
                return;

            var wielded = objects.GetWielded(objects.PlayerId);
            var step = (location & Jewelry) != 0 ? WieldRules.GetJewelryStep(item, wielded) : WieldRules.GetNextStep(item, wielded, Array.Empty<uint>(), false);

            if (step.Location == location)
                totals.Wields++;
            else
                totals.OtherWields.Add($"{where}: retail put {item.Name} at {location}, and the client: {step.Problem ?? step.Blocker?.Name ?? step.Location.ToString()}");
        }
    }
}
