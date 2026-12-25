using System;
using System.Collections.Generic;

using ACE.Entity;

namespace Mag_ACClient.Core.Routes
{
    /// <summary>
    /// What a way is looked for with.
    /// </summary>
    internal sealed class RouteRequest
    {
        public WorldPosition From { get; init; }

        public RouteGoal Goal { get; init; }

        /// <summary>
        /// How near to the goal is near enough, in meters.
        /// </summary>
        public float Within { get; init; }

        /// <summary>
        /// The character's level, or null for a way that a character of some level could take.
        /// </summary>
        public int? Level { get; init; }

        /// <summary>
        /// How fast the character runs, in meters a second.
        /// </summary>
        public float Speed { get; init; }

        /// <summary>
        /// Whether portals may be used that ask for a quest.
        /// </summary>
        public bool UsesQuestPortals { get; init; }

        /// <summary>
        /// The recalls that may be used, and where they lead.
        /// </summary>
        public IReadOnlyList<(RecallPlace Place, WorldPosition Position)> Recalls { get; init; } = Array.Empty<(RecallPlace Place, WorldPosition Position)>();

        /// <summary>
        /// The portals that turned out not to be of use.
        /// </summary>
        public IReadOnlySet<MappedPortal> Closed { get; init; } = new HashSet<MappedPortal>();
    }
}
