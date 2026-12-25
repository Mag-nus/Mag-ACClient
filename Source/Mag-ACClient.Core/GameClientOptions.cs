using System;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What a <see cref="GameClient"/> needs.
    /// </summary>
    public sealed class GameClientOptions
    {
        /// <summary>
        /// The server, the account, and how the session behaves.
        /// </summary>
        public required ClientSessionOptions Session { get; init; }

        /// <summary>
        /// How much of the world the client keeps in <see cref="GameClient.Objects"/>.
        /// A client that only needs to be in the world, as in a load test, can keep less.
        /// </summary>
        public ObjectTracking ObjectTracking { get; init; } = ObjectTracking.All;

        /// <summary>
        /// The dat files that moving the character and casting take, or null for a character that stands where the server puts it and casts nothing.
        /// Clients share one.
        /// </summary>
        public ClientPhysics Physics { get; init; }

        /// <summary>
        /// When true, the caller steps <see cref="GameClient.Motion"/> on its own frame loop instead of starting a background timer.
        /// </summary>
        public bool ManualPhysicsTick { get; init; }
    }
}
