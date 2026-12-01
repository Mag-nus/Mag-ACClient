using System;

namespace Mag_ACClient.Cli
{
    /// <summary>
    /// Where a session is in its life.
    /// </summary>
    internal enum SessionStatus
    {
        NotStarted,

        LoggingIn,

        InWorld,

        /// <summary>
        /// It lost its connection, or couldn't get in, and is waiting to log in again.
        /// </summary>
        WaitingToLogIn,

        /// <summary>
        /// It ended because it was asked to.
        /// </summary>
        LoggedOut,

        /// <summary>
        /// It ended because the server refused it, or because it has no such character.
        /// </summary>
        Failed,
    }
}
