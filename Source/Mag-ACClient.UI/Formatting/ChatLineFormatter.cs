using System;

using ACE.Entity.Enum;

using Mag_ACClient.Core;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Retail's lines for what the character hears, each with its kind of text.
    /// </summary>
    // retail: the ClientCommunicationSystem::Handle_Communication__ functions
    public static class ChatLineFormatter
    {
        // Object IDs in this range are players' characters, whose names in chat are links.
        private const uint FirstPlayerId = 0x50000001;
        private const uint LastPlayerId = 0x6FFFFFFF;

        /// <param name="own">The character said it itself.</param>
        /// <param name="sent">The kind of text the message carries, if it carries one.</param>
        public static (string Line, ChatMessageType Type) Format(ChatKind kind, string text, string name, uint senderId, bool own,
            Channel channel = Channel.Undef, ChatType roomType = ChatType.Undef, ChatMessageType? sent = null)
        {
            var type = sent ?? ChatMessageType.Broadcast;
            text = text?.TrimEnd('\r', '\n');
            if (string.IsNullOrEmpty(text))
                return (null, type);

            var named = !string.IsNullOrEmpty(name);
            var linked = named && senderId is >= FirstPlayerId and <= LastPlayerId ? FormatNameLink(senderId, name) : name;

            switch (kind)
            {
                // retail: Handle_Communication__HearSpeech
                case ChatKind.Speech:
                    if (own)
                        return ($"You say, \"{text}\"", type);
                    return (named ? $"{linked} says, \"{text}\"" : text, type);

                // retail: Handle_Communication__HearDirectSpeech
                case ChatKind.Tell:
                    if (own)
                        return ($"You think, \"{text}\"", type);
                    return (named ? $"{linked} tells you, \"{text}\"" : text, type);

                // retail: Handle_Communication__HearEmote, which leaves out the space before an apostrophe
                case ChatKind.Emote:
                    return (!named ? text : text[0] == '\'' ? $"{name}{text}" : $"{name} {text}", type);

                case ChatKind.Channel:
                    return FormatChannelLine(channel, name, text);

                // retail: ChatRoomTracker::GetChatFormat
                case ChatKind.Room:
                    var label = FormatChatRoomLabel(roomType);
                    return (named ? $"[{label}] {FormatNameLink(0, name)} says, \"{text}\"" : $"[{label}] {text}", ChatRoomType(roomType));

                case ChatKind.Transient:
                    return (text, (ChatMessageType)ChatManager.TransientNoticeChannel);

                default:
                    return (text, type);
            }
        }

        private static string FormatNameLink(uint id, string name) => $"<Tell:IIDString:{id}:{name}>{name}<\\Tell>";

        // A line with no sender's name is the character's own. retail: Handle_Communication__ChannelBroadcast
        private static (string Line, ChatMessageType Type) FormatChannelLine(Channel channel, string sender, string text)
        {
            var channelName = ChannelName(channel);
            var link = string.IsNullOrEmpty(sender) ? null : FormatNameLink(0, sender);
            var said = $"\"{text}\"";

            switch (channel)
            {
                case Channel.Fellow:
                    return (link == null ? $"[Fellowship] You say, {said}" : $"[Fellowship] {link} says, {said}", ChatMessageType.Fellowship);
                case Channel.Vassals:
                    return link == null
                        ? ($"You say to your {channelName}, {said}", ChatMessageType.SocialSend)
                        : ($"Your patron {link} says to you, {said}", ChatMessageType.Social);
                case Channel.Patron:
                    return link == null
                        ? ($"You say to your {channelName}, {said}", ChatMessageType.SocialSend)
                        : ($"Your vassal {link} says to you, {said}", ChatMessageType.Social);
                case Channel.Monarch:
                    return link == null
                        ? ($"You say to your {channelName}, {said}", ChatMessageType.SocialSend)
                        : ($"Your follower {link} says to you, {said}", ChatMessageType.Social);
                case Channel.CoVassals:
                    return (link == null ? $"[Co-Vassals] You say, {said}" : $"[Co-Vassals] {link} says, {said}", ChatMessageType.Social);
                case Channel.AllegianceBroadcast:
                    return (link == null ? $"[Allegiance Broadcast] You say, {said}" : $"[Allegiance Broadcast] {link} says, {said}", ChatMessageType.Social);

                // The fellowship's broadcast has no quotes around the character's own, and none after anyone else's.
                case Channel.FellowBroadcast when link == null:
                    return (text, ChatMessageType.Fellowship);
            }

            var type = channel == Channel.Help ? ChatMessageType.Help
                : channel == Channel.Abuse ? ChatMessageType.Abuse
                : link == null ? ChatMessageType.ChannelSend : ChatMessageType.Channel;
            if (link == null)
                return ($"You say on the {channelName} channel, {said}", type);

            var closing = channel == Channel.FellowBroadcast ? string.Empty : "\"";
            return ($"{link} says on the {channelName} channel, \"{text}{closing}", type);
        }

        // retail: ChannelSystem::GetChannelName
        private static string ChannelName(Channel channel) => channel switch
        {
            Channel.Abuse => "Abuse",
            Channel.Admin => "Admin",
            Channel.Audit => "Audit",
            Channel.Advocate1 => "Advocate 1",
            Channel.Advocate2 => "Advocate 2",
            Channel.Advocate3 => "Advocate 3",
            Channel.Sentinel => "Sentinel",
            Channel.Help => "Help",
            Channel.Fellow => "Fellowship",
            Channel.Vassals => "Vassals",
            Channel.Patron => "Patron",
            Channel.Monarch => "Monarch",
            Channel.CoVassals => "Co-vassals",
            Channel.AllegianceBroadcast => "Allegiance",
            Channel.FellowBroadcast => "FellowBroadcast",
            Channel.SocietyCelHanBroadcast => "Celestial Hand",
            Channel.SocietyEldWebBroadcast => "Eldrytch Web",
            Channel.SocietyRadBloBroadcast => "Radiant Blood",
            Channel.Olthoi => "Olthoi",
            _ => "<unknown>"
        };

        private static ChatMessageType ChatRoomType(ChatType roomType) => roomType switch
        {
            ChatType.Allegiance => ChatMessageType.Allegiance,
            ChatType.General => (ChatMessageType)27,
            ChatType.Trade => (ChatMessageType)28,
            ChatType.LFG => (ChatMessageType)29,
            ChatType.Roleplay => (ChatMessageType)30,
            ChatType.Society or ChatType.SocietyCelHan or ChatType.SocietyEldWeb or ChatType.SocietyRadBlo => (ChatMessageType)32,
            ChatType.Olthoi => ChatMessageType.Allegiance,
            _ => ChatMessageType.Channel
        };

        private static string FormatChatRoomLabel(ChatType roomType) => roomType switch
        {
            ChatType.Allegiance => "Allegiance",
            ChatType.General => "General",
            ChatType.Trade => "Trade",
            ChatType.LFG => "LFG",
            ChatType.Roleplay => "Roleplay",
            ChatType.Olthoi => "Olthoi",
            ChatType.Society => "Society",
            ChatType.SocietyCelHan => "Celestial Hand",
            ChatType.SocietyEldWeb => "Eldrytch Web",
            ChatType.SocietyRadBlo => "Radiant Blood",
            _ => "Chat"
        };
    }
}
