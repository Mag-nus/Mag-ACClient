using System;

using Microsoft.Extensions.Logging;

namespace ACE.Networking.Client
{
    /// <summary>
    /// The session's log messages, generated at compile time.
    /// </summary>
    internal static partial class SessionLog
    {
        [LoggerMessage(EventId = 100, Level = LogLevel.Information, Message = "{Account}: logged in, {Count} characters")]
        public static partial void LoggedIn(ILogger logger, string account, int count);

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

        [LoggerMessage(EventId = 106, Level = LogLevel.Warning, Message = "{Account}: a list of what the character carries couldn't be read, so login complete won't wait for what is on it")]
        public static partial void CarriedListNotRead(ILogger logger, string account);

        [LoggerMessage(EventId = 107, Level = LogLevel.Debug, Message = "{Account}: holding login complete for {Count} objects that haven't arrived")]
        public static partial void WaitingForCarriedObjects(ILogger logger, string account, int count);

        [LoggerMessage(EventId = 108, Level = LogLevel.Debug, Message = "{Account}: the server is teleporting the character")]
        public static partial void TeleportStarted(ILogger logger, string account);

        [LoggerMessage(EventId = 109, Level = LogLevel.Debug, Message = "{Account}: the character has arrived, {Seconds:F1} s after the teleport began")]
        public static partial void TeleportCompleted(ILogger logger, string account, double seconds);

        [LoggerMessage(EventId = 110, Level = LogLevel.Information, Message = "{Account}: leaving the world")]
        public static partial void LeavingWorld(ILogger logger, string account);

        [LoggerMessage(EventId = 111, Level = LogLevel.Information, Message = "{Account}: back at character selection, {Count} characters")]
        public static partial void LeftWorld(ILogger logger, string account, int count);

        [LoggerMessage(EventId = 112, Level = LogLevel.Information, Message = "{Account}: created character {CharacterId:X8}")]
        public static partial void CharacterCreated(ILogger logger, string account, uint characterId);

        [LoggerMessage(EventId = 113, Level = LogLevel.Information, Message = "{Account}: deleted character {CharacterId:X8}")]
        public static partial void CharacterDeleted(ILogger logger, string account, uint characterId);
    }
}
