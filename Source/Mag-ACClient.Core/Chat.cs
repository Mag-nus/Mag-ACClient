using System;
using System.Collections.Generic;
using System.Threading;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Networking;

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

        // The refusals that a room's command and the chat box's talk focus share.
        private const string NoRooms = "Turbine chat is not available.";
        private const string TooSoon = "You must wait 0s before communicating again!";

        private static readonly char[] whitespace = { ' ', '\t', '\r', '\n' };
        private static readonly char[] wordSeparators = { ' ', '\t' };

        // Two rooms can share an ID, and the first one here then names it.
        private static readonly ChatType[] roomMatchOrder =
        {
            ChatType.Allegiance, ChatType.General, ChatType.Trade, ChatType.LFG, ChatType.Roleplay, ChatType.Olthoi,
            ChatType.Society, ChatType.SocietyCelHan, ChatType.SocietyEldWeb, ChatType.SocietyRadBlo,
        };

        private readonly ClientSession session;
        private readonly CharacterState character;
        private readonly TimeProvider timeProvider;
        private readonly long startTimestamp;
        private readonly Lock gate = new Lock();

        private GameEventSetTurbineChatChannels rooms;
        private uint roomRequests;

        // Who last sent the character a tell, and whom the character last sent one by name.
        private uint lastTeller;
        private string lastTellerName;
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
        public GameEventSetTurbineChatChannels Rooms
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
        /// The name of <see cref="LastTeller"/>, or null.
        /// </summary>
        public string LastTellerName
        {
            get
            {
                lock (gate)
                    return lastTellerName;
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
        /// Retail EoR 11.6096 ClientCommunicationSystem::IsMessageSafe (0x0056FB20):
        /// rejects messages over 255 characters (its length of 0x100 counts the ending NUL), newlines, and raw &lt;tell: markup injection.
        /// </summary>
        public static bool IsMessageSafe(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length >= 0x100)
                return false;

            if (text.IndexOf('\n') >= 0)
                return false;

            if (text.IndexOf("<tell:", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;

            return true;
        }

        /// <summary>
        /// Whether one of the server's squelch masks covers a kind of text. "All" is covered when all of its first 128 bits are set.
        /// retail: SquelchInfo::IsSquelched
        /// </summary>
        public static bool MaskCovers(IReadOnlyList<uint> mask, ChatMessageType type)
        {
            if (mask == null)
                return false;

            if (type == ChatMessageType.AllChannels)
                return mask.Count >= 4 && (mask[0] & mask[1] & mask[2] & mask[3]) == uint.MaxValue;

            var word = (int)type >> 5;
            return word < mask.Count && (mask[word] & (1u << ((int)type & 31))) != 0;
        }

        /// <summary>
        /// Says something aloud.
        /// </summary>
        public void Say(string text)
        {
            session.SendAction(new GameActionTalk(text));
        }

        public void Emote(string text)
        {
            session.SendAction(new GameActionEmote(text));
        }

        public void SoulEmote(string text)
        {
            session.SendAction(new GameActionSoulEmote(text));
        }

        /// <summary>
        /// Says something to one character, by name.
        /// </summary>
        public void Tell(string targetName, string text)
        {
            session.SendAction(new GameActionTell(text, targetName));
        }

        /// <summary>
        /// Says something to one object, by its ID.
        /// </summary>
        public void Tell(uint targetId, string text)
        {
            session.SendAction(new GameActionTalkDirect(text, targetId));
        }

        /// <summary>
        /// Says something on one of the game's own channels, such as the fellowship's or the allegiance's.
        /// </summary>
        public void SendToChannel(Channel channel, string text)
        {
            session.SendAction(new GameActionChatChannel(channel, text));
        }

        /// <summary>
        /// Says something in a chat room, such as General or Trade.
        /// It returns false if the server hasn't given the character a room of that kind.
        /// </summary>
        public bool SendToRoom(ChatType room, string text)
        {
            if (!IsMessageSafe(text))
                return false;

            uint roomId;
            uint contextId;

            lock (gate)
            {
                roomId = GetRoom(rooms, room);
                if (roomId == 0)
                    return false;

                // The retail client numbers its requests from 1.
                contextId = ++roomRequests;
            }

            session.Send(new GameMessageTurbineChatRequest
            {
                TargetType = 1,
                ContextId = contextId,
                RoomId = roomId,
                Text = text,
                SenderId = session.CharacterId,
                ChatType = room,
            });

            return true;
        }

        /// <summary>
        /// Sets a chat room line's <see cref="ChatMessage.RoomType"/> from the room it came in, and returns false for a room the character doesn't have.
        /// Any other kind of message is left alone.<para />
        /// The kind the message itself names is not used: the retail client's Talk Focus sends Allegiance for General, Trade and the rest.
        /// retail: ChatRoomTracker::GetChatFormat
        /// </summary>
        public bool TryMatchRoom(ChatMessage chat)
        {
            if (chat.Kind != ChatKind.Room)
                return true;

            var list = Rooms;
            foreach (var type in roomMatchOrder)
            {
                if (chat.RoomId != 0 && GetRoom(list, type) == chat.RoomId)
                {
                    chat.RoomType = type;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Takes the list of rooms when the server sends it, and notes who sends the character a tell.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            switch (message.EventType())
            {
                case GameEventType.SetTurbineChatChannels:
                    if (message.TryReadEvent(out GameEventSetTurbineChatChannels list))
                    {
                        lock (gate)
                            rooms = list;
                    }

                    break;

                // retail: ClientCommunicationSystem::Handle_Communication__HearDirectSpeech keeps the sender of a tell to the character,
                // if it is another player whose words the character understands.
                case GameEventType.Tell:
                    if (message.TryReadEvent(out GameEventTell tell) && tell.TargetId == session.CharacterId && tell.SenderId != tell.TargetId
                        && tell.SenderId >= FirstPlayerId && tell.SenderId <= LastPlayerId)
                    {
                        var name = tell.SenderName;
                        if (OlthoiSpeech.Garble(ref name, IsOlthoi(), character.GetBool(PropertyBool.NoOlthoiTalk) == true) != null)
                            break;

                        lock (gate)
                        {
                            lastTeller = tell.SenderId;
                            lastTellerName = name;
                        }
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
                lastTellerName = null;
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

            var usesRooms = session.Characters is { UseTurbineChat: true };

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
                    session.SendAction(new GameActionQueryAge(0));
                    return ChatInputResult.Sent;

                case ChatCommand.Birth:
                    session.SendAction(new GameActionQueryBirth(0));
                    return ChatInputResult.Sent;

                case ChatCommand.Lifestone:
                    return Recall(new GameActionTeleToLifestone(), arguments, "Please see @help lifestone for more information on how to use this command.");

                case ChatCommand.Marketplace:
                    return Recall(new GameActionTeleToMarketPlace(), arguments, "Please see @help marketplace for more information on how to use this command.");

                case ChatCommand.HouseRecall:
                    return Recall(new GameActionTeleToHouse(), arguments, "Please see @help House for more information on how to use this command");

                case ChatCommand.MansionRecall:
                    return Recall(new GameActionTeleToMansion(), arguments, "Please see @help House for more information on how to use this command");

                case ChatCommand.PkArena:
                    return Recall(new GameActionTeleToPkArena(), arguments, "Please see @help pkarena for more information on how to use this command.");

                case ChatCommand.PkLiteArena:
                    return Recall(new GameActionTeleToPklArena(), arguments, "Please see @help pklarena for more information on how to use this command.");

                case ChatCommand.AllegianceHometown:
                    return Recall(new GameActionRecallAllegianceHometown(), arguments, "This command takes no arguments!");

                default:
                    return new ChatInputResult(ChatInputOutcome.NotSupported, $"This client doesn't do the retail client's \"{word}\" command yet.");
            }
        }

        /// <summary>
        /// Says a whole line in a chat room, as the chat box does when it is set to talk to one.
        /// Unlike the room's command it sends the words as typed, and drops a line that isn't safe to send without a word.
        /// retail: ClientCommunicationSystem::OnChatCommand, ClientCommunicationSystem::SendTurbineChat
        /// </summary>
        public ChatInputResult TalkInRoom(ChatType room, string text)
        {
            if (GetRoom(Rooms, room) == 0)
                return ChatInputResult.RefusedInChat(NoRooms);

            if (!IsListening(room))
                return ChatInputResult.RefusedInChat(NotListening(room));

            if (!IsMessageSafe(text))
                return ChatInputResult.Nothing;

            if (IsRoomSpam())
                return ChatInputResult.RefusedInChat(TooSoon);

            return SendToRoom(room, text) ? ChatInputResult.Sent : ChatInputResult.RefusedInChat(NoRooms);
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
            // Each refusal is followed by "not a valid command", as the command's function fails.
            if (arguments.Length == 0)
                return ChatInputResult.NotValid with { AlsoNotValid = true };

            if (GetRoom(Rooms, room) == 0)
                return (room == ChatType.Allegiance
                    ? ChatInputResult.Refused("You are not in an allegiance!")
                    : ChatInputResult.RefusedInChat(NoRooms)) with { AlsoNotValid = true };

            if (!IsListening(room))
                return ChatInputResult.RefusedInChat(NotListening(room));

            // The retail client won't send a line break, the mark-up that makes a name in chat a link, or too long a line.
            var text = Join(arguments);
            if (!IsMessageSafe(text))
                return ChatInputResult.NotValid;

            if (IsRoomSpam())
                return ChatInputResult.RefusedInChat(TooSoon) with { AlsoNotValid = true };

            return SendToRoom(room, text) ? ChatInputResult.Sent : ChatInputResult.RefusedInChat(NoRooms) with { AlsoNotValid = true };
        }

        private static string NotListening(ChatType room) => $"You are not listening to the {room} channel!";

        // Only an Olthoi character listens to the Olthoi room; the others are character options.
        private bool IsListening(ChatType room)
        {
            return room switch
            {
                ChatType.Allegiance => character.HasOption(CharacterOption.ListenToAllegianceChat),
                ChatType.General => character.HasOption(CharacterOption.ListenToGeneralChat),
                ChatType.Trade => character.HasOption(CharacterOption.ListenToTradeChat),
                ChatType.LFG => character.HasOption(CharacterOption.ListenToLFGChat),
                ChatType.Roleplay => character.HasOption(CharacterOption.ListenToRoleplayChat),
                ChatType.Society => character.HasOption(CharacterOption.ListenToSocietyChat),
                ChatType.Olthoi => IsOlthoi(),
                _ => true
            };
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

                session.SendAction(new GameActionSetAfkMode(true));
                return ChatInputResult.Sent;
            }

            if (what.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                if (!isAfk)
                    return ChatInputResult.Nothing;

                session.SendAction(new GameActionSetAfkMode(false));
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

                session.SendAction(new GameActionSetAfkMessage(text));
                var shown = text.Length > 0 ? text.TrimEnd('\n') : "I am currently away from the keyboard.";
                return ChatInputResult.Sent with { Message = "New AFK message set: " + shown, InChat = true };
            }

            // retail: ClientCommunicationSystem::HelpAFK
            return ChatInputResult.RefusedInChat(HelpTexts.Afk);
        }

        private ChatInputResult Recall<T>(in T action, ReadOnlySpan<string> arguments, string help) where T : IGameAction<T>
        {
            if (arguments.Length != 0)
                return ChatInputResult.Refused(help);

            session.SendAction(action);
            return ChatInputResult.Sent;
        }

        /// <summary>
        /// The ID of the room of one kind, or 0.
        /// </summary>
        private static uint GetRoom(in GameEventSetTurbineChatChannels rooms, ChatType type)
        {
            switch (type)
            {
                case ChatType.Allegiance: return rooms.Allegiance;
                case ChatType.General: return rooms.General;
                case ChatType.Trade: return rooms.Trade;
                case ChatType.LFG: return rooms.Lfg;
                case ChatType.Roleplay: return rooms.Roleplay;
                case ChatType.Olthoi: return rooms.Olthoi;
                case ChatType.Society: return rooms.Society;
                case ChatType.SocietyCelHan: return rooms.SocietyCelestialHand;
                case ChatType.SocietyEldWeb: return rooms.SocietyEldrytchWeb;
                case ChatType.SocietyRadBlo: return rooms.SocietyRadiantBlood;
                default: return 0;
            }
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
