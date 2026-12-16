using System;
using System.IO;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Core.Movement;

namespace Mag_ACClient.Core.Tests.Helpers
{
    /// <summary>
    /// The retail client's dat files, for the tests that need them.
    /// They aren't in the repository: they are looked for in a "resources" folder beside it, and the tests are inconclusive without them.
    /// </summary>
    internal static class DatFiles
    {
        private static readonly Lazy<ClientPhysics> physics = new Lazy<ClientPhysics>(() => Folder == null ? null : ClientPhysics.Load(Folder));

        /// <summary>
        /// The folder they are in, or null.
        /// </summary>
        public static string Folder { get; } = Find();

        /// <summary>
        /// What is read from them, once for the whole run.
        /// </summary>
        public static ClientPhysics Physics
        {
            get
            {
                if (physics.Value == null)
                    Assert.Inconclusive("The dat files weren't found.");

                return physics.Value;
            }
        }

        private static string Find()
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            {
                var path = Path.Combine(directory.FullName, "resources", "Dats");
                if (ClientPhysics.IsIn(path))
                    return path;
            }

            return null;
        }
    }
}
