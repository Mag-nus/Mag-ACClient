using System;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The arguments of the game actions a client talks with.
    /// Send each with <see cref="ClientSession.SendGameAction"/>, under the action named.
    /// A chat room takes <see cref="TurbineChat.WriteRequest"/> instead.
    /// </summary>
    public static class ChatMessages
    {
        /// <summary>
        /// For <c>Talk</c>, <c>Emote</c> and <c>SoulEmote</c>: the text alone.
        /// retail: CM_Communication::Event_Talk, CM_Communication::Event_Emote, CM_Communication::Event_SoulEmote
        /// </summary>
        public static byte[] Text(string text)
        {
            ArgumentNullException.ThrowIfNull(text);

            var arguments = new byte[MessageWriter.GetString16Size(text)];
            var writer = new MessageWriter(arguments);
            writer.WriteString16(text);

            return arguments;
        }

        /// <summary>
        /// For <c>Tell</c>: something said to one character, named.
        /// retail: CM_Communication::Event_TalkDirectByName
        /// </summary>
        public static byte[] Tell(string text, string targetName)
        {
            ArgumentNullException.ThrowIfNull(text);
            ArgumentNullException.ThrowIfNull(targetName);

            var arguments = new byte[MessageWriter.GetString16Size(text) + MessageWriter.GetString16Size(targetName)];
            var writer = new MessageWriter(arguments);
            writer.WriteString16(text);
            writer.WriteString16(targetName);

            return arguments;
        }

        /// <summary>
        /// For <c>TalkDirect</c>: something said to one object, by its ID.
        /// retail: CM_Communication::Event_TalkDirect
        /// </summary>
        public static byte[] TalkDirect(string text, uint targetId)
        {
            ArgumentNullException.ThrowIfNull(text);

            var arguments = new byte[MessageWriter.GetString16Size(text) + 4];
            var writer = new MessageWriter(arguments);
            writer.WriteString16(text);
            writer.WriteUInt32(targetId);

            return arguments;
        }

        /// <summary>
        /// For <c>ChatChannel</c>: something said on one of the game's own channels.
        /// retail: CM_Communication::Event_ChannelBroadcast
        /// </summary>
        public static byte[] ChatChannel(Channel channel, string text)
        {
            ArgumentNullException.ThrowIfNull(text);

            var arguments = new byte[4 + MessageWriter.GetString16Size(text)];
            var writer = new MessageWriter(arguments);
            writer.WriteUInt32((uint)channel);
            writer.WriteString16(text);

            return arguments;
        }
    }
}
