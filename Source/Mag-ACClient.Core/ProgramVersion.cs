using System;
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
            var name = program.GetName();
            var version = program.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? name.Version?.ToString();

            return $"{name.Name} {version}";
        }
    }
}
