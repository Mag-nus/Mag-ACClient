using System;
using System.IO;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Mag_ACClient.Core.Tests.Helpers
{
    /// <summary>
    /// Finds the repo's own scripts, in the folder "scripts" above the test's own.
    /// </summary>
    internal static class RepoScripts
    {
        /// <param name="name">The file or the folder in "scripts", such as "hunting/hunt.lua".</param>
        public static string Find(string name)
        {
            for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
            {
                var path = Path.Combine(folder.FullName, "scripts", name);
                if (Path.Exists(path))
                    return path;
            }

            Assert.Inconclusive($"The repo's scripts/{name} wasn't found above the test's own folder.");
            return null;
        }
    }
}
