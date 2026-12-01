using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What came of a line given to <see cref="Chat.Submit"/>.
    /// </summary>
    /// <param name="Message">What the retail client shows the player when it won't send the line, and otherwise null.</param>
    public readonly record struct ChatInputResult(ChatInputOutcome Outcome, string Message)
    {
        internal static ChatInputResult Nothing => new ChatInputResult(ChatInputOutcome.Nothing, null);

        internal static ChatInputResult Sent => new ChatInputResult(ChatInputOutcome.Sent, null);

        internal static ChatInputResult Refused(string message)
        {
            return new ChatInputResult(ChatInputOutcome.Refused, message);
        }

        /// <summary>
        /// What the retail client shows when a command's own function says the command was wrong.
        /// retail: ClientCommunicationSystem::DoCommand, with error 0x26
        /// </summary>
        internal static ChatInputResult NotValid => Refused("That is not a valid command.");
    }
}
