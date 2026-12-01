using System;

using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The server's answer to a request to create a character.
    /// retail: CPlayerSystem::Handle_CharGenVerificationResponse
    /// </summary>
    /// <param name="Code">
    /// 1 if the character was created.
    /// Otherwise why not: 3 if the name is taken, 4 if it isn't allowed, 5 if the server couldn't make sense of the request, 6 if its database is
    /// down, 7 if the account may not make such a character.
    /// </param>
    /// <param name="Character">The new character, if it was created.</param>
    public readonly record struct CharacterCreateResponse(uint Code, CharacterIdentity Character)
    {
        public const uint Created = 1;
        public const uint NameInUse = 3;
        public const uint NameBanned = 4;
        public const uint Corrupt = 5;
        public const uint DatabaseDown = 6;
        public const uint AdminPrivilegeDenied = 7;

        public bool IsCreated => Code == Created;

        /// <summary>
        /// Reads a whole message, opcode included.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out CharacterCreateResponse response)
        {
            return TryParse(message, out response, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out CharacterCreateResponse response, out int length)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.CharacterCreateResponse)
                reader.Fail();

            var code = reader.ReadUInt32();
            var character = default(CharacterIdentity);

            if (code == Created)
            {
                var id = reader.ReadUInt32();
                var name = reader.ReadString16();
                character = new CharacterIdentity(id, name, reader.ReadUInt32());
            }

            response = new CharacterCreateResponse(code, character);
            length = reader.Position;
            return !reader.Failed;
        }
    }
}
