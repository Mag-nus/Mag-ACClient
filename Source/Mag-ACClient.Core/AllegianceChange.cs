using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// A member of the character's allegiance who has come or gone.
    /// </summary>
    /// <param name="Name">What they are called, or null for a member the server hasn't told of.</param>
    public readonly record struct AllegianceChange(AllegianceChangeKind Kind, uint MemberId, string Name);
}
