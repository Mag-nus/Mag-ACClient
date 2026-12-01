using System;

using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// An emote the character can see: text that follows the sender's name, as in "Name waves."
    /// </summary>
    /// <param name="IsSoulEmote">Whether it came as a soul emote (<c>0x1E2</c>), not a plain one (<c>0x1E0</c>).</param>
    public readonly record struct HeardEmote(uint SenderId, string SenderName, string Text, bool IsSoulEmote)
    {
        /// <summary>
        /// Reads a whole message, opcode included.
        /// retail: CM_Communication::DispatchUI_HearEmote, CM_Communication::DispatchUI_HearSoulEmote
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out HeardEmote emote)
        {
            return TryParse(message, out emote, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out HeardEmote emote, out int length)
        {
            var reader = new MessageReader(message);
            var opcode = reader.ReadUInt32();
            var isSoulEmote = opcode == (uint)GameMessageOpcode.SoulEmote;

            if (!isSoulEmote && opcode != (uint)GameMessageOpcode.EmoteText)
                reader.Fail();

            var senderId = reader.ReadUInt32();
            var senderName = reader.ReadString16();

            emote = new HeardEmote(senderId, senderName, reader.ReadString16(), isSoulEmote);
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
