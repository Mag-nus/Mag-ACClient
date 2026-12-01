using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameEvent;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// Something said on one of the game's own channels, such as the fellowship's or the allegiance's.
    /// The chat rooms, such as General and Trade, come as <see cref="TurbineChat"/>.
    /// </summary>
    /// <param name="SenderName">
    /// Who said it.
    /// Servers leave it empty on the copy they send back to the one who said it.
    /// </param>
    public readonly record struct ChannelBroadcast(Channel Channel, string SenderName, string Text)
    {
        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, and the broadcast.
        /// retail: CM_Communication::DispatchUI_ChannelBroadcast
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out ChannelBroadcast broadcast)
        {
            return TryParse(message, out broadcast, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out ChannelBroadcast broadcast, out int length)
        {
            var reader = GameEventReader.Open(message, GameEventType.ChannelBroadcast);

            var channel = (Channel)reader.ReadUInt32();
            var senderName = reader.ReadString16();

            broadcast = new ChannelBroadcast(channel, senderName, reader.ReadString16());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
