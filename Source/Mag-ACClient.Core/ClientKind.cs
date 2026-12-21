using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Which of the three clients a program is, for what differs between them: the arguments each takes.
    /// </summary>
    public enum ClientKind
    {
        // Mag-ACClient-cli: many accounts at once, and no screen.
        Headless,

        // Mag-ACClient-tui
        Terminal,

        // Mag-ACClient
        Graphical,
    }
}
