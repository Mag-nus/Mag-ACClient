using System;

using ACE.Networking.Client.Messages;

namespace ACE.Networking.Client
{
    /// <summary>
    /// What a <see cref="ClientSession"/> needs.
    /// </summary>
    public sealed class ClientSessionOptions
    {
        public required ClientConnectionOptions Connection { get; init; }

        /// <summary>
        /// The dat file iterations to report when the server checks.
        /// By default, the files as they were at the end of retail.
        /// </summary>
        public DatIterations Dats { get; init; } = DatIterations.EndOfRetail;

        /// <summary>
        /// The least time, after the character's description arrives, before the client reports that it has finished entering the world.
        /// Retail reports it when its portal animation ends, 4 to 7 seconds after the world is ready.
        /// Like retail, the client then still waits for everything the character carries to arrive.
        /// retail: CPlayerSystem::UseTime, CPlayerSystem::SendLoginCompleteNotification
        /// </summary>
        public TimeSpan LoginCompleteDelay { get; init; } = TimeSpan.FromSeconds(4);

        /// <summary>
        /// How much of the world the session keeps in <see cref="ClientSession.Objects"/>.
        /// A session that only needs to be in the world, as in a load test, can keep less.
        /// </summary>
        public ObjectTracking ObjectTracking { get; init; } = ObjectTracking.All;

        /// <summary>
        /// How long entering the world may take before the client gives up.
        /// retail: CPlayerSystem's 110 second watchdog
        /// </summary>
        public TimeSpan EnterWorldTimeout { get; init; } = TimeSpan.FromSeconds(110);
    }
}
