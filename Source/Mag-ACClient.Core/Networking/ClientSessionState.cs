using System;

namespace Mag_ACClient.Core.Networking
{
    /// <summary>
    /// Where a session is between connecting and standing in the world.
    /// </summary>
    public enum ClientSessionState
    {
        NotStarted,

        /// <summary>
        /// Connecting, and waiting for the character list.
        /// </summary>
        LoggingIn,

        /// <summary>
        /// Logged in, with the character list in hand.
        /// </summary>
        CharacterSelect,

        /// <summary>
        /// A character has been chosen, and the world is loading.
        /// </summary>
        EnteringWorld,

        InWorld,

        /// <summary>
        /// The character has asked to leave the world, and the server hasn't yet said it has.
        /// </summary>
        LeavingWorld,

        /// <summary>
        /// The connection is over.
        /// </summary>
        Closed,
    }
}
