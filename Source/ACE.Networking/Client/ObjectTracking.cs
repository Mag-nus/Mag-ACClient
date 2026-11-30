using System;

namespace ACE.Networking.Client
{
    /// <summary>
    /// How much of the world a session keeps track of.
    /// Tracking everything costs memory for every object near the character.
    /// </summary>
    public enum ObjectTracking
    {
        /// <summary>
        /// Nothing.
        /// </summary>
        None,

        /// <summary>
        /// The session's own character.
        /// </summary>
        OwnCharacter,

        /// <summary>
        /// Every object the server tells the client about.
        /// </summary>
        All,
    }
}
