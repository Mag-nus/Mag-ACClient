using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Creation;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The fellowship the character is in: who its members are and how they fare, and what the retail client's fellowship window does with it.
    /// The server says who is in it. An invitation to somebody else's comes as one of the server's questions, and isn't here.<para />
    /// retail: ClientFellowshipSystem, gmFellowshipUI, Fellowship
    /// </summary>
    public sealed class Fellowship
    {
        // retail: Fellowship::IsFull
        private const int MostFellows = 9;

        // The retail client keeps the members in a table of as many buckets as the server says, which in the captures is always 16.
        private const uint TableSize = 16;

        /// <summary>
        /// Something asked of the server that it hasn't answered.
        /// </summary>
        private sealed class Request
        {
            public readonly TaskCompletionSource<UseResult> Answer = new TaskCompletionSource<UseResult>(TaskCreationOptions.RunContinuationsAsynchronously);

            /// <summary>
            /// Whether the fellowship, or null for none, is as it was asked to be.
            /// </summary>
            public Func<GameEventFellowshipFullUpdate?, bool> IsDone;

            /// <summary>
            /// Whether it takes a fellowship to be in.
            /// </summary>
            public bool NeedsFellowship = true;

            /// <summary>
            /// Whom it is about, for the lines in which the server says what became of an invitation.
            /// </summary>
            public string PlayerName;
        }

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly CharacterState character;
        private readonly Lock gate = new Lock();
        private readonly List<Request> pending = new List<Request>();

        private GameEventFellowshipFullUpdate? current;
        private bool isWatching;

        internal Fellowship(ClientSession session, ObjectTable objects, CharacterState character)
        {
            this.session = session;
            this.objects = objects;
            this.character = character;
        }

        /// <summary>
        /// Raised when somebody joins or leaves the fellowship, the character among them, or when it has another leader.
        /// It is raised on the thread that takes the server's messages, with no lock of this class held.
        /// </summary>
        public event Action<FellowshipChange> Changed;

        /// <summary>
        /// The fellowship as it is now, or null when the character is in none. It doesn't change afterwards.
        /// </summary>
        public GameEventFellowshipFullUpdate? Current
        {
            get
            {
                lock (gate)
                    return current;
            }
        }

        /// <summary>
        /// The members in the order the retail client's window lists them: that of its table, the newest first in each bucket.
        /// </summary>
        public Fellow[] GetFellowsInOrder()
        {
            return Current is GameEventFellowshipFullUpdate now ? now.Fellows.Reverse().OrderBy(fellow => fellow.CharacterId % TableSize).ToArray() : Array.Empty<Fellow>();
        }

        /// <summary>
        /// Shows the fellowship as open or closed before the server says so. retail: gmFellowshipUI::ListenToElementMessage
        /// </summary>
        public void ShowOpen(bool isOpen)
        {
            lock (gate)
            {
                if (current is GameEventFellowshipFullUpdate now)
                    current = now with { IsOpen = isOpen };
            }
        }

        /// <summary>
        /// Whether the server has been asked to keep telling the members' health, stamina and mana.
        /// </summary>
        public bool IsWatching
        {
            get
            {
                lock (gate)
                    return isWatching;
            }
        }

        /// <summary>
        /// Begins a fellowship with the character as its leader. Whether experience is shared goes by <paramref name="shareXp"/>, or else by the character's option FellowshipShareXP.
        /// retail: gmFellowshipUI::CreateFellowship
        /// </summary>
        /// <param name="name">What to call it. It is put in the form of a character's name, as the retail client does.</param>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> CreateAsync(string name, CancellationToken cancellationToken = default, bool? shareXp = null)
        {
            if (Current is GameEventFellowshipFullUpdate now)
                return UseResult.Declined($"You are already a member of the {now.Name} Fellowship");

            // How long a name may be typed in the retail client's window is in its dat files, and wasn't looked up. Its buffer has room for 33.
            var formatted = CharacterName.Format(name);
            if (formatted.Length == 0)
                return UseResult.Declined("A fellowship needs a name");

            return await AskAsync(new GameActionFellowshipCreate(formatted, shareXp ?? character.HasOption(CharacterOptions1.FellowshipShareXP)),
                new Request { IsDone = fellowship => fellowship != null, NeedsFellowship = false }, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Invites a player, and waits until they have joined or the server says why not. They may take their time to answer.
        /// retail: gmFellowshipUI::RecruitFellow, gmFellowshipUI::UpdateButtons
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> RecruitAsync(uint playerId, CancellationToken cancellationToken = default)
        {
            if (Current is not GameEventFellowshipFullUpdate now)
                return UseResult.Declined("You are not in a fellowship");

            if (!objects.TryGet(playerId, out var player))
                return UseResult.Declined("The client doesn't know of that object.");

            if ((player.Weenie.ObjectFlags & ObjectDescriptionFlag.Player) == 0)
                return UseResult.Declined($"{player.Name} isn't a player");

            if (playerId == session.CharacterId)
                return UseResult.Declined("You can't recruit yourself");

            if (IndexOf(now.Fellows, playerId) >= 0)
                return UseResult.Declined($"{player.Name} is already in your fellowship");

            if (!now.IsOpen && now.LeaderId != session.CharacterId)
                return UseResult.Declined("Only the leader can recruit into a closed fellowship");

            if (now.Fellows.Count >= MostFellows)
                return UseResult.Declined("The fellowship is full");

            return await AskAsync(new GameActionFellowshipRecruit(playerId),
                new Request { IsDone = fellowship => IndexOf(fellowship?.Fellows, playerId) >= 0, PlayerName = player.Name }, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Puts a member out of the fellowship. Only its leader can.
        /// retail: gmFellowshipUI::DismissFellow
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> DismissAsync(uint playerId, CancellationToken cancellationToken = default)
        {
            var problem = WhyNotLeader() ?? WhyNotOtherFellow(playerId, "You can't dismiss yourself");
            if (problem != null)
                return UseResult.Declined(problem);

            return await AskAsync(new GameActionFellowshipDismiss(playerId), new Request { IsDone = fellowship => IndexOf(fellowship?.Fellows, playerId) < 0 },
                cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Makes another member the leader. Only the leader can.
        /// retail: gmFellowshipUI::AssignLeadershipToFellow
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> SetLeaderAsync(uint playerId, CancellationToken cancellationToken = default)
        {
            var problem = WhyNotLeader() ?? WhyNotOtherFellow(playerId, "You already lead the fellowship");
            if (problem != null)
                return UseResult.Declined(problem);

            return await AskAsync(new GameActionFellowshipAssignNewLeader(playerId), new Request { IsDone = fellowship => fellowship?.LeaderId == playerId },
                cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Opens the fellowship, so that every member can recruit, or closes it, so that only its leader can. Only the leader can do this.
        /// retail: gmFellowshipUI::ListenToElementMessage
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> SetOpenAsync(bool isOpen, CancellationToken cancellationToken = default)
        {
            var problem = WhyNotLeader();
            if (problem != null)
                return UseResult.Declined(problem);

            if (Current?.IsOpen == isOpen)
                return UseResult.Done;

            return await AskAsync(new GameActionFellowshipChangeOpenness(isOpen), new Request { IsDone = fellowship => fellowship?.IsOpen == isOpen },
                cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Leaves the fellowship. A leader first makes another member the leader, if there is one.
        /// retail: gmFellowshipUI::ListenToElementMessage
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> QuitAsync(CancellationToken cancellationToken = default)
        {
            if (Current is not GameEventFellowshipFullUpdate now)
                return UseResult.Declined("You are not in a fellowship");

            if (now.LeaderId == session.CharacterId && ChooseNextLeader(now) is uint next)
                session.SendAction(new GameActionFellowshipAssignNewLeader(next));

            return await AskAsync(new GameActionFellowshipQuit(false), new Request { IsDone = fellowship => fellowship == null, NeedsFellowship = false },
                cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Ends the fellowship for all its members. Only its leader can.
        /// retail: gmFellowshipUI::ListenToElementMessage
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> DisbandAsync(CancellationToken cancellationToken = default)
        {
            var problem = WhyNotLeader();
            if (problem != null)
                return UseResult.Declined(problem);

            return await AskAsync(new GameActionFellowshipQuit(true), new Request { IsDone = fellowship => fellowship == null, NeedsFellowship = false },
                cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Tells the server that the fellowship window is open, or no longer is. While it is, the server keeps telling the members' health,
        /// stamina and mana. It holds from one fellowship to the next, until the character leaves the world.
        /// In a fellowship, this waits until the server has told how it is now.
        /// retail: gmFellowshipUI::OnVisibilityChanged
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> WatchAsync(bool isOpen, CancellationToken cancellationToken = default)
        {
            bool answers;

            lock (gate)
            {
                if (isWatching == isOpen)
                    return UseResult.Done;

                isWatching = isOpen;
                answers = isOpen && current != null;
            }

            var action = new GameActionFellowshipUpdateRequest(isOpen);

            if (answers)
                return await AskAsync(action, new Request { IsDone = _ => true }, cancellationToken).ConfigureAwait(false);

            session.SendAction(action);
            return UseResult.Done;
        }

        /// <summary>
        /// Who leads the fellowship after its leader has quit: the first other member in the order of the retail client's table, or null when
        /// there is no other. Of two in the same bucket, that is the one the server named last.
        /// retail: Fellowship::GetNonLeaderFellowID, PackableHashTable::add
        /// </summary>
        internal static uint? ChooseNextLeader(in GameEventFellowshipFullUpdate fellowship)
        {
            uint? first = null;

            foreach (var fellow in fellowship.Fellows)
            {
                if (fellow.CharacterId != fellowship.LeaderId && (first == null || fellow.CharacterId % TableSize <= first % TableSize))
                    first = fellow.CharacterId;
            }

            return first;
        }

        /// <summary>
        /// Takes the server's word on the fellowship.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            if (message.TryReadEvent(out GameEventFellowshipFullUpdate full))
                OnFullUpdate(full);
            else if (message.TryReadEvent(out GameEventFellowshipUpdateFellow updated))
                OnFellowUpdated(updated.Fellow);
            else if (message.TryReadEvent(out GameEventFellowshipQuit quit))
                OnFellowGone(FellowshipChangeKind.MemberLeft, quit.PlayerId);
            else if (message.TryReadEvent(out GameEventFellowshipDismiss dismissed))
                OnFellowGone(FellowshipChangeKind.MemberDismissed, dismissed.PlayerId);
            else if (message.EventType() == GameEventType.FellowshipDisband)
                OnDisbanded();
            else if (message.TryReadEvent(out GameEventWeenieError error))
                OnError(error.Error);
            else if (message.TryReadEvent(out GameEventWeenieErrorWithString errorWithText))
                OnError((WeenieError)errorWithText.Error);
            else if (message.TryRead(out GameMessageServerMessage line))
                OnLine(line.Text);
        }

        /// <summary>
        /// Forgets the fellowship of a stay in the world that is over.
        /// retail: ClientFellowshipSystem::OnEndCharacterSession
        /// </summary>
        internal void Reset()
        {
            Request[] abandoned;

            lock (gate)
            {
                current = null;
                isWatching = false;
                abandoned = pending.ToArray();
                pending.Clear();
            }

            foreach (var request in abandoned)
                request.Answer.TrySetCanceled();
        }

        /// <summary>
        /// Takes the whole fellowship anew. In the captures it is now and then the first word of a member who has come or gone.
        /// retail: ClientFellowshipSystem::Handle_Fellowship__FullUpdate
        /// </summary>
        private void OnFullUpdate(in GameEventFellowshipFullUpdate fellowship)
        {
            GameEventFellowshipFullUpdate? replaced;

            lock (gate)
            {
                replaced = current;
                current = fellowship;
            }

            if (replaced is GameEventFellowshipFullUpdate before)
            {
                foreach (var fellow in fellowship.Fellows)
                {
                    if (IndexOf(before.Fellows, fellow.CharacterId) < 0)
                        Raise(FellowshipChangeKind.MemberJoined, fellowship, fellow.CharacterId);
                }

                if (before.LeaderId != fellowship.LeaderId)
                    Raise(FellowshipChangeKind.LeaderChanged, fellowship, fellowship.LeaderId);

                foreach (var fellow in before.Fellows)
                {
                    if (IndexOf(fellowship.Fellows, fellow.CharacterId) < 0)
                        Raise(FellowshipChangeKind.MemberLeft, before, fellow.CharacterId);
                }
            }
            else
            {
                Raise(FellowshipChangeKind.Joined, fellowship, fellowship.LeaderId);
            }

            AnswerRequests();
        }

        /// <summary>
        /// retail: ClientFellowshipSystem::Handle_Fellowship__UpdateFellow, Fellowship::UpdateFellow
        /// </summary>
        private void OnFellowUpdated(in Fellow fellow)
        {
            GameEventFellowshipFullUpdate now;
            bool isNew;

            lock (gate)
            {
                if (current is not GameEventFellowshipFullUpdate before)
                    return;

                var fellows = new List<Fellow>(before.Fellows);
                var index = IndexOf(fellows, fellow.CharacterId);
                isNew = index < 0;

                if (isNew)
                    fellows.Add(fellow);
                else
                    fellows[index] = fellow;

                current = now = WithFellows(before, fellows);
            }

            if (isNew)
                Raise(FellowshipChangeKind.MemberJoined, now, fellow.CharacterId);

            AnswerRequests();
        }

        /// <summary>
        /// retail: ClientFellowshipSystem::Handle_Fellowship__Quit, ClientFellowshipSystem::Handle_Fellowship__Dismiss
        /// </summary>
        private void OnFellowGone(FellowshipChangeKind kind, uint playerId)
        {
            GameEventFellowshipFullUpdate before;

            lock (gate)
            {
                if (current is not GameEventFellowshipFullUpdate now || IndexOf(now.Fellows, playerId) < 0 && playerId != session.CharacterId)
                    return;

                before = now;

                if (playerId == session.CharacterId)
                {
                    current = null;
                }
                else
                {
                    var fellows = new List<Fellow>(now.Fellows);
                    fellows.RemoveAll(fellow => fellow.CharacterId == playerId);
                    current = WithFellows(now, fellows);
                }
            }

            Raise(kind, before, playerId);
            AnswerRequests();
        }

        /// <summary>
        /// retail: ClientFellowshipSystem::Handle_Fellowship__Disband
        /// </summary>
        private void OnDisbanded()
        {
            GameEventFellowshipFullUpdate before;

            lock (gate)
            {
                if (current is not GameEventFellowshipFullUpdate now)
                    return;

                before = now;
                current = null;
            }

            Raise(FellowshipChangeKind.Disbanded, before, before.LeaderId);
            AnswerRequests();
        }

        /// <summary>
        /// Gives an error to what was asked first, if it is one of those about a fellowship.
        /// </summary>
        private void OnError(WeenieError error)
        {
            switch (error)
            {
                case WeenieError.FellowshipIgnoringRequests:
                case WeenieError.FellowshipSquelched:
                case WeenieError.FellowshipMaxDistanceExceeded:
                case WeenieError.FellowshipMember:
                case WeenieError.FellowshipIllegalLevel:
                case WeenieError.FellowshipRecruitBusy:
                case WeenieError.YouMustBeLeaderOfFellowship:
                case WeenieError.YourFellowshipIsFull:
                case WeenieError.FellowshipNameIsNotPermitted:
                case WeenieError.FellowshipDeclined:
                case WeenieError.FellowshipTimeout:
                case WeenieError.YouDoNotBelongToAFellowship:
                case WeenieError.LockedFellowshipCannotRecruitYou:
                case WeenieError.FellowshipIsLocked:
                case WeenieError.OlthoiCannotJoinFellowship:
                case (WeenieError)WeenieErrorWithString.LockedFellowshipCannotRecruit_:
                    Request first;

                    lock (gate)
                        first = pending.Count > 0 ? pending[0] : null;

                    first?.Answer.TrySetResult(new UseResult(true, error, null));
                    break;
            }
        }

        /// <summary>
        /// Takes a line of the server's text that says what became of an invitation. For most of them it says no more than that:
        /// "Bob is already a member of a Fellowship.", "Bob is busy.", "Bob is not accepting Fellowship requests.",
        /// "Bob did not respond to your offer of fellowship.", "Bob has declined your offer of fellowship."
        /// </summary>
        private void OnLine(string text)
        {
            if (string.IsNullOrEmpty(text))
                return;

            lock (gate)
            {
                foreach (var request in pending)
                {
                    if (request.PlayerName == null || !text.StartsWith(request.PlayerName + " ", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (text.Contains("fellowship", StringComparison.OrdinalIgnoreCase) || text.TrimEnd().EndsWith(" is busy.", StringComparison.OrdinalIgnoreCase))
                    {
                        request.Answer.TrySetResult(UseResult.Refused(text.TrimEnd()));
                        return;
                    }
                }
            }
        }

        private void AnswerRequests()
        {
            lock (gate)
            {
                foreach (var request in pending)
                {
                    if (current == null && request.NeedsFellowship)
                        request.Answer.TrySetResult(UseResult.Refused("You are no longer in a fellowship"));
                    else if (request.IsDone(current))
                        request.Answer.TrySetResult(UseResult.Done);
                }
            }
        }

        private async Task<UseResult> AskAsync<T>(T action, Request request, CancellationToken cancellationToken) where T : IGameAction<T>
        {
            lock (gate)
                pending.Add(request);

            try
            {
                session.SendAction(action);
                return await request.Answer.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                lock (gate)
                    pending.Remove(request);
            }
        }

        private void Raise(FellowshipChangeKind kind, in GameEventFellowshipFullUpdate fellowship, uint playerId)
        {
            var index = IndexOf(fellowship.Fellows, playerId);
            Changed?.Invoke(new FellowshipChange(kind, fellowship.Name, playerId, index < 0 ? null : fellowship.Fellows[index].Name));
        }

        /// <summary>
        /// Why the character can't do what the retail client has only a leader do, or null.
        /// retail: gmFellowshipUI::UpdateButtons
        /// </summary>
        private string WhyNotLeader()
        {
            if (Current is not GameEventFellowshipFullUpdate now)
                return "You are not in a fellowship";

            return now.LeaderId == session.CharacterId ? null : "Only the leader of the fellowship can do that";
        }

        private string WhyNotOtherFellow(uint playerId, string whenSelf)
        {
            if (playerId == session.CharacterId)
                return whenSelf;

            return IndexOf(Current?.Fellows, playerId) < 0 ? "That person is not in the fellowship." : null;
        }

        // The server says whether experience is split evenly only in a full update.
        private static GameEventFellowshipFullUpdate WithFellows(in GameEventFellowshipFullUpdate fellowship, List<Fellow> fellows)
        {
            var isEven = false;

            if (fellowship.ShareExperience && fellows.Count > 0)
            {
                var leader = IndexOf(fellows, fellowship.LeaderId);
                var leaderLevel = fellows[Math.Max(leader, 0)].Level;
                isEven = fellows.TrueForAll(fellow => fellow.Level >= 50) || fellows.TrueForAll(fellow => fellow.Level + 5 >= leaderLevel && leaderLevel + 5 >= fellow.Level);
            }

            return fellowship with { Fellows = fellows, EvenShare = isEven };
        }

        private static int IndexOf(IReadOnlyList<Fellow> fellows, uint playerId)
        {
            for (var i = 0; i < (fellows?.Count ?? 0); i++)
            {
                if (fellows[i].CharacterId == playerId)
                    return i;
            }

            return -1;
        }
    }
}
