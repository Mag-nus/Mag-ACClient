using System;
using System.Collections.Generic;
using System.Threading;

using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    public readonly record struct FellowshipSnapshot(
        bool InFellowship,
        string Name,
        uint LeaderId,
        bool ShareExperience,
        bool EvenShare,
        bool IsOpen,
        bool IsLocked,
        Fellow[] Fellows);

    /// <param name="Updates">Counts the server's allegiance updates.</param>
    public readonly record struct AllegianceSnapshot(uint Rank, AllegianceProfile? Profile, int Updates);

    /// <summary>
    /// Tracks the character's fellowship, allegiance, friends, and squelch lists from server events.
    /// </summary>
    public sealed class SocialState
    {
        private readonly Lock gate = new Lock();
        private long version;
        private uint characterId;

        private bool inFellowship;
        private string fellowshipName = string.Empty;
        private uint fellowshipLeaderId;
        private bool fellowshipShareXp;
        private bool fellowshipEvenShare;
        private bool fellowshipIsOpen;
        private bool fellowshipIsLocked;
        private readonly List<Fellow> fellows = new List<Fellow>();

        private uint allegianceRank;
        private int allegianceUpdates;
        private AllegianceProfile? allegianceProfile;

        private readonly List<FriendData> friends = new List<FriendData>();
        private readonly List<SquelchedCharacter> squelchedCharacters = new List<SquelchedCharacter>();
        private SquelchInfo? globalSquelch;

        public long Version => Volatile.Read(ref version);

        public FellowshipSnapshot GetFellowship()
        {
            lock (gate)
                return new FellowshipSnapshot(
                    inFellowship,
                    fellowshipName,
                    fellowshipLeaderId,
                    fellowshipShareXp,
                    fellowshipEvenShare,
                    fellowshipIsOpen,
                    fellowshipIsLocked,
                    fellows.ToArray());
        }

        public AllegianceSnapshot GetAllegiance()
        {
            lock (gate)
                return new AllegianceSnapshot(allegianceRank, allegianceProfile, allegianceUpdates);
        }

        public FriendData[] GetFriends()
        {
            lock (gate)
                return friends.ToArray();
        }

        public SquelchedCharacter[] GetSquelchedCharacters()
        {
            lock (gate)
                return squelchedCharacters.ToArray();
        }

        public SquelchInfo? GetGlobalSquelch()
        {
            lock (gate)
                return globalSquelch;
        }

        public bool TryGetAllegianceMemberName(uint playerId, out string name)
        {
            lock (gate)
            {
                if (allegianceProfile is AllegianceProfile profile)
                {
                    var hierarchy = profile.Hierarchy;
                    if (hierarchy.Monarch is AllegianceData monarch && monarch.CharacterId == playerId)
                    {
                        name = monarch.Name;
                        return !string.IsNullOrEmpty(name);
                    }
                    if (hierarchy.Records != null)
                        for (var i = 0; i < hierarchy.Records.Count; i++)
                            if (hierarchy.Records[i].Data.CharacterId == playerId)
                            {
                                name = hierarchy.Records[i].Data.Name;
                                return !string.IsNullOrEmpty(name);
                            }
                }
            }

            name = null;
            return false;
        }

        internal void Reset(uint newCharacterId)
        {
            lock (gate)
            {
                characterId = newCharacterId;
                ClearFellowshipLocked();
                allegianceRank = 0;
                allegianceProfile = null;
                friends.Clear();
                squelchedCharacters.Clear();
                globalSquelch = null;
            }

            Interlocked.Increment(ref version);
        }

        internal void Process(ArrivedMessage message)
        {
            switch (message.EventType())
            {
                case GameEventType.FellowshipFullUpdate:
                    if (message.TryReadEvent(out GameEventFellowshipFullUpdate fullFellow))
                    {
                        lock (gate)
                        {
                            inFellowship = true;
                            fellowshipName = fullFellow.Name ?? string.Empty;
                            fellowshipLeaderId = fullFellow.LeaderId;
                            fellowshipShareXp = fullFellow.ShareExperience;
                            fellowshipEvenShare = fullFellow.EvenShare;
                            fellowshipIsOpen = fullFellow.IsOpen;
                            fellowshipIsLocked = fullFellow.IsLocked;
                            fellows.Clear();
                            if (fullFellow.Fellows != null)
                                foreach (var fellow in fullFellow.Fellows)
                                    AddFellowLocked(fellow);
                        }
                        Interlocked.Increment(ref version);
                    }
                    break;

                case GameEventType.FellowshipUpdateFellow:
                    if (message.TryReadEvent(out GameEventFellowshipUpdateFellow upd))
                    {
                        var updated = false;
                        lock (gate)
                        {
                            if (inFellowship)
                            {
                                var incoming = upd.Fellow;
                                // retail: Fellowship::UpdateFellow replaces the whole record, whatever the update is for
                                var idx = fellows.FindIndex(f => f.CharacterId == incoming.CharacterId);
                                if (idx < 0)
                                    AddFellowLocked(incoming);
                                else
                                    fellows[idx] = incoming;
                                RecalculateEvenShareLocked();
                                updated = true;
                            }
                        }
                        if (updated)
                            Interlocked.Increment(ref version);
                    }
                    break;

                case GameEventType.FellowshipQuit:
                    if (message.TryReadEvent(out GameEventFellowshipQuit quit))
                        RemoveFellowOrClear(quit.PlayerId);
                    break;

                case GameEventType.FellowshipDismiss:
                    if (message.TryReadEvent(out GameEventFellowshipDismiss dismiss))
                        RemoveFellowOrClear(dismiss.PlayerId);
                    break;

                case GameEventType.FellowshipDisband:
                    lock (gate)
                        ClearFellowshipLocked();
                    Interlocked.Increment(ref version);
                    break;

                case GameEventType.AllegianceUpdate:
                    if (message.TryReadEvent(out GameEventAllegianceUpdate alleg))
                    {
                        lock (gate)
                        {
                            allegianceRank = alleg.Rank;
                            allegianceProfile = alleg.Profile;
                            allegianceUpdates++;
                        }
                        Interlocked.Increment(ref version);
                    }
                    break;

                case GameEventType.AllegianceLoginNotification:
                    if (message.TryReadEvent(out GameEventAllegianceLoginNotification login))
                    {
                        lock (gate)
                            ApplyAllegianceLoginLocked(login.PlayerId, login.IsLoggedIn);
                        Interlocked.Increment(ref version);
                    }
                    break;

                case GameEventType.FriendsListUpdate:
                    if (message.TryReadEvent(out GameEventFriendsListUpdate friendUpd))
                    {
                        lock (gate)
                            ApplyFriendsUpdateLocked(friendUpd);
                        Interlocked.Increment(ref version);
                    }
                    break;

                case GameEventType.SetSquelchDB:
                    if (message.TryReadEvent(out GameEventSetSquelchDB squelchDb))
                    {
                        lock (gate)
                        {
                            squelchedCharacters.Clear();
                            if (squelchDb.Squelches.Characters != null)
                                squelchedCharacters.AddRange(squelchDb.Squelches.Characters);
                            globalSquelch = squelchDb.Squelches.Globals;
                        }
                        Interlocked.Increment(ref version);
                    }
                    break;
            }
        }

        private void RemoveFellowOrClear(uint playerId)
        {
            lock (gate)
            {
                if (playerId == characterId)
                    ClearFellowshipLocked();
                else
                {
                    fellows.RemoveAll(f => f.CharacterId == playerId);
                    RecalculateEvenShareLocked();
                }
            }

            Interlocked.Increment(ref version);
        }

        // retail: the order of Fellowship's hash table of 16 buckets, the newest first in each
        private void AddFellowLocked(Fellow fellow)
        {
            var index = fellows.FindIndex(f => f.CharacterId % 16 >= fellow.CharacterId % 16);
            fellows.Insert(index < 0 ? fellows.Count : index, fellow);
        }

        /// <summary>
        /// Empties the friends list before the server says so. retail: gmFriendsUI::RecvNotice_ChatCommand_ClearFriends
        /// </summary>
        public void ClearFriends()
        {
            lock (gate)
                friends.Clear();
            Interlocked.Increment(ref version);
        }

        /// <summary>
        /// Shows the fellowship as open or closed before the server says so. retail: gmFellowshipUI::ListenToElementMessage
        /// </summary>
        public void SetFellowshipOpen(bool open)
        {
            lock (gate)
                fellowshipIsOpen = open;
            Interlocked.Increment(ref version);
        }

        private void RecalculateEvenShareLocked()
        {
            if (!inFellowship || !fellowshipShareXp || fellows.Count == 0)
            {
                fellowshipEvenShare = false;
                return;
            }

            var leaderIdx = fellows.FindIndex(f => f.CharacterId == fellowshipLeaderId);
            var leaderLevel = leaderIdx >= 0 ? fellows[leaderIdx].Level : fellows[0].Level;
            var allAtLeast50 = true;
            var allWithin5OfLeader = true;
            for (var i = 0; i < fellows.Count; i++)
            {
                var lvl = fellows[i].Level;
                if (lvl < 50)
                    allAtLeast50 = false;
                if (lvl + 5 < leaderLevel || leaderLevel + 5 < lvl)
                    allWithin5OfLeader = false;
            }

            fellowshipEvenShare = allAtLeast50 || allWithin5OfLeader;
        }

        private void ClearFellowshipLocked()
        {
            inFellowship = false;
            fellowshipName = string.Empty;
            fellowshipLeaderId = 0;
            fellowshipShareXp = false;
            fellowshipEvenShare = false;
            fellowshipIsOpen = false;
            fellowshipIsLocked = false;
            fellows.Clear();
        }

        private void ApplyAllegianceLoginLocked(uint playerId, bool isLoggedIn)
        {
            if (allegianceProfile is not AllegianceProfile profile)
                return;

            var hierarchy = profile.Hierarchy;
            var changed = false;
            var monarch = hierarchy.Monarch;
            if (monarch is AllegianceData m && m.CharacterId == playerId)
            {
                var flags = isLoggedIn ? (m.Flags | AllegianceIndex.LoggedIn) : (m.Flags & ~AllegianceIndex.LoggedIn);
                monarch = m with { Flags = flags };
                changed = true;
            }

            IReadOnlyList<AllegianceRecord> updatedRecords = hierarchy.Records;
            if (hierarchy.Records != null)
                for (var i = 0; i < hierarchy.Records.Count; i++)
                {
                    var rec = hierarchy.Records[i];
                    if (rec.Data.CharacterId != playerId)
                        continue;

                    var copy = new List<AllegianceRecord>(hierarchy.Records);
                    var flags = isLoggedIn ? (rec.Data.Flags | AllegianceIndex.LoggedIn) : (rec.Data.Flags & ~AllegianceIndex.LoggedIn);
                    copy[i] = rec with { Data = rec.Data with { Flags = flags } };
                    updatedRecords = copy;
                    changed = true;
                    break;
                }

            if (changed)
                allegianceProfile = profile with { Hierarchy = hierarchy with { Monarch = monarch, Records = updatedRecords } };
        }

        private void ApplyFriendsUpdateLocked(GameEventFriendsListUpdate update)
        {
            var incoming = update.Friends;
            switch (update.UpdateType)
            {
                case FriendsUpdateType.FullList:
                    friends.Clear();
                    if (incoming != null)
                        friends.AddRange(incoming);
                    break;

                case FriendsUpdateType.FriendAdded:
                case FriendsUpdateType.FriendStatusChanged:
                    if (incoming != null)
                        foreach (var f in incoming)
                        {
                            var idx = friends.FindIndex(x => x.Id == f.Id);
                            if (idx >= 0)
                                friends[idx] = f;
                            else
                                friends.Add(f);
                        }
                    break;

                case FriendsUpdateType.FriendRemoved:
                case (FriendsUpdateType)3:
                    if (incoming != null)
                        foreach (var f in incoming)
                            friends.RemoveAll(x => x.Id == f.Id);
                    break;
            }
        }
    }
}
