using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.GameActions;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Changes the character's options, as the retail client's options panel does.<para />
    /// The client is the one that knows them: the server keeps what it is told, and doesn't answer.
    /// retail: PlayerModule::SetOption, CPlayerModule::OnChanged
    /// </summary>
    public sealed class CharacterSettings
    {
        private static readonly Dictionary<CharacterOptions1, CharacterOption> first = new Dictionary<CharacterOptions1, CharacterOption>();
        private static readonly Dictionary<CharacterOptions2, CharacterOption> second = new Dictionary<CharacterOptions2, CharacterOption>();

        private readonly ClientSession session;
        private readonly CharacterState character;

        static CharacterSettings()
        {
            foreach (var option in Enum.GetValues<CharacterOption>())
            {
                if (option.GetCharacterOptions1Attribute() is { } one && BitOperations.IsPow2((uint)one.Option))
                    first[one.Option] = option;
                else if (option.GetCharacterOptions2Attribute() is { } two && BitOperations.IsPow2((uint)two.Option))
                    second[two.Option] = option;
            }
        }

        internal CharacterSettings(ClientSession session, CharacterState character)
        {
            this.session = session;
            this.character = character;
        }

        /// <summary>
        /// Turns an option on or off. Returns false when the server hasn't said yet what the character's options are, and nothing is changed then.
        /// </summary>
        public bool Set(CharacterOptions1 option, bool on)
        {
            if (!first.TryGetValue(option, out var number))
                throw new ArgumentOutOfRangeException(nameof(option), option, "Not one of the options.");

            return Set(number, option, 0, on);
        }

        public bool Set(CharacterOptions2 option, bool on)
        {
            if (!second.TryGetValue(option, out var number))
                throw new ArgumentOutOfRangeException(nameof(option), option, "Not one of the options.");

            return Set(number, 0, option, on);
        }

        private bool Set(CharacterOption number, CharacterOptions1 firstFlag, CharacterOptions2 secondFlag, bool on)
        {
            var isOn = firstFlag != 0 ? character.HasOption(firstFlag) : character.HasOption(secondFlag);

            if (character.SetOption(firstFlag, secondFlag, on) is not { } options)
                return false;

            if (isOn == on)
                return true;

            // Joining every fellowship and ignoring them all don't go together. The one that was on goes off first.
            if (on && number == CharacterOption.IgnoreFellowshipRequests)
                Set(CharacterOptions1.AutoAcceptFellowRequest, false);
            else if (on && number == CharacterOption.AutomaticallyAcceptFellowshipRequests)
                Set(CharacterOptions1.IgnoreFellowshipRequests, false);

            // The rest wait for the player to apply them, or to log off, and all of the options go out together then.
            if (IsSentAtOnce(number))
                session.SendAction(new GameActionSetSingleCharacterOption(number, on));
            else
                session.SendAction(new GameActionSetCharacterOptions(options));

            return true;
        }

        /// <summary>
        /// Whether the client tells the server of a change to this option by itself.
        /// retail: CPlayerModule::IsAutoSaveOption
        /// </summary>
        private static bool IsSentAtOnce(CharacterOption option)
        {
            switch ((uint)option)
            {
                case 0x00:
                case 0x01:
                case 0x02:
                case 0x0F:
                case 0x10:
                case 0x11:
                case 0x12:
                case 0x19:
                case 0x1B:
                case 0x23:
                case 0x24:
                case 0x25:
                case 0x26:
                case 0x27:
                case 0x2A:
                case 0x2B:
                case 0x2E:
                case 0x2F:
                case 0x31:
                case 0x32:
                case 0x33:
                    return true;

                default:
                    return false;
            }
        }
    }
}
