using System;

using ACE.Entity;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// A way the character has to recall itself: one of the retail client's commands, a spell it knows, or a spell in something it carries.
    /// </summary>
    /// <param name="Name">The command's place, the spell's name, or the item's.</param>
    /// <param name="Place">Which command it is, or null for a spell.</param>
    /// <param name="SpellId">The spell, or 0 for a command.</param>
    /// <param name="ItemId">What has the spell in it, or 0 when the character casts it itself.</param>
    /// <param name="IsUsedUp">Whether the item is a gem or the like, and may be gone afterward.</param>
    /// <param name="Position">Where it leads, or null when that isn't known.</param>
    public sealed record Recall(string Name, RecallPlace? Place, uint SpellId, uint ItemId, bool IsUsedUp, WorldPosition? Position);
}
