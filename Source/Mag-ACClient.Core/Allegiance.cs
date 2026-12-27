using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The allegiance the character is in, and what the retail client's allegiance panel does with it: swearing to a patron, and breaking with
    /// the patron or a vassal.
    /// The server tells of the monarch, the patron, the character and its own vassals, and only counts the others.
    /// Somebody who wants to swear to the character comes as one of the server's questions, and isn't here.<para />
    /// retail: ClientAllegianceSystem, gmAllegianceUI, AllegianceProfile
    /// </summary>
    public sealed class Allegiance
    {
        /// <summary>
        /// Something asked of the server that it hasn't answered.
        /// </summary>
        private sealed class Request
        {
            public readonly TaskCompletionSource<UseResult> Answer = new TaskCompletionSource<UseResult>(TaskCreationOptions.RunContinuationsAsynchronously);

            /// <summary>
            /// Whether the allegiance is as it was asked to be. It is looked at after each update from the server.
            /// </summary>
            public Func<bool> IsDone;

            /// <summary>
            /// Whom the character wants to swear to, for the errors and the lines in which the server says why not. Null for the other requests.
            /// </summary>
            public string PatronName;
        }

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly Lock gate = new Lock();
        private readonly List<Request> pending = new List<Request>();

        private GameEventAllegianceUpdate? current;

        // Whether the server has told of the allegiance in this stay, be it that there is none.
        private bool isTold;

        private bool isPanelOpen;
        private int updates;

        internal Allegiance(ClientSession session, ObjectTable objects, CharacterState character)
        {
            this.session = session;
            this.objects = objects;
            character.InstanceIdChanged += OnInstanceIdChanged;
        }

        /// <summary>
        /// Raised on the thread that takes the server's messages.
        /// </summary>
        public event Action<AllegianceChange> Changed;

        /// <summary>
        /// The allegiance as the server last told of it, or null when the character is in none. It doesn't change afterwards.
        /// </summary>
        public GameEventAllegianceUpdate? Current
        {
            get
            {
                lock (gate)
                    return current;
            }
        }

        /// <summary>
        /// Counts the server's updates of the allegiance.
        /// </summary>
        public int Updates
        {
            get
            {
                lock (gate)
                    return updates;
            }
        }

        /// <summary>
        /// The one the character has sworn to, or null when it has sworn to nobody.
        /// retail: AllegianceHierarchy::GetPatron
        /// </summary>
        public AllegianceData? Patron
        {
            get
            {
                if (Current is not GameEventAllegianceUpdate now)
                    return null;

                var hierarchy = now.Profile.Hierarchy;

                foreach (var record in hierarchy.Records)
                {
                    if (record.Data.CharacterId == objects.PlayerId)
                        return Find(hierarchy, record.TreeParentId);
                }

                return null;
            }
        }

        /// <summary>
        /// Those who have sworn to the character itself.
        /// </summary>
        public IReadOnlyList<AllegianceData> Vassals
        {
            get
            {
                var vassals = new List<AllegianceData>();

                if (Current is GameEventAllegianceUpdate now)
                {
                    foreach (var record in now.Profile.Hierarchy.Records)
                    {
                        if (record.TreeParentId == objects.PlayerId)
                            vassals.Add(record.Data);
                    }
                }

                return vassals;
            }
        }

        /// <summary>
        /// Everyone the server tells of: the monarch, the patron, the character and its vassals, each of them once.
        /// </summary>
        public IReadOnlyList<AllegianceData> Members
        {
            get
            {
                var members = new List<AllegianceData>();

                if (Current is GameEventAllegianceUpdate now)
                {
                    members.Add(now.Profile.Hierarchy.Monarch.GetValueOrDefault());

                    foreach (var record in now.Profile.Hierarchy.Records)
                        members.Add(record.Data);
                }

                return members;
            }
        }

        /// <summary>
        /// Asks the server for the allegiance as it is now, as opening the retail client's panel does, and waits for it.
        /// A panel that is already open is closed first.
        /// retail: gmAllegianceUI::OnVisibilityChanged
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> RefreshAsync(CancellationToken cancellationToken = default)
        {
            bool wasOpen;

            lock (gate)
            {
                wasOpen = isPanelOpen;
                isPanelOpen = true;
            }

            // ACE answers the closing too, with the same as it does the opening.
            if (wasOpen)
                session.SendAction(new GameActionAllegianceUpdateRequest(PanelOpen: false));

            return await AskAsync(new GameActionAllegianceUpdateRequest(PanelOpen: true), new Request { IsDone = () => true }, cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>
        /// Offers a player the character's allegiance, and waits until they have taken it or the server says why not.
        /// The server first walks the character over to them, and they may take their time to answer.
        /// retail: gmAllegianceUI::UpdateSwearButton, gmAllegianceUI::RecvNotice_CloseDialog
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> SwearAsync(uint playerId, CancellationToken cancellationToken = default)
        {
            if (Patron is AllegianceData patron)
                return UseResult.Declined($"You have already sworn allegiance to {patron.Name}");

            if (playerId == objects.PlayerId)
                return UseResult.Declined("You can't swear allegiance to yourself");

            if (!objects.TryGet(playerId, out var player))
                return UseResult.Declined("The client doesn't know of that object.");

            if ((player.Weenie.ObjectFlags & ObjectDescriptionFlag.Player) == 0)
                return UseResult.Declined($"{player.Name} isn't a player");

            if (Current is GameEventAllegianceUpdate now && Find(now.Profile.Hierarchy, playerId) != null)
                return UseResult.Declined($"{player.Name} is already in your allegiance");

            return await AskAsync(new GameActionSwearAllegiance(playerId),
                new Request { IsDone = () => Patron?.CharacterId == playerId, PatronName = player.Name }, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Breaks with the patron. The character's own vassals stay with it.
        /// retail: gmAllegianceUI::UpdateBreakButton, gmAllegianceUI::CloseBreakConfirmationDialog
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> BreakFromPatronAsync(CancellationToken cancellationToken = default)
        {
            if (Patron is not AllegianceData patron)
                return UseResult.Declined("You have no patron");

            return await AskAsync(new GameActionBreakAllegiance(patron.CharacterId), new Request { IsDone = () => Patron == null }, cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>
        /// Sends one of the character's own vassals away, wherever they are.
        /// retail: gmAllegianceUI::MakeKickConfirmationDialog, gmAllegianceUI::CloseKickConfirmationDialog
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> BreakFromVassalAsync(uint vassalId, CancellationToken cancellationToken = default)
        {
            if (!HasVassal(vassalId))
                return UseResult.Declined("That person is not your vassal");

            return await AskAsync(new GameActionBreakAllegiance(vassalId), new Request { IsDone = () => !HasVassal(vassalId) }, cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>
        /// Takes the server's word on the allegiance.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            if (message.TryReadEvent(out GameEventAllegianceUpdate update))
                OnUpdate(update);
            else if (message.TryReadEvent(out GameEventAllegianceLoginNotification login))
                OnLogin(login.PlayerId, login.IsLoggedIn);
            else if (message.TryReadEvent(out GameEventWeenieError error))
                OnError(error.Error);
            else if (message.TryReadEvent(out GameEventWeenieErrorWithString errorWithText))
                OnError((WeenieError)errorWithText.Error);
            else if (message.TryRead(out GameMessageServerMessage line))
                OnLine(line.Text);
        }

        /// <summary>
        /// Forgets the allegiance of a stay in the world that is over.
        /// retail: ClientAllegianceSystem::OnEndCharacterSession
        /// </summary>
        internal void Reset()
        {
            Request[] abandoned;

            lock (gate)
            {
                current = null;
                isTold = false;
                isPanelOpen = false;
                abandoned = pending.ToArray();
                pending.Clear();
            }

            foreach (var request in abandoned)
                request.Answer.TrySetCanceled();
        }

        /// <summary>
        /// retail: ClientAllegianceSystem::Handle_Allegiance__AllegianceUpdate
        /// </summary>
        private void OnUpdate(in GameEventAllegianceUpdate update)
        {
            var before = Members;
            bool isFirst;

            lock (gate)
            {
                isFirst = !isTold;
                isTold = true;
                current = update.Profile.Hierarchy.Monarch == null ? null : update;
                updates++;
            }

            foreach (var request in GetPending())
            {
                if (request.IsDone())
                    request.Answer.TrySetResult(UseResult.Done);
            }

            if (isFirst || Changed == null)
                return;

            var after = Members;
            RaiseMissing(AllegianceChangeKind.Left, before, after);
            RaiseMissing(AllegianceChangeKind.Joined, after, before);
        }

        /// <summary>
        /// Raises a change for each of the first members who isn't one of the second. The character itself isn't told of.
        /// </summary>
        private void RaiseMissing(AllegianceChangeKind kind, IReadOnlyList<AllegianceData> members, IReadOnlyList<AllegianceData> others)
        {
            foreach (var member in members)
            {
                var isAmongOthers = false;

                foreach (var other in others)
                    isAmongOthers |= other.CharacterId == member.CharacterId;

                if (!isAmongOthers && member.CharacterId != objects.PlayerId)
                    Changed?.Invoke(new AllegianceChange(kind, member.CharacterId, member.Name));
            }
        }

        /// <summary>
        /// retail: gmAllegianceUI::RecvNotice_AllegianceLogin, which tells its player only of a member whose name it knows.
        /// </summary>
        private void OnLogin(uint playerId, bool isLoggedIn)
        {
            AllegianceData WithLogin(AllegianceData data) =>
                data with { Flags = isLoggedIn ? data.Flags | AllegianceIndex.LoggedIn : data.Flags & ~AllegianceIndex.LoggedIn };

            lock (gate)
            {
                if (current is GameEventAllegianceUpdate now)
                {
                    var hierarchy = now.Profile.Hierarchy;
                    var monarch = hierarchy.Monarch;
                    if (monarch?.CharacterId == playerId)
                        monarch = WithLogin(monarch.Value);

                    var records = new List<AllegianceRecord>(hierarchy.Records);
                    for (var i = 0; i < records.Count; i++)
                    {
                        if (records[i].Data.CharacterId == playerId)
                            records[i] = records[i] with { Data = WithLogin(records[i].Data) };
                    }

                    current = now with { Profile = now.Profile with { Hierarchy = hierarchy with { Monarch = monarch, Records = records } } };
                }
            }

            string name = null;

            foreach (var member in Members)
            {
                if (member.CharacterId == playerId)
                    name = member.Name;
            }

            Changed?.Invoke(new AllegianceChange(isLoggedIn ? AllegianceChangeKind.Online : AllegianceChangeKind.Offline, playerId, name));
        }

        /// <summary>
        /// Asks for the allegiance anew whenever the server says who the character's patron or monarch is, even if it is who it was, or that there
        /// is none any more. In the captures that is how the client learns of a new patron or vassal.
        /// What comes before the character itself has appeared goes with the request that its description brings.
        /// retail: gmAllegianceUI::PostInit, gmAllegianceUI::OnQualityRemoved, which is also its OnQualityChanged
        /// </summary>
        private void OnInstanceIdChanged(PropertyInstanceId property)
        {
            if (property is PropertyInstanceId.Patron or PropertyInstanceId.Monarch && objects.Player != null)
                session.QueueAction(new GameActionAllegianceUpdateRequest(PanelOpen: true));
        }

        private void OnError(WeenieError error)
        {
            switch (error)
            {
                // The first four aren't only about allegiances. The server says them when it couldn't walk the character over, or when somebody
                // is still thinking about an offer.
                case WeenieError.YoureTooBusy:
                case WeenieError.CantGetThere:
                case WeenieError.YouChargedTooFar:
                case WeenieError.ActionCancelled:
                case WeenieError.YouveAlreadySwornAllegiance:
                case WeenieError.CantSwearAllegianceInsufficientXp:
                case WeenieError.AllegianceIgnoringRequests:
                case WeenieError.AllegianceSquelched:
                case WeenieError.AllegianceMaxDistanceExceeded:
                case WeenieError.AllegianceIllegalLevel:
                case WeenieError.AllegianceBadCreation:
                case WeenieError.AllegiancePatronBusy:
                case WeenieError.AllegianceTimeout:
                case WeenieError.YourOfferOfAllegianceWasIgnored:
                case WeenieError.CannotSwearAllegianceWhileOwningMansion:
                case WeenieError.OlthoiCannotJoinAllegiance:
                case (WeenieError)WeenieErrorWithString._CannotHaveAnyMoreVassals:
                case (WeenieError)WeenieErrorWithString.YouAreBannedFromAllegiance:
                case (WeenieError)WeenieErrorWithString.YouCannotSwearAllegiance_AllegianceOf_IsLocked:
                    Fail(error, isSwearing: true);
                    break;

                case WeenieError.YouAreNotInAllegiance:
                case WeenieError.CantBreakFromPatronNotInAllegiance:
                case WeenieError.AllegianceRemoveHierarchyFailure:
                    Fail(error, isSwearing: false);
                    break;
            }
        }

        /// <summary>
        /// Takes a line of the server's text, which may be all it says when an offer comes to nothing.
        /// </summary>
        private void OnLine(string text)
        {
            var line = text?.Trim();
            var refused = Array.Find(GetPending(), request => request.PatronName != null && IsRefusal(line, request.PatronName));

            refused?.Answer.TrySetResult(UseResult.Refused(line));
        }

        /// <summary>
        /// The first three are in the captures, and ACE has them all.
        /// They are compared whole, because others name a player and the allegiance too, such as "Bob is recalling to the Allegiance housing."
        /// </summary>
        private static bool IsRefusal(string line, string patron)
        {
            return line == $"{patron} is busy."
                || line == $"{patron} has declined your offer of allegiance."
                || line == $"{patron} did not respond to your offer of allegiance."
                || line == $"{patron} is not accepting allegiance requests."
                || line == $"{patron} already has the maximum # of vassals"
                || line == $"You cannot swear allegiance to {patron}."
                || line == $"You are banned from joining {patron}'s allegiance."
                || line == "The Olthoi have loyalty only to their Olthoi Queen!";
        }

        /// <summary>
        /// Gives an error to what was asked first of its kind.
        /// </summary>
        private void Fail(WeenieError error, bool isSwearing)
        {
            Array.Find(GetPending(), request => request.PatronName != null == isSwearing)?.Answer.TrySetResult(new UseResult(true, error, null));
        }

        /// <summary>
        /// What the server hasn't answered, in the order it was asked.
        /// </summary>
        private Request[] GetPending()
        {
            // One that was answered a moment ago is still here until whoever waits for it goes on.
            lock (gate)
                return pending.FindAll(request => !request.Answer.Task.IsCompleted).ToArray();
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

        private bool HasVassal(uint playerId)
        {
            foreach (var vassal in Vassals)
            {
                if (vassal.CharacterId == playerId)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// retail: AllegianceProfile::GetData
        /// </summary>
        private static AllegianceData? Find(in AllegianceHierarchy hierarchy, uint playerId)
        {
            if (hierarchy.Monarch?.CharacterId == playerId)
                return hierarchy.Monarch;

            foreach (var record in hierarchy.Records)
            {
                if (record.Data.CharacterId == playerId)
                    return record.Data;
            }

            return null;
        }
    }
}
