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
        /// Whether the session stays at the character list for its script, because it isn't told a character to enter the world as.
        /// </summary>
        public bool BeginsAtCharacterList => Character == null && CharacterIndex == null;

        /// <summary>
        /// The Lua script the character runs once it is in the world, or that the session runs at the character list, or null for none.
        /// /script changes it while the client runs.
        /// </summary>
        public string Script { get; set; }
    }
}
