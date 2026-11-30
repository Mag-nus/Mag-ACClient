using System;

using ACE.Networking.Client;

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
    }
}
