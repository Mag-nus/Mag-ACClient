using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// Something said aloud where the character can hear it.
    /// </summary>
    /// <param name="SenderId">The object that spoke.</param>
    /// <param name="IsRanged">Whether the message says how far the speech carries.</param>
    /// <param name="Range">That distance, or 0.</param>
    /// <param name="Type">The kind of text, which the retail client colors and filters by.</param>
    public readonly record struct HeardSpeech(string Text, string SenderName, uint SenderId, bool IsRanged, float Range, ChatMessageType Type)
    {
        /// <summary>
        /// Reads a whole message, opcode included.
        /// retail: CM_Communication::DispatchUI_HearSpeech, CM_Communication::DispatchUI_HearRangedSpeech
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out HeardSpeech speech)
        {
            return TryParse(message, out speech, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out HeardSpeech speech, out int length)
        {
            var reader = new MessageReader(message);
            var opcode = reader.ReadUInt32();
            var isRanged = opcode == (uint)GameMessageOpcode.HearRangedSpeech;

            if (!isRanged && opcode != (uint)GameMessageOpcode.HearSpeech)
                reader.Fail();

            var text = reader.ReadString16();
            var senderName = reader.ReadString16();
            var senderId = reader.ReadUInt32();
            var range = isRanged ? reader.ReadSingle() : 0;

            speech = new HeardSpeech(text, senderName, senderId, isRanged, range, (ChatMessageType)reader.ReadUInt32());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
