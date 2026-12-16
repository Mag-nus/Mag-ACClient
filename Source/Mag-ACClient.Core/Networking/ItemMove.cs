using System;

using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;

namespace Mag_ACClient.Core.Networking
{
    /// <summary>
    /// The server's word on where an item now is: in a container, on the player's character, or out in the world.
    /// Three game events say it, one for each place, and the retail client handles all three in one function.
    /// retail: ACCWeenieObject::ServerSaysMoveItem
    /// </summary>
    /// <param name="ContainerId">The container the item is now in, or 0.</param>
    /// <param name="Slot">Where in the container's list the item goes.</param>
    /// <param name="Kind">Whether the item is itself a container, which a container lists apart from its other contents.</param>
    /// <param name="Location">Where on the character the item is now worn or wielded, or none.</param>
    internal readonly record struct ItemMove(uint ItemId, uint ContainerId, uint Slot, ContainerType Kind, EquipMask Location)
    {
        /// <summary>
        /// Whether the player's character now wears or wields the item.
        /// </summary>
        public bool IsWielded => Location != EquipMask.None;

        /// <summary>
        /// Reads a message as any of the three events.
        /// False when it is none of them, or can't be read.
        /// </summary>
        public static bool TryRead(InboundMessage message, out ItemMove move)
        {
            switch (message.EventType())
            {
                case GameEventType.InventoryPutObjInContainer when message.TryReadEvent(out GameEventInventoryPutObjInContainer stored):
                    move = new ItemMove(stored.ObjectId, stored.ContainerId, stored.Slot, stored.ContainerType, EquipMask.None);
                    return true;

                case GameEventType.WieldObject when message.TryReadEvent(out GameEventWieldObject wielded):
                    move = new ItemMove(wielded.ObjectId, 0, 0, ContainerType.NonContainer, wielded.Location);
                    return true;

                case GameEventType.InventoryPutObjectIn3D when message.TryReadEvent(out GameEventInventoryPutObjectIn3D dropped):
                    move = new ItemMove(dropped.ObjectId, 0, 0, ContainerType.NonContainer, EquipMask.None);
                    return true;

                default:
                    move = default;
                    return false;
            }
        }
    }
}
