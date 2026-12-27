using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests.Networking
{
    /// <summary>
    /// Checks what the session does in the world, and on the way out of it, against what retail clients and servers did in captures: teleports,
    /// leaving for character selection, and creating and deleting characters.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailWorldSessionTests
    {
        // A position report: its header, the place, four sequences, the contact byte and its padding.
        private const int PositionReportLength = 56;

        private sealed class Totals
        {
            public int Teleports;
            public int TeleportsCompleted;
            public int CompletedOnTime;
            public int StatesRebuilt;
            public int StatesOther;
            public int ReportsRebuilt;
            public int ReportsOther;
            public int LaterPositions;

            /// <summary>
            /// What the client first sent within a second of a later position of a teleport, and with which teleport number.
            /// </summary>
            public readonly SortedDictionary<string, int> LaterAnswers = new SortedDictionary<string, int>();

            public int LogOffRequests;
            public int LogOffRequestsWithNoCharacter;
            public int LogOffAnswers;
            public int LogOffAnswersWithAList;
            public int WorldEntriesAfterALogOff;
            public int WorldEntriesNumberedFromOne;

            public int Creates;
            public int CreateResponses;
            public int CharactersCreated;
            public int Deletes;
            public int DeletesOfTheListedCharacter;

            /// <summary>
            /// Which parts of the client's message weren't what the session would have sent.
            /// </summary>
            public readonly SortedDictionary<string, int> Differences = new SortedDictionary<string, int>();

            public readonly List<double> SecondsToComplete = new List<double>();
            public readonly List<double> SecondsToLogOff = new List<double>();

            public void Add(Totals other)
            {
                foreach (var field in typeof(Totals).GetFields().Where(field => field.FieldType == typeof(int)))
                    field.SetValue(this, (int)field.GetValue(this) + (int)field.GetValue(other));

                foreach (var pair in other.Differences)
                    Differences[pair.Key] = Differences.GetValueOrDefault(pair.Key) + pair.Value;

                foreach (var pair in other.LaterAnswers)
                    LaterAnswers[pair.Key] = LaterAnswers.GetValueOrDefault(pair.Key) + pair.Value;

                SecondsToComplete.AddRange(other.SecondsToComplete);
                SecondsToLogOff.AddRange(other.SecondsToLogOff);
            }

            public void Print()
            {
                Console.WriteLine($"  teleports: {Teleports}, {TeleportsCompleted} answered with login complete, {Middle(SecondsToComplete)} after the server's message, " +
                    $"{CompletedOnTime} of them between 6.5 and 7.5 s");
                Console.WriteLine($"  after a teleport's first position: the movement state's place and sequences rebuilt in {StatesRebuilt}, not in {StatesOther}; " +
                    $"the position report rebuilt byte for byte in {ReportsRebuilt}, not in {ReportsOther}");
                Console.WriteLine($"  what differed: {string.Join(", ", Differences.Select(pair => $"{pair.Key} {pair.Value}"))}");
                Console.WriteLine($"  after its {LaterPositions} later positions, the client first sent: {string.Join(", ", LaterAnswers.Select(pair => $"{pair.Key} {pair.Value}"))}");
                Console.WriteLine($"  leaving the world: {LogOffRequests} requests ({LogOffRequestsWithNoCharacter} more sent from character selection, naming no character), {LogOffAnswers} answered, {Middle(SecondsToLogOff)} later, " +
                    $"{LogOffAnswersWithAList} of the answers followed at once by the character list; " +
                    $"{WorldEntriesAfterALogOff} world entries after one, {WorldEntriesNumberedFromOne} with their actions numbered from 1");
                Console.WriteLine($"  characters: {Creates} create requests rebuilt byte for byte, {CreateResponses} answers, {CharactersCreated} created; " +
                    $"{Deletes} delete requests rebuilt, {DeletesOfTheListedCharacter} of them naming a character the next list marks as deleted");
            }

            private static string Middle(List<double> values)
            {
                if (values.Count == 0)
                    return "no time";

                var sorted = values.OrderBy(value => value).ToList();
                return $"{sorted[sorted.Count / 2]:F2} s at the median ({sorted[sorted.Count / 10]:F2} to {sorted[sorted.Count * 9 / 10]:F2} s for the middle 80%)";
            }
        }

        /// <summary>
        /// What the session follows of one capture's world session.
        /// </summary>
        private sealed class Follower
        {
            public uint Player;
            public bool HasObject;
            public WorldPosition Position;
            public ObjectSequences Sequences;
            public bool LoginCompleteSent;

            public bool Teleporting;
            public double TeleportBegan;
            public bool AwaitingState;
            public bool AwaitingReport;

            /// <summary>
            /// Where the last few teleports put the character, with the sequences as they then were.
            /// The client's answer to one can be captured after the server's next has arrived.
            /// </summary>
            public readonly List<(WorldPosition Position, ObjectSequences Sequences)> Arrivals = new List<(WorldPosition, ObjectSequences)>();

            /// <summary>
            /// The place in the client's last position report: 32 bytes.
            /// </summary>
            public byte[] Reported = new byte[32];

            public bool AwaitingLaterAnswer;
            public double LaterArrivalAt;

            public double LogOffRequested = -1;
            public bool LoggedOff;
            public bool AwaitingListAfterLogOff;
            public bool AwaitingFirstAction;

            public GameMessageCharacterList? Characters;
            public CharacterIdentity? Deleting;
        }

        [TestMethod]
        [DataRow("02-01-2017/Asherons-Call-1/pkt_2017-1-29_1485716588_log.pcap")]
        [DataRow("02-01-2017/Asherons-Call-5/pkt_2017-1-31_1485861182_log.pcap")]
        [DataRow("02-01-2017/baron-of-colier-random-last-day/pkt_2017-1-30_1485816047_log.pcap")]
        public void WhatTheSessionDoesInTheWorld_MatchesACapture(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            var follower = new Follower();

            foreach (var message in CaptureMessages.Read(path))
                Check(totals, follower, message);

            Console.WriteLine(capture);
            totals.Print();

            // These three have a log-off or a teleport each at most.
            // The wider run below is the real check.
            Assert.IsTrue(totals.LogOffRequests + totals.Teleports > 0);
        }

        /// <summary>
        /// A wider run: every capture under a folder of the capture collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void WhatTheSessionDoesInTheWorld_MatchesAFolderOfCaptures()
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
                var follower = new Follower();

                try
                {
                    foreach (var message in CaptureMessages.Read(file))
                        Check(totals, follower, message);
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

        private static void Check(Totals totals, Follower follower, CapturedMessage message)
        {
            if (message.Data.Length < 4)
                return;

            if (message.FromServer)
                CheckServerMessage(totals, follower, message);
            else
                CheckClientMessage(totals, follower, message);
        }

        private static void CheckServerMessage(Totals totals, Follower follower, CapturedMessage message)
        {
            var data = message.Data;
            var where = $"packet {message.Packet}";

            // The list is expected right behind the server's word that the character is out.
            var listExpected = follower.AwaitingListAfterLogOff;
            follower.AwaitingListAfterLogOff = false;

            switch ((GameMessageOpcode)message.Opcode)
            {
                case GameMessageOpcode.CharacterList:
                    Assert.IsTrue(WholeMessage.TryRead(data, out GameMessageCharacterList list), $"{where}: character list");
                    totals.LogOffAnswersWithAList += listExpected ? 1 : 0;

                    // The character a delete named is the one this list marks, or no longer has.
                    if (follower.Deleting.HasValue)
                    {
                        var deleted = follower.Deleting.Value;
                        var now = list.Characters.Where(character => character.Id == deleted.Id).ToList();
                        totals.DeletesOfTheListedCharacter += now.Count == 0 || now[0].SecondsGreyedOut != 0 ? 1 : 0;
                        follower.Deleting = null;
                    }

                    follower.Characters = list;
                    break;

                case GameMessageOpcode.CharacterLogOff:
                    Assert.AreEqual(4, data.Length, $"{where}: the server's log-off");
                    totals.LogOffAnswers++;
                    follower.AwaitingListAfterLogOff = true;
                    follower.LoggedOff = true;
                    follower.LoginCompleteSent = false;
                    follower.Teleporting = false;

                    if (follower.LogOffRequested >= 0)
                        totals.SecondsToLogOff.Add(message.Time - follower.LogOffRequested);

                    follower.LogOffRequested = -1;
                    break;

                case GameMessageOpcode.CharacterCreateResponse:
                    Assert.IsTrue(WholeMessage.TryRead(data, out GameMessageCharacterCreateResponse response), $"{where}: create response");
                    totals.CreateResponses++;
                    totals.CharactersCreated += response.Character != null ? 1 : 0;
                    break;

                case GameMessageOpcode.ObjectCreate:
                    if (data.Length >= 8 && BitConverter.ToUInt32(data, 4) == follower.Player && follower.Player != 0 && message.ToInbound().TryRead(out GameMessageObjectCreate created))
                    {
                        follower.HasObject = true;
                        follower.Position = created.Physics.Position.GetValueOrDefault();
                        follower.Sequences = created.Physics.Sequences;
                    }

                    break;

                case GameMessageOpcode.PlayerTeleport:
                    if (follower.LoginCompleteSent && !follower.Teleporting)
                        BeginTeleport(totals, follower, message.Time);

                    break;

                // The session's own rules for these two: StandingCharacter.OnPosition and OnMotion.
                case GameMessageOpcode.UpdatePosition:
                    if (!follower.HasObject || data.Length < 8 || BitConverter.ToUInt32(data, 4) != follower.Player || !message.ToInbound().TryRead(out GameMessageUpdatePosition update))
                        break;

                    if (update.InstanceSequence != follower.Sequences.Instance)
                        break;

                    var moved = OwnPositionRules.Apply(ref follower.Position, ref follower.Sequences, update);
                    if (moved == OwnPositionChange.None)
                        break;

                    if (follower.LoginCompleteSent && moved == OwnPositionChange.Teleported)
                    {
                        if (!follower.Teleporting)
                            BeginTeleport(totals, follower, message.Time);

                        // Retail servers follow the first position of a teleport with another, 0.5 to 5 s later, under a newer teleport number again.
                        // What the client sends after the first is checked against the session's writers, and after a later one only counted.
                        var isFirst = follower.Arrivals.Count == 0;
                        var placeChanged = !Place(follower.Position).AsSpan().SequenceEqual(follower.Reported);

                        follower.Arrivals.Add((follower.Position, follower.Sequences));

                        follower.AwaitingState = isFirst;
                        follower.AwaitingReport = isFirst && placeChanged;
                        follower.AwaitingLaterAnswer = !isFirst;
                        follower.LaterArrivalAt = message.Time;
                        totals.LaterPositions += isFirst ? 0 : 1;
                    }

                    break;

                case GameMessageOpcode.Motion:
                    if (!follower.HasObject || data.Length < 14 || BitConverter.ToUInt32(data, 4) != follower.Player)
                        break;

                    var movement = BitConverter.ToUInt16(data, 10);
                    var serverControl = BitConverter.ToUInt16(data, 12);
                    if (BitConverter.ToUInt16(data, 8) != follower.Sequences.Instance || !ObjectSequences.IsNewer(follower.Sequences.Movement, movement))
                        break;

                    follower.Sequences = follower.Sequences with { Movement = movement };
                    if (!ObjectSequences.IsNewer(serverControl, follower.Sequences.ServerControl))
                        follower.Sequences = follower.Sequences with { ServerControl = serverControl };

                    break;
            }
        }

        private static void BeginTeleport(Totals totals, Follower follower, double time)
        {
            follower.Teleporting = true;
            follower.TeleportBegan = time;
            follower.AwaitingState = false;
            follower.AwaitingReport = false;
            follower.AwaitingLaterAnswer = false;
            follower.Arrivals.Clear();
            totals.Teleports++;
        }

        private static void CheckClientMessage(Totals totals, Follower follower, CapturedMessage message)
        {
            var data = message.Data;
            var where = $"packet {message.Packet}";

            switch ((GameMessageOpcode)message.Opcode)
            {
                case GameMessageOpcode.CharacterEnterWorld:
                    follower.Player = data.Length >= 8 ? BitConverter.ToUInt32(data, 4) : 0;
                    follower.HasObject = false;
                    follower.Arrivals.Clear();
                    follower.Reported = new byte[32];
                    follower.LoginCompleteSent = false;
                    follower.Teleporting = false;

                    if (follower.LoggedOff)
                    {
                        totals.WorldEntriesAfterALogOff++;
                        follower.AwaitingFirstAction = true;
                        follower.LoggedOff = false;
                    }

                    return;

                // The request names the character in the world, on the login queue.
                case GameMessageOpcode.CharacterLogOff:
                    Assert.AreEqual(8, data.Length, $"{where}: log-off request");
                    Assert.AreEqual(GameMessageGroup.LoginQueue, message.Queue, $"{where}: log-off request");

                    // The retail client also sends one when the player quits from character selection, with no character in it.
                    // The session has no reason to.
                    if (follower.LoggedOff || follower.Player == 0)
                    {
                        totals.LogOffRequestsWithNoCharacter++;
                        return;
                    }

                    var rebuilt = RecordingSender.Write(new GameMessageCharacterLogOffRequest(follower.Player));
                    Assert.AreEqual(Convert.ToHexString(rebuilt), Convert.ToHexString(data), $"{where}: log-off request");

                    totals.LogOffRequests++;
                    follower.LogOffRequested = message.Time;
                    return;

                case GameMessageOpcode.CharacterCreate:
                    Assert.AreEqual(GameMessageGroup.LoginQueue, message.Queue, $"{where}: create request");
                    Assert.IsTrue(WholeMessage.TryRead(data, out GameMessageCharacterCreate creation), $"{where}: create request");
                    Assert.AreEqual(Convert.ToHexString(data), Convert.ToHexString(RecordingSender.Write(creation)), $"{where}: create request");
                    Assert.HasCount(55, creation.Character.Skills, $"{where}: create request");
                    totals.Creates++;
                    return;

                case GameMessageOpcode.CharacterDelete:
                    Assert.AreEqual(GameMessageGroup.LoginQueue, message.Queue, $"{where}: delete request");

                    Assert.IsTrue(WholeMessage.TryRead(data, out GameMessageCharacterDeleteRequest deletion), $"{where}: delete request");
                    Assert.AreEqual(Convert.ToHexString(data), Convert.ToHexString(RecordingSender.Write(deletion)), $"{where}: delete request");

                    totals.Deletes++;
                    if (follower.Characters is GameMessageCharacterList listed && deletion.Slot < listed.Characters.Count)
                        follower.Deleting = listed.Characters[(int)deletion.Slot];

                    return;
            }

            // The opcode, the action's number in the world session, then which action it is.
            if (message.Opcode != (uint)GameMessageOpcode.GameAction || data.Length < 12)
                return;

            var sequence = BitConverter.ToUInt32(data, 4);

            if (follower.AwaitingFirstAction)
            {
                follower.AwaitingFirstAction = false;
                totals.WorldEntriesNumberedFromOne += sequence == 1 ? 1 : 0;
            }

            switch ((GameActionType)BitConverter.ToUInt32(data, 8))
            {
                case GameActionType.LoginComplete:
                    if (follower.Teleporting)
                    {
                        var seconds = message.Time - follower.TeleportBegan;
                        totals.TeleportsCompleted++;
                        totals.SecondsToComplete.Add(seconds);
                        totals.CompletedOnTime += seconds >= 6.5 && seconds <= 7.5 ? 1 : 0;
                        follower.Teleporting = false;
                    }

                    follower.LoginCompleteSent = true;
                    break;

                // After a teleport the client says at once where it now stands: the same place and sequences the session would send.
                // The motion ahead of them is the player's own, which the session doesn't have.
                case GameActionType.MoveToState:
                    if (data.Length >= 60)
                        NoteLaterAnswer(totals, follower, message.Time, "a movement state", BitConverter.ToUInt16(data, data.Length - 8));

                    if (!follower.AwaitingState || data.Length < 60)
                        break;

                    follower.AwaitingState = false;

                    if (MatchesAnArrival(follower, data.AsSpan(data.Length - 44), out var nearestState))
                        totals.StatesRebuilt++;
                    else
                        totals.StatesOther += NoteDifference(totals, "state", data.AsSpan(data.Length - 44), nearestState);

                    break;

                case GameActionType.AutonomousPosition:
                    if (data.Length != PositionReportLength)
                        break;

                    NoteLaterAnswer(totals, follower, message.Time, "a position report", BitConverter.ToUInt16(data, 48));

                    var awaited = follower.AwaitingReport;
                    follower.AwaitingReport = false;
                    follower.Reported = data.AsSpan(12, 32).ToArray();

                    if (!awaited)
                        break;

                    if (MatchesAnArrival(follower, data.AsSpan(12), out var nearestReport))
                        totals.ReportsRebuilt++;
                    else
                        totals.ReportsOther += NoteDifference(totals, "report", data.AsSpan(12), nearestReport);

                    break;
            }
        }

        /// <summary>
        /// Counts what the client first sends within a second of a later position of a teleport.
        /// </summary>
        private static void NoteLaterAnswer(Totals totals, Follower follower, double time, string what, ushort teleportSequence)
        {
            if (!follower.AwaitingLaterAnswer)
                return;

            follower.AwaitingLaterAnswer = false;
            if (time - follower.LaterArrivalAt > 1)
                return;

            var number = teleportSequence == follower.Sequences.Teleport ? "the new teleport number" : "an earlier teleport number";
            var key = $"{what} with {number}";
            totals.LaterAnswers[key] = totals.LaterAnswers.GetValueOrDefault(key) + 1;
        }

        /// <summary>
        /// The session's report of where the character is.
        /// </summary>
        private static byte[] PositionReport(WorldPosition position, ObjectSequences sequences, bool isGrounded)
        {
            return RecordingSender.WriteAction(0, new GameActionAutonomousPosition(position, sequences.Instance, sequences.ServerControl, sequences.Teleport,
                sequences.ForcePosition, isGrounded));
        }

        /// <summary>
        /// A position as the client's messages carry it: 32 bytes.
        /// </summary>
        private static byte[] Place(WorldPosition position)
        {
            return PositionReport(position, default, isGrounded: false).AsSpan(12, 32).ToArray();
        }

        /// <summary>
        /// Whether the end of a client's message, its place, sequences and contact, is what the session would send for one of the last few
        /// teleports, or for where the character is now.
        /// </summary>
        /// <param name="sent">44 bytes: the place, four sequences, the contact byte and its padding.</param>
        private static bool MatchesAnArrival(Follower follower, ReadOnlySpan<byte> sent, out byte[] nearest)
        {
            var candidates = new List<(WorldPosition Position, ObjectSequences Sequences)>(follower.Arrivals) { (follower.Position, follower.Sequences) };
            nearest = null;

            for (var i = candidates.Count - 1; i >= 0; i--)
            {
                var report = PositionReport(candidates[i].Position, candidates[i].Sequences, isGrounded: sent[40] != 0);

                var built = report.AsSpan(12).ToArray();
                nearest = nearest ?? built;

                if (sent.SequenceEqual(built))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Says which part of a place and its sequences differs: 32 bytes of position, four sequences, then the contact byte.
        /// </summary>
        private static int NoteDifference(Totals totals, string what, ReadOnlySpan<byte> retail, ReadOnlySpan<byte> built)
        {
            string part;
            if (!retail.Slice(0, 4).SequenceEqual(built.Slice(0, 4)))
                part = "cell";
            else if (!retail.Slice(4, 12).SequenceEqual(built.Slice(4, 12)))
                part = "place in the cell";
            else if (!retail.Slice(16, 16).SequenceEqual(built.Slice(16, 16)))
                part = "facing";
            else if (!retail.Slice(32, 2).SequenceEqual(built.Slice(32, 2)))
                part = "instance";
            else if (!retail.Slice(34, 2).SequenceEqual(built.Slice(34, 2)))
                part = "server-control sequence";
            else if (!retail.Slice(36, 2).SequenceEqual(built.Slice(36, 2)))
                part = "teleport sequence";
            else if (!retail.Slice(38, 2).SequenceEqual(built.Slice(38, 2)))
                part = "force-position sequence";
            else
                part = "contact";

            var key = $"{what}: {part}";
            totals.Differences[key] = totals.Differences.GetValueOrDefault(key) + 1;
            return 1;
        }
    }
}
