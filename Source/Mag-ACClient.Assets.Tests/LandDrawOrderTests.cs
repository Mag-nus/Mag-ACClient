using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

using Mag_ACClient.Assets;

namespace Mag_ACClient.Assets.Tests
{
    [TestClass]
    public class LandDrawOrderTests
    {
        [TestMethod]
        public void GetRingPlace_FollowsRetailsTables()
        {
            // read from acclient.exe: LScape::get_block_order walks them by ring, step and half side
            int[] xStart = [0, 0, 0, 0, 1, 0, -1, 0], xRing = [0, -1, 0, 1, 0, -1, 0, 1], xStep = [-1, 0, 1, 0, 1, 0, -1, 0];
            int[] yStart = [0, 0, 0, 0, 0, 1, 0, -1], yRing = [1, 0, -1, 0, 1, 0, -1, 0], yStep = [0, -1, 0, 1, 0, 1, 0, -1];

            Assert.AreEqual(0, LandDrawOrder.GetRingPlace(0, 0));
            var place = 1;
            for (var ring = 1; ring < 12; ring++)
                for (var step = 0; step < ring; step++)
                    for (var half = 0; half < 8; half++)
                    {
                        var x = xStart[half] + ring * xRing[half] + step * xStep[half];
                        var y = yStart[half] + ring * yRing[half] + step * yStep[half];
                        Assert.AreEqual(place++, LandDrawOrder.GetRingPlace(x, y), $"({x}, {y})");
                    }
        }

        [TestMethod]
        public void GetOrder_DrawsTheViewersCellLastAndWholeBlocksInTurn()
        {
            const int ViewerX = 100 * 8 + 2;
            const int ViewerY = 50 * 8 + 5;
            Assert.AreEqual(0, LandDrawOrder.GetOrder(ViewerX, ViewerY, ViewerX, ViewerY));

            var orders = new Dictionary<int, (int X, int Y)>();
            for (var x = ViewerX - 40; x <= ViewerX + 40; x++)
                for (var y = ViewerY - 40; y <= ViewerY + 40; y++)
                    Assert.IsTrue(orders.TryAdd(LandDrawOrder.GetOrder(ViewerX, ViewerY, x, y), (x, y)), $"({x}, {y}) shares its turn");

            // every cell of the block to the east comes before any of the viewer's, although some are nearer than the far cells of that one
            Assert.IsTrue(Enumerable.Range(0, 64).All(i => LandDrawOrder.GetOrder(ViewerX, ViewerY, 101 * 8 + i / 8, 50 * 8 + i % 8) < LandDrawOrder.GetOrder(ViewerX, ViewerY, 100 * 8 + 7, 50 * 8)));
            // in the block to the east, the column next to the viewer's block is the last, in the one to the west the first
            Assert.IsTrue(LandDrawOrder.GetOrder(ViewerX, ViewerY, 101 * 8, ViewerY) > LandDrawOrder.GetOrder(ViewerX, ViewerY, 101 * 8 + 1, ViewerY));
            Assert.IsTrue(LandDrawOrder.GetOrder(ViewerX, ViewerY, 99 * 8 + 7, ViewerY) > LandDrawOrder.GetOrder(ViewerX, ViewerY, 99 * 8, ViewerY));
        }

        [TestMethod]
        public void GetCellId_AndGetPlaceAreInverse()
        {
            Assert.AreEqual(0xA9B4000Au, LandDrawOrder.GetCellId(0xA9 * 8 + 1, 0xB4 * 8 + 1));
            Assert.AreEqual((0xA9 * 8 + 1, 0xB4 * 8 + 1), LandDrawOrder.GetPlace(0xA9B4000Au));
            Assert.IsTrue(LandDrawOrder.IsLandCell(0xA9B40040u));
            Assert.IsFalse(LandDrawOrder.IsLandCell(0xA9B40000u));
            Assert.IsFalse(LandDrawOrder.IsLandCell(0xA9B40100u));
        }

