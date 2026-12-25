using System;
using System.Collections.Generic;

using ACE.Entity;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// A death of the character's.
    /// </summary>
    /// <param name="Text">What the server said of it.</param>
    /// <param name="Place">Where the character was, or null when the client didn't know.</param>
    /// <param name="Outfit">What it wore and wielded. After a death on the way to an earlier corpse, also what it wore before that one.</param>
    /// <param name="Timestamp">When it was, by the client's clock.</param>
    public sealed record Death(string Text, WorldPosition? Place, IReadOnlyList<OutfitItem> Outfit, long Timestamp);
}
