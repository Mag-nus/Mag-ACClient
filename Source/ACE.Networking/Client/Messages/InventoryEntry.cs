using System;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// Something a character carries in its main pack, or one of its side packs.
    /// The object itself comes in an <see cref="ObjectCreate"/>.
    /// retail: ContentProfile
    /// </summary>
    public readonly record struct InventoryEntry(uint ObjectId, ContainerType Kind)
    {
        /// <summary>
        /// retail: PackableList&lt;ContentProfile&gt;::UnPack
        /// </summary>
        internal static InventoryEntry[] ReadList(ref MessageReader reader)
        {
            var entries = new InventoryEntry[reader.ReadCount(8)];
            for (var i = 0; i < entries.Length; i++)
            {
                var objectId = reader.ReadUInt32();
                entries[i] = new InventoryEntry(objectId, (ContainerType)reader.ReadUInt32());
            }

            return entries;
        }
    }
}
