using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;

using Mag_ACClient.Assets;

namespace Mag_ACClient.Assets.Tests
{
    [TestClass]
    public class IndoorAndSkyTests
    {
        [TestMethod]
        public void ComputeDayGroupAndPhase_MatchesRetailHashBoundaryAndWrapsPhase()
        {
            // Dereth has 20 day groups; retail verified boundary: absDay = 44315 -> group 0, absDay = 44316 -> group 8.
            var region = MakeTestRegion(dayGroups: 20, dayLength: 6000f, zeroYear: 10, zeroTimeOfYear: 0.0, daysPerYear: 360);

            var dayIndex44315 = 44315 - (10 * 360);
            var (groupA, phaseA) = SkyState.ComputeDayGroupAndPhase(region, dayIndex44315 * 6000.0 + 1500.0);
            var (groupB, phaseB) = SkyState.ComputeDayGroupAndPhase(region, (dayIndex44315 + 1) * 6000.0 + 4500.0);

            Assert.AreEqual(0, groupA);
            Assert.AreEqual(0.25f, phaseA, 1e-4f);
            Assert.AreEqual(8, groupB);
            Assert.AreEqual(0.75f, phaseB, 1e-4f);
        }

        [TestMethod]
        public void SkyStateGet_WrapsLastKeyframeAtOneAndRetainsFogOnFoglessInterval()
        {
            var region = MakeTestRegion(dayGroups: 1, dayLength: 6000f, zeroYear: 0, zeroTimeOfYear: 0.0, daysPerYear: 360);
            var skyTimes = region.SkyInfo.DayGroups[0].SkyTime;
            skyTimes.Add(new SkyTimeOfDay
            {
                Begin = 0.0f,
                DirBright = 0.2f,
                AmbBright = 0.2f,
                DirColor = 0xFFFFFFFF,
                AmbColor = 0xFFFFFFFF,
                WorldFog = 1,
                MinWorldFog = 10f,
                MaxWorldFog = 200f,
                WorldFogColor = 0xFF804020
            });
            skyTimes.Add(new SkyTimeOfDay
            {
                Begin = 0.5f,
                DirBright = 1.0f,
                AmbBright = 0.6f,
                DirColor = 0xFFFFFFFF,
                AmbColor = 0xFFFFFFFF,
                WorldFog = 0
            });

            // Phase 0.75 lies halfway through the wrapped [0.5..1.0] interval from times[1] back to times[0].
            var retained = new SkyState
            {
                FogStart = 50f,
                FogEnd = 400f,
                FogColor = new Vector3(0.1f, 0.2f, 0.3f)
            };
            var wrapped = SkyState.Get(region, 0, 0.75f, retained);
            Assert.AreEqual(0.4f, wrapped.AmbientLevel, 1e-4f);
            // Because times[1].WorldFog == 0, previous fog must be retained instead of reset to zero.
            Assert.AreEqual(50f, wrapped.FogStart, 1e-4f);
            Assert.AreEqual(400f, wrapped.FogEnd, 1e-4f);
            Assert.AreEqual(0.2f, wrapped.FogColor.Y, 1e-4f);

            var defaultIndoor = SkyState.DefaultIndoorFog;
            Assert.AreEqual(0f, defaultIndoor.FogStart, 1e-4f);
            Assert.AreEqual(1000f, defaultIndoor.FogEnd, 1e-4f);
            Assert.AreEqual(Vector3.One, defaultIndoor.FogColor);
        }

        [TestMethod]
        public void SkyStateGet_LightingOverrideKeepsLivePhaseFog()
        {
            var region = MakeTestRegion(dayGroups: 1, dayLength: 6000f, zeroYear: 0, zeroTimeOfYear: 0.0, daysPerYear: 360);
            var skyTimes = region.SkyInfo.DayGroups[0].SkyTime;
            skyTimes.Add(new SkyTimeOfDay
            {
                Begin = 0.0f,
                DirBright = 0.2f,
                AmbBright = 0.2f,
                DirColor = 0xFFFFFFFF,
                AmbColor = 0xFFFFFFFF,
                WorldFog = 1,
                MinWorldFog = 20f,
                MaxWorldFog = 100f,
                WorldFogColor = 0xFF102030
            });
            skyTimes.Add(new SkyTimeOfDay
            {
                Begin = 0.5f,
                DirBright = 1.0f,
                AmbBright = 0.8f,
                DirColor = 0xFFFFFFFF,
                AmbColor = 0xFFFFFFFF,
                WorldFog = 1,
                MinWorldFog = 200f,
                MaxWorldFog = 2000f,
                WorldFogColor = 0xFFFFFFFF
            });

            // /day at live night phase 0.0: lighting must sample noon (0.5), while fog stays at live phase 0.0.
            var persistentDay = SkyState.Get(region, 0, timeOfDay: 0.0f, previousFog: null, lightingTimeOfDay: 0.5f);
            Assert.AreEqual(0.8f, persistentDay.AmbientLevel, 1e-4f);
            Assert.AreEqual(20f, persistentDay.FogStart, 1e-4f);
            Assert.AreEqual(100f, persistentDay.FogEnd, 1e-4f);
        }

