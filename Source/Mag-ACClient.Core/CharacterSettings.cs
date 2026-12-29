using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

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
        private readonly TimeProvider timeProvider;
        private readonly Lock gate = new Lock();

        // When the first of the changes was made that the server hasn't been told of.
        private long? changedAt;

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

        internal CharacterSettings(ClientSession session, CharacterState character, TimeProvider timeProvider)
        {
            this.session = session;
            this.character = character;
            this.timeProvider = timeProvider;
        }

        /// <summary>
        /// How long the retail client holds a change that it doesn't send by itself, before it sends all of the options.
        /// retail: CPlayerModule::UseTime
        /// </summary>
        public static readonly TimeSpan SaveDelay = TimeSpan.FromMinutes(8);

        /// <summary>
        /// Turns an option on or off, and tells the server at once. Returns false when the server hasn't said yet what the character's options are, and nothing is changed then.
        /// </summary>
        public bool Set(CharacterOptions1 option, bool on)
        {
            if (!first.TryGetValue(option, out var number))
                throw new ArgumentOutOfRangeException(nameof(option), option, "Not one of the options.");

            return SetAndSave(number, on);
        }

        public bool Set(CharacterOptions2 option, bool on)
        {
            if (!second.TryGetValue(option, out var number))
                throw new ArgumentOutOfRangeException(nameof(option), option, "Not one of the options.");

            return SetAndSave(number, on);
        }

        private bool SetAndSave(CharacterOption number, bool on)
        {
            if (!Set(number, on))
                return false;

            SaveChanged();
            return true;
        }

        /// <summary>
        /// Turns an option on or off. The server is told of some at once, and of the rest with <see cref="SaveChanged"/>.
        /// Returns false when the server hasn't said yet what the character's options are, and nothing is changed then.
        /// retail: CPlayerModule::OnChanged(PlayerOption)
        /// </summary>
        public bool Set(CharacterOption number, bool on)
        {
            var firstFlag = number.GetCharacterOptions1Attribute()?.Option ?? 0;
            var secondFlag = firstFlag != 0 ? 0 : number.GetCharacterOptions2Attribute()?.Option ?? 0;
            var isOn = character.HasOption(number);

            if (firstFlag == 0 && secondFlag == 0 || character.SetOption(firstFlag, secondFlag, on) == null)
                return false;

            if (isOn == on)
                return true;

            // Joining every fellowship and ignoring them all don't go together. The one that was on goes off first.
            if (on && number == CharacterOption.IgnoreFellowshipRequests)
                Set(CharacterOption.AutomaticallyAcceptFellowshipRequests, false);
            else if (on && number == CharacterOption.AutomaticallyAcceptFellowshipRequests)
                Set(CharacterOption.IgnoreFellowshipRequests, false);

            // The rest wait for the player to apply them, or to log off, and all of the options go out together then.
            if (IsSentAtOnce(number))
                session.SendAction(new GameActionSetSingleCharacterOption(number, on));
            else
                MarkChanged();

            return true;
        }

        /// <summary>
        /// Keeps the place and looks of a window of the retail client, which the server is told with the next <see cref="SaveChanged"/>.
        /// Values that are null stay as they are. Returns false when nothing can be stored.
        /// retail: PlayerModule::SetChatWindowOption
        /// </summary>
        public bool SetWindow(int number, GameplayWindow values) => MarkChanged(character.SetGameplayWindow(number, values));

        /// <summary>
        /// Counts the options as changed after the stored windows were put in place, though no value differs.
        /// retail: PlayerModule::SetChatWindowOption
        /// </summary>
        public void MarkWindowsPlaced() => MarkChanged();

        /// <summary>
        /// Keeps the opacities of the chat windows, as <see cref="SetWindow"/> keeps a window.
        /// </summary>
        public bool SetChatOpacities(float? inactive, float? active) => MarkChanged(character.SetChatOpacities(inactive, active));

        private bool MarkChanged(bool? changed)
        {
            if (changed == true)
                MarkChanged();

            return changed != null;
        }

        private void MarkChanged()
        {
            lock (gate)
                changedAt ??= timeProvider.GetTimestamp();
        }

        /// <summary>
        /// Sends all of the options, if there is a change among them that the server hasn't been told of.
        /// retail: CPlayerModule::SaveToServer
        /// </summary>
        /// <param name="age">How old the change has to be.</param>
        public void SaveChanged(TimeSpan age = default)
        {
            lock (gate)
            {
                if (changedAt is not long since || timeProvider.GetElapsedTime(since) < age)
                    return;

                changedAt = null;
            }

            session.SendAction(new GameActionSetCharacterOptions(character.BuildPlayerOptions()));
        }

        /// <summary>
        /// Forgets the changes of a stay in the world that is over.
        /// </summary>
        internal void Reset()
        {
            lock (gate)
                changedAt = null;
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
                // HearPKDeaths, which only 11.6096 has
                case 0x34:
                    return true;

                default:
                    return false;
            }
        }
    }
}
