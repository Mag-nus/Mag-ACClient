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
    /// Runs every chat message in retail captures through its reader, and rebuilds every one the client sent with its writer.
    /// The captures aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    [TestClass]
    public class RetailChatTests
    {
        private sealed class Totals
        {
            public int Speech;
            public int RangedSpeech;
            public int Emotes;
            public int Tells;
            public int Broadcasts;
            public int BroadcastsWithoutASender;
            public int OwnBroadcastsEchoed;
            public int ServerTexts;
            public int Transients;
            public int Popups;
            public int Errors;
            public int RoomLists;
            public int RoomEvents;
            public int RoomResponses;
            public int FailedRoomResponses;
            public int LongRoomTexts;

            public int Says;
            public int TellsSent;
            public int TellsSentById;
            public int EmotesSent;
            public int ChannelSends;
            public int RoomRequests;
            public int RoomRequestsOutOfStep;

            // What the chat commands send besides text.
            public int Recalls;
            public int AgeAndBirthQueries;
            public int AgeAndBirthQueriesAboutAnother;
            public int AfkModes;
            public int AfkMessages;
            public int AfkMessagesWithoutALineBreak;

            /// <summary>
            /// How often each character outside Latin-1 turned up, which is where Windows-1252 and Latin-1 differ.
            /// </summary>
            public readonly SortedDictionary<char, int> Windows1252Only = new SortedDictionary<char, int>();

            public uint LastContext;

            /// <summary>
            /// What the client has said on a channel and not yet had back.
            /// </summary>
            public readonly List<string> SentToChannels = new List<string>();

            public readonly List<string> OutOfStep = new List<string>();

            public void CountText(string text)
            {
                foreach (var character in text)
                {
                    if (character <= 0xFF && (character < 0x80 || character > 0x9F))
                        continue;

                    Windows1252Only.TryGetValue(character, out var count);
                    Windows1252Only[character] = count + 1;
                }
            }

            public void Add(Totals other)
            {
                foreach (var field in typeof(Totals).GetFields().Where(field => field.FieldType == typeof(int)))
                    field.SetValue(this, (int)field.GetValue(this) + (int)field.GetValue(other));

                OutOfStep.AddRange(other.OutOfStep);

                foreach (var pair in other.Windows1252Only)
                {
                    Windows1252Only.TryGetValue(pair.Key, out var count);
                    Windows1252Only[pair.Key] = count + pair.Value;
                }
            }

            public void Print()
            {
                Console.WriteLine($"  heard: {Speech} speech ({RangedSpeech} with a range), {Emotes} emotes, {Tells} tells, {Broadcasts} channel broadcasts " +
                    $"({BroadcastsWithoutASender} without a sender's name, {OwnBroadcastsEchoed} of those the client's own text coming back), {ServerTexts} lines of server text, {Transients} transient, {Popups} popups, {Errors} errors");

                Console.WriteLine($"  chat rooms: {RoomLists} room lists, {RoomEvents} events ({LongRoomTexts} with text of 128 characters or more), " +
                    $"{RoomResponses} responses ({FailedRoomResponses} failed)");

                Console.WriteLine($"  sent, each rebuilt byte for byte: {Says} say, {TellsSent} tells by name, {TellsSentById} by ID, {EmotesSent} emotes, " +
                    $"{ChannelSends} to channels, {RoomRequests} to chat rooms ({RoomRequestsOutOfStep} not numbered one after the last: " +
                    $"{string.Join(", ", OutOfStep.Take(12))})");

                Console.WriteLine($"  commands: {Recalls} recalls, each the action alone; {AgeAndBirthQueries} age and birth queries " +
                    $"({AgeAndBirthQueriesAboutAnother} about another character); {AfkModes} away switches; {AfkMessages} away messages rebuilt " +
                    $"({AfkMessagesWithoutALineBreak} not ending in a line break)");

                Console.WriteLine($"  characters outside Latin-1: {string.Join(", ", Windows1252Only.Select(pair => $"U+{(int)pair.Key:X4} x{pair.Value}"))}");
            }
        }

        [TestMethod]
        [DataRow("02-01-2017/Asherons-Call-1/pkt_2017-1-29_1485716588_log.pcap")]
        [DataRow("02-01-2017/Asherons-Call-5/pkt_2017-1-31_1485861182_log.pcap")]
        [DataRow("02-01-2017/baron-of-colier-random-last-day/pkt_2017-1-30_1485816047_log.pcap")]
        public void EveryChatMessage_Parses(string capture)
        {
            var path = CaptureMessages.Find(capture);
            if (path == null)
                Assert.Inconclusive($"Capture not found: {capture}");

            var totals = new Totals();
            foreach (var message in CaptureMessages.Read(path))
                Check(totals, message);

            Console.WriteLine(capture);
            totals.Print();

            // These three have little chat in them.
            // The wider run below is the real check.
            Assert.IsTrue(totals.ServerTexts > 0);
        }

        /// <summary>
        /// A wider run, for when a reader changes: every capture under a folder of the capture collection.
        /// Set ACE_CAPTURE_SWEEP to the folder, relative to the collection, and optionally ACE_CAPTURE_SWEEP_LIMIT to the number of files to read.
        /// </summary>
        [TestMethod]
        public void ChatMessages_AcrossAFolderOfCaptures_Parse()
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
            if (message.Data.Length < 4)
                return;

            if (message.FromServer)
                CheckServerMessage(totals, message);
            else
                CheckClientMessage(totals, message);
        }

        private static void CheckServerMessage(Totals totals, CapturedMessage message)
        {
            var data = message.Data;
            var where = $"packet {message.Packet}";

            switch ((GameMessageOpcode)message.Opcode)
            {
                case GameMessageOpcode.HearSpeech:
                case GameMessageOpcode.HearRangedSpeech:
                    Assert.IsTrue(HeardSpeech.TryParse(data, out var speech, out var length), $"{where}: speech");
                    Assert.AreEqual(data.Length, length, $"{where}: speech");
                    totals.Speech++;
                    totals.RangedSpeech += speech.IsRanged ? 1 : 0;
                    totals.CountText(speech.Text);
                    totals.CountText(speech.SenderName);
                    break;

                case GameMessageOpcode.EmoteText:
                case GameMessageOpcode.SoulEmote:
                    Assert.IsTrue(HeardEmote.TryParse(data, out var emote, out length), $"{where}: emote");
                    Assert.AreEqual(data.Length, length, $"{where}: emote");
                    totals.Emotes++;
                    totals.CountText(emote.Text);
                    break;

                case GameMessageOpcode.ServerMessage:
                    Assert.IsTrue(ServerText.TryParse(data, out var text, out length), $"{where}: server text");
                    Assert.AreEqual(data.Length, length, $"{where}: server text");
                    totals.ServerTexts++;
                    totals.CountText(text.Text);
                    break;

                case GameMessageOpcode.TurbineChat:
                    Assert.AreEqual(GameMessageGroupOf.LoginQueue, (int)message.Queue, $"{where}: chat room message off the login queue");
                    Assert.IsTrue(TurbineChat.TryParse(data, out var chat, out length), $"{where}: chat room message");
                    Assert.AreEqual(data.Length, length, $"{where}: chat room message");
                    CheckRoomSizes(data, where);

                    if (chat.BlobType == ChatNetworkBlobType.NETBLOB_EVENT_BINARY)
                    {
                        totals.RoomEvents++;
                        totals.LongRoomTexts += chat.Text.Length >= 128 ? 1 : 0;
                        totals.CountText(chat.Text);
                    }
                    else
                    {
                        Assert.AreEqual(ChatNetworkBlobType.NETBLOB_RESPONSE_BINARY, chat.BlobType, where);
                        totals.RoomResponses++;
                        totals.FailedRoomResponses += chat.Result != 0 ? 1 : 0;
                    }

                    break;

                case GameMessageOpcode.GameEvent:
                    CheckEvent(totals, message, where);
                    break;
            }
        }

        private static void CheckEvent(Totals totals, CapturedMessage message, string where)
        {
            var data = message.Data;
            if (data.Length < 16)
                return;

            int length;

            switch ((GameEventType)BitConverter.ToUInt32(data, 12))
            {
                case GameEventType.Tell:
                    Assert.IsTrue(HeardTell.TryParse(data, out var tell, out length), $"{where}: tell");
                    Assert.AreEqual(data.Length, length, $"{where}: tell");
                    totals.Tells++;
                    totals.CountText(tell.Text);
                    break;

                case GameEventType.ChannelBroadcast:
                    Assert.IsTrue(ChannelBroadcast.TryParse(data, out var broadcast, out length), $"{where}: channel broadcast");
                    Assert.AreEqual(data.Length, length, $"{where}: channel broadcast");
                    totals.Broadcasts++;
                    if (broadcast.SenderName.Length == 0)
                    {
                        totals.BroadcastsWithoutASender++;
                        totals.OwnBroadcastsEchoed += totals.SentToChannels.Remove(broadcast.Text) ? 1 : 0;
                    }

                    totals.CountText(broadcast.Text);
                    break;

                case GameEventType.CommunicationTransientString:
                    Assert.IsTrue(TransientText.TryParse(data, out var transient, out length), $"{where}: transient text");
                    Assert.AreEqual(data.Length, length, $"{where}: transient text");
                    totals.Transients++;
                    totals.CountText(transient.Text);
                    break;

                case GameEventType.PopupString:
                    Assert.IsTrue(PopupText.TryParse(data, out var popup, out length), $"{where}: popup");
                    Assert.AreEqual(data.Length, length, $"{where}: popup");
                    totals.Popups++;
                    totals.CountText(popup.Text);
                    break;

                case GameEventType.WeenieError:
                case GameEventType.WeenieErrorWithString:
                    Assert.IsTrue(ErrorNotice.TryParse(data, out var notice, out length), $"{where}: error");
                    Assert.AreEqual(data.Length, length, $"{where}: error");
                    Assert.AreEqual(BitConverter.ToUInt32(data, 12) == (uint)GameEventType.WeenieErrorWithString, notice.HasText, where);
                    totals.Errors++;
                    break;

                case GameEventType.SetTurbineChatChannels:
                    Assert.IsTrue(ChatRoomList.TryParse(data, out _, out length), $"{where}: room list");
                    Assert.AreEqual(data.Length, length, $"{where}: room list");
                    totals.RoomLists++;
                    break;
            }
        }

        private static void CheckClientMessage(Totals totals, CapturedMessage message)
        {
            var data = message.Data;
            var where = $"packet {message.Packet}";

            if (message.Opcode == (uint)GameMessageOpcode.TurbineChat)
            {
                Assert.AreEqual(GameMessageGroupOf.LoginQueue, (int)message.Queue, $"{where}: chat room request off the login queue");
                Assert.IsTrue(TurbineChat.TryParse(data, out var chat, out var length), $"{where}: chat room request");
                Assert.AreEqual(data.Length, length, $"{where}: chat room request");
                CheckRoomSizes(data, where);
                Assert.AreEqual(ChatNetworkBlobType.NETBLOB_REQUEST_BINARY, chat.BlobType, where);

                var rebuilt = TurbineChat.WriteRequest(chat.ContextId, chat.RoomId, chat.Text, chat.SenderId, chat.ChatType);
                Assert.AreEqual(Convert.ToHexString(data), Convert.ToHexString(rebuilt), $"{where}: chat room request");

                totals.RoomRequests++;
                if (chat.ContextId != totals.LastContext + 1)
                {
                    totals.RoomRequestsOutOfStep++;
                    totals.OutOfStep.Add($"{totals.LastContext} then {chat.ContextId}");
                }

                totals.LastContext = chat.ContextId;
                return;
            }

            // The opcode, the action's number in the session, then which action it is.
            if (message.Opcode != (uint)GameMessageOpcode.GameAction || data.Length < 12)
                return;

            var arguments = data.AsSpan(12);
            var reader = new MessageReader(arguments);
            byte[] rebuiltArguments;

            switch ((GameActionType)BitConverter.ToUInt32(data, 8))
            {
                case GameActionType.Talk:
                    rebuiltArguments = ChatMessages.Text(reader.ReadString16());
                    totals.Says++;
                    break;

                case GameActionType.Emote:
                case GameActionType.SoulEmote:
                    rebuiltArguments = ChatMessages.Text(reader.ReadString16());
                    totals.EmotesSent++;
                    break;

                case GameActionType.Tell:
                    var text = reader.ReadString16();
                    rebuiltArguments = ChatMessages.Tell(text, reader.ReadString16());
                    totals.TellsSent++;
                    break;

                case GameActionType.TalkDirect:
                    text = reader.ReadString16();
                    rebuiltArguments = ChatMessages.TalkDirect(text, reader.ReadUInt32());
                    totals.TellsSentById++;
                    break;

                case GameActionType.ChatChannel:
                    var channel = (Channel)reader.ReadUInt32();
                    var said = reader.ReadString16();
                    rebuiltArguments = ChatMessages.ChatChannel(channel, said);
                    totals.ChannelSends++;
                    totals.SentToChannels.Add(said);
                    break;

                // What the recall commands send: the action and nothing more.
                case GameActionType.TeleToLifestone:
                case GameActionType.TeleToMarketPlace:
                case GameActionType.TeleToHouse:
                case GameActionType.TeleToMansion:
                case GameActionType.TeleToPkArena:
                case GameActionType.TeleToPklArena:
                case GameActionType.RecallAllegianceHometown:
                    Assert.AreEqual(0, arguments.Length, $"{where}: a recall with arguments");
                    totals.Recalls++;
                    return;

                // One number: the character asked about, or 0 for the client's own.
                case GameActionType.QueryAge:
                case GameActionType.QueryBirth:
                    Assert.AreEqual(4, arguments.Length, $"{where}: an age or birth query");
                    totals.AgeAndBirthQueries++;
                    totals.AgeAndBirthQueriesAboutAnother += BitConverter.ToUInt32(arguments) != 0 ? 1 : 0;
                    return;

                case GameActionType.SetAfkMode:
                    Assert.AreEqual(4, arguments.Length, $"{where}: an away switch");
                    Assert.IsTrue(BitConverter.ToUInt32(arguments) <= 1, $"{where}: an away switch");
                    totals.AfkModes++;
                    return;

                case GameActionType.SetAfkMessage:
                    var away = reader.ReadString16();
                    rebuiltArguments = ChatMessages.Text(away);
                    totals.AfkMessages++;
                    totals.AfkMessagesWithoutALineBreak += away.Length > 0 && !away.EndsWith('\n') ? 1 : 0;
                    break;

                default:
                    return;
            }

            Assert.IsFalse(reader.Failed, $"{where}: a chat action that doesn't read");
            Assert.AreEqual(Convert.ToHexString(arguments), Convert.ToHexString(rebuiltArguments), $"{where}: a chat action");
        }

        /// <summary>
        /// Each of a chat room message's two sizes is the number of bytes after it.
        /// The reader doesn't hold a server to that, because ACE writes both 8 larger.
        /// </summary>
        private static void CheckRoomSizes(byte[] data, string where)
        {
            Assert.AreEqual(data.Length - 8, BitConverter.ToInt32(data, 4), $"{where}: a chat room message's first size");
            Assert.AreEqual(data.Length - 40, BitConverter.ToInt32(data, 36), $"{where}: a chat room message's second size");
        }

        private static class GameMessageGroupOf
        {
            public const int LoginQueue = (int)ACE.Networking.Common.GameMessageGroup.LoginQueue;
        }
    }
}
