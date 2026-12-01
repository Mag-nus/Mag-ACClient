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
        /// How long after its movement state the client reports its character's position, with the character standing on the ground.
        /// Retail reports it when its physics first finds ground under the character: 2 seconds later at the median in captures, and
        /// from 0.3 to 6 seconds in most.
        /// retail: CommandInterpreter::ShouldSendPositionEvent
        /// </summary>
        public TimeSpan PositionReportDelay { get; init; } = TimeSpan.FromSeconds(2);

        /// <summary>
        /// How long entering the world may take before the client gives up.
        /// retail: CPlayerSystem's 110 second watchdog
        /// </summary>
        public TimeSpan EnterWorldTimeout { get; init; } = TimeSpan.FromSeconds(110);
    }
}
