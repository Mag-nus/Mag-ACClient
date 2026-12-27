using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What the server has said a spell did to its target.
    /// </summary>
    public enum CastOutcome
    {
        /// <summary>
        /// Nothing, as for a portal or a recall. A bolt may still be on its way, and the server says nothing of one that hits a wall.
        /// </summary>
        Unknown,

        Landed,
        Resisted,

        /// <summary>
        /// The target already has a stronger spell of the kind, and this one does nothing.
        /// </summary>
        Surpassed,
    }
}
