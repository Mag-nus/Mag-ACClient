using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What a <see cref="FellowshipChange"/> says has happened in the character's fellowship.
    /// </summary>
    public enum FellowshipChangeKind
    {
        /// <summary>The character is in a fellowship now. The player is its leader: the character itself, if it began the fellowship.</summary>
        Joined,

        /// <summary>The player is a member now.</summary>
        MemberJoined,

        /// <summary>The player has left. When it is the character itself, it is in no fellowship any more.</summary>
        MemberLeft,

        /// <summary>The leader has put the player out. When it is the character itself, it is in no fellowship any more.</summary>
        MemberDismissed,

        /// <summary>The player, who led it, has ended the fellowship.</summary>
        Disbanded,

        /// <summary>The player is the leader now.</summary>
        LeaderChanged,
    }
}
