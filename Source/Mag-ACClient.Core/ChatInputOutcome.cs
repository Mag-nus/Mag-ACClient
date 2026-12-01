using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What came of a line given to <see cref="Chat.Submit"/>.
    /// </summary>
    public enum ChatInputOutcome
    {
        /// <summary>
        /// The line was empty, or a command with nothing to do, and the retail client says nothing about it.
        /// </summary>
        Nothing,

        /// <summary>
        /// Something went to the server.
        /// </summary>
        Sent,

        /// <summary>
        /// The retail client wouldn't send it, and <see cref="ChatInputResult.Message"/> is what it tells the player.
        /// </summary>
        Refused,

        /// <summary>
        /// It is one of the retail client's commands that this client doesn't do yet.
        /// Nothing was sent: the retail client handles the command itself, and never passes it to the server as speech.
        /// </summary>
        NotSupported,
    }
}
