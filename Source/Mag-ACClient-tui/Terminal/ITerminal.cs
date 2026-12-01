using System;

using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui.Terminal
{
    /// <summary>
    /// The screen the client draws on.
    /// The real one is a terminal; tests have one that keeps what it is shown.
    /// </summary>
    internal interface ITerminal
    {
        int Width { get; }

        int Height { get; }

        /// <summary>
        /// Shows a frame.
        /// </summary>
        /// <param name="cursor">Where the text cursor is to blink, or null to hide it.</param>
        void Present(ScreenBuffer frame, (int X, int Y)? cursor);
    }
}
