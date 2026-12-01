using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameEvent;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// Something said to the character alone.
    /// </summary>
    /// <param name="SenderId">The object that spoke.</param>
    /// <param name="TargetId">The object spoken to: the character.</param>
    /// <param name="Type">The kind of text, which the retail client colors and filters by.</param>
    public readonly record struct HeardTell(string Text, string SenderName, uint SenderId, uint TargetId, ChatMessageType Type, uint SecretFlags)
    {
        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, and the tell.
        /// retail: CM_Communication::DispatchUI_HearDirectSpeech
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out HeardTell tell)
        {
            return TryParse(message, out tell, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out HeardTell tell, out int length)
        {
            var reader = GameEventReader.Open(message, GameEventType.Tell);

            var text = reader.ReadString16();
            var senderName = reader.ReadString16();
            var senderId = reader.ReadUInt32();
            var targetId = reader.ReadUInt32();
            var type = (ChatMessageType)reader.ReadUInt32();

            tell = new HeardTell(text, senderName, senderId, targetId, type, reader.ReadUInt32());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