        [TestMethod]
        public void PortalVisibility_ClipsThroughDoorwayAndCullsBackfacingPortal()
        {
            var scene = new IndoorScene
            {
                RootCellId = 0x00660100,
                BlockPrefix = 0x00660000,
                RootSeenOutside = false,
                RootOrigin = Vector3.Zero
            };

            // Room 0x0100 has a doorway at Y = +5 facing into room 0x0101 (positive normal along -Y, viewer at Y = 0 is on + side).
            var room0 = new IndoorCellData { CellId = 0x00660100, SeenOutside = false, Origin = Vector3.Zero };
            room0.Portals.Add(MakeQuadPortal(
                portalIndex: 0,
                otherCellIndex: 0x0101,
                otherPortalIndex: 0,
                exactMatch: true,
                outgoingPositiveSide: true,
                normal: -Vector3.UnitY,
                v0: new Vector3(-1f, 5f, -1f),
                v1: new Vector3(1f, 5f, -1f),
                v2: new Vector3(1f, 5f, 1f),
                v3: new Vector3(-1f, 5f, 1f)));

            // Room 0x0101 has a doorway at Y = +10 into room 0x0102.
            var room1 = new IndoorCellData { CellId = 0x00660101, SeenOutside = false, Origin = new Vector3(0f, 7.5f, 0f) };
            room1.Portals.Add(MakeQuadPortal(
                portalIndex: 0,
                otherCellIndex: 0x0100,
                otherPortalIndex: 0,
                exactMatch: true,
                outgoingPositiveSide: true,
                normal: Vector3.UnitY,
                v0: new Vector3(-1f, 5f, -1f),
                v1: new Vector3(1f, 5f, -1f),
                v2: new Vector3(1f, 5f, 1f),
                v3: new Vector3(-1f, 5f, 1f)));
            room1.Portals.Add(MakeQuadPortal(
                portalIndex: 1,
                otherCellIndex: 0x0102,
                otherPortalIndex: 0,
                exactMatch: true,
                outgoingPositiveSide: true,
                normal: -Vector3.UnitY,
                v0: new Vector3(-0.5f, 10f, -0.5f),
                v1: new Vector3(0.5f, 10f, -0.5f),
                v2: new Vector3(0.5f, 10f, 0.5f),
                v3: new Vector3(-0.5f, 10f, 0.5f)));

            var room2 = new IndoorCellData { CellId = 0x00660102, SeenOutside = false, Origin = new Vector3(0f, 12f, 0f) };

            scene.Cells[room0.CellId] = room0;
            scene.Cells[room1.CellId] = room1;
            scene.Cells[room2.CellId] = room2;

            var eye = Vector3.Zero;
            var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2f, 1f, 0.1f, 100f);

            // Looking toward +Y: all three rooms are reached, with progressively tighter scissor rects.
            var viewForward = Matrix4x4.CreateLookAt(eye, new Vector3(0f, 1f, 0f), Vector3.UnitZ) * proj;
            var resForward = PortalVisibility.Compute(scene, eye, in viewForward);
            Assert.AreEqual(3, resForward.VisibleCells.Count);
            Assert.AreEqual(0x00660100u, resForward.VisibleCells[0].CellId);
            Assert.AreEqual(0x00660101u, resForward.VisibleCells[1].CellId);
            Assert.AreEqual(0x00660102u, resForward.VisibleCells[2].CellId);
            Assert.IsTrue(resForward.VisibleCells[1].ViewRect.MaxX < 0.5f);
            Assert.IsTrue(resForward.VisibleCells[2].ViewRect.MaxX < resForward.VisibleCells[1].ViewRect.MaxX);
            Assert.IsFalse(resForward.SeesOutside);

            // Looking away (-Y): only the root room is visible; portals behind camera are culled.
            var viewBack = Matrix4x4.CreateLookAt(eye, new Vector3(0f, -1f, 0f), Vector3.UnitZ) * proj;
            var resBack = PortalVisibility.Compute(scene, eye, in viewBack);
            Assert.AreEqual(1, resBack.VisibleCells.Count);
            Assert.AreEqual(0x00660100u, resBack.VisibleCells[0].CellId);
        }

