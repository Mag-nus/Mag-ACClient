using System;

using Mag_ACClient.Core;

namespace Mag_ACClient.Tui
{
    /// <summary>
    /// What the terminal client is to do: which account logs in where, and as which character.
    /// </summary>
    internal sealed class TuiOptions
    {
        public string Account { get; init; }

        /// <summary>
        /// The server, as the screen names it while logging in.
        /// </summary>
        public string Host { get; init; }

        /// <summary>
        /// The character to enter the world as without asking, by name, or null.
        /// </summary>
        public string Character { get; init; }

        /// <summary>
        /// The character to enter the world as without asking, by its place in the server's list from 0, or null.
        /// </summary>
        public int? CharacterIndex { get; init; }

        /// <summary>
        /// The Lua script the character runs once it is in the world, or null for none.
        /// </summary>
        public string Script { get; init; }

        /// <summary>
        /// The folder the dat files were read from, which moving the character and casting take, or null without them.
        /// </summary>
        public string DatsFolder { get; init; }

        /// <summary>
        /// Makes the options of the session's client, each time it logs in.
        /// </summary>
        public Func<GameClientOptions> CreateClientOptions { get; init; }
    }
}
