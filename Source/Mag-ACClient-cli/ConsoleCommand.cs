using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Mag_ACClient.Cli
{
    /// <summary>
    /// One line typed at the command input, read as a command for the application.
    /// A command is for every session, or for the one that -account or -character names.
    /// A name with spaces goes in double quotes, as on the command line.
    /// </summary>
    internal sealed class ConsoleCommand
    {
        private ConsoleCommand()
        {
        }

        public ConsoleCommandKind Kind { get; private set; }

        /// <summary>
        /// The account whose session the command is for, or null.
        /// </summary>
        public string Account { get; private set; }

        /// <summary>
        /// The character whose session the command is for, or null.
        /// </summary>
        public string Character { get; private set; }

        /// <summary>
        /// For /script: whether it is to stop the script that is running, and start none.
        /// </summary>
        public bool Stop { get; private set; }

        /// <summary>
        /// For /quit: the time between one session's logout and the next, or null for half the launch delay.
        /// </summary>
        public TimeSpan? Delay { get; private set; }

        /// <summary>
        /// What else the line has: for /script, the file; for /quit, the seconds.
        /// </summary>
        public IReadOnlyList<string> Arguments { get; private set; }

        /// <param name="error">What to tell the user, when the line isn't a command.</param>
        public static bool TryParse(string line, out ConsoleCommand command, out string error)
        {
            command = null;
            error = null;

            var words = Split(line);
            if (words.Count == 0)
            {
                error = "Nothing was typed.";
                return false;
            }

            ConsoleCommandKind kind;
            switch (words[0].ToLowerInvariant())
            {
                case "/scripts":
                    kind = ConsoleCommandKind.Scripts;
                    break;

                case "/script":
                    kind = ConsoleCommandKind.Script;
                    break;

                case "/logout":
                    kind = ConsoleCommandKind.Logout;
                    break;

                case "/quit":
                    kind = ConsoleCommandKind.Quit;
                    break;

                // Typing for a character is the terminal client's: nothing typed here is sent to a server.
                default:
                    error = $"'{words[0]}' isn't a command here. The commands are /scripts, /script, /logout and /quit.";
                    return false;
            }

            var parsed = new ConsoleCommand { Kind = kind };
            var arguments = new List<string>();

            for (var i = 1; i < words.Count; i++)
            {
                if (kind == ConsoleCommandKind.Script && words[i].Equals("-stop", StringComparison.OrdinalIgnoreCase))
                {
                    parsed.Stop = true;
                    continue;
                }

                var isAccount = words[i].Equals("-account", StringComparison.OrdinalIgnoreCase);
                var isCharacter = words[i].Equals("-character", StringComparison.OrdinalIgnoreCase);

                if (!isAccount && !isCharacter)
                {
                    arguments.Add(words[i]);
                    continue;
                }

                if (i + 1 >= words.Count)
                {
                    error = $"{words[i]} needs a name.";
                    return false;
                }

                if (isAccount)
                    parsed.Account = words[++i];
                else
                    parsed.Character = words[++i];
            }

            if (parsed.Account != null && parsed.Character != null)
            {
                error = "Name the session by -account or by -character, not both.";
                return false;
            }

            if (kind == ConsoleCommandKind.Scripts && (parsed.Account != null || parsed.Character != null || arguments.Count > 0))
            {
                error = $"{words[0]} takes nothing after it.";
                return false;
            }

            if (kind == ConsoleCommandKind.Quit && (parsed.Account != null || parsed.Character != null || arguments.Count > 1))
            {
                error = "/quit is for every session. It takes nothing after it but the seconds between one session's logout and the next.";
                return false;
            }

            if (kind == ConsoleCommandKind.Quit && arguments.Count == 1)
            {
                // Read as --launch-delay is.
                if (!double.TryParse(arguments[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds) || seconds > 86400)
                {
                    error = $"/quit: '{arguments[0]}' isn't a number of seconds.";
                    return false;
                }

                parsed.Delay = TimeSpan.FromSeconds(seconds);
            }

            if (kind == ConsoleCommandKind.Logout && arguments.Count > 0)
            {
                error = $"'{arguments[0]}' isn't something /logout takes. Name a session with -account or -character, or none for all of them.";
                return false;
            }

            if (kind == ConsoleCommandKind.Script && (parsed.Stop ? arguments.Count != 0 : arguments.Count != 1))
            {
                error = "/script takes one file, or -stop. A name with spaces in it goes in double quotes.";
                return false;
            }

            parsed.Arguments = arguments;
            command = parsed;
            return true;
        }

        /// <summary>
        /// Splits a line at its spaces and tabs, keeping what is between double quotes together.
        /// </summary>
        private static List<string> Split(string line)
        {
            var words = new List<string>();
            var word = new StringBuilder();
            var quoted = false;
            var started = false;

            foreach (var character in line ?? string.Empty)
            {
                if (character == '"')
                {
                    quoted = !quoted;
                    started = true;
                }
                else if (!quoted && (character == ' ' || character == '\t'))
                {
                    if (started)
                        words.Add(word.ToString());

                    word.Clear();
                    started = false;
                }
                else
                {
                    word.Append(character);
                    started = true;
                }
            }

            if (started)
                words.Add(word.ToString());

            return words;
        }
    }
}
