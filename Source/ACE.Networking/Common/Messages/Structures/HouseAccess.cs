using System;
using System.Collections.Generic;

using ACE.Entity.Enum;

namespace ACE.Networking.Common.Messages.Structures
{
    /// <summary>
    /// Who has access to a house, as its owner sees it.<para />
    /// retail: HAR::Pack, HAR::UnPack
    /// </summary>
    /// <param name="MonarchId">The monarch whose allegiance has access, or zero.</param>
    /// <param name="Guests">In the order that they are sent in.</param>
    /// <param name="Roommates">The other characters of the owner's account.</param>
    public readonly record struct HouseAccess(HARBitfield Flags, uint MonarchId, IReadOnlyList<HouseAccessGuest> Guests, IReadOnlyList<uint> Roommates)
        : IMessageStructure<HouseAccess>
    {
        /// <summary>
        /// The one layout that retail servers sent at the end, and the one that is written. The client also reads the two older ones.
        /// </summary>
        public const uint Version = 0x10000002;

        // The size of the table of guests that the last retail client makes (11.6096), where the client of 2013 made 64.
        // Retail servers sent 128 with guests and 32 without. A reader doesn't use it.
        // retail: HAR::HAR
        private const ushort GuestBuckets = 128;

        public static int MinSize => 8;

        public void Write(ref MessageWriter writer)
        {
            writer.WriteUInt32(Version);
            writer.WriteUInt32((uint)Flags);
            writer.WriteUInt32(MonarchId);
            writer.WriteTable(Guests, GuestBuckets);
            writer.WriteUInt32List(Roommates);
        }

        public static HouseAccess Read(ref MessageReader reader)
        {
            var version = reader.ReadUInt32();

            // The oldest has no version: a number that says whether the house is open to all, then the guests.
            if ((version & 0xFFFF0000) == 0)
                return new HouseAccess(version != 0 ? HARBitfield.OpenHouse : 0, 0, reader.ReadTable<HouseAccessGuest>(), Array.Empty<uint>());

            var flags = (HARBitfield)reader.ReadUInt32();
            var monarchId = reader.ReadUInt32();
            var guests = reader.ReadTable<HouseAccessGuest>();
            var roommates = version >= Version ? reader.ReadUInt32List() : Array.Empty<uint>();

            return new HouseAccess(flags, monarchId, guests, roommates);
        }
    }
}
