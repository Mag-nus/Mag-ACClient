using System;
using System.Collections.Generic;

using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The account's characters, which the server sends once the login is accepted.
    /// </summary>
    public sealed class CharacterList
    {
        private CharacterList()
        {
        }

        public IReadOnlyList<CharacterIdentity> Characters { get; private set; }

        /// <summary>
        /// How many characters the account may have.
        /// </summary>
        public uint SlotCount { get; private set; }

        /// <summary>
        /// The account's name as the server spells it.
        /// The enter-world message has to repeat it exactly.
        /// </summary>
        public string AccountName { get; private set; }

        public bool UseTurbineChat { get; private set; }

        public bool HasThroneOfDestiny { get; private set; }

        /// <summary>
        /// The same list with one more character at its end, which is where the retail client puts one it has just created.
        /// retail: CharacterSet::AddIdentity
        /// </summary>
        internal CharacterList With(CharacterIdentity character)
        {
            var characters = new List<CharacterIdentity>(Characters) { character };

            return new CharacterList
            {
                Characters = characters,
                SlotCount = SlotCount,
                AccountName = AccountName,
                UseTurbineChat = UseTurbineChat,
                HasThroneOfDestiny = HasThroneOfDestiny,
            };
        }

        /// <summary>
        /// Reads a whole message, opcode included.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out CharacterList list)
        {
            list = null;

            var reader = new MessageReader(message);
            if (!reader.TryReadUInt32(out var opcode) || opcode != (uint)GameMessageOpcode.CharacterList)
                return false;

            if (!reader.TryReadUInt32(out _) || !reader.TryReadUInt32(out var count))
                return false;

            // Each character takes at least 12 bytes, so a count the message can't hold is refused before anything is allocated.
            if (count > (uint)reader.Remaining / 12)
                return false;

            var characters = new List<CharacterIdentity>((int)count);
            for (var i = 0; i < count; i++)
            {
                if (!reader.TryReadUInt32(out var id) || !reader.TryReadString16(out var name) || !reader.TryReadUInt32(out var greyedOut))
                    return false;

                characters.Add(new CharacterIdentity(id, name, greyedOut));
            }

            if (!reader.TryReadUInt32(out _) || !reader.TryReadUInt32(out var slotCount) || !reader.TryReadString16(out var accountName))
                return false;

            if (!reader.TryReadUInt32(out var useTurbineChat) || !reader.TryReadUInt32(out var hasThroneOfDestiny))
                return false;

            list = new CharacterList
            {
                Characters = characters,
                SlotCount = slotCount,
                AccountName = accountName,
                UseTurbineChat = useTurbineChat != 0,
                HasThroneOfDestiny = hasThroneOfDestiny != 0,
            };
            return true;
        }
    }
}
