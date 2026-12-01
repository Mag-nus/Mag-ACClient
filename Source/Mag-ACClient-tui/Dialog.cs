using System;

namespace Mag_ACClient.Tui
{
    /// <summary>
    /// A box on top of the screen that has to be answered before anything else is done.
    /// Enter accepts it, and Esc declines it if it can be declined.
    /// </summary>
    internal sealed class Dialog
    {
        public string Title { get; init; }

        public string Text { get; init; }

        /// <summary>
        /// What Enter does, as its hint says it: "Accept", "OK", "Exit".
        /// </summary>
        public string AcceptLabel { get; init; } = "OK";

        /// <summary>
        /// What Esc does, or null for a box that can only be accepted.
        /// </summary>
        public string DeclineLabel { get; init; }

        /// <summary>
        /// Called with the answer: true for Enter.
        /// </summary>
        public Action<bool> Answered { get; init; }

        /// <summary>
        /// For a question from the server, its number, so that the box can be taken away if the server withdraws the question.
        /// </summary>
        public uint? ContextId { get; init; }

        /// <summary>
        /// The line under the text that says which keys answer.
        /// </summary>
        public string Hint => DeclineLabel == null ? $"[Enter] {AcceptLabel}" : $"[Enter] {AcceptLabel}    [Esc] {DeclineLabel}";
    }
}
