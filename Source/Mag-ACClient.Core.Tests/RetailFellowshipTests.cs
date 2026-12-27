using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Creation;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Runs the fellowships in retail captures through the client.
    /// What a retail server sent about a fellowship goes to a client, and whenever the server says who is in it, that is compared with whom the
    /// client had in it. What the capture's player asked for is held against what the client would have allowed, and whom they made the leader
    /// before quitting against whom the client chooses.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailFellowshipTests
    {
        private const uint Character = TestWorld.Character;

        /// <summary>
        /// What the captures had, and what the client made of it.
        /// </summary>
        private sealed class Totals
        {
            public int Captures;
            public int CapturesWithAFellowship;
            public int FullUpdates;
            public int SameMembers;
            public int FellowUpdates;
            public int Names;
            public int Recruits;
            public int NextLeaders;
            public readonly int[] Changes = new int[Enum.GetValues<FellowshipChangeKind>().Length];

            /// <summary>
            /// Full updates that had other members than the client: now and then the server says so before anything else, or only that way.
            /// </summary>
            public readonly List<string> OtherMembers = new List<string>();

            public readonly List<string> Failures = new List<string>();

            public void Print()
            {
                Console.WriteLine($"  {Captures} captures, {CapturesWithAFellowship} with a fellowship");
                Console.WriteLine($"  {FullUpdates} full updates, {SameMembers} with the members the client had, {OtherMembers.Count} with others; {FellowUpdates} updates of a member");
                Console.WriteLine("  changes: " + string.Join(", ", Enum.GetValues<FellowshipChangeKind>().Select(kind => $"{kind} {Changes[(int)kind]}")));
                Console.WriteLine($"  asked for as the client would: {Names} names, {Recruits} invitations, {NextLeaders} next leaders; {Failures.Count} failures");

                foreach (var line in OtherMembers.Take(20))
                    Console.WriteLine("    " + line);
            }
        }

        [TestMethod]
        [DataRow("02-02-2017/Callaway-1-28-2017-LotsofQuestsVR/pkt_2017-1-28_1485660672_log.pcap", 1)]
        [DataRow("02-03-2017/pcaps3/pkt_2017-1-26_1485427639_log.pcap", 1)]
        [DataRow("02-02-2017/Dr_Doom_Random_Running_Around/pkt_2017-1-29_1485735833_log.pcap", 1)]
        [DataRow("02-06-2017/tunziSC_-_pkt_2017-1-27_1485573948_/pkt_2017-1-27_1485573948_log.pcap", 0)]
        public async Task AFellowship_IsKeptAsTheServerSays(string capture, int nextLeaders)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            await RunAsync(new[] { path }, totals);

            Console.WriteLine(capture);
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
            Assert.IsTrue(totals.FullUpdates > 0);
            Assert.AreEqual(nextLeaders, totals.NextLeaders);
        }

        /// <summary>
        /// A wider run, for when the reader or the fellowship changes: every capture under a folder of the capture collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public async Task Fellowships_AcrossAFolderOfCaptures_AreKeptAsTheServerSays()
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
            await RunAsync(files, totals);

            Console.WriteLine($"{files.Count} files");
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
        }

        private static async Task RunAsync(IEnumerable<string> paths, Totals totals)
        {
            using (var server = new ScriptedServer())
            {
                // The client is in the world for its character's ID. The fellowship is given the captures' messages without the server.
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                client.Fellowship.Changed += change => totals.Changes[(int)change.Kind]++;

                foreach (var path in paths)
                {
                    client.Fellowship.Reset();

                    try
                    {
                        Replay(path, client.Fellowship, totals);
                    }
                    catch (InvalidDataException)
                    {
                        // A capture that isn't a whole session, which the transport tests account for.
                    }
                }

                await client.DisposeAsync();
            }
        }

        private static void Replay(string path, Fellowship fellowship, Totals totals)
        {
            totals.Captures++;

            var before = totals.FullUpdates;
            uint theirs = 0;
            uint? passedTo = null;

            foreach (var message in CaptureMessages.Read(path))
            {
                var data = message.Data;
                if (data.Length < 4)
                    continue;

                var opcode = (GameMessageOpcode)message.Opcode;
                var where = $"{Path.GetFileName(path)}, packet {message.Packet}";

                if (message.FromServer && opcode == GameMessageOpcode.GameEvent && data.Length >= 16)
                {
                    theirs = BitConverter.ToUInt32(data, 4);
                    TakeEvent(data, theirs, where, fellowship, totals);
                }
                else if (!message.FromServer && opcode == GameMessageOpcode.CharacterEnterWorld)
                {
                    fellowship.Reset();
                }
                else if (!message.FromServer && opcode == GameMessageOpcode.GameAction && data.Length >= 12)
                {
                    var action = (GameActionType)BitConverter.ToUInt32(data, 8);

                    if (action == GameActionType.FellowshipCreate)
                    {
                        var create = Read<GameActionFellowshipCreate>(data);

                        if (CharacterName.Format(create.Name) == create.Name)
                            totals.Names++;
                        else
                            totals.Failures.Add($"{where}: the client would call the fellowship \"{CharacterName.Format(create.Name)}\", and retail \"{create.Name}\"");
                    }
                    else if (action == GameActionType.FellowshipRecruit)
                    {
                        // A capture that began later has nothing on the fellowship.
                        if (fellowship.Current is not GameEventFellowshipFullUpdate now)
                            continue;

                        var isFellow = now.Fellows.Any(fellow => fellow.CharacterId == BitConverter.ToUInt32(data, 12));

                        if (!isFellow && now.Fellows.Count < 9 && (now.IsOpen || now.LeaderId == Character))
                            totals.Recruits++;
                        else
                            totals.Failures.Add($"{where}: the client wouldn't invite, with {now.Fellows.Count} members, open {now.IsOpen}, a member already {isFellow}");
                    }
                    else if (action == GameActionType.FellowshipQuit && fellowship.Current is GameEventFellowshipFullUpdate now && now.LeaderId == Character
                        && BitConverter.ToUInt32(data, 12) == 0)
                    {
                        var ours = Fellowship.ChooseNextLeader(now);

                        if (ours != passedTo)
                            totals.Failures.Add($"{where}: the client would pass the leadership to {ours:X8}, and retail passed it to {passedTo:X8}");
                        else if (ours != null)
                            totals.NextLeaders++;
                    }

                    passedTo = action == GameActionType.FellowshipAssignNewLeader ? BitConverter.ToUInt32(data, 12) : null;
                }
            }

            if (totals.FullUpdates > before)
                totals.CapturesWithAFellowship++;
        }

        /// <summary>
        /// Gives the fellowship one of the capture's events, with the test's character in place of the capture's.
        /// </summary>
        private static void TakeEvent(byte[] data, uint theirs, string where, Fellowship fellowship, Totals totals)
        {
            Fellow Ours(Fellow fellow)
            {
                return fellow.CharacterId == theirs ? fellow with { CharacterId = Character } : fellow;
            }

            var before = fellowship.Current;

            switch ((GameEventType)BitConverter.ToUInt32(data, 12))
            {
                case GameEventType.FellowshipFullUpdate:
                {
                    if (!WholeMessage.TryReadEvent(data, out GameEventFellowshipFullUpdate full))
                    {
                        totals.Failures.Add($"{where}: a full update that doesn't read");
                        return;
                    }

                    // The members keep the order they came in, which says who leads next.
                    var members = full.Fellows.Select(Ours).ToList();
                    full = full with { Fellows = members, LeaderId = full.LeaderId == theirs ? Character : full.LeaderId };
                    totals.FullUpdates++;

                    if (before is GameEventFellowshipFullUpdate had)
                    {
                        var added = members.Select(fellow => fellow.Name).Except(had.Fellows.Select(fellow => fellow.Name)).Count();
                        var gone = had.Fellows.Select(fellow => fellow.Name).Except(members.Select(fellow => fellow.Name)).Count();

                        if (added + gone == 0)
                            totals.SameMembers++;
                        else
                            totals.OtherMembers.Add($"{where}: {added} more, {gone} fewer, of {had.Fellows.Count}");
                    }

                    Give(fellowship, full);
                    Assert.AreEqual(members.Count, fellowship.Current?.Fellows.Count, where);
                    break;
                }

                case GameEventType.FellowshipUpdateFellow:
                {
                    if (!WholeMessage.TryReadEvent(data, out GameEventFellowshipUpdateFellow update))
                    {
                        totals.Failures.Add($"{where}: an update of a member that doesn't read");
                        return;
                    }

                    // The client puts it in place of what it had, so whatever the update is about, it has to have everything.
                    if (string.IsNullOrEmpty(update.Fellow.Name) || update.Fellow.Level == 0 || update.Fellow.MaxHealth == 0)
                        totals.Failures.Add($"{where}: an update of type {update.UpdateType} without the member's name, level or health");

                    totals.FellowUpdates++;
                    Give(fellowship, update with { Fellow = Ours(update.Fellow) });
                    break;
                }

                case GameEventType.FellowshipQuit:
                    Give(fellowship, new GameEventFellowshipQuit(OursOf(data, theirs)));
                    break;

                case GameEventType.FellowshipDismiss:
                    Give(fellowship, new GameEventFellowshipDismiss(OursOf(data, theirs)));
                    break;

                case GameEventType.FellowshipDisband:
                    fellowship.Process(new InboundMessage(GameMessageGroup.UIQueue, data));
                    Assert.IsNull(fellowship.Current, where);
                    break;
            }
        }

        private static uint OursOf(byte[] data, uint theirs)
        {
            var player = BitConverter.ToUInt32(data, 16);
            return player == theirs ? Character : player;
        }

        private static void Give<T>(Fellowship fellowship, in T gameEvent) where T : IGameEvent<T>
        {
            fellowship.Process(new InboundMessage(GameMessageGroup.UIQueue, RecordingSender.WriteEvent(Character, 1, gameEvent)));
        }

        private static T Read<T>(byte[] action) where T : IGameAction<T>
        {
            var reader = new MessageReader(action.AsSpan(12));
            Assert.IsTrue(T.TryRead(ref reader, out var read) && !reader.Failed);
            return read;
        }
    }
}
