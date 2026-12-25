using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What came of casting a spell.
    /// </summary>
    /// <param name="Answer">Whether the character got the spell off, and if not why.</param>
    /// <param name="Outcome">What the server had said the spell did by the time the character was done with it.</param>
    public readonly record struct CastResult(UseResult Answer, CastOutcome Outcome)
    {
        public bool Succeeded => Answer.Succeeded;
    }
}
