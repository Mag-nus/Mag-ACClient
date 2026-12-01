using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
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
    public readonly record struct ItemMove(uint ItemId, uint ContainerId, uint Slot, ContainerType Kind, EquipMask Location)
    {
        /// <summary>
        /// Whether the player's character now wears or wields the item.
        /// </summary>
        public bool IsWielded => Location != EquipMask.None;

        /// <summary>
        /// Whether a game event of this type is one of the three.
        /// </summary>
        public static bool IsItemMove(GameEventType type)
        {
            return type == GameEventType.InventoryPutObjInContainer || type == GameEventType.WieldObject || type == GameEventType.InventoryPutObjectIn3D;
        }

        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, and the move.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out ItemMove move)
        {
            return TryParse(message, out move, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out ItemMove move, out int length)
        {
            var reader = new MessageReader(message);
            if (reader.ReadUInt32() != (uint)GameMessageOpcode.GameEvent)
                reader.Fail();

            // The character the event is for, and the stamp the session has already put the events in order by.
            reader.Skip(8);

            var type = (GameEventType)reader.ReadUInt32();
            var itemId = reader.ReadUInt32();

            switch (type)
            {
                case GameEventType.InventoryPutObjInContainer:
                    var containerId = reader.ReadUInt32();
                    var slot = reader.ReadUInt32();
                    move = new ItemMove(itemId, containerId, slot, (ContainerType)reader.ReadUInt32(), EquipMask.None);
                    break;

                case GameEventType.WieldObject:
                    move = new ItemMove(itemId, 0, 0, ContainerType.NonContainer, (EquipMask)reader.ReadUInt32());
                    break;

                case GameEventType.InventoryPutObjectIn3D:
                    move = new ItemMove(itemId, 0, 0, ContainerType.NonContainer, EquipMask.None);
                    break;

                default:
                    move = default;
                    reader.Fail();
                    break;
            }

            length = reader.Position;
            return !reader.Failed;
        }
    }
}
