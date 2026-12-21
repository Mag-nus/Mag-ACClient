using System;
using System.IO;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests.Movement
{
    [TestClass]
    public class ClientPhysicsTests
    {
        private string directory;

        [TestInitialize]
        public void MakeDirectory()
        {
            directory = Directory.CreateTempSubdirectory("mag-acclient-").FullName;
        }

        [TestCleanup]
        public void DeleteDirectory()
        {
            Directory.Delete(directory, true);
        }

        [TestMethod]
        public void WithoutTheFiles_AClientDoesWithoutThem_UnlessItsCommandLineNamesTheirFolder()
        {
            Assert.IsNull(ClientPhysics.LoadFor(null, directory));
            Assert.IsNull(ClientPhysics.LoadFor("None", directory));

            var error = Assert.ThrowsExactly<FileNotFoundException>(() => ClientPhysics.LoadFor(directory, directory));
            StringAssert.StartsWith(error.Message, $"--dats: '{directory}' doesn't have ");
        }

        [TestMethod]
        public void TheFiles_AreLookedForInTheProgramsFolder_AndInDatsInsideIt()
        {
            var program = Directory.CreateDirectory(Path.Combine(directory, "client")).FullName;
            MakeFiles(directory);
            MakeFiles(Path.Combine(directory, "Dats"));
            Assert.IsNull(ClientPhysics.Find(program), "Not in the folders above.");

            var inside = MakeFiles(Path.Combine(program, "Dats"));
            Assert.AreEqual(inside, ClientPhysics.Find(program));

            Assert.AreEqual(MakeFiles(program), ClientPhysics.Find(program), "The program's own folder comes first.");
        }

        [TestMethod]
        public void TheFiles_AreReadFromWhereTheyAreFound_UnlessTheCommandLineSaysNone()
        {
            Assert.IsNotNull(DatFiles.Physics);
            var program = Path.GetDirectoryName(DatFiles.Folder);

            Assert.AreEqual(DatFiles.Folder, ClientPhysics.LoadFor(null, program).Folder);
            Assert.IsNull(ClientPhysics.LoadFor("none", program));
        }

        private static string MakeFiles(string folder)
        {
            folder = Directory.CreateDirectory(folder).FullName;
            File.WriteAllBytes(Path.Combine(folder, ClientPhysics.PortalFileName), Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(folder, ClientPhysics.CellFileName), Array.Empty<byte>());

            return folder;
        }
    }
}
