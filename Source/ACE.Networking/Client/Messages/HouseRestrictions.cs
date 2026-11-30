using System;
using System.Collections.Generic;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// Who may enter a house.
    /// retail: RestrictionDB
    /// </summary>
    public sealed class HouseRestrictions
    {
        /// <summary>
        /// The version retail servers and ACE send.
        /// The retail client also reads an older layout, which this doesn't.
        /// </summary>
        private const uint CurrentVersion = 0x10000002;

        private HouseRestrictions()
        {
        }

        /// <summary>
        /// Bit 0 is set for a house that is open to everyone.
        /// </summary>
        public uint Flags { get; private set; }

        /// <summary>
        /// The monarch whose allegiance may enter, or 0.
        /// </summary>
        public uint MonarchId { get; private set; }

        /// <summary>
        /// The guests by character ID, each with 1 if the guest may use the house's storage and 0 if not.
        /// </summary>
        public IReadOnlyDictionary<uint, uint> Guests { get; private set; }

        /// <summary>
        /// retail: RestrictionDB::UnPack
        /// </summary>
        internal static HouseRestrictions Read(ref MessageReader reader)
        {
            if (reader.ReadUInt32() < CurrentVersion)
                reader.Fail();

            var flags = reader.ReadUInt32();
            var monarchId = reader.ReadUInt32();

            var count = reader.ReadTableCount(8);
            var guests = new Dictionary<uint, uint>(count);
            for (var i = 0; i < count; i++)
            {
                var characterId = reader.ReadUInt32();
                guests[characterId] = reader.ReadUInt32();
            }

            return new HouseRestrictions { Flags = flags, MonarchId = monarchId, Guests = guests };
        }
    }
}
