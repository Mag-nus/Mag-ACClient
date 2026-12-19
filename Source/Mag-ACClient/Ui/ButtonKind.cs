using System;

namespace Mag_ACClient.Ui
{
    /// <summary>
    /// How much a button stands out.
    /// </summary>
    internal enum ButtonKind
    {
        Normal,

        /// <summary>
        /// The one that carries the screen forward.
        /// </summary>
        Primary,

        /// <summary>
        /// One that destroys something.
        /// </summary>
        Danger,
    }
}
