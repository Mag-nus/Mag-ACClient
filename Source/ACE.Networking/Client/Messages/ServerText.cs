using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// A line of text from the server for the chat window: the result of a spell, a combat line, a broadcast and so on.
    /// </summary>
    /// <param name="Type">The kind of text, which the retail client colors and filters by.</param>
    public readonly record struct ServerText(string Text, ChatMessageType Type)
    {
        /// <summary>
        /// Reads a whole message, opcode included.
        /// retail: CM_Communication::DispatchUI_TextboxString
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out ServerText text)
        {
            return TryParse(message, out text, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out ServerText text, out int length)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.ServerMessage)
                reader.Fail();

            var line = reader.ReadString16();

            text = new ServerText(line, (ChatMessageType)reader.ReadUInt32());
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
