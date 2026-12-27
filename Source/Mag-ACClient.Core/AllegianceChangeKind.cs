using System;

namespace Mag_ACClient.Core
{
    public enum AllegianceChangeKind
    {
        /// <summary>
        /// A member has entered the world. The server says so for any member, if the character has its option DisplayAllegianceLogonNotifications on.
        /// </summary>
        Online,
        Offline,

        /// <summary>
        /// Somebody is among those the server tells of who wasn't before: the monarch, the patron or a vassal.
        /// </summary>
        Joined,
        Left,
    }
}
