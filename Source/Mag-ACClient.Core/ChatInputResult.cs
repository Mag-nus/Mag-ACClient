using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What came of a line given to <see cref="Chat.Submit"/>.
    /// </summary>
    /// <param name="Message">What the retail client tells the player: why it won't send the line, or what it just set. Otherwise null.</param>
    public readonly record struct ChatInputResult(ChatInputOutcome Outcome, string Message)
    {
        /// <summary>Whether the retail client puts the refusal in the chat window rather than at the top of the screen.</summary>
        public bool InChat { get; init; }

        /// <summary>Whether the retail client also says that the command wasn't valid.</summary>
        public bool AlsoNotValid { get; init; }

        internal static ChatInputResult Nothing => new ChatInputResult(ChatInputOutcome.Nothing, null);

        internal static ChatInputResult Sent => new ChatInputResult(ChatInputOutcome.Sent, null);

        internal static ChatInputResult Refused(string message)
        {
            return new ChatInputResult(ChatInputOutcome.Refused, message);
        }

        internal static ChatInputResult RefusedInChat(string message)
        {
            return Refused(message) with { InChat = true };
        }

        /// <summary>
        /// What the retail client shows when a command's own function says the command was wrong.
        /// retail: ClientCommunicationSystem::DoCommand, with error 0x26
        /// </summary>
        internal static ChatInputResult NotValid => Refused("That is not a valid command.");
    }
}
