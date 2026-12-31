using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Whom the character doesn't want to hear, and which kinds of text it doesn't want at all.
    /// The server keeps the list and leaves out much of it by itself. The client leaves out what comes all the same.<para />
    /// retail: SquelchDB, gmCCommunicationSystem::IsSquelched
    /// </summary>
    public sealed class Squelches
    {
        // retail: gmSquelchUI::UpdateButtons, nothing more can be squelched from the panel at this many entries
        public const int MostSquelches = 100;

        /// <summary>
        /// The kinds of text that can be squelched. <see cref="ChatMessageType.AllChannels"/> stands for all of them.
        /// retail: LogTextTypeEnumMapper::IsLegalChannel
        /// </summary>
        public static readonly IReadOnlyList<ChatMessageType> Types =
        [
            ChatMessageType.Speech, ChatMessageType.Tell, ChatMessageType.Combat, ChatMessageType.Magic, ChatMessageType.Emote, ChatMessageType.Appraisal,
            ChatMessageType.Spellcasting, ChatMessageType.Allegiance, ChatMessageType.Fellowship, ChatMessageType.CombatEnemy, ChatMessageType.CombatSelf,
            ChatMessageType.Recall, ChatMessageType.Craft, ChatMessageType.Salvaging,
        ];

        private const int BitsPerFilter = 32;

        private readonly ClientSession session;
        private readonly ServerRequests requests;
        private readonly Lock gate = new Lock();

        private SquelchList current;

        internal Squelches(ClientSession session)
        {
            this.session = session;
            requests = new ServerRequests(session);
        }

        /// <summary>
        /// Those who are squelched. One whose whole account is has <see cref="SquelchInfo.IsAccount"/>.
        /// </summary>
        public IReadOnlyList<SquelchedCharacter> Characters => Current.Characters ?? [];

        /// <summary>
        /// The kinds of text that are left out whoever they are from.
        /// </summary>
        public SquelchInfo Everyone => Current.Globals;

        private SquelchList Current
        {
            get
            {
                lock (gate)
                    return current;
            }
        }

        /// <summary>
        /// Whether a kind of text is among those an entry leaves out.
        /// retail: SquelchInfo::IsSquelched
        /// </summary>
        public static bool Has(in SquelchInfo info, ChatMessageType type)
        {
            if (type != ChatMessageType.AllChannels)
                return HasBit(info, (int)type);

            // The retail client looks for all 128 bits. Its servers sent as many, and ACE sends the first 32, so every bit sent has to be set.
            var filters = info.Filters;
            if (filters == null || filters.Count == 0)
                return false;

            foreach (var word in filters)
            {
                if (word != uint.MaxValue)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Squelches one character or lets it be heard again, for one kind of text or for all.
        /// retail: ClientCommunicationSystem::DoSquelch, DoUnSquelch
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> SetCharacterAsync(string name, ChatMessageType type, bool isSquelched, CancellationToken cancellationToken = default)
        {
            name = Friends.TrimName(name);

            if (name.Length == 0)
                return UseResult.Declined("You have not specified a squelch target.");

            var request = GetRequest(name, () => IsSquelched(name, type) == isSquelched);

            return await requests.AskAsync(new GameActionModifyCharacterSquelch(isSquelched, 0, name, type), request, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Squelches the whole account of a character, or lets it be heard again.
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> SetAccountAsync(string name, bool isSquelched, CancellationToken cancellationToken = default)
        {
            name = Friends.TrimName(name);

            if (name.Length == 0)
                return UseResult.Declined("You have not specified a squelch target.");

            var request = GetRequest(name, () => IsAccountSquelched(name) == isSquelched);

            return await requests.AskAsync(new GameActionModifyAccountSquelch(isSquelched, name), request, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Leaves a kind of text out whoever it is from, or lets it be heard again.
        /// retail: ClientCommunicationSystem::PerformGlobalSquelchMod
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> SetEveryoneAsync(ChatMessageType type, bool isSquelched, CancellationToken cancellationToken = default)
        {
            var request = new ServerRequest
            {
                IsDone = () => Has(Everyone, type) == isSquelched,
                Fails = line => line.StartsWith("The ", StringComparison.Ordinal) && line.Contains(" channel is already ", StringComparison.Ordinal),
            };

            return await requests.AskAsync(new GameActionModifyGlobalSquelch(isSquelched, type), request, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Asks for one character to be squelched or heard again, and doesn't wait: the server's words are shown as they come.
        /// </summary>
        /// <param name="characterId">The character, or 0 when only its name is known.</param>
        public void SetCharacter(uint characterId, string name, bool isSquelched, ChatMessageType type = ChatMessageType.AllChannels)
        {
            if (characterId != 0 || !string.IsNullOrWhiteSpace(name))
                session.SendAction(new GameActionModifyCharacterSquelch(isSquelched, characterId, (name ?? string.Empty).Trim(), type));
        }

        /// <summary>
        /// Asks for the whole account of a character to be squelched or heard again, and doesn't wait.
        /// </summary>
        public void SetAccount(string name, bool isSquelched)
        {
            if (!string.IsNullOrWhiteSpace(name))
                session.SendAction(new GameActionModifyAccountSquelch(isSquelched, name.Trim()));
        }

        /// <summary>
        /// Whether the retail client wouldn't show a line of chat. It shows every tell, because the server has left out those of the squelched.
        /// retail: Handle_Communication__HearSpeech, HearEmote, ChannelBroadcast and TextboxString of ClientCommunicationSystem,
        /// gmCCommunicationSystem::HandleRangedTalkEvent
        /// </summary>
        public bool Hides(ChatMessage chat)
        {
            switch (chat.Kind)
            {
                // retail: Handle_Communication__HearSpeech shows the character's own words before it asks about squelches
                case ChatKind.Speech when chat.Range <= 0 && chat.SenderId == session.CharacterId:
                    return false;

                case ChatKind.Speech:
                case ChatKind.Emote:
                    return chat.SenderId != 0 && chat.Type is ChatMessageType type && IsHidden(chat.SenderId, type);

                case ChatKind.Room:
                    return IsHidden(chat.SenderId, ChatMessageType.AllChannels);

                // The other channels' lines are of kinds that can't be squelched, as is another's fellowship broadcast.
                case ChatKind.Channel:
                    return (chat.Channel == Channel.Fellow || (chat.Channel == Channel.FellowBroadcast && string.IsNullOrEmpty(chat.SenderName)))
                        && IsHidden(0, ChatMessageType.Fellowship);

                case ChatKind.ServerText:
                    return chat.Type is ChatMessageType kind && IsHidden(0, kind);

                default:
                    return false;
            }
        }

        internal void Process(ArrivedMessage message)
        {
            if (!message.TryReadEvent(out GameEventSetSquelchDB update))
            {
                requests.TakeLine(message);
                return;
            }

            lock (gate)
                current = update.Squelches;

            requests.Check();
        }

        internal void Reset()
        {
            lock (gate)
                current = default;

            requests.Reset();
        }

        /// <summary>
        /// Whether everything from this character is hidden.
        /// </summary>
        public bool IsSquelched(uint characterId) => IsHidden(characterId, ChatMessageType.AllChannels);

        /// <summary>
        /// retail: SquelchDB::IsSquelched
        /// </summary>
        private bool IsHidden(uint senderId, ChatMessageType type)
        {
            if (type != ChatMessageType.AllChannels && !IsLegal(type))
                return false;

            var list = Current;

            if (Has(list.Globals, type))
                return true;

            if (type == ChatMessageType.Spellcasting || senderId == 0)
                return false;

            foreach (var one in list.Characters ?? [])
            {
                if (one.CharacterId == senderId)
                    return Has(one.Info, type);
            }

            return false;
        }

        private bool IsSquelched(string name, ChatMessageType type)
        {
            foreach (var one in Characters)
            {
                if (!one.Info.IsAccount && IsCalled(one, name))
                    return Has(one.Info, type);
            }

            return false;
        }

        private bool IsAccountSquelched(string name)
        {
            foreach (var one in Characters)
            {
                if (one.Info.IsAccount && IsCalled(one, name))
                    return true;
            }

            return false;
        }

        private static bool IsCalled(in SquelchedCharacter one, string name)
        {
            return string.Equals(Friends.TrimName(one.Info.Name), name, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsLegal(ChatMessageType type)
        {
            foreach (var one in Types)
            {
                if (one == type)
                    return true;
            }

            return false;
        }

        private static bool HasBit(in SquelchInfo info, int bit)
        {
            var filters = info.Filters;
            return filters != null && bit / BitsPerFilter < filters.Count && (filters[bit / BitsPerFilter] >> (bit % BitsPerFilter) & 1) != 0;
        }

        /// <summary>
        /// The server says in a line what it did, and then sends the list. A character can be on it once for itself and once for its account.
        /// </summary>
        private static ServerRequest GetRequest(string name, Func<bool> isDone)
        {
            return new ServerRequest
            {
                IsDone = isDone,

                // The first two are in the retail captures, and the others are ACE's.
                Succeeds = line => line.StartsWith("You squelch ", StringComparison.Ordinal)
                    || line.StartsWith("You succeeded in ", StringComparison.Ordinal)
                    || line.Contains(" has been squelched", StringComparison.Ordinal)
                    || line.Contains(" has been unsquelched", StringComparison.Ordinal),
                IsFollowedByUpdate = true,
                Fails = line => IsRefusal(line, name),
            };
        }

        /// <summary>
        /// The first is in the retail captures, and the others are ACE's.
        /// </summary>
        private static bool IsRefusal(string line, string name)
        {
            return line == "That person does not exist!"
                || line == "You can't squelch yourself!"
                || line == "Couldn't find player to squelch."
                || (Friends.TrimName(line).StartsWith(name, StringComparison.OrdinalIgnoreCase)
                    && (line.EndsWith(" not found.", StringComparison.Ordinal)
                        || line.Contains(" is already squelched", StringComparison.Ordinal)
                        || line.Contains(" is not squelched", StringComparison.Ordinal)));
        }
    }
}
