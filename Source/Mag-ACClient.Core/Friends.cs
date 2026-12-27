using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The character's friends list. The server keeps it, and says when a friend comes or goes.<para />
    /// retail: gmFriendsUI
    /// </summary>
    public sealed class Friends
    {
        /// <summary>
        /// retail: gmFriendsUI::Request_AddFriend, which has 100 in 11.6096 and 50 before it
        /// </summary>
        public const int MostFriends = 100;

        // One that the client is to take off its list without telling the player. The library has no name for it.
        private const FriendsUpdateType RemovedSilently = (FriendsUpdateType)3;

        private readonly ClientSession session;
        private readonly ServerRequests requests;
        private readonly Lock gate = new Lock();

        private FriendData[] all = [];

        internal Friends(ClientSession session)
        {
            this.session = session;
            requests = new ServerRequests(session);
        }

        /// <summary>
        /// Raised on the thread that takes the server's messages, for each change after the whole list has come.
        /// </summary>
        public event Action<FriendChange> Changed;

        /// <summary>
        /// The friends as the server last told of them. The list doesn't change afterwards.
        /// </summary>
        public IReadOnlyList<FriendData> All
        {
            get
            {
                lock (gate)
                    return all;
            }
        }

        /// <summary>
        /// Puts a player on the list, who may be anywhere and isn't asked.
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> AddAsync(string name, CancellationToken cancellationToken = default)
        {
            name = TrimName(name);

            if (name.Length == 0)
                return UseResult.Declined("Please specify an actual name.");

            if (All.Count >= MostFriends)
                return UseResult.Declined("Your friends list is full");

            var request = new ServerRequest
            {
                IsDone = () => TryFind(name, out _),

                // The first two are in the retail captures, one of them with a period. ACE has the others.
                Fails = line => line.StartsWith("That character does not exist", StringComparison.Ordinal)
                    || line.StartsWith("That character is already in your friends list", StringComparison.Ordinal)
                    || line == "Sorry, but you can't be friends with yourself.",
            };

            return await requests.AskAsync(new GameActionAddFriend(name), request, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Takes a player off the list.
        /// retail: gmFriendsUI::RecvNotice_ChatCommand_RemoveFriend
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<UseResult> RemoveAsync(string name, CancellationToken cancellationToken = default)
        {
            name = TrimName(name);

            if (!TryFind(name, out var friend))
                return UseResult.Declined("That character is not on your friends list");

            var request = new ServerRequest
            {
                IsDone = () => !TryFind(name, out _),
                Fails = line => line.StartsWith("That character is not in your friends list", StringComparison.Ordinal),
            };

            return await requests.AskAsync(new GameActionRemoveFriend(friend.Id), request, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Asks for a player to be put on the list, and doesn't wait: the server's words are shown as they come.
        /// </summary>
        public void Add(string name)
        {
            if (!string.IsNullOrWhiteSpace(name))
                session.SendAction(new GameActionAddFriend(name.Trim()));
        }

        /// <summary>
        /// Asks for a player to be taken off the list, and doesn't wait.
        /// </summary>
        public void Remove(uint friendId)
        {
            if (friendId != 0)
                session.SendAction(new GameActionRemoveFriend(friendId));
        }

        /// <summary>
        /// Empties the list. The server doesn't answer, and the retail client doesn't wait for it.
        /// </summary>
        public void Clear()
        {
            session.SendAction(new GameActionRemoveAllFriends());

            lock (gate)
                all = [];
        }

        /// <summary>
        /// A name as the retail client sends it: the plus signs that mark a server's staff aren't part of it.
        /// retail: JoinArgsAsName
        /// </summary>
        internal static string TrimName(string name)
        {
            return (name ?? string.Empty).Trim().TrimStart('+');
        }

        internal void Process(ArrivedMessage message)
        {
            if (message.TryReadEvent(out GameEventFriendsListUpdate update))
                OnUpdate(update);
            else
                requests.TakeLine(message);
        }

        internal void Reset()
        {
            lock (gate)
                all = [];

            requests.Reset();
        }

        /// <summary>
        /// retail: gmFriendsUI::RecvNotice_UpdateFriendsList
        /// </summary>
        private void OnUpdate(in GameEventFriendsListUpdate update)
        {
            lock (gate)
            {
                var friends = update.UpdateType == FriendsUpdateType.FullList ? new List<FriendData>() : new List<FriendData>(all);

                foreach (var friend in update.Friends)
                {
                    var index = friends.FindIndex(known => known.Id == friend.Id);

                    if (update.UpdateType is FriendsUpdateType.FriendRemoved or RemovedSilently)
                    {
                        if (index >= 0)
                            friends.RemoveAt(index);
                    }
                    else if (index >= 0)
                    {
                        friends[index] = friend;
                    }
                    else
                    {
                        friends.Add(friend);
                    }
                }

                all = friends.ToArray();
            }

            requests.Check();

            foreach (var friend in update.Friends)
            {
                switch (update.UpdateType)
                {
                    case FriendsUpdateType.FriendAdded:
                        Changed?.Invoke(new FriendChange(FriendChangeKind.Added, friend));
                        break;

                    case FriendsUpdateType.FriendRemoved:
                        Changed?.Invoke(new FriendChange(FriendChangeKind.Removed, friend));
                        break;

                    case FriendsUpdateType.FriendStatusChanged:
                        Changed?.Invoke(new FriendChange(friend.IsOnline ? FriendChangeKind.Online : FriendChangeKind.Offline, friend));
                        break;
                }
            }
        }

        private bool TryFind(string name, out FriendData friend)
        {
            foreach (var one in All)
            {
                if (string.Equals(TrimName(one.Name), name, StringComparison.OrdinalIgnoreCase))
                {
                    friend = one;
                    return true;
                }
            }

            friend = default;
            return false;
        }
    }
}
