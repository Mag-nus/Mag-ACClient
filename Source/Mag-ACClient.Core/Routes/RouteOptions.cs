using System;

namespace Mag_ACClient.Core.Routes
{
    /// <summary>
    /// How a journey is to be made.
    /// </summary>
    public sealed class RouteOptions
    {
        /// <summary>
        /// How near to the place is near enough, in meters.
        /// </summary>
        public float Within { get; init; } = 5f;

        /// <summary>
        /// Whether the character may recall itself.
        /// </summary>
        public bool UsesRecalls { get; init; } = true;

        /// <summary>
        /// Whether portals may be tried that ask for a quest. The client doesn't know which quests the character has done.
        /// </summary>
        public bool UsesQuestPortals { get; init; }
    }
}
