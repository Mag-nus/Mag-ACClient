using System;

namespace Mag_ACClient.Tui
{
    /// <summary>
    /// What a line in the chat window is, for the views that leave some kinds out.
    /// </summary>
    internal enum ChatLineKind
    {
        Chat,
        Combat,
        Magic,
        Log,
    }
}
