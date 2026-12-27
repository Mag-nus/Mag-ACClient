using System;
using System.Collections.Generic;
using System.Linq;

namespace Mag_ACClient.Core.Routes
{
    /// <summary>
    /// The way to a place: walks, portals and recalls.
    /// </summary>
    public sealed class Route
    {
        internal Route(IReadOnlyList<RouteStep> steps)
        {
            Steps = steps;
        }

        /// <summary>
        /// Empty when the character is there already.
        /// </summary>
        public IReadOnlyList<RouteStep> Steps { get; }

        /// <summary>
        /// How long it is likely to take, with nothing in the way.
        /// </summary>
        public double Seconds => Steps.Sum(step => step.Seconds);
    }
}
