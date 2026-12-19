using System;

namespace Mag_ACClient.Screens
{
    /// <summary>
    /// What the player asked for on the character list in a frame.
    /// </summary>
    internal enum CharacterListAction
    {
        None,
        Create,

        /// <summary>
        /// Delete the selected character, which the player has confirmed.
        /// </summary>
        Delete,
        Quit,
    }
}
