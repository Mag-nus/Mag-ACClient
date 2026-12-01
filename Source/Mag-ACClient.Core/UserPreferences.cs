using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// acclient's preferences file, UserPreferences.ini.
    /// It is a reference for these clients: read, and never written.<para />
    /// A preference's name is its section, a dot and its key, so "Net.UserSpecifiedPort" is the key UserSpecifiedPort under [Net].
    /// Every section is read.
    /// retail: UserPreferences::Load, UserPreferences::Save
    /// </summary>
    public sealed class UserPreferences
    {
        public const string FileName = "UserPreferences.ini";

        private readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private UserPreferences()
        {
        }

        /// <summary>
        /// A file with nothing in it: every preference has its default.
        /// </summary>
        public static UserPreferences Empty { get; } = new UserPreferences();

        /// <summary>
        /// The network the client's socket is to be on, as "address/mask", or null.
        /// retail: Net.BindInterface
        /// </summary>
        public string BindInterface => TryGetValue("Net.BindInterface", out var value) && value.Length > 0 ? value : null;

        /// <summary>
        /// Whether the retail client is to work out a local port from its address, and not use the one given.
        /// How the retail client spells true in the file wasn't traced: "True" and "1" are both taken.
        /// retail: Net.ComputeUniquePort
        /// </summary>
        public bool ComputeUniquePort
        {
            get
            {
                return TryGetValue("Net.ComputeUniquePort", out var value) && (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase));
            }
        }

        /// <summary>
        /// The local UDP port, or 0 for one the system chooses.
        /// The command line's outport comes before it.
        /// retail: Net.UserSpecifiedPort
        /// </summary>
        public int UserSpecifiedPort
        {
            get
            {
                if (TryGetValue("Net.UserSpecifiedPort", out var value) && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port <= 65535)
                    return port;

                return 0;
            }
        }

        /// <exception cref="IOException">The file couldn't be read.</exception>
        public static UserPreferences Load(string path)
        {
            return Parse(File.ReadLines(path));
        }

        /// <summary>
        /// Reads the file's lines: a section in square brackets, then its keys, each with a value after an equals sign.
        /// A line that starts with a semicolon is a comment.
        /// </summary>
        public static UserPreferences Parse(IEnumerable<string> lines)
        {
            var preferences = new UserPreferences();
            string section = null;

            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == ';')
                    continue;

                if (line[0] == '[')
                {
                    var end = line.IndexOf(']');
                    section = end > 0 ? line.Substring(1, end - 1).Trim() : null;
                    continue;
                }

                var equals = line.IndexOf('=');
                if (section == null || equals <= 0)
                    continue;

                // A key that comes twice has its last value.
                preferences.values[section + "." + line.Substring(0, equals).TrimEnd()] = line.Substring(equals + 1).TrimStart();
            }

            return preferences;
        }

        /// <param name="name">The section, a dot and the key, without regard to case.</param>
        public bool TryGetValue(string name, out string value)
        {
            return values.TryGetValue(name, out value);
        }
    }
}
