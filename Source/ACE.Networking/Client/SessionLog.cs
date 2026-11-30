using System;

using Microsoft.Extensions.Logging;

namespace ACE.Networking.Client
{
    /// <summary>
    /// The session's log messages, generated at compile time.
    /// </summary>
    internal static partial class SessionLog
    {
        [LoggerMessage(EventId = 100, Level = LogLevel.Information, Message = "{Account}: logged in to {Server}, {Count} characters")]
        public static partial void LoggedIn(ILogger logger, string account, string server, int count);

        [LoggerMessage(EventId = 101, Level = LogLevel.Information, Message = "{Account}: entering the world as {CharacterId:X8}")]
        public static partial void EnteringWorld(ILogger logger, string account, uint characterId);

        [LoggerMessage(EventId = 102, Level = LogLevel.Information, Message = "{Account}: in the world as {CharacterId:X8}")]
        public static partial void InWorld(ILogger logger, string account, uint characterId);

        [LoggerMessage(EventId = 103, Level = LogLevel.Warning, Message = "{Account}: refused by the server, {Reason}")]
        public static partial void Rejected(ILogger logger, string account, string reason);

        [LoggerMessage(EventId = 104, Level = LogLevel.Warning, Message = "{Account}: the server wants to patch the dat files, which this client can't do")]
        public static partial void PatchOffered(ILogger logger, string account);

        [LoggerMessage(EventId = 105, Level = LogLevel.Debug, Message = "{Account}: answered the dat check")]
        public static partial void DatCheckAnswered(ILogger logger, string account);
    }
}
