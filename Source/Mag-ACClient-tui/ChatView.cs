using System;

namespace Mag_ACClient.Tui
{
    /// <summary>
    /// What the chat window shows, in the order of its number keys from 1.
    /// </summary>
    internal enum ChatView
    {
        /// <summary>Every line: chat, combat, magic and the log.</summary>
        Everything,

        /// <summary>What people and the server say, without combat, magic or the log.</summary>
        Chat,

        /// <summary>The client's own log.</summary>
        Log,
    }
}
