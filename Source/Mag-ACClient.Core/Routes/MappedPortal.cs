using System;

using ACE.Entity;
using ACE.Entity.Enum;

namespace Mag_ACClient.Core.Routes
{
    /// <summary>
    /// A portal that stands somewhere in the world, as <see cref="PortalList"/> has it.
    /// </summary>
    internal sealed class MappedPortal
    {
        public string Name { get; init; }

        public WorldPosition Position { get; init; }

        public WorldPosition Destination { get; init; }

        /// <summary>
        /// The lowest level it takes, or 0 for any. Likewise the highest.
        /// </summary>
        public int MinLevel { get; init; }

        public int MaxLevel { get; init; }

        public PortalBitmask Restrictions { get; init; }

        /// <summary>
        /// The quest that a character must have done to be let through, or empty.
        /// </summary>
        public string Quest { get; init; }

        /// <summary>
        /// Whether it lets a character of a level, or of any, through that isn't a player killer, as far as the list says.
        /// </summary>
        public bool Takes(int? level)
        {
            const PortalBitmask others = PortalBitmask.OnlyOlthoiPCs | PortalBitmask.NoNPK;

            return Restrictions != PortalBitmask.Undef && (Restrictions & others) == 0
                && (level == null || level >= MinLevel && (MaxLevel == 0 || level <= MaxLevel));
        }
    }
}
