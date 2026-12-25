using System;
using System.Globalization;
using System.IO;
using System.Reflection;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What a client answers to --version.
    /// </summary>
    public static class ProgramVersion
    {
        /// <summary>
        /// The program's name and the version it was built as, with the commit it was built from when the build knew it.
        /// </summary>
        public static string Describe(Assembly program)
        {
            return $"{program.GetName().Name} {VersionOf(program)}";
        }

        /// <summary>
        /// The line @version prints: retail's "Client version &lt;build&gt;", with our version, short commit and d or r, then when
        /// the dll was written.
        /// </summary>
        public static string VersionLine(Assembly program)
        {
            var version = VersionOf(program);
            var commit = version.IndexOf('+') + 1;
            if (commit > 0 && version.Length > commit + 7)
                version = version.Substring(0, commit + 7);

            var flavour = program.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration == "Debug" ? "d" : "r";

            // A single-file publish has no dll to date.
            var compiled = program.Location.Length == 0
                ? ""
                : " - compiled " + File.GetLastWriteTime(program.Location).ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture);

            return $"Client version {version}.{flavour}{compiled}";
        }

        private static string VersionOf(Assembly program)
        {
            return program.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? program.GetName().Version?.ToString();
        }
    }
}
