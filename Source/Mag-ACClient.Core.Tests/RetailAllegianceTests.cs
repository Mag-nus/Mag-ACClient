using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Runs the allegiances in retail captures through the client.
    /// What a retail server sent goes to the client's allegiance. Whenever the capture's player swore or broke, the client is asked to do the same,
    /// and has to come to the same end by the same answers. Whenever the retail client asked for its allegiance because its patron or monarch had
    /// changed, the client has to ask too.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailAllegianceTests
    {
        // The slowest retail client took 1 s to ask.
        private const double LongestToAsk = 3;

        // The test's server says nothing while the captures are read, and a client gives up on such a server after a minute.
        private static readonly TimeSpan longestConnection = TimeSpan.FromSeconds(15);

        /// <summary>
        /// What the captures had, and what the client made of it.
        /// </summary>
        private sealed class Totals
        {
            public int Captures;
            public int Updates;
            public int InNone;
            public int SamePatron;
            public int Changes;
            public int ChangesOnEntering;
            public int Requests;
            public int Breaks;
            public readonly SortedDictionary<string, int> Offers = new SortedDictionary<string, int>(StringComparer.Ordinal);

            /// <summary>
            /// Updates that name another patron than the character's own properties: one of the two comes first.
            /// </summary>
            public readonly List<string> OtherPatron = new List<string>();

            public readonly List<string> Failures = new List<string>();

            public void Print()
            {
                Console.WriteLine($"  {Captures} captures: {Updates} updates, {InNone} of them of no allegiance, {SamePatron} with the patron the character has, "
                    + $"{OtherPatron.Count} with another");
                Console.WriteLine($"  {Changes} changes of patron or monarch, {Requests} requests from the client; {ChangesOnEntering} more on entering the world");
                Console.WriteLine($"  {Offers.Values.Sum()} offers, {Breaks} breaks; {Failures.Count} failures");

                foreach (var pair in Offers)
                    Console.WriteLine($"    {pair.Key}: {pair.Value}");

                foreach (var line in OtherPatron.Take(10))
                    Console.WriteLine("    " + line);
            }
        }

        /// <summary>
        /// Something the capture's player asked for, asked for by the client.
        /// </summary>
        private sealed class Asked
        {
            public string Where;
            public uint PlayerId;
            public Task<UseResult> Task;
            public bool IsBreak;

            /// <summary>
            /// Whether the server said that it was done.
            /// </summary>
            public bool WasDone;
        }

        [TestMethod]
        [DataRow("02-02-2017/Asherons-Call-20170203024646/pkt_2017-1-21_1485046110_log.pcap", 10, 0)]
        [DataRow("01-31-2017/Asherons-Call/pkt_2017-1-31_1485875393_log.pcap", 11, 1)]
        public async Task AnAllegiance_ComesToTheSameEnd(string capture, int offers, int breaks)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            await RunAsync(new[] { path }, totals);

            Console.WriteLine(capture);
            totals.Print();

            Assert.AreEqual(0, totals.Failures.Count, string.Join(Environment.NewLine, totals.Failures.Take(20)));
            Assert.AreEqual(offers, totals.Offers.Values.Sum());
            Assert.AreEqual(breaks, totals.Breaks);
            Assert.IsTrue(totals.Changes > 0);
        }

        /// <summary>
        /// A wider run, for when the reader or the allegiance changes: every capture under a folder of the capture collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public async Task Allegiances_AcrossAFolderOfCaptures_ComeToTheSameEnd()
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
            var left = new Queue<string>(paths);

            while (left.Count > 0)
                await RunForAWhileAsync(left, totals);
        }

        private static async Task RunForAWhileAsync(Queue<string> paths, Totals totals)
        {
            using (var server = new ScriptedServer())
            {
                // The client is in the world to be able to send. The captures' messages don't come through its server.
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.SettleAsync(server, client);

                for (var watch = Stopwatch.StartNew(); watch.Elapsed < longestConnection && paths.TryDequeue(out var path);)
                {
                    totals.Captures++;

                    var asked = new List<Asked>();
                    var changes = totals.Changes;

                    using (var end = new CancellationTokenSource())
                    {
                        try
                        {
                            Replay(path, client.Session, asked, totals, end.Token);
                        }
                        catch (InvalidDataException)
                        {
                            // A capture that isn't a whole session, which the transport tests account for.
                        }

                        end.Cancel();

                        foreach (var one in asked)
                            await JudgeAsync(one, asked, totals);
                    }

                    if (asked.Count > 0 || totals.Changes > changes)
                        await CheckWhatWasSentAsync(server, client.Session, Path.GetFileName(path), asked, totals.Changes - changes, totals);
                }

                await client.DisposeAsync();
            }
        }

        private static void Replay(string path, ClientSession session, List<Asked> asked, Totals totals, CancellationToken end)
        {
            var objects = new ObjectTable(ObjectTracking.All);
            var character = new CharacterState(TimeProvider.System);
            var allegiance = new Allegiance(session, objects, character);
            var unasked = new Queue<double>();
            var hasEntered = false;

            foreach (var message in CaptureMessages.Read(path))
            {
                var data = message.Data;
                if (data.Length < 4)
                    continue;

                var where = $"{Path.GetFileName(path)}, packet {message.Packet}";

                if (unasked.Count > 0 && message.Time - unasked.Peek() > LongestToAsk)
                {
                    unasked.Dequeue();
                    totals.Failures.Add($"{where}: the client asks for the allegiance, and retail didn't");
                }

                if (message.FromServer)
                {
                    ArrivedMessage arrived = message.ToInbound();
                    objects.Process(arrived, message.Time);

                    if (hasEntered && PropertyUpdate.TryRead(arrived, out var update) && update.Kind == PropertyUpdateKind.InstanceId
                        && (PropertyInstanceId)update.Property is PropertyInstanceId.Patron or PropertyInstanceId.Monarch
                        && (update.IsPrivate || update.ObjectId == objects.PlayerId))
                    {
                        if (objects.Player == null)
                        {
                            totals.ChangesOnEntering++;
                        }
                        else
                        {
                            totals.Changes++;
                            unasked.Enqueue(message.Time);
                        }
                    }

                    character.Process(arrived);
                    allegiance.Process(arrived);
                    Note(arrived, where, allegiance, character, asked, totals);
                    continue;
                }

                if (message.Opcode == (uint)GameMessageOpcode.CharacterEnterWorld && data.Length >= 8)
                {
                    objects.Reset(BitConverter.ToUInt32(data, 4));
                    character.Reset(BitConverter.ToUInt32(data, 4));
                    allegiance.Reset();
                    unasked.Clear();
                    hasEntered = true;
                    continue;
                }

                // A capture begun in the middle lacks the character and its allegiance.
                if (message.Opcode != (uint)GameMessageOpcode.GameAction || data.Length < 16 || !hasEntered)
                    continue;

                var value = BitConverter.ToUInt32(data, 12);

                switch ((GameActionType)BitConverter.ToUInt32(data, 8))
                {
                    case GameActionType.AllegianceUpdateRequest when value == 1 && unasked.Count > 0:
                        unasked.Dequeue();
                        break;

                    case GameActionType.SwearAllegiance:
                        asked.Add(new Asked { Where = where, PlayerId = value, Task = allegiance.SwearAsync(value, end) });
                        break;

                    case GameActionType.BreakAllegiance:
                        var breaking = value == allegiance.Patron?.CharacterId ? allegiance.BreakFromPatronAsync(end) : allegiance.BreakFromVassalAsync(value, end);
                        asked.Add(new Asked { Where = where, PlayerId = value, IsBreak = true, Task = breaking });
                        break;
                }
            }
        }

        private static void Note(ArrivedMessage message, string where, Allegiance allegiance, CharacterState character, List<Asked> asked, Totals totals)
        {
            if (message.EventType() == GameEventType.AllegianceUpdate)
            {
                totals.Updates++;

                if (!message.TryReadEvent(out GameEventAllegianceUpdate _))
                    totals.Failures.Add($"{where}: an update that doesn't read");

                if (allegiance.Current == null)
                    totals.InNone++;

                var patron = allegiance.Patron?.CharacterId ?? 0;

                if (patron == (character.GetInstanceId(PropertyInstanceId.Patron) ?? 0))
                    totals.SamePatron++;
                else
                    totals.OtherPatron.Add($"{where}: {patron:X8}, and the character's is {character.GetInstanceId(PropertyInstanceId.Patron) ?? 0:X8}");
            }
            else if (message.TryRead(out GameMessageServerMessage line) && asked.Count > 0)
            {
                // The last one of its kind is the one that was done: the player may have asked several times.
                if (line.Text.Contains("has accepted your oath of Allegiance!", StringComparison.Ordinal) && asked.FindLast(one => !one.IsBreak) is Asked offer)
                    offer.WasDone = true;
                else if (line.Text.Contains("You have broken your Allegiance to ", StringComparison.Ordinal) && asked.FindLast(one => one.IsBreak) is Asked broken)
                    broken.WasDone = true;
            }
        }

        private static async Task JudgeAsync(Asked one, List<Asked> asked, Totals totals)
        {
            UseResult? result;

            try
            {
                result = await one.Task.WaitAsync(TestWorld.Timeout);
            }
            catch (OperationCanceledException)
            {
                result = null;
            }

            var end = result is not UseResult told ? "no answer" : told.Succeeded ? "done"
                : told.Message == null ? Enum.IsDefined(told.Error) ? told.Error.ToString() : ((WeenieErrorWithString)told.Error).ToString()
                : string.Join(' ', told.Message.Split(' ').TakeLast(4));

            if (result is UseResult { Sent: false })
                totals.Failures.Add($"{one.Where}: the client wouldn't ask: {result.Value.Message}");
            else if (one.WasDone != (result?.Succeeded == true) && !asked.Any(other => other != one && other.WasDone && other.PlayerId == one.PlayerId))
                totals.Failures.Add($"{one.Where}: done {one.WasDone}, and the client has {end}");

            if (one.IsBreak)
                totals.Breaks++;
            else
                totals.Offers[end] = totals.Offers.GetValueOrDefault(end) + 1;
        }

        /// <summary>
        /// Reads what the client sent for one capture, up to a request that only marks its end.
        /// </summary>
        private static async Task CheckWhatWasSentAsync(ScriptedServer server, ClientSession session, string file, List<Asked> asked, int changes, Totals totals)
        {
            session.FlushQueued();
            session.SendAction(new GameActionAllegianceInfoRequest(file));

            var expected = asked.Select(one => $"{(one.IsBreak ? GameActionType.BreakAllegiance : GameActionType.SwearAllegiance)} {one.PlayerId:X8}").ToList();
            var sent = new List<string>();
            var requests = 0;

            while (true)
            {
                var data = (await server.ReceiveAsync().WaitAsync(TestWorld.Timeout)).Data;
                if (data.Length < 16 || BitConverter.ToUInt32(data, 0) != (uint)GameMessageOpcode.GameAction)
                    continue;

                var type = (GameActionType)BitConverter.ToUInt32(data, 8);

                if (type == GameActionType.AllegianceInfoRequest)
                    break;

                if (type == GameActionType.AllegianceUpdateRequest && data[12] == 1)
                    requests++;
                else if (type is GameActionType.SwearAllegiance or GameActionType.BreakAllegiance)
                    sent.Add($"{type} {BitConverter.ToUInt32(data, 12):X8}");
            }

            totals.Requests += requests;

            if (requests != changes)
                totals.Failures.Add($"{file}: {changes} changes of patron or monarch, and {requests} requests");

            if (!expected.SequenceEqual(sent))
                totals.Failures.Add($"{file}: retail sent {string.Join(", ", expected)}, and the client {string.Join(", ", sent)}");
        }
    }
}
