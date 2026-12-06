using System;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The arguments of the game actions a client moves and uses items with.
    /// Send each with <see cref="ClientSession.SendGameAction"/>, under the action named.
    /// </summary>
    public static class InventoryMessages
    {
        /// <summary>
        /// For <c>PutItemInContainer</c>: into a pack, at a slot.
        /// It is also how an item is picked up, and how one that is worn or wielded is taken off.
        /// retail: CM_Inventory::Event_PutItemInContainer
        /// </summary>
        public static byte[] PutItemInContainer(uint itemId, uint containerId, uint slot)
        {
            var arguments = new byte[12];
            var writer = new MessageWriter(arguments);
            writer.WriteUInt32(itemId);
            writer.WriteUInt32(containerId);
            writer.WriteUInt32(slot);

            return arguments;
        }

        /// <summary>
        /// For <c>GetAndWieldItem</c>: onto the character, at a place on its body.
        /// retail: CM_Inventory::Event_GetAndWieldItem
        /// </summary>
        public static byte[] GetAndWieldItem(uint itemId, EquipMask location)
        {
            var arguments = new byte[8];
            var writer = new MessageWriter(arguments);
            writer.WriteUInt32(itemId);
            writer.WriteUInt32((uint)location);

            return arguments;
        }

        /// <summary>
        /// For <c>DropItem</c>: onto the ground.
        /// retail: CM_Inventory::Event_DropItem
        /// </summary>
        public static byte[] DropItem(uint itemId)
        {
            return BitConverter.GetBytes(itemId);
        }

        /// <summary>
        /// For <c>Use</c>: an item, or something in the world such as a door.
        /// retail: CM_Inventory::Event_UseEvent
        /// </summary>
        public static byte[] Use(uint objectId)
        {
            return BitConverter.GetBytes(objectId);
        }

        /// <summary>
        /// For <c>UseWithTarget</c>: one thing on another, such as a healing kit on the character.
        /// retail: CM_Inventory::Event_UseWithTargetEvent
        /// </summary>
        public static byte[] UseWithTarget(uint objectId, uint targetId)
        {
            var arguments = new byte[8];
            var writer = new MessageWriter(arguments);
            writer.WriteUInt32(objectId);
            writer.WriteUInt32(targetId);

            return arguments;
        }
    }
}
