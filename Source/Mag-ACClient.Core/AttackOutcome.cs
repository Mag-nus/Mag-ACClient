using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What came of asking to attack.
    /// </summary>
    public enum AttackOutcome
    {
        /// <summary>
        /// The attack was sent, and the server has said it is over.
        /// </summary>
        Done,

        /// <summary>
        /// An earlier attack is still waiting for the server, so this one wasn't sent.
        /// </summary>
        Busy,

        /// <summary>
        /// The retail client wouldn't send it, and the result's message is what it tells the player.
        /// </summary>
        Declined,
    }
}
