using System;

namespace Mag_ACClient.Screens
{
    /// <summary>
    /// What the player asked for on the creation screens in a frame.
    /// </summary>
    internal enum CreationAction
    {
        None,

        /// <summary>
        /// Give the character up and go back to the list.
        /// </summary>
        Cancel,

        /// <summary>
        /// Send the character to the server.
        /// </summary>
        Create,
    }
}
