using System;

namespace Mag_ACClient.Cli
{
    /// <summary>
    /// What one session is to do: which account logs in, and which of its characters enters the world.
    /// </summary>
    internal sealed class SessionSettings
    {
        public string Account { get; init; }

        public string Password { get; init; }

        /// <summary>
        /// The character by name, or null if it is given by its place in the list.
        /// </summary>
        public string Character { get; init; }

        /// <summary>
        /// The character by its place in the server's list, from 0, or null if it is given by name.
        /// </summary>
        public int? CharacterIndex { get; init; }

        /// <summary>
        /// The Lua script the character runs once it is in the world, or null for none.
        /// /script changes it while the client runs.
        /// </summary>
        public string Script { get; set; }

        /// <summary>
        /// Whether the session ends at character selection, without entering the world.
        /// </summary>
        public bool LoginOnly { get; set; }

        /// <summary>
        /// The local UDP port, or 0 for one the system chooses.
        /// </summary>
        public int LocalPort { get; set; }
    }
}
