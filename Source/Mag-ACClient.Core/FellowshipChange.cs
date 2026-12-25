using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// A change to who is in the character's fellowship, or to who leads it.
    /// </summary>
    /// <param name="PlayerId">Whom it is about.</param>
    /// <param name="PlayerName">What they are called, or null when the fellowship didn't say.</param>
    public readonly record struct FellowshipChange(FellowshipChangeKind Kind, string FellowshipName, uint PlayerId, string PlayerName);
}