        [TestMethod]
        public void PortalVisibility_UnionsMultiPathRoomAndDetectsOutsidePortal()
        {
            var scene = new IndoorScene
            {
                RootCellId = 0xA9B40100,
                BlockPrefix = 0xA9B40000,
                RootSeenOutside = true,
                RootOrigin = Vector3.Zero
            };

            // Root room has two separate doorways into 0x0101 (left and right) plus an outdoor doorway.
            var room0 = new IndoorCellData { CellId = 0xA9B40100, SeenOutside = true, Origin = Vector3.Zero };
            room0.Portals.Add(MakeQuadPortal(0, 0x0101, 0, true, true, -Vector3.UnitY,
                new Vector3(-3f, 5f, -1f), new Vector3(-1f, 5f, -1f), new Vector3(-1f, 5f, 1f), new Vector3(-3f, 5f, 1f)));
            room0.Portals.Add(MakeQuadPortal(1, 0x0101, 1, true, true, -Vector3.UnitY,
                new Vector3(1f, 5f, -1f), new Vector3(3f, 5f, -1f), new Vector3(3f, 5f, 1f), new Vector3(1f, 5f, 1f)));
            room0.Portals.Add(MakeQuadPortal(2, 0x0001, -1, true, true, -Vector3.UnitY,
                new Vector3(-0.5f, 5f, -1f), new Vector3(0.5f, 5f, -1f), new Vector3(0.5f, 5f, 1f), new Vector3(-0.5f, 5f, 1f)));

            var room1 = new IndoorCellData { CellId = 0xA9B40101, SeenOutside = true, Origin = new Vector3(0f, 8f, 0f) };
            scene.Cells[room0.CellId] = room0;
            scene.Cells[room1.CellId] = room1;

            var eye = Vector3.Zero;
            var viewProj = Matrix4x4.CreateLookAt(eye, new Vector3(0f, 1f, 0f), Vector3.UnitZ)
                * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2f, 1f, 0.1f, 100f);

            var result = PortalVisibility.Compute(scene, eye, in viewProj);
            Assert.AreEqual(2, result.VisibleCells.Count);
            // Multi-path union must cover both left (negative NDC X) and right (positive NDC X) doorways.
            Assert.IsTrue(result.VisibleCells[1].ViewRect.MinX < -0.2f);
            Assert.IsTrue(result.VisibleCells[1].ViewRect.MaxX > 0.2f);
            Assert.IsTrue(result.SeesOutside);
            Assert.AreEqual(1, result.VisibleOutsidePortals.Count);
        }

        [TestMethod]
        public void BuildIndoorScene_LoadsRealDungeonPortalsWhenDatsPresent()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not found in workspace.");

            if (DatManager.PortalDat == null || DatManager.CellDat == null)
                DatManager.Initialize(dats, true);

            var terrain = new TerrainBuilder();
            var builder = new ObjectBuilder(terrain);
            var scene = builder.BuildIndoorScene(0x00660100);

            Assert.IsNotNull(scene);
            Assert.IsFalse(scene.RootSeenOutside);
            Assert.IsTrue(scene.Cells.Count > 1, "Expected dungeon PVS to include neighboring EnvCells.");
            Assert.IsTrue(scene.Cells[0x00660100].Portals.Count > 0, "Expected dungeon root cell to expose portal polygons.");

            var eye = scene.RootOrigin + new Vector3(0f, 0f, 1.5f);
            var viewProj = Matrix4x4.CreateLookAt(eye, eye + Vector3.UnitY, Vector3.UnitZ)
                * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, 16f / 9f, 0.1f, 4000f);
            var vis = PortalVisibility.Compute(scene, eye, in viewProj);

            Assert.IsTrue(vis.VisibleCells.Count >= 1);
            Assert.AreEqual(0x00660100u, vis.VisibleCells[0].CellId);
            Assert.IsFalse(vis.SeesOutside);
        }

        private static IndoorPortalPoly MakeQuadPortal(
            int portalIndex,
            ushort otherCellIndex,
            int otherPortalIndex,
            bool exactMatch,
            bool outgoingPositiveSide,
            Vector3 normal,
            Vector3 v0,
            Vector3 v1,
            Vector3 v2,
            Vector3 v3)
        {
            var n = Vector3.Normalize(normal);
            return new IndoorPortalPoly
            {
                PortalIndex = portalIndex,
                OtherCellIndex = otherCellIndex,
                OtherPortalIndex = otherPortalIndex,
                ExactMatch = exactMatch,
                OutgoingFromPositiveSide = outgoingPositiveSide,
                WorldVertices = new[] { v0, v1, v2, v3 },
                PlaneNormal = n,
                PlaneD = -Vector3.Dot(n, v0),
                Center = (v0 + v1 + v2 + v3) * 0.25f
            };
        }

        private static RegionDesc MakeTestRegion(int dayGroups, float dayLength, uint zeroYear, double zeroTimeOfYear, uint daysPerYear)
        {
            var region = new RegionDesc
            {
                GameTime = new GameTime
                {
                    DayLength = dayLength,
                    ZeroYear = zeroYear,
                    ZeroTimeOfYear = zeroTimeOfYear,
                    DaysPerYear = daysPerYear
                },
                SkyInfo = new SkyDesc
                {
                    DayGroups = new List<DayGroup>()
                }
            };
            for (var i = 0; i < dayGroups; i++)
                region.SkyInfo.DayGroups.Add(new DayGroup { SkyTime = new List<SkyTimeOfDay>() });
            return region;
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
