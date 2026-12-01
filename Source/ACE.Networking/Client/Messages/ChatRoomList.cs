using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.GameEvent;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The IDs of the chat rooms the character can talk in, which <see cref="TurbineChat"/> messages name their room by.
    /// A room the character has no part in is 0.
    /// </summary>
    public readonly record struct ChatRoomList(uint Allegiance, uint General, uint Trade, uint LookingForGroup, uint Roleplay, uint Olthoi,
        uint Society, uint CelestialHand, uint EldrytchWeb, uint RadiantBlood)
    {
        /// <summary>
        /// Reads a whole message: the game event's opcode, the character's ID, the event's stamp and type, and the ten rooms.
        /// retail: CM_Communication::DispatchUI_Recv_ChatRoomTracker, ChatRoomTracker::UnPack
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> message, out ChatRoomList rooms)
        {
            return TryParse(message, out rooms, out _);
        }

        /// <param name="length">How much of the message was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> message, out ChatRoomList rooms, out int length)
        {
            var reader = GameEventReader.Open(message, GameEventType.SetTurbineChatChannels);

            rooms = new ChatRoomList(reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(),
                reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32());

            length = reader.Position;
            return !reader.Failed;
        }

        /// <summary>
        /// The ID of the room of one kind, or 0.
        /// </summary>
        public uint GetRoom(ChatType type)
        {
            switch (type)
            {
                case ChatType.Allegiance: return Allegiance;
                case ChatType.General: return General;
                case ChatType.Trade: return Trade;
                case ChatType.LFG: return LookingForGroup;
                case ChatType.Roleplay: return Roleplay;
                case ChatType.Olthoi: return Olthoi;
                case ChatType.Society: return Society;
                case ChatType.SocietyCelHan: return CelestialHand;
                case ChatType.SocietyEldWeb: return EldrytchWeb;
                case ChatType.SocietyRadBlo: return RadiantBlood;
                default: return 0;
            }
        }
    }
}
