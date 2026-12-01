using System;

using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What came of asking to attack.
    /// </summary>
    /// <param name="Error">The server's last word on the attack. A server may end even a good fight with an error, as ACE does.</param>
    /// <param name="Swings">How many blows the server said the character began.</param>
    /// <param name="Message">What the retail client tells the player when it won't attack, and otherwise null.</param>
    public readonly record struct AttackResult(AttackOutcome Outcome, WeenieError Error, int Swings, string Message);
}
