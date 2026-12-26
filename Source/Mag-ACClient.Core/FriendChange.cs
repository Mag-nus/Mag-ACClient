using System;

using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// A change to the character's friends list, or a friend who has come or gone.
    /// </summary>
    public readonly record struct FriendChange(FriendChangeKind Kind, FriendData Friend);
}