        [TestMethod]
        public void GetLandCells_OfCylindersReachesNeighborsNearerThanTheRadius()
        {
            var builder = InitializeBuilder();
            var (modelId, radius) = FindSetup(setup => setup.CylSpheres.Count == 1 && setup.CylSpheres[0].Origin == Vector3.Zero && setup.CylSpheres[0].Radius is > 0.1f and < 5f);

            uint[] CellsAt(float x, float y, float scale = 1f) => builder.GetLandCells(modelId, new Frame(new Vector3(x, y, 0f), Quaternion.Identity), scale, 0xA9, 0xB4).Order().ToArray();
            var near = radius * 0.5f;
            var far = radius * 1.5f;

            CollectionAssert.AreEqual(new[] { Cell(1, 1) }, CellsAt(24f + far, 24f + far));
            CollectionAssert.AreEqual(new[] { Cell(0, 1), Cell(1, 1) }, CellsAt(24f + near, 24f + far));
            CollectionAssert.AreEqual(new[] { Cell(0, 0), Cell(0, 1), Cell(1, 0), Cell(1, 1) }, CellsAt(24f + near, 24f + near));
            // retail leaves the scale out
            CollectionAssert.AreEqual(new[] { Cell(1, 1) }, CellsAt(24f + far, 24f + far, scale: 3f));
            // over the edge of the block
            CollectionAssert.AreEqual(new[] { LandDrawOrder.GetCellId(0xA8 * 8 + 7, 0xB4 * 8 + 1), Cell(0, 1) }, CellsAt(near, 24f + far));
        }

        [TestMethod]
        public void GetLandCells_OfABoxFillsTheRectangleUnderIt()
        {
            var builder = InitializeBuilder();
            foreach (var id in DatManager.PortalDat.AllFiles.Keys.Where(id => id >> 24 == 0x01).Order())
            {
                var vertices = DatManager.PortalDat.ReadFromDat<GfxObj>(id).VertexArray.Vertices.Values;
                if (vertices.Count == 0 || builder.GetDegradeBands(id) != null)
                    continue;

                var min = new Vector2(vertices.Min(v => v.Origin.X), vertices.Min(v => v.Origin.Y));
                var max = new Vector2(vertices.Max(v => v.Origin.X), vertices.Max(v => v.Origin.Y));
                if (min.X > -2f || max.X < 2f || min.X < -20f || max.X > 20f || min.Y < -2f || max.Y > 2f)
                    continue;

                uint[] CellsAt(float x, Quaternion orientation) => builder.GetLandCells(id, new Frame(new Vector3(x, 36f, 0f), orientation), 1f, 0xA9, 0xB4).Order().ToArray();
                CollectionAssert.AreEqual(new[] { Cell(0, 1), Cell(1, 1) }, CellsAt(25f, Quaternion.Identity));
                CollectionAssert.AreEqual(new[] { Cell(1, 1) }, CellsAt(36f, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI * 0.5f)).Except([Cell(1, 0), Cell(1, 2)]).ToArray());
                return;
            }
            Assert.Fail("no long box among the models");
        }

        private static uint Cell(int x, int y) => LandDrawOrder.GetCellId(0xA9 * 8 + x, 0xB4 * 8 + y);

        private static (uint ModelId, float Radius) FindSetup(Predicate<SetupModel> fits)
        {
            foreach (var id in DatManager.PortalDat.AllFiles.Keys.Where(id => id >> 24 == 0x02).Order())
            {
                var setup = DatManager.PortalDat.ReadFromDat<SetupModel>(id);
                if (fits(setup) && !setup.Parts.Exists(p => DatManager.PortalDat.ReadFromDat<GfxObj>(p).Flags.HasFlag(GfxObjFlags.HasPhysics)))
                    return (id, setup.CylSpheres[0].Radius);
            }
            throw new AssertFailedException("no such setup");
        }

        private static ObjectBuilder InitializeBuilder()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var dats = Path.Combine(dir.FullName, "Dats");
                if (!File.Exists(Path.Combine(dats, "client_portal.dat")))
                    continue;

                DatManager.Initialize(dats, keepOpen: true, loadCell: true);
                return new ObjectBuilder(new TerrainBuilder());
            }
            throw new AssertInconclusiveException("DAT files not present in workspace.");
        }
    }
}
