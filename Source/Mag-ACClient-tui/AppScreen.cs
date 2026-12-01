using System;

namespace Mag_ACClient.Tui
{
    /// <summary>
    /// Which of the client's screens is showing.
    /// </summary>
    internal enum AppScreen
    {
        /// <summary>A line of text while the client logs in, enters the world or leaves.</summary>
        Waiting,

        /// <summary>The account's characters, to pick one.</summary>
        Selection,

        /// <summary>The windows, with a character in the world.</summary>
        Game,
    }
}
