using System;

using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// Tells the client which object is its own character.
    /// It comes once in each world session, before the character's own <see cref="ObjectCreate"/>.
    /// </summary>
    public readonly record struct PlayerCreate(uint ObjectId)
    {
        /// <summary>
        /// Reads a whole message, opcode included.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out PlayerCreate created)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.PlayerCreate)
                reader.Fail();

            created = new PlayerCreate(reader.ReadUInt32());
            return !reader.Failed;
        }
    }
}
