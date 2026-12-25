using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Where a character can recall to with one of the retail client's commands.
    /// </summary>
    public enum RecallPlace
    {
        /// <summary>
        /// The lifestone the character is bound to.
        /// </summary>
        Lifestone,

        Marketplace,

        /// <summary>
        /// The character's own house.
        /// </summary>
        House,

        /// <summary>
        /// The mansion or villa of the allegiance's monarch.
        /// </summary>
        Mansion,

        /// <summary>
        /// The allegiance's hometown, which its monarch sets.
        /// </summary>
        Hometown,

        PkArena,

        PkLiteArena,
    }
}
