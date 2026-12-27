using System;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What the retail client's <c>@allegiance</c> and <c>@motd</c> commands do for those who run an allegiance.
    /// The server answers each with a line of text, or with an error when the character isn't in an allegiance or hasn't the rank for it.
    /// No retail capture has any of them, so the lines looked for are ACE's.
    /// Of what they change, <see cref="Allegiance.Current"/> has only the name. In the 240 captures looked at the servers never sent the message of
    /// the day, the officers or the lock along with an allegiance, and ACE doesn't either.<para />
    /// retail: the ClientCommunicationSystem::DoAllegiance functions
    /// </summary>
    public sealed class AllegianceCommands
    {
        public const uint LowestOfficer = 1;
        public const uint HighestOfficer = 3;

        // retail: ClientCommunicationSystem::DoAllegianceChat
        private const string NoReason = "No reason given.";

        private readonly ServerRequests requests;

        internal AllegianceCommands(ClientSession session)
        {
            requests = new ServerRequests(session);
        }

        public Task<UseResult> SetNameAsync(string name, CancellationToken cancellationToken = default)
        {
            return AskAsync(new GameActionSetAllegianceName(name.Trim()), "Your allegiance name has been set.", null, cancellationToken);
        }

        public Task<UseResult> ClearNameAsync(CancellationToken cancellationToken = default)
        {
            return AskAsync(new GameActionClearAllegianceName(), "Your allegiance name has been cleared.", null, cancellationToken);
        }

        /// <summary>
        /// Asks for the message of the day and who set it. The text is empty when there is none.
        /// </summary>
        public async Task<(UseResult Result, string Text, string SetBy)> GetMotdAsync(CancellationToken cancellationToken = default)
        {
            const string none = "Your allegiance has not set a message of the day.";
            const string after = "\" -- ";

            // "Be good" -- Bob
            var request = new ServerRequest
            {
                Succeeds = line => line == none || (line.StartsWith('"') && line.LastIndexOf(after, StringComparison.Ordinal) > 0),
            };

            var result = await requests.AskAsync(new GameActionQueryMotd(), request, cancellationToken).ConfigureAwait(false);

            if (!result.Succeeded || request.Text == none)
                return (result, string.Empty, string.Empty);

            var end = request.Text.LastIndexOf(after, StringComparison.Ordinal);
            return (result, request.Text.Substring(1, end - 1), request.Text.Substring(end + after.Length));
        }

        /// <summary>
        /// Sets the message of the day, which each member sees when it enters the world.
        /// </summary>
        public Task<UseResult> SetMotdAsync(string text, CancellationToken cancellationToken = default)
        {
            return AskAsync(new GameActionSetMotd(text.Trim()), "Your message of the day has been set.", null, cancellationToken);
        }

        public Task<UseResult> ClearMotdAsync(CancellationToken cancellationToken = default)
        {
            return AskAsync(new GameActionClearMotd(), "Your message of the day has been cleared.", null, cancellationToken);
        }

        /// <summary>
        /// Asks for the officers: the monarch first, and each with the title of the office in parentheses.
        /// </summary>
        public Task<AllegianceList> GetOfficersAsync(CancellationToken cancellationToken = default)
        {
            return ListAsync(new GameActionListAllegianceOfficers(), "Allegiance Officers:", null, cancellationToken);
        }

        /// <param name="level">From <see cref="LowestOfficer"/>, a speaker, to <see cref="HighestOfficer"/>, a castellan.</param>
        public Task<UseResult> SetOfficerAsync(string name, uint level, CancellationToken cancellationToken = default)
        {
            return AskAboutAsync(name, member => new GameActionSetAllegianceOfficer(member, level), " is now ", cancellationToken);
        }

        public Task<UseResult> RemoveOfficerAsync(string name, CancellationToken cancellationToken = default)
        {
            return AskAboutAsync(name, member => new GameActionRemoveAllegianceOfficer(member), " has been removed from allegiance officers.", cancellationToken);
        }

        public Task<UseResult> ClearOfficersAsync(CancellationToken cancellationToken = default)
        {
            return AskAsync(new GameActionClearAllegianceOfficers(), "The list of officers has been cleared.", null, cancellationToken);
        }

        /// <summary>
        /// Asks for what the three levels of officers are called, each with its number.
        /// </summary>
        public Task<AllegianceList> GetOfficerTitlesAsync(CancellationToken cancellationToken = default)
        {
            return ListAsync(new GameActionListAllegianceOfficerTitles(), "Allegiance Officer Titles:", null, cancellationToken);
        }

        public Task<UseResult> SetOfficerTitleAsync(uint level, string title, CancellationToken cancellationToken = default)
        {
            return AskAsync(new GameActionSetAllegianceOfficerTitle(level, title.Trim()), "Your allegiance ", " title has been set.", cancellationToken);
        }

        public Task<UseResult> ClearOfficerTitlesAsync(CancellationToken cancellationToken = default)
        {
            return AskAsync(new GameActionClearAllegianceOfficerTitles(), "Your allegiance officer titles have been cleared.", null, cancellationToken);
        }

        /// <summary>
        /// Asks whether the allegiance is locked.
        /// </summary>
        public async Task<(UseResult Result, bool IsLocked)> IsLockedAsync(CancellationToken cancellationToken = default)
        {
            const string locked = "The allegiance is currently locked.";
            var request = new ServerRequest { Succeeds = line => line is locked or "The allegiance is currently unlocked." };

            var result = await requests.AskAsync(new GameActionDoAllegianceLockAction(AllegianceLockAction.Check), request, cancellationToken)
                .ConfigureAwait(false);

            return (result, request.Text == locked);
        }

        /// <summary>
        /// Locks the allegiance, so that nobody can swear into it who isn't approved, or unlocks it.
        /// </summary>
        public Task<UseResult> SetLockedAsync(bool isLocked, CancellationToken cancellationToken = default)
        {
            return AskAsync(new GameActionDoAllegianceLockAction(isLocked ? AllegianceLockAction.On : AllegianceLockAction.Off),
                $"The allegiance is now {(isLocked ? "locked" : "unlocked")}.", null, cancellationToken);
        }

        /// <summary>
        /// Asks who may swear into the allegiance while it is locked.
        /// </summary>
        public Task<AllegianceList> GetApprovedAsync(CancellationToken cancellationToken = default)
        {
            return ListAsync(new GameActionDoAllegianceLockAction(AllegianceLockAction.CheckApproved), "Approved vassals:",
                "The approved vassals list is currently empty.", cancellationToken);
        }

        public Task<UseResult> ApproveAsync(string name, CancellationToken cancellationToken = default)
        {
            return AskAboutAsync(name, player => new GameActionSetAllegianceApprovedVassal(player), " is now an approved vassal.", cancellationToken);
        }

        public Task<UseResult> ClearApprovedAsync(CancellationToken cancellationToken = default)
        {
            return AskAsync(new GameActionDoAllegianceLockAction(AllegianceLockAction.ClearApproved), "The approved vassals list has been cleared.", null,
                cancellationToken);
        }

        public Task<AllegianceList> GetBansAsync(CancellationToken cancellationToken = default)
        {
            return ListAsync(new GameActionListAllegianceBans(), "Allegiance ban list:", "The ban list is currently empty.", cancellationToken);
        }

        public Task<UseResult> BanAsync(string name, CancellationToken cancellationToken = default)
        {
            return AskAboutAsync(name, player => new GameActionAddAllegianceBan(player), " has been banned from the allegiance.", cancellationToken);
        }

        public Task<UseResult> UnbanAsync(string name, CancellationToken cancellationToken = default)
        {
            return AskAboutAsync(name, player => new GameActionRemoveAllegianceBan(player), " is no longer banned from the allegiance.", cancellationToken);
        }

        /// <summary>
        /// Puts a member out of the allegiance, wherever they are in it.
        /// </summary>
        /// <param name="wholeAccount">Whether to put out all characters of the member's account.</param>
        public Task<UseResult> BootAsync(string name, bool wholeAccount, CancellationToken cancellationToken = default)
        {
            return AskAboutAsync(name, member => new GameActionBreakAllegianceBoot(member, wholeAccount), " has been removed from the allegiance.",
                cancellationToken);
        }

        /// <summary>
        /// Puts a member out of the allegiance's chat for a time.
        /// </summary>
        /// <param name="reason">What the member is told, or null.</param>
        public Task<UseResult> KickFromChatAsync(string name, string reason, CancellationToken cancellationToken = default)
        {
            reason = string.IsNullOrWhiteSpace(reason) ? NoReason : reason.Trim();
            return AskAboutAsync(name, member => new GameActionAllegianceChatBoot(member, reason), " has been booted from allegiance chat.", cancellationToken);
        }

        /// <summary>
        /// Keeps a member from talking in the allegiance's chat, or lets them talk again.
        /// </summary>
        public Task<UseResult> SetGaggedAsync(string name, bool isGagged, CancellationToken cancellationToken = default)
        {
            return AskAboutAsync(name, member => new GameActionAllegianceChatGag(member, isGagged), isGagged ? " has been gagged." : " has been ungagged.",
                cancellationToken);
        }

        internal void Process(ArrivedMessage message)
        {
            if (message.TryReadEvent(out GameEventWeenieError error))
            {
                if (error.Error is WeenieError.YouAreNotInAllegiance or WeenieError.YouDoNotHaveAuthorityInAllegiance)
                    requests.Fail(error.Error);

                return;
            }

            requests.TakeLine(message);
        }

        internal void Reset()
        {
            requests.Reset();
        }

        /// <summary>
        /// Asks for something about one player. A line that begins with the name and doesn't say that it is done says why not.
        /// </summary>
        private Task<UseResult> AskAboutAsync<T>(string name, Func<string, T> getAction, string done, CancellationToken cancellationToken) where T : IGameAction<T>
        {
            name = Friends.TrimName(name);

            if (name.Length == 0)
                return Task.FromResult(UseResult.Declined("Please specify an actual name."));

            bool IsAbout(string line)
            {
                return Friends.TrimName(line).StartsWith(name + " ", StringComparison.OrdinalIgnoreCase);
            }

            // "Bob is now Speaker." is ACE's word for an officer, and "Bob is now an approved vassal." for somebody else.
            var request = new ServerRequest
            {
                Succeeds = line => IsAbout(line) && line.Contains(done, StringComparison.Ordinal),
                Fails = line => IsAbout(line) || line.StartsWith("You cannot ", StringComparison.Ordinal),
            };

            return requests.AskAsync(getAction(name), request, cancellationToken);
        }

        /// <param name="done">How the line begins that says it is done.</param>
        /// <param name="end">How it ends, or null for one that is known whole.</param>
        private Task<UseResult> AskAsync<T>(T action, string done, string end, CancellationToken cancellationToken) where T : IGameAction<T>
        {
            var request = new ServerRequest
            {
                Succeeds = line => end == null ? line == done : line.StartsWith(done, StringComparison.Ordinal) && line.EndsWith(end, StringComparison.Ordinal),
                Fails = line => line.StartsWith("The allegiance is already ", StringComparison.Ordinal),
            };

            return requests.AskAsync(action, request, cancellationToken);
        }

        private async Task<AllegianceList> ListAsync<T>(T action, string heading, string empty, CancellationToken cancellationToken) where T : IGameAction<T>
        {
            var request = new ServerRequest { Succeeds = line => line == empty || line.StartsWith(heading, StringComparison.Ordinal) };
            var result = await requests.AskAsync(action, request, cancellationToken).ConfigureAwait(false);

            if (!result.Succeeded || request.Text == empty)
                return new AllegianceList(result, []);

            var lines = request.Text.Substring(heading.Length).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return new AllegianceList(result, lines);
        }
    }
}
