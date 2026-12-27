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
        /// Whether the character may recall itself, by command, by spell, or with a wand or the like.
        /// </summary>
        public bool UsesRecalls { get; init; } = true;

        /// <summary>
        /// Whether it may also do so with what is used up by it, such as a gem.
        /// </summary>
        public bool UsesItemsUp { get; init; }

        /// <summary>
        /// Whether portals may be tried that ask for a quest. The client doesn't know which quests the character has done.
        /// </summary>
        public bool UsesQuestPortals { get; init; }
    }
}
