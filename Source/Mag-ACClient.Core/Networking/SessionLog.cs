using System;

using Microsoft.Extensions.Logging;

using ACE.Networking.Client;

namespace Mag_ACClient.Core.Networking
{
    /// <summary>
    /// The session's log messages, generated at compile time.
    /// </summary>
    internal static partial class SessionLog
    {
        [LoggerMessage(EventId = 101, Level = LogLevel.Information, Message = "Entering the world as {CharacterName} ({CharacterId:X8})")]
        public static partial void EnteringWorld(ILogger logger, string characterName, uint characterId);

        [LoggerMessage(EventId = 102, Level = LogLevel.Information, Message = "In the world as {CharacterName} ({CharacterId:X8})")]
        public static partial void InWorld(ILogger logger, string characterName, uint characterId);

        [LoggerMessage(EventId = 103, Level = LogLevel.Warning, Message = "Refused by the server, {Reason}")]
        public static partial void Rejected(ILogger logger, string reason);

        [LoggerMessage(EventId = 104, Level = LogLevel.Warning, Message = "The server wants to patch the dat files, which this client can't do")]
        public static partial void PatchOffered(ILogger logger);

        [LoggerMessage(EventId = 118, Level = LogLevel.Information, Message = "The server offers a dat file patch")]
        public static partial void DatPatchStarting(ILogger logger);

        [LoggerMessage(EventId = 105, Level = LogLevel.Debug, Message = "Answered the dat check")]
        public static partial void DatCheckAnswered(ILogger logger);

        [LoggerMessage(EventId = 106, Level = LogLevel.Warning, Message = "A list of what the character carries couldn't be read, so login complete won't wait for what is on it")]
        public static partial void CarriedListNotRead(ILogger logger);

        [LoggerMessage(EventId = 107, Level = LogLevel.Debug, Message = "Holding login complete for {Count} objects that haven't arrived")]
        public static partial void WaitingForCarriedObjects(ILogger logger, int count);

        [LoggerMessage(EventId = 108, Level = LogLevel.Debug, Message = "The server is teleporting the character")]
        public static partial void TeleportStarted(ILogger logger);

        [LoggerMessage(EventId = 109, Level = LogLevel.Debug, Message = "The character has arrived, {Seconds:F1} s after the teleport began")]
        public static partial void TeleportCompleted(ILogger logger, double seconds);

        [LoggerMessage(EventId = 110, Level = LogLevel.Information, Message = "Leaving the world")]
        public static partial void LeavingWorld(ILogger logger);

        [LoggerMessage(EventId = 111, Level = LogLevel.Information, Message = "The server took the character out of the world")]
        public static partial void TakenOutOfWorld(ILogger logger);

        [LoggerMessage(EventId = 112, Level = LogLevel.Information, Message = "Created character {CharacterId:X8}")]
        public static partial void CharacterCreated(ILogger logger, uint characterId);

        // The connection itself logs that it closed and the reason, whatever the reason was.
        [LoggerMessage(EventId = 114, Level = LogLevel.Warning, Message = "Connection lost, {Reason}")]
        public static partial void ConnectionLost(ILogger logger, DisconnectReason reason);

        [LoggerMessage(EventId = 115, Level = LogLevel.Warning, Message = "Connection lost, {Reason}, server error {StringId:X8} in table {TableId}")]
        public static partial void ConnectionLostToAnError(ILogger logger, DisconnectReason reason, uint stringId, uint tableId);

        [LoggerMessage(EventId = 116, Level = LogLevel.Error, Message = "The character's physics failed, and goes on. Later failures in this stay in the world are logged as debug")]
        public static partial void PhysicsFailed(ILogger logger, Exception exception);

        [LoggerMessage(EventId = 117, Level = LogLevel.Debug, Message = "The character's physics failed again")]
        public static partial void PhysicsFailedAgain(ILogger logger, Exception exception);

        [LoggerMessage(EventId = 113, Level = LogLevel.Information, Message = "Deleted character {CharacterId:X8}")]
        public static partial void CharacterDeleted(ILogger logger, uint characterId);
    }
}
