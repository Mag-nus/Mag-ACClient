using System;

using Microsoft.Extensions.Logging;

using Mag_ACClient.Core;
using Mag_ACClient.Core.Movement;

namespace Mag_ACClient
{
    /// <summary>
    /// What the graphical client runs with, worked out from its command line.
    /// </summary>
    internal sealed class ClientAppOptions
    {
        public required string Host { get; init; }

        public required int Port { get; init; }

        public required string Account { get; init; }

        /// <summary>
        /// Makes the options for a connection. It is called again for each new try.
        /// </summary>
        public required Func<GameClientOptions> CreateClientOptions { get; init; }

        /// <summary>
        /// The dat files, which character creation reads its choices from, or null when the client runs without them.
        /// </summary>
        public ClientPhysics Physics { get; init; }

        public ILogger Logger { get; init; }

        /// <summary>
        /// What a new character's looks are drawn with, for a test to fix.
        /// </summary>
        public Random Random { get; init; }
    }
}
