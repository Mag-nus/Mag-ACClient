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
    /// <summary>
    /// Tracks the character's friends and squelch lists from server events.
    /// </summary>
    public sealed class SocialState
    {
        private readonly Lock gate = new Lock();
        private readonly List<FriendData> friends = new List<FriendData>();
        private readonly List<SquelchedCharacter> squelchedCharacters = new List<SquelchedCharacter>();
        private SquelchInfo? globalSquelch;
        private long version;

        public long Version => Volatile.Read(ref version);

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

        internal void Reset()
        {
            lock (gate)
            {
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

        /// <summary>
        /// Empties the friends list before the server says so. retail: gmFriendsUI::RecvNotice_ChatCommand_ClearFriends
        /// </summary>
        public void ClearFriends()
        {
            lock (gate)
                friends.Clear();
            Interlocked.Increment(ref version);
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
