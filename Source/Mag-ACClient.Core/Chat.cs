using System;
using System.Threading;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What the character says.
    /// What it hears comes with the rest of the server's messages: pass each to <see cref="ChatMessage.TryRead"/>.<para />
    /// <see cref="Submit"/> takes a line as a player types it, with the retail client's commands.
    /// The other methods send text as given.
    /// </summary>
    public sealed class Chat
    {
        // Object IDs in this range are players' characters.
        private const uint FirstPlayerId = 0x50000001;
        private const uint LastPlayerId = 0x6FFFFFFF;

        // retail: ClientCommunicationSystem::DoAFK cuts a longer message to this.
        private const int MaxAfkMessageLength = 192;

        private static readonly char[] whitespace = { ' ', '\t', '\r', '\n' };
        private static readonly char[] wordSeparators = { ' ', '\t' };

        private readonly ClientSession session;
        private readonly CharacterState character;
        private readonly TimeProvider timeProvider;
        private readonly long startTimestamp;
        private readonly Lock gate = new Lock();

        private ChatRoomList rooms;
        private uint roomRequests;

        // Who last sent the character a tell, and whom the character last sent one by name.
        private uint lastTeller;
        private string lastTelleeName;

        // retail: ClientCommunicationSystem::IsMessageSpam, which counts in whole seconds.
        private long lastRoomCheck;
        private long roomMessageCount;

        internal Chat(ClientSession session, CharacterState character, TimeProvider timeProvider)
        {
            this.session = session;
            this.character = character;
            this.timeProvider = timeProvider;
            startTimestamp = timeProvider.GetTimestamp();
        }

        /// <summary>
        /// The chat rooms the server has given the character.
        /// Every room is 0 until it has.
        /// </summary>
        public ChatRoomList Rooms
        {
            get
            {
                lock (gate)
                    return rooms;
            }
        }

        /// <summary>
        /// The player who last sent the character a tell, whom a reply goes to, or 0.
        /// </summary>
        public uint LastTeller
        {
            get
            {
                lock (gate)
                    return lastTeller;
            }
        }

        /// <summary>
        /// Takes a line as a player types it into the retail client's chat box, and does what that client does with it.
        /// A line that starts with <c>/</c> or <c>@</c> is a command.
        /// One that starts with <c>:</c> or <c>;</c> is an emote, and anything else is said aloud.
        /// A command the retail client doesn't have goes to the server as speech, <c>@</c> and all, which is how a server gets commands of its own.
        /// <para />
        /// Not done: the poses the retail client takes out of speech, which are in the dat files, and the chat box's choice of whom to talk to.
        /// retail: ClientCommunicationSystem::OnChatCommand, ClientCommunicationSystem::DoCommand
        /// </summary>
        public ChatInputResult Submit(string line)
        {
            ArgumentNullException.ThrowIfNull(line);

            line = line.Trim(whitespace);
            if (line.Length == 0)
                return ChatInputResult.Nothing;

            switch (line[0])
            {
                case '/':
                    return RunCommand("@" + line.Substring(1));

                case '@':
                    return RunCommand(line);

                case ':':
                case ';':
                    return RunCommand("@emote " + line.Substring(1));

                default:
                    return SayAloud(line);
            }
        }

        /// <summary>
        /// Says something aloud.
        /// </summary>
        public void Say(string text)
        {
            session.SendGameAction(GameActionType.Talk, ChatMessages.Text(text));
        }

        public void Emote(string text)
        {
            session.SendGameAction(GameActionType.Emote, ChatMessages.Text(text));
        }

        public void SoulEmote(string text)
        {
            session.SendGameAction(GameActionType.SoulEmote, ChatMessages.Text(text));
        }

        /// <summary>
        /// Says something to one character, by name.
        /// </summary>
        public void Tell(string targetName, string text)
        {
            session.SendGameAction(GameActionType.Tell, ChatMessages.Tell(text, targetName));
        }

        /// <summary>
        /// Says something to one object, by its ID.
        /// </summary>
        public void Tell(uint targetId, string text)
        {
            session.SendGameAction(GameActionType.TalkDirect, ChatMessages.TalkDirect(text, targetId));
        }

        /// <summary>
        /// Says something on one of the game's own channels, such as the fellowship's or the allegiance's.
        /// </summary>
        public void SendToChannel(Channel channel, string text)
        {
            session.SendGameAction(GameActionType.ChatChannel, ChatMessages.ChatChannel(channel, text));
        }

        /// <summary>
        /// Says something in a chat room, such as General or Trade.
        /// It returns false if the server hasn't given the character a room of that kind.
        /// </summary>
        public bool SendToRoom(ChatType room, string text)
        {
            uint roomId;
            uint contextId;

            lock (gate)
            {
                roomId = rooms.GetRoom(room);
                if (roomId == 0)
                    return false;

                // The retail client numbers its requests from 1.
                contextId = ++roomRequests;
            }

            session.Connection.Send(TurbineChat.WriteRequest(contextId, roomId, text, session.CharacterId, room), GameMessageGroup.LoginQueue);
            return true;
        }

        /// <summary>
        /// Takes the list of rooms when the server sends it, and notes who sends the character a tell.
        /// </summary>
        internal void Process(InboundMessage message)
        {
            if (message.Opcode != (uint)GameMessageOpcode.GameEvent)
                return;

            // The opcode, the character, the event's number, then which event it is.
            var data = message.Data.Span;
            if (data.Length < 16)
                return;

            switch ((GameEventType)BitConverter.ToUInt32(data.Slice(12)))
            {
                case GameEventType.SetTurbineChatChannels:
                    if (ChatRoomList.TryParse(data, out var list))
                    {
                        lock (gate)
                            rooms = list;
                    }

                    break;

                // retail: ClientCommunicationSystem::Handle_Communication__HearDirectSpeech keeps the sender if it is a player.
                case GameEventType.Tell:
                    if (HeardTell.TryParse(data, out var tell) && tell.TargetId == session.CharacterId
                        && tell.SenderId >= FirstPlayerId && tell.SenderId <= LastPlayerId)
                    {
                        lock (gate)
                            lastTeller = tell.SenderId;
                    }

                    break;
            }
        }

        /// <summary>
        /// Forgets what belongs to one world session.
        /// The count of chat room requests carries on, as the retail client's does.
        /// </summary>
        internal void Reset()
        {
            lock (gate)
            {
                rooms = default;
                lastTeller = 0;
                lastTelleeName = null;
            }
        }

        /// <summary>
        /// retail: ClientCommunicationSystem::DoCommand
        /// </summary>
        private ChatInputResult RunCommand(string line)
        {
            // Words are split at spaces and tabs, and a run of them counts as one.
            var words = line.Split(wordSeparators, StringSplitOptions.RemoveEmptyEntries);

            // The command word loses its first character, and any commas at its end.
            var word = words[0].Substring(1).TrimEnd(',');
            var arguments = words.AsSpan(1);

            var usesRooms = session.Characters != null && session.Characters.UseTurbineChat;

            if (usesRooms && ChatCommandTable.TryGetRoom(word, out var room))
                return SayInRoom(room, arguments);

            if (ChatCommandTable.TryGetCommand(word, out var command))
                return RunCommand(command, word, arguments);

            // Not one of the client's commands: a channel by name, or else something for the server.
            if (SayOnChannel(word, arguments))
                return ChatInputResult.Sent;

            Say(line);
            return ChatInputResult.Sent;
        }

        private ChatInputResult RunCommand(ChatCommand command, string word, ReadOnlySpan<string> arguments)
        {
            switch (command)
            {
                // retail: ClientCommunicationSystem::DoSay
                case ChatCommand.Say:
                    var said = Join(arguments).Trim(whitespace);
                    return said.Length == 0 ? ChatInputResult.Refused("You must specify the text you wish to say!") : SayAloud(said);

                case ChatCommand.Tell:
                    return TellByName(arguments);

                // retail: ClientCommunicationSystem::DoReply
                case ChatCommand.Reply:
                    var reply = Join(arguments).Trim(whitespace);
                    if (reply.Length == 0)
                        return ChatInputResult.Refused("You must specify the text you wish to say!");

                    var teller = LastTeller;
                    if (teller == 0)
                        return ChatInputResult.Refused("Someone must @tell you first!");

                    Tell(teller, reply);
                    return ChatInputResult.Sent;

                // retail: ClientCommunicationSystem::DoReTell
                case ChatCommand.Retell:
                    var again = Join(arguments).Trim(whitespace);
                    if (again.Length == 0)
                        return ChatInputResult.Nothing;

                    string tellee;
                    lock (gate)
                        tellee = lastTelleeName;

                    if (string.IsNullOrEmpty(tellee))
                        return ChatInputResult.Refused("You must first provide a name using @tell");

                    Tell(tellee, again);
                    return ChatInputResult.Sent;

                // retail: ClientCommunicationSystem::DoEmote
                case ChatCommand.Emote:
                    var emote = Join(arguments);
                    if (emote.Length == 0)
                        return ChatInputResult.Nothing;

                    Emote(emote);
                    return ChatInputResult.Sent;

                // retail: ClientCommunicationSystem::DoStupidChannelHack
                case ChatCommand.Channel:
                    if (arguments.Length == 0)
                        return ChatInputResult.Refused("You must specify the text you wish to broadcast!");

                    return SayOnChannel(word, arguments) ? ChatInputResult.Sent : ChatInputResult.NotValid;

                // retail: ClientCommunicationSystem::DoAllegianceBroadcast
                case ChatCommand.AllegianceBroadcast:
                    var broadcast = Join(arguments);
                    if (broadcast.Length == 0)
                        return ChatInputResult.NotValid;

                    SendToChannel(Channel.AllegianceBroadcast, broadcast);
                    return ChatInputResult.Sent;

                case ChatCommand.Afk:
                    return SetAfk(arguments);

                // retail: CM_Character::Event_QueryAge and Event_QueryBirth, about the character itself
                case ChatCommand.Age:
                    session.SendGameAction(GameActionType.QueryAge, stackalloc byte[4]);
                    return ChatInputResult.Sent;

                case ChatCommand.Birth:
                    session.SendGameAction(GameActionType.QueryBirth, stackalloc byte[4]);
                    return ChatInputResult.Sent;

                case ChatCommand.Lifestone:
                    return Recall(GameActionType.TeleToLifestone, arguments, "Please see @help lifestone for more information on how to use this command.");

                case ChatCommand.Marketplace:
                    return Recall(GameActionType.TeleToMarketPlace, arguments, "Please see @help marketplace for more information on how to use this command.");

                case ChatCommand.HouseRecall:
                    return Recall(GameActionType.TeleToHouse, arguments, "Please see @help House for more information on how to use this command");

                case ChatCommand.MansionRecall:
                    return Recall(GameActionType.TeleToMansion, arguments, "Please see @help House for more information on how to use this command");

                case ChatCommand.PkArena:
                    return Recall(GameActionType.TeleToPkArena, arguments, "Please see @help pkarena for more information on how to use this command.");

                case ChatCommand.PkLiteArena:
                    return Recall(GameActionType.TeleToPklArena, arguments, "Please see @help pklarena for more information on how to use this command.");

                case ChatCommand.AllegianceHometown:
                    return Recall(GameActionType.RecallAllegianceHometown, arguments, "This command takes no arguments!");

                default:
                    return new ChatInputResult(ChatInputOutcome.NotSupported, $"This client doesn't do the retail client's \"{word}\" command yet.");
            }
        }

        /// <summary>
        /// Plain speech.
        /// The retail client first takes out anything between asterisks or angle brackets that names a pose, which this doesn't.
        /// retail: ClientCommunicationSystem::PublicChat
        /// </summary>
        private ChatInputResult SayAloud(string text)
        {
            text = text.Trim(whitespace);
            if (text.Length == 0)
                return ChatInputResult.Nothing;

            Say(text);
            return ChatInputResult.Sent;
        }

        /// <summary>
        /// The name is everything up to the first comma, and the text everything after it.
        /// retail: ClientCommunicationSystem::DoTell, JoinArgsAsName
        /// </summary>
        private ChatInputResult TellByName(ReadOnlySpan<string> arguments)
        {
            // A name's leading plus signs, which mark a server's staff, aren't part of it.
            var joined = Join(arguments).Trim(whitespace).TrimStart('+');

            var comma = joined.IndexOf(',');
            if (comma < 1)
                return ChatInputResult.Refused("Use comma after the name for targeted chat.");

            var name = joined.Substring(0, comma);
            var text = joined.Substring(comma + 1).Trim(whitespace);

            lock (gate)
                lastTelleeName = name;

            Tell(name, text);
            return ChatInputResult.Sent;
        }

        /// <summary>
        /// Says the words on the channel the command word names, if it names one.
        /// retail: ClientCommunicationSystem::DoChannelCommand
        /// </summary>
        private bool SayOnChannel(string word, ReadOnlySpan<string> arguments)
        {
            if (arguments.Length == 0)
                return false;

            var channel = ChatCommandTable.GetChannel(word);
            if (channel == Channel.Undef || channel == Channel.Help)
                return false;

            SendToChannel(channel, Join(arguments));
            return true;
        }

        /// <summary>
        /// retail: the ClientCommunicationSystem::DoTurbineChat functions, ClientCommunicationSystem::SendTurbineChat
        /// </summary>
        private ChatInputResult SayInRoom(ChatType room, ReadOnlySpan<string> arguments)
        {
            if (arguments.Length == 0)
                return ChatInputResult.NotValid;

            if (Rooms.GetRoom(room) == 0)
                return ChatInputResult.Refused("Turbine chat is not available.");

            // Only an Olthoi character listens to the Olthoi room.
            if (room == ChatType.Olthoi && !IsOlthoi())
                return ChatInputResult.Refused("You are not listening to the Olthoi channel!");

            // The retail client won't send a line break, or the mark-up that makes a name in chat a link.
            var text = Join(arguments);
            if (text.Contains('\n') || text.Contains("<tell:", StringComparison.OrdinalIgnoreCase))
                return ChatInputResult.NotValid;

            if (IsRoomSpam())
                return ChatInputResult.Refused("You must wait 0s before communicating again!");

            return SendToRoom(room, text) ? ChatInputResult.Sent : ChatInputResult.Refused("Turbine chat is not available.");
        }

        /// <summary>
        /// The retail client's limit on chat room messages: about one a second, and two seconds' quiet after going over.
        /// retail: ClientCommunicationSystem::IsMessageSpam
        /// </summary>
        private bool IsRoomSpam()
        {
            // Whole seconds, from 1 so that 0 can mean no message has been checked yet.
            var now = (long)timeProvider.GetElapsedTime(startTimestamp).TotalSeconds + 1;

            lock (gate)
            {
                var last = lastRoomCheck;
                lastRoomCheck = now;

                if (last == 0)
                    return false;

                roomMessageCount = Math.Max(0, roomMessageCount + 1 - (now - last));
                return roomMessageCount > 0;
            }
        }

        /// <summary>
        /// retail: ClientCommunicationSystem::DoAFK
        /// </summary>
        private ChatInputResult SetAfk(ReadOnlySpan<string> arguments)
        {
            var what = arguments.Length == 0 ? "on" : arguments[0];
            var isAfk = character.GetBool(PropertyBool.Afk) == true;

            if (what.Equals("on", StringComparison.OrdinalIgnoreCase))
            {
                if (isAfk)
                    return ChatInputResult.Nothing;

                session.SendGameAction(GameActionType.SetAfkMode, BitConverter.GetBytes(1u));
                return ChatInputResult.Sent;
            }

            if (what.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                if (!isAfk)
                    return ChatInputResult.Nothing;

                session.SendGameAction(GameActionType.SetAfkMode, BitConverter.GetBytes(0u));
                return ChatInputResult.Sent;
            }

            if (what.Equals("msg", StringComparison.OrdinalIgnoreCase))
            {
                // An empty message asks for the server's own.
                var text = Join(arguments.Slice(1)).Trim(' ');
                if (text.Length > 0)
                {
                    if (text.Length > MaxAfkMessageLength)
                        text = text.Substring(0, MaxAfkMessageLength);

                    if (!text.Contains('\n'))
                        text += "\n";
                }

                session.SendGameAction(GameActionType.SetAfkMessage, ChatMessages.Text(text));
                return ChatInputResult.Sent;
            }

            return ChatInputResult.NotValid;
        }

        private ChatInputResult Recall(GameActionType action, ReadOnlySpan<string> arguments, string help)
        {
            if (arguments.Length != 0)
                return ChatInputResult.Refused(help);

            session.SendGameAction(action);
            return ChatInputResult.Sent;
        }

        private bool IsOlthoi()
        {
            var heritage = (HeritageGroup)(character.GetInt(PropertyInt.HeritageGroup) ?? 0);
            return heritage == HeritageGroup.Olthoi || heritage == HeritageGroup.OlthoiAcid;
        }

        /// <summary>
        /// Puts the words back together with one space between them.
        /// retail: JoinArgs
        /// </summary>
        private static string Join(ReadOnlySpan<string> words)
        {
            return string.Join(' ', words);
        }
    }
}
