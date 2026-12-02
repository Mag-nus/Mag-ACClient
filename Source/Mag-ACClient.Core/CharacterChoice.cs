using System;
using System.Collections.Generic;

using ACE.Networking.Client.Messages;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Finds the character a client was told to enter the world as, by name or by number.
    /// The retail client's player picks from the list; choosing by number is this client's own.
    /// </summary>
    public static class CharacterChoice
    {
        /// <summary>
        /// The character with the name, or the one at the place among the account's characters, counting from 0 in the order they were made.
        /// That order is the order of their IDs, which ACE gives out one after another.
        /// It isn't the order of the server's list, which changes as characters are played: ACE puts the one played last first.
        /// Retail servers did much the same: in their captures a list's order stays put during a connection and changes between them.
        /// </summary>
        /// <param name="name">The name, without the plus sign the server puts before an admin's character; or null to choose by place.</param>
        public static bool TryFind(IReadOnlyList<CharacterIdentity> characters, string name, int? place, out CharacterIdentity character, out string problem)
        {
            character = default;
            problem = null;

            if (place is int index)
            {
                if (index >= characters.Count)
                {
                    problem = $"The account has {characters.Count} characters, so none is at place {index}.";
                    return false;
                }

                var made = new List<CharacterIdentity>(characters);
                made.Sort((a, b) => a.Id.CompareTo(b.Id));
                character = made[index];
                return true;
            }

            foreach (var candidate in characters)
            {
                if (string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(candidate.Name.TrimStart('+'), name, StringComparison.OrdinalIgnoreCase))
                {
                    character = candidate;
                    return true;
                }
            }

            problem = $"The account has no character named '{name}'.";
            return false;
        }
    }
}
