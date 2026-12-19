using System;

namespace Mag_ACClient.Screens
{
    /// <summary>
    /// What the player asked for in the world in a frame.
    /// </summary>
    internal enum WorldAction
    {
        None,

        /// <summary>
        /// Take the character out of the world, back to the list.
        /// </summary>
        LogOut,
    }
}
