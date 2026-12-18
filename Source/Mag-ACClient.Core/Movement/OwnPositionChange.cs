using System;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// What a position update from the server did to the client's own character.
    /// </summary>
    internal enum OwnPositionChange
    {
        /// <summary>
        /// Nothing: the client says where its own character is, and the server's ordinary updates don't move it.
        /// </summary>
        None,

        /// <summary>
        /// The server forced the character to a place, without a teleport.
        /// </summary>
        Forced,

        /// <summary>
        /// The server teleported the character.
        /// </summary>
        Teleported,
    }
}
