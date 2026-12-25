using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Runs the trades in retail captures through the client.
    /// What a retail server sent about a trade goes to a client in the world of the network tests' scripted server, and each time the capture's
    /// player accepted, the client accepts too and what it sends is compared with what the retail client sent.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailTradeTests
    {
        private const uint Character = TestWorld.Character;

        /// <summary>
        /// An acceptance with a trade nobody set up in it: no partner, a stamp of -1, and nothing else.
        /// It goes out when the trade window's lists don't have as many items as the trade that is sent back.
        /// </summary>
        // retail: gmSecureTradeUI::AcceptTheTrade, ClientTradeSystem::NotifyServerThatTradeIsOutOfSync, Trade::Trade
        private const string OutOfSync = "00000000" + "000000000000F0BF" + "00000000" + "00000000" + "00000000" + "00000000" + "00000000" + "00000000";

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        /// <summary>
        /// What the captures had, and what the client made of it.
        /// </summary>
        private sealed class Totals
        {
            public int Captures;
            public int CapturesWithATrade;

            /// <summary>
            /// The server's trade events, by <see cref="TradeUpdateKind"/>.
            /// </summary>
            public readonly int[] Events = new int[Enum.GetValues<TradeUpdateKind>().Length];

            public int Deaths;

            /// <summary>
            /// The other players the server described, and those of them that using doesn't open a trade with.
            /// </summary>
            public int Players;
            public int PlayersNotTradedWith;

            /// <summary>
            /// The reasons the server gave for closing a trade, apart for the closes that came after the capture's own player closed it.
            /// </summary>
            public readonly SortedDictionary<string, int> Closes = new SortedDictionary<string, int>(StringComparer.Ordinal);

            /// <summary>
            /// The resets that name nobody and those that name a player, apart for the resets that came straight after an acceptance, which is
            /// where a trade that went through has one.
            /// </summary>
            public readonly SortedDictionary<string, int> Resets = new SortedDictionary<string, int>(StringComparer.Ordinal);

            /// <summary>
            /// Acceptances the client sent as the retail client did, and those the retail client sent to say that its window was out of sync.
            /// </summary>
            public int Acceptances;
            public int OutOfSyncNotices;

            public readonly List<string> Failures = new List<string>();

            public void Print()
            {
                Console.WriteLine($"  {Captures} captures, {CapturesWithATrade} with a trade; {Deaths} deaths read");
                Console.WriteLine($"  other players: {Players}, of which {PlayersNotTradedWith} aren't traded with when used");
                Console.WriteLine("  events: " + string.Join(", ", Enum.GetValues<TradeUpdateKind>().Select(kind => $"{kind} {Events[(int)kind]}")));
                Console.WriteLine("  resets: " + string.Join(", ", Resets.Select(pair => $"{pair.Key} x{pair.Value}")));
                Console.WriteLine("  closes: " + string.Join(", ", Closes.Select(pair => $"{pair.Key} x{pair.Value}")));
                Console.WriteLine($"  acceptances: {Acceptances} sent as retail sent them, {OutOfSyncNotices} out-of-sync notices, {Failures.Count} failures");
            }
        }

        [TestMethod]
        [DataRow("02-02-2017/CatDevnull-01-30-2107-Aerbax-Citadel/pkt_2017-1-30_1485844148_log.pcap")]
        [DataRow("02-03-2017/Tiderius-playthrough-early-level-pcap-2017-01/pkt_2017-1-3_1483504905_log.pcap")]
        [DataRow("02-03-2017/pcaps-20170203071513/pkt_2017-1-26_1485458004_log.pcap")]
        [DataRow("02-03-2017/pcaps2-20170203071709/pkt_2017-1-28_1485598252_log.pcap")]
        public async Task EveryAcceptance_IsWhatTheRetailClientSent(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            await RunAsync(path, totals);

            Console.WriteLine(capture);
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
            Assert.IsTrue(totals.Acceptances > 0);
            Assert.AreEqual(0, totals.PlayersNotTradedWith);
        }

        /// <summary>
        /// A wider run, for when the reader or the trade changes: every capture under a folder of the capture collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public async Task Trades_AcrossAFolderOfCaptures_AreAcceptedAsRetailDid()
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
                    await RunAsync(file, totals);
                }
                catch (InvalidDataException)
                {
                    // A capture that isn't a whole session, which the transport tests account for.
                }
                catch (AssertFailedException exception)
                {
                    totals.Failures.Add($"{Path.GetFileName(file)}: {exception.Message}");
                }
            }

            Console.WriteLine($"{files.Count} files");
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
        }

        private static async Task RunAsync(string path, Totals totals)
        {
            totals.Captures++;

            var messages = TradeMessagesOf(path, totals);
            if (!messages.Any(message => message.FromServer))
                return;

            totals.CapturesWithATrade++;
            await ReplayAsync(Path.GetFileName(path), messages, totals);
        }

        /// <summary>
        /// A capture's messages about trades, in the order they crossed the wire: the server's trade events, each acceptance the client sent, and
        /// each time the client entered the world, which is when it starts with no trade.
        /// Every trade event, and every word of the character's death, must read.
        /// </summary>
        private static List<CapturedMessage> TradeMessagesOf(string path, Totals totals)
        {
            var kept = new List<CapturedMessage>();
            uint player = 0;
            var playerClosed = false;
            var afterAnAcceptance = false;

            foreach (var message in CaptureMessages.Read(path))
            {
                var data = message.Data;
                if (data.Length < 4)
                    continue;

                var opcode = (GameMessageOpcode)message.Opcode;

                if (!message.FromServer)
                {
                    var action = opcode == GameMessageOpcode.GameAction && data.Length >= 12 ? (GameActionType)BitConverter.ToUInt32(data, 8) : 0;

                    if (action == GameActionType.CloseTradeNegotiations)
                        playerClosed = true;

                    if (action == GameActionType.AcceptTrade && data.Length >= 16 || opcode == GameMessageOpcode.CharacterEnterWorld)
                        kept.Add(message);

                    continue;
                }

                if (opcode == GameMessageOpcode.PlayerCreate && data.Length >= 8)
                    player = BitConverter.ToUInt32(data, 4);

                if (opcode == GameMessageOpcode.ObjectCreate && WholeMessage.TryRead(data, out GameMessageObjectCreate created)
                    && (created.Weenie.ObjectFlags & ObjectDescriptionFlag.Player) != 0 && created.ObjectId != player)
                {
                    totals.Players++;

                    // retail: ItemHolder::DetermineUseResult, where anything loose is picked up, and what can be used is.
                    if ((created.Weenie.ObjectFlags & ObjectDescriptionFlag.Stuck) == 0 || ((created.Weenie.Usable ?? Usable.Undef) & Usable.No) == 0)
                        totals.PlayersNotTradedWith++;
                }

                if (opcode != GameMessageOpcode.GameEvent || data.Length < 16)
                    continue;

                var type = (GameEventType)BitConverter.ToUInt32(data, 12);
                var where = $"{Path.GetFileName(path)}, packet {message.Packet}: {Convert.ToHexString(data)}";

                if (type == GameEventType.VictimNotification)
                {
                    Assert.IsTrue(WholeMessage.TryReadEvent(data, out GameEventVictimNotification death) && death.Text.Length > 0, where);
                    totals.Deaths++;
                }
                else if (IsTradeUpdate(type))
                {
                    Assert.IsTrue(TradeUpdate.TryRead(message.ToInbound(), out var update), where);
                    Assert.AreEqual(LengthOf(update.Kind), data.Length, where);
                    totals.Events[(int)update.Kind]++;
                    kept.Add(message);

                    if (update.Kind == TradeUpdateKind.Reset)
                    {
                        var reset = $"{(update.SourceId == 0 ? "by nobody" : "by a player")} {(afterAnAcceptance ? "after an acceptance" : "otherwise")}";
                        totals.Resets[reset] = totals.Resets.GetValueOrDefault(reset) + 1;
                    }
                    else if (update.Kind == TradeUpdateKind.Closed)
                    {
                        var close = $"0x{(uint)update.Reason:X} {(playerClosed ? "after the player closed" : "unasked")}";
                        totals.Closes[close] = totals.Closes.GetValueOrDefault(close) + 1;
                    }

                    if (update.Kind == TradeUpdateKind.Closed || update.Kind == TradeUpdateKind.Registered)
                        playerClosed = false;

                    afterAnAcceptance = update.Kind == TradeUpdateKind.Accepted;
                }
            }

            return kept;
        }

        private static bool IsTradeUpdate(GameEventType type)
        {
            switch (type)
            {
                case GameEventType.RegisterTrade:
                case GameEventType.CloseTrade:
                case GameEventType.AddToTrade:
                case GameEventType.RemoveFromTrade:
                case GameEventType.AcceptTrade:
                case GameEventType.DeclineTrade:
                case GameEventType.ResetTrade:
                case GameEventType.TradeFailure:
                case GameEventType.ClearTradeAcceptance:
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// How long each event is: its 16 bytes of opcode, character, stamp and type, and its own fields.
        /// </summary>
        private static int LengthOf(TradeUpdateKind kind)
        {
            switch (kind)
            {
                case TradeUpdateKind.Registered:
                    return 16 + 4 + 4 + 8;

                case TradeUpdateKind.ItemAdded:
                    return 16 + 4 + 4 + 4;

                case TradeUpdateKind.ItemRemoved:
                case TradeUpdateKind.ItemFailed:
                    return 16 + 4 + 4;

                case TradeUpdateKind.AcceptanceCleared:
                    return 16;

                default:
                    return 16 + 4;
            }
        }

        private static async Task ReplayAsync(string name, List<CapturedMessage> messages, Totals totals)
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                // The character's events are numbered from 2 here. The client is known to have taken in those up to the last one read.
                uint next = 2;
                uint read = 1;

                foreach (var message in messages)
                {
                    var data = message.Data;

                    if (message.FromServer)
                    {
                        await server.SendAsync(ForTheTestCharacter(data, next++));

                        // The scripted server never sends a packet again, and a capture can have hundreds of items offered at once.
                        // So it stays close enough to the client that the socket drops nothing.
                        if (next - 1 - read >= 50)
                        {
                            read = next - 1;
                            await TestWorld.ReadUntilEventAsync(client, read);
                        }

                        continue;
                    }

                    // Whatever the capture's client did next, it had everything the server had sent it by then.
                    if (read != next - 1)
                    {
                        read = next - 1;
                        await TestWorld.ReadUntilEventAsync(client, read);
                    }

                    if (message.Opcode == (uint)GameMessageOpcode.CharacterEnterWorld)
                    {
                        client.Trade.Reset();
                        continue;
                    }

                    var theirs = Convert.ToHexString(data.AsSpan(12));

                    var refusal = client.Trade.Accept();

                    if (refusal != null)
                    {
                        totals.Failures.Add($"{name}, packet {message.Packet}: the client doesn't accept, because {refusal}, and retail sent {theirs}");
                        continue;
                    }

                    var ours = TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.AcceptTrade).WaitAsync(timeout));

                    if (ours == theirs && theirs == OutOfSync)
                        totals.OutOfSyncNotices++;
                    else if (ours == theirs)
                        totals.Acceptances++;
                    else
                        totals.Failures.Add($"{name}, packet {message.Packet}: retail sent {theirs} and the client {ours}");
                }

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// One of the capture's events as the test's character would get it: for that character, with the next stamp, and with the test's
        /// character wherever the event names the capture's.
        /// </summary>
        private static byte[] ForTheTestCharacter(byte[] captured, uint stamp)
        {
            var message = (byte[])captured.Clone();
            var theirs = BitConverter.ToUInt32(message, 4);

            BinaryPrimitives.WriteUInt32LittleEndian(message.AsSpan(4), Character);
            BinaryPrimitives.WriteUInt32LittleEndian(message.AsSpan(8), stamp);

            // The fields that name a player: who asked for the trade and whom, and who accepted, declined or reset it.
            var players = 0;

            switch ((GameEventType)BitConverter.ToUInt32(message, 12))
            {
                case GameEventType.RegisterTrade:
                    players = 2;
                    break;

                case GameEventType.AcceptTrade:
                case GameEventType.DeclineTrade:
                case GameEventType.ResetTrade:
                    players = 1;
                    break;
            }

            for (var index = 0; index < players; index++)
            {
                var field = message.AsSpan(16 + 4 * index);
                if (BinaryPrimitives.ReadUInt32LittleEndian(field) == theirs)
                    BinaryPrimitives.WriteUInt32LittleEndian(field, Character);
            }

            return message;
        }
    }
}
