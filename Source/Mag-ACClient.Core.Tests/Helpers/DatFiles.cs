using System;
using System.IO;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader.FileTypes;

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

        /// <summary>
        /// The height of the highest corner of one of a landblock's 64 squares of ground, which nothing standing in that square is under.
        /// </summary>
        /// <param name="landblock">The landblock's number, with its place from the west in the high byte.</param>
        /// <param name="squareX">Which square from the west, from 0, and likewise from the south.</param>
        public static float HighestGroundIn(uint landblock, int squareX, int squareY)
        {
            var data = Physics.Data;
            var block = data.CellDat.ReadFromDat<CellLandblock>(landblock << 16 | 0xFFFF);
            var heights = data.PortalDat.RegionDesc.LandDefs.LandHeightTable;
            var highest = float.MinValue;

            // The corners are numbered up each column, 9 to a column.
            foreach (var corner in new[] { squareX * 9 + squareY, squareX * 9 + squareY + 1, (squareX + 1) * 9 + squareY, (squareX + 1) * 9 + squareY + 1 })
                highest = Math.Max(highest, heights[block.Height[corner]]);

            return highest;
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
