using System;
using System.Collections.Generic;

using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// The account's characters as the retail client lists them, and the one a client was told to enter the world as, by name or by number.
    /// The retail client's player picks from the list; choosing by number is this client's own.
    /// </summary>
    public static class CharacterChoice
    {
        /// <summary>
        /// The character with the name, or the one at the place in the list the retail client shows, counting from 0.
        /// </summary>
        /// <param name="characters">The characters in the server's order.</param>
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

                character = InRetailOrder(characters)[index];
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

        /// <summary>
        /// The characters in the order the retail client lists them: by name, comparing character codes, and those waiting to be deleted after the
        /// rest.
        /// The server's own order doesn't show in it: ACE sends the character played last first.
        /// retail: gmCharacterManagementUI::RebuildCharacterList
        /// </summary>
        public static List<CharacterIdentity> InRetailOrder(IReadOnlyList<CharacterIdentity> characters)
        {
            var shown = new List<CharacterIdentity>(characters);

            // Names are unique, so the order of a sort that isn't stable is still the retail client's.
            shown.Sort((a, b) =>
            {
                var waiting = (a.SecondsGreyedOut != 0).CompareTo(b.SecondsGreyedOut != 0);
                return waiting != 0 ? waiting : string.CompareOrdinal(a.Name, b.Name);
            });

            return shown;
        }

        /// <summary>
        /// The character the retail client's cursor starts on: the first the server listed that isn't waiting to be deleted, or else its first.
        /// On ACE that is the one played last. Returns 0 for an empty list.
        /// retail: gmCharacterManagementUI::RebuildCharacterList, with no character just made or chosen before
        /// </summary>
        /// <param name="characters">The characters in the server's order.</param>
        public static uint FirstSelected(IReadOnlyList<CharacterIdentity> characters)
        {
            foreach (var character in characters)
            {
                if (character.SecondsGreyedOut == 0)
                    return character.Id;
            }

            return characters.Count > 0 ? characters[0].Id : 0;
        }

        /// <summary>
        /// The characters by place, for a log: "0 Heavy (50000FE0), 1 Missile (50000FE2)".
        /// </summary>
        public static string DescribePlaces(IReadOnlyList<CharacterIdentity> characters)
        {
            var shown = InRetailOrder(characters);
            var places = new string[shown.Count];

            for (var i = 0; i < shown.Count; i++)
                places[i] = $"{i} {shown[i].Name} ({shown[i].Id:X8})";

            return string.Join(", ", places);
        }
    }
}
