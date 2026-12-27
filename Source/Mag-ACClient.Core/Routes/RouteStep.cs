using System;
using System.Collections.Generic;

using ACE.Entity;

namespace Mag_ACClient.Core.Routes
{
    /// <summary>
    /// One leg of a <see cref="Route"/>.
    /// </summary>
    public sealed class RouteStep
    {
        public RouteStepKind Kind { get; init; }

        /// <summary>
        /// The name of the portal or the recall, or of the portal that is walked to. Null for a walk to the end.
        /// </summary>
        public string Name { get; init; }

        /// <summary>
        /// Where the character is after it.
        /// </summary>
        public WorldPosition Position { get; init; }

        /// <summary>
        /// How far there is to walk.
        /// </summary>
        public float Meters { get; init; }

        /// <summary>
        /// How long it is likely to take.
        /// </summary>
        public double Seconds { get; init; }

        /// <summary>
        /// Which recall it is, or null when it isn't one.
        /// </summary>
        public Recall Recall { get; init; }

        /// <summary>
        /// The places to walk by one after the other, <see cref="Position"/> the last of them. The others don't say how high they are.
        /// </summary>
        internal IReadOnlyList<WorldPosition> Way { get; init; }

        internal MappedPortal Portal { get; init; }
    }
}
