using System;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// Something a character wears or wields.
    /// The object itself comes in an <see cref="ObjectCreate"/>.
    /// retail: InventoryPlacement
    /// </summary>
    /// <param name="Location">Where it is worn or held.</param>
    /// <param name="Priority">Which layer of clothing it is drawn as.</param>
    public readonly record struct EquippedEntry(uint ObjectId, EquipMask Location, CoverageMask Priority);
}
