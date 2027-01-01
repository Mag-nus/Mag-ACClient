using System;

using ACE.Networking.Client;

namespace Mag_ACClient.Core.Networking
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
        /// The id of the client's language, which it tells the server when that checks the dats. 1 is English.
        /// retail: DBCache::GetLocalLanguage
        /// </summary>
        public uint Language { get; init; } = 1;

        /// <summary>
        /// The host handles the server's DDD messages and writes the patch into the dats.
        /// </summary>
        public bool PatchesDats { get; init; }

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
        /// How long after the server starts to teleport the character the client reports that it has arrived, as it does on entering the world.
        /// Retail reports it when its portal animation ends, which is 6.7 seconds after the server's message in nearly every teleport in captures.
        /// retail: gmSmartBoxUI::UseTime
        /// </summary>
        public TimeSpan TeleportCompleteDelay { get; init; } = TimeSpan.FromSeconds(6.7);

        /// <summary>
        /// How long the server may take to log the character off before the client gives up waiting.
        /// Retail servers took 5.2 seconds, and a server may hold a character longer after a fight.
        /// </summary>
        public TimeSpan LeaveWorldTimeout { get; init; } = TimeSpan.FromSeconds(60);

        /// <summary>
        /// How long the server may take to create or delete a character before the client gives up waiting.
        /// </summary>
        public TimeSpan CharacterRequestTimeout { get; init; } = TimeSpan.FromSeconds(30);

        /// <summary>
        /// When true, <see cref="ClientSession"/> waits for <see cref="ClientSession.NotifyPortalAnimationComplete"/>
        /// (driven by the graphical <c>TeleportAnim</c> state machine) instead of fixed <see cref="LoginCompleteDelay"/>
        /// / <see cref="TeleportCompleteDelay"/> timers before sending <c>GameActionLoginComplete</c>.
        /// </summary>
        public bool ManualLoginCompleteNotification { get; init; }

        /// <summary>
        /// How long entering the world may take before the client gives up.
        /// retail: CPlayerSystem's 110 second watchdog
        /// </summary>
        public TimeSpan EnterWorldTimeout { get; init; } = TimeSpan.FromSeconds(110);
    }
}
