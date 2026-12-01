using System;
using System.Collections.Generic;
using System.Globalization;

using Mag_ACClient.Core;

namespace Mag_ACClient.Cli
{
    /// <summary>
    /// The file of accounts for many sessions, one session to a line: account,password,character,script.
    /// The character is a name, or a number for its place in the server's list.
    /// A line that starts with # is a comment.
    /// A field can't have a comma in it.
    /// </summary>
    internal static class AccountsFile
    {
        /// <param name="defaults">The command line, whose character stands in for a line's empty one.</param>
        /// <param name="error">What is wrong with the file, when it can't be used.</param>
        public static bool TryParse(IEnumerable<string> lines, ClientArguments defaults, out List<SessionSettings> sessions, out string error)
        {
            sessions = new List<SessionSettings>();
            error = null;

            var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var number = 0;

            foreach (var raw in lines)
            {
                number++;

                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#')
                    continue;

                var fields = line.Split(',');
                for (var i = 0; i < fields.Length; i++)
                    fields[i] = fields[i].Trim();

                if (fields.Length < 2 || fields.Length > 4 || fields[0].Length == 0 || fields[1].Length == 0)
                {
                    error = $"Line {number} of the accounts file isn't account,password,character,script. The last two can be left out.";
                    return false;
                }

                if (seen.TryGetValue(fields[0], out var earlier))
                {
                    error = $"Line {number} of the accounts file has the account '{fields[0]}', which line {earlier} has too. Every session needs an account of its own.";
                    return false;
                }

                seen.Add(fields[0], number);

                if (fields.Length > 3 && fields[3].Length > 0)
                {
                    error = $"Line {number} of the accounts file names a script, and scripts aren't run yet.";
                    return false;
                }

                var character = fields.Length > 2 && fields[2].Length > 0 ? fields[2] : null;
                var index = defaults.CharacterIndex;
                var name = defaults.Character;

                // No character's name is a number, so a number is a place in the list.
                if (character != null)
                {
                    if (int.TryParse(character, NumberStyles.None, CultureInfo.InvariantCulture, out var place))
                    {
                        index = place;
                        name = null;
                    }
                    else
                    {
                        index = null;
                        name = character;
                    }
                }

                sessions.Add(new SessionSettings { Account = fields[0], Password = fields[1], Character = name, CharacterIndex = index });
            }

            if (sessions.Count == 0)
            {
                error = "The accounts file has no accounts in it.";
                return false;
            }

            return true;
        }
    }
}
