using System;

namespace Mag_ACClient.Cli
{
    /// <summary>
    /// The application's own commands, typed at its command input.
    /// None of the words is one of acclient's commands or a channel's name.
    /// </summary>
    internal enum ConsoleCommandKind
    {
        /// <summary>/scripts: lists every session.</summary>
        Scripts,

        /// <summary>/script: changes the script sessions run.</summary>
        Script,

        /// <summary>/logout: logs sessions out.</summary>
        Logout,

        /// <summary>/quit: logs every session out, one at a time, and the process ends.</summary>
        Quit,
    }
}
