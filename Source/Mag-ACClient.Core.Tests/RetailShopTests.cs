using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Makes every purchase and sale in retail captures as the client would: with what message, and for how much money.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailShopTests
    {
        // The answer to every purchase and sale in the captures came sooner than this, in seconds.
        private const double AnsweredWithin = 2;

        private sealed class Totals
        {
            public int Captures;
            public int Purchases;
            public int Sales;

            /// <summary>
            /// Those the server refused, all or in part, and those of something that the client wouldn't offer. The server took none of the latter.
            /// </summary>
            public int Refused;
            public int NotOffered;

            public int RightPrices;

            public readonly List<string> Failures = new List<string>();

            public void Print()
            {
                Console.WriteLine($"  {Captures} captures: {Purchases} purchases and {Sales} sales rebuilt byte for byte");
                Console.WriteLine($"  {RightPrices} at the price the client works out, {Refused} refused by the server, {NotOffered} the client wouldn't ask for");
                Console.WriteLine($"  {Failures.Count} failures");
            }
        }

        /// <summary>
        /// A purchase or a sale that is waiting for its answer.
        /// </summary>
        private sealed class Request
        {
            public string Where;
            public double SentAt;
            public int MoneyBefore;

            /// <summary>
            /// What the character's money is to change by, or null when that isn't known.
            /// </summary>
            public long? Change;

            public bool IsRefused;
        }

        [TestMethod]
        [DataRow("02-05-2017/The-Scuba-Squad-02-05-2017-Random-Logs/pkt_2017-1-27_1485528236_log.pcap")]
        public void EveryPurchaseAndSale_IsOneTheClientWouldMake(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            Run(path, totals);

            Console.WriteLine(capture);
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
            Assert.IsTrue(totals.Purchases > 0 && totals.Sales > 0 && totals.RightPrices > 0);
        }

        /// <summary>
        /// A wider run, for when the object table or the rules for a shop change: every capture under a folder of the capture collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void PurchasesAndSales_AcrossAFolderOfCaptures_AreOnesTheClientWouldMake()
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
            var character = new CharacterState();
            GameEventApproachVendor? shop = null;
            Request pending = null;

            foreach (var message in CaptureMessages.Read(path))
            {
                var data = message.Data;

                if (message.FromServer)
                {
                    if (pending != null && message.Time - pending.SentAt > AnsweredWithin)
                        Finish(ref pending, character, totals);

                    ArrivedMessage arrived = message.ToInbound();
                    objects.Process(arrived, message.Time);
                    character.Process(arrived);

                    if (arrived.TryReadEvent(out GameEventApproachVendor shown))
                        shop = shown;
                    else if (pending != null && (arrived.TryReadEvent(out GameEventCommunicationTransientString _) || arrived.TryReadEvent(out GameEventInventoryServerSaveFailed _)))
                        pending.IsRefused = true;

                    continue;
                }

                if (message.Opcode == (uint)GameMessageOpcode.CharacterEnterWorld && data.Length >= 8)
                {
                    var playerId = BitConverter.ToUInt32(data, 4);
                    objects.Reset(playerId);
                    character.Reset(playerId);
                    shop = null;
                    pending = null;
                    continue;
                }

                if (message.Opcode != (uint)GameMessageOpcode.GameAction || data.Length < 24)
                    continue;

                var type = (GameActionType)BitConverter.ToUInt32(data, 8);
                if (type != GameActionType.Buy && type != GameActionType.Sell)
                    continue;

                Finish(ref pending, character, totals);

                // A capture begun in the middle may lack the shop.
                if (shop is not GameEventApproachVendor open || open.VendorId != BitConverter.ToUInt32(data, 12))
                    continue;

                var where = $"{Path.GetFileName(path)}, packet {message.Packet}";
                var change = type == GameActionType.Buy ? CheckPurchase(open, data, where, totals) : CheckSale(open, objects, data, where, totals);

                pending = new Request { Where = where, SentAt = message.Time, MoneyBefore = character.GetInt(PropertyInt.CoinValue) ?? -1, Change = change };
            }
        }

        /// <returns>What the character's money is to change by, or null when that isn't known.</returns>
        private static long? CheckPurchase(in GameEventApproachVendor shop, byte[] data, string where, Totals totals)
        {
            var bought = ReadItems(data);
            var cost = 0L;

            foreach (var item in bought)
            {
                var sold = shop.Items.FirstOrDefault(other => other.ObjectId == item.ObjectId);
                if (sold.Description is not WeenieDescription description)
                    return null;

                cost += ShopRules.GetCost(shop.Profile, KnownObject.InShop(item.ObjectId, description, shop.VendorId), item.Amount);
            }

            if (Compare(new GameActionBuy(shop.VendorId, bought, shop.Profile.CurrencyClassId), data, where, totals))
                totals.Purchases++;

            return shop.Profile.CurrencyClassId == 0 ? -cost : null;
        }

        private static long? CheckSale(in GameEventApproachVendor shop, ObjectTable objects, byte[] data, string where, Totals totals)
        {
            var sold = new List<ItemProfile>();
            var payment = 0L;
            var asked = ReadItems(data);

            foreach (var item in asked)
            {
                if (!objects.TryGet(item.ObjectId, out var known))
                    return null;

                if (ShopRules.WhyNotTaken(shop.Profile, known) != null)
                {
                    totals.NotOffered++;
                    return null;
                }

                // The retail client sells from a list, with a stack's size, or a single thing by itself, which it always sends as one.
                // This client does the first.
                var isSingle = asked.Count == 1 && item.Amount == 1;

                sold.Add(new ItemProfile(isSingle ? 1 : ShopRules.GetAmount(known), item.ObjectId));
                payment += ShopRules.GetPayment(shop.Profile, known);
            }

            if (Compare(new GameActionSell(shop.VendorId, sold), data, where, totals))
                totals.Sales++;

            return payment;
        }

        /// <summary>
        /// Compares the money with what it was to be, once the request has been answered.
        /// </summary>
        private static void Finish(ref Request pending, CharacterState character, Totals totals)
        {
            if (pending == null)
                return;

            var change = (character.GetInt(PropertyInt.CoinValue) ?? -1) - pending.MoneyBefore;

            if (pending.IsRefused)
                totals.Refused++;
            else if (pending.Change == change)
                totals.RightPrices++;
            else if (pending.Change != null && pending.MoneyBefore >= 0)
                totals.Failures.Add($"{pending.Where}: the money was to change by {pending.Change} and changed by {change}");

            pending = null;
        }

        private static List<ItemProfile> ReadItems(byte[] data)
        {
            var items = new List<ItemProfile>();

            for (var i = 0; i < BitConverter.ToInt32(data, 16); i++)
                items.Add(new ItemProfile(BitConverter.ToInt32(data, 20 + i * 8), BitConverter.ToUInt32(data, 24 + i * 8)));

            return items;
        }

        private static bool Compare<T>(in T ours, byte[] theirs, string where, Totals totals) where T : IGameAction<T>
        {
            var written = RecordingSender.WriteAction(BitConverter.ToUInt32(theirs, 4), ours);
            if (written.AsSpan().SequenceEqual(theirs))
                return true;

            totals.Failures.Add($"{where}: retail sent {Convert.ToHexString(theirs)} and the client would send {Convert.ToHexString(written)}");
            return false;
        }
    }
}
