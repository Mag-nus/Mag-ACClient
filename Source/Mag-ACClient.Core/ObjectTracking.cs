using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// How much of the world a <see cref="GameClient"/> keeps track of.
    /// Tracking everything costs memory for every object near the character.
    /// </summary>
    public enum ObjectTracking
    {
        /// <summary>
        /// Nothing.
        /// </summary>
        None,

        /// <summary>
        /// The client's own character.
        /// </summary>
        OwnCharacter,

        /// <summary>
        /// Every object the server tells the client about.
        /// </summary>
        All,
    }
}
