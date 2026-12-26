using System;

using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What came of asking to attack.
    /// </summary>
    /// <param name="Error">
    /// The server's last word on the attack. A server may end even a good fight with an error, as ACE does.
    /// Where the server gave a better reason just before, such as being out of ammunition, it is that one.
    /// </param>
    /// <param name="Blows">How many blows the server reported on: those that landed and those the creature evaded.</param>
    /// <param name="Hits">How many of them landed.</param>
    /// <param name="Misses">How many missiles hit something else on the way, which aren't among the blows.</param>
    /// <param name="Message">What the retail client tells the player when it won't attack, and otherwise null.</param>
    public readonly record struct AttackResult(AttackOutcome Outcome, WeenieError Error, int Blows, int Hits, int Misses, string Message)
    {
        /// <summary>
        /// Whether the character's side called the attack off, and not the server.
        /// </summary>
        public bool IsCancelled { get; init; }

        /// <summary>
        /// An attack that isn't sent.
        /// </summary>
        internal static AttackResult Declined(string message)
        {
            return new AttackResult(AttackOutcome.Declined, WeenieError.None, 0, 0, 0, message);
        }
    }
}
