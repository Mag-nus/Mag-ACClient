using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using Mag_ACClient.Assets;

namespace Mag_ACClient.Assets.Tests
{
    [TestClass]
    public class StreamingConcurrencyTests
    {
        [TestMethod]
        public void LockFreeDatAndBuilders_ParallelStressProducesDeterministicResults()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not present in workspace.");

            DatManager.Initialize(dats, keepOpen: true, loadCell: true);
            var terrain = new TerrainBuilder();
            var objects = new ObjectBuilder(terrain);

            // Holtburg 3x3 ring (0xA9, 0xB4) has dense buildings, scenery, portals, and terrain overlays.
            var coords = new List<(int X, int Y)>();
            for (var x = 0xA8; x <= 0xAA; x++)
                for (var y = 0xB3; y <= 0xB5; y++)
                    coords.Add((x, y));

            var terrainResults = new TerrainBlock[coords.Count];
            var objectResults = new BuiltObjectBlock[coords.Count];

            Parallel.For(0, coords.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            {
                var (x, y) = coords[i];
                var block = terrain.Build(x, y, 1, BlockSides.None);
                terrainResults[i] = block;

                var size = terrain.MergeSize;
                var buf = new byte[size * size * 4];
                foreach (var surface in block.Surfaces)
                    terrain.MergeSurfaceInto(false, surface, buf);

                objectResults[i] = objects.BuildBlockPayload(x, y, includeBuildings: true, localToBlock: true);
            });

            // Thread-safe BuildBlockPayload must never touch ObjectBuilder's legacy shared accumulators.
            Assert.AreEqual(0, objects.DynamicObjects.Count);
            Assert.AreEqual(0, objects.Lights.Count);
            Assert.AreEqual(0, objects.StaticAnimatedObjects.Count);
            Assert.AreEqual(0, objects.StaticScripts.Count);

            for (var i = 0; i < coords.Count; i++)
            {
                var block = terrainResults[i];
                Assert.IsNotNull(block);
                Assert.IsTrue(block.VertexCount > 0);
                Assert.IsNotNull(block.Surfaces);
                Assert.IsTrue(block.Surfaces.Length > 0);
                Assert.IsTrue(block.Max.X >= block.Min.X && block.Max.Y >= block.Min.Y && block.Max.Z >= block.Min.Z);

                var payload = objectResults[i];
                Assert.IsNotNull(payload);
                Assert.AreEqual(coords[i].X, payload.BlockX);
                Assert.AreEqual(coords[i].Y, payload.BlockY);
            }

            // MergeSurfaceInto must produce bit-identical RGBA pixels to MergeSurface.
            var sampleSurface = terrainResults[4].Surfaces[0];
            var expected = terrain.MergeSurface(false, sampleSurface);
            var actual = new byte[expected.Length];
            terrain.MergeSurfaceInto(false, sampleSurface, actual);
            CollectionAssert.AreEqual(expected, actual);

            // Re-running BuildBlockPayload sequentially must match the parallel output counts for Holtburg center.
            var sequential = objects.BuildBlockPayload(0xA9, 0xB4, includeBuildings: true, localToBlock: true);
            var parallel = objectResults[4];
            Assert.AreEqual(sequential.Draws.Count, parallel.Draws.Count);
            Assert.AreEqual(sequential.DynamicObjects.Count, parallel.DynamicObjects.Count);
            Assert.AreEqual(sequential.Buildings?.Cells.Count ?? 0, parallel.Buildings?.Cells.Count ?? 0);
        }

        [TestMethod]
        public void BuildIndoorScene_ReusesExistingCachedCellsAcrossRoomSteps()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not present in workspace.");

            DatManager.Initialize(dats, keepOpen: true, loadCell: true);
            var terrain = new TerrainBuilder();
            var objects = new ObjectBuilder(terrain);

            // Town Network / Holtburg indoor cell 0x00660100 has multiple connected rooms.
            var firstScene = objects.BuildIndoorScene(0x00660100u, localToBlock: true);
            Assert.IsNotNull(firstScene);
            Assert.IsTrue(firstScene.Cells.Count > 1);

            var cache = new Dictionary<uint, IndoorCellData>(firstScene.Cells);
            var neighborId = firstScene.Cells.Keys.First(id => id != 0x00660100u);
            var secondScene = objects.BuildIndoorScene(neighborId, localToBlock: true, existingCells: cache);
            Assert.IsNotNull(secondScene);

            var reusedCount = 0;
            foreach (var (cellId, cellData) in secondScene.Cells)
                if (cache.TryGetValue(cellId, out var cached))
                {
                    Assert.IsTrue(ReferenceEquals(cached, cellData), $"Expected cached IndoorCellData instance to be reused for cell 0x{cellId:X8}.");
                    reusedCount++;
                }

            Assert.IsTrue(reusedCount > 0, "Expected at least one shared room to be reused from the existing cell cache.");
        }

        private static string FindDatsFolder()
        {
            var dir = AppContext.BaseDirectory;
            for (var i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                var candidate = Path.Combine(dir, "Dats");
                if (File.Exists(Path.Combine(candidate, "client_portal.dat")) && File.Exists(Path.Combine(candidate, "client_cell_1.dat")))
                    return candidate;
                dir = Directory.GetParent(dir)?.FullName;
            }
            return null;
        }
    }
}
