using System;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// Something a character carries in its main pack, or one of its side packs.
    /// The object itself comes in an <see cref="ObjectCreate"/>.
    /// retail: ContentProfile
    /// </summary>
    public readonly record struct InventoryEntry(uint ObjectId, ContainerType Kind);
}
