using System;

using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    internal static class GameEventReader
    {
        /// <summary>
        /// Starts reading a game event of one type, and leaves the reader at the event's own fields.
        /// The reader has failed if the message is another opcode or another event.
        /// </summary>
        public static MessageReader Open(ReadOnlySpan<byte> message, GameEventType type)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.GameEvent)
                reader.Fail();

            // The character the event is for, and the stamp the session has already put the events in order by.
            reader.Skip(8);

            if (reader.ReadUInt32() != (uint)type)
                reader.Fail();

            return reader;
        }
    }
}
