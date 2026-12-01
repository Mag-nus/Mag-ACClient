using System;
using System.Collections.Generic;

using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The retail client's command words, and what each one runs.
    /// The words are matched without regard to case.
    /// retail: ClientCommunicationSystem::InitializeCommands, ClientCommunicationSystem::StartupTurbineChatSystem, ChannelSystem::GetChannelID
    /// </summary>
    internal static class ChatCommandTable
    {
        private static readonly Dictionary<string, ChatCommand> commands = new Dictionary<string, ChatCommand>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, ChatType> rooms = new Dictionary<string, ChatType>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Channel> channels = new Dictionary<string, Channel>(StringComparer.OrdinalIgnoreCase);

        static ChatCommandTable()
        {
            Add(ChatCommand.Say, "say", "s");
            Add(ChatCommand.Tell, "tell", "t", "send", "whisper", "w");
            Add(ChatCommand.Reply, "reply", "r", "rp");
            Add(ChatCommand.Retell, "retell", "rt");
            Add(ChatCommand.Emote, "e", "em", "emote", "me");
            Add(ChatCommand.Channel, "a", "co-vassals", "covassals", "covassal", "c", "fellowship", "fellows", "fellow", "f", "group", "g", "party",
                "monarch", "m", "patron", "p", "vassals", "vassal", "v");
            Add(ChatCommand.AllegianceBroadcast, "ab");
            Add(ChatCommand.Afk, "afk");
            Add(ChatCommand.Age, "age");
            Add(ChatCommand.Birth, "birth");
            Add(ChatCommand.Lifestone, "lifestone", "lif", "ls");
            Add(ChatCommand.Marketplace, "marketplace", "mar", "mp");
            Add(ChatCommand.HouseRecall, "hor", "hr");
            Add(ChatCommand.MansionRecall, "hom", "hoa");
            Add(ChatCommand.PkArena, "pkarena", "pka");
            Add(ChatCommand.PkLiteArena, "pklarena", "pla");
            Add(ChatCommand.AllegianceHometown, "alh", "ah");

            // The rest of the retail client's 107 words that run something.
            // Nine more are only topics of its help: commands, allegiances, channels, chatting, mr, pr, death, status and text.
            Add(ChatCommand.NotSupported, "allegiance", "all", "index", "clist", "off", "on", "chat", "clear", "consent", "corpse", "cor", "day", "die",
                "emotes", "endurance", "fillcomps", "filter", "framerate", "friends", "friends_add", "friends_remove", "?", "help", "house", "hou",
                "hslist", "join", "leave", "loadautoui", "loadfile", "loadui", "loc", "lockui", "messagetypes", "message_types", "msgtypes",
                "msg_types", "motd", "notell", "pklite", "pkl", "permit", "render", "saveautoui", "saveui", "log", "speaker", "squelch", "title",
                "unfilter", "unsquelch", "version");

            // When the server uses chat rooms, these words are theirs, and "a" no longer means the allegiance channel.
            AddRoom(ChatType.Allegiance, "a", "guild", "gu");
            AddRoom(ChatType.General, "general", "cg");
            AddRoom(ChatType.Trade, "trade", "ct");
            AddRoom(ChatType.LFG, "lfg", "clfg");
            AddRoom(ChatType.Roleplay, "roleplay", "crp");
            AddRoom(ChatType.Society, "society", "soc");
            AddRoom(ChatType.Olthoi, "olthoi", "o");

            AddChannel(Channel.AllegianceBroadcast, "allegiance", "a", "ab");
            AddChannel(Channel.CoVassals, "co-vassals", "covassals", "covassal", "c");
            AddChannel(Channel.Monarch, "monarch", "m");
            AddChannel(Channel.Patron, "patron", "p");
            AddChannel(Channel.Vassals, "vassals", "vassal", "v");
            AddChannel(Channel.Fellow, "fellowship", "fellows", "fellow", "f", "group", "g", "party");
            AddChannel(Channel.Advocate1, "av", "av1", "advocate", "advocate1");
            AddChannel(Channel.Advocate2, "av2", "advocate2");
            AddChannel(Channel.Advocate3, "av3", "advocate3");
            AddChannel(Channel.Abuse, "abuse");
            AddChannel(Channel.Admin, "ad", "admin");
            AddChannel(Channel.Audit, "au", "audit");
            AddChannel(Channel.Help, "help");
            AddChannel(Channel.Sentinel, "sent", "sentinel");
            AddChannel(Channel.SocietyCelHanBroadcast, "celestialhand", "celhan");
            AddChannel(Channel.SocietyEldWebBroadcast, "eldrytchweb", "eldweb");
            AddChannel(Channel.SocietyRadBloBroadcast, "radiantblood", "radblo");
            AddChannel(Channel.Olthoi, "olthoi", "ol");
        }

        /// <summary>
        /// How many of the retail client's command words are here, for the tests.
        /// </summary>
        public static int CommandCount => commands.Count;

        public static bool TryGetCommand(string word, out ChatCommand command)
        {
            return commands.TryGetValue(word, out command);
        }

        public static bool TryGetRoom(string word, out ChatType room)
        {
            return rooms.TryGetValue(word, out room);
        }

        /// <summary>
        /// The channel a word names, or <see cref="Channel.Undef"/>.
        /// </summary>
        public static Channel GetChannel(string word)
        {
            return channels.TryGetValue(word, out var channel) ? channel : Channel.Undef;
        }

        private static void Add(ChatCommand command, params string[] words)
        {
            foreach (var word in words)
                commands.Add(word, command);
        }

        private static void AddRoom(ChatType room, params string[] words)
        {
            foreach (var word in words)
                rooms.Add(word, room);
        }

        private static void AddChannel(Channel channel, params string[] words)
        {
            foreach (var word in words)
                channels.Add(word, channel);
        }
    }
}
