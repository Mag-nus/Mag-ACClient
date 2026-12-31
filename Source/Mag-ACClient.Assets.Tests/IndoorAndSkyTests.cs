using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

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
            Assert.IsFalse(defaultIndoor.FogEnabled);
            Assert.AreEqual(400f, defaultIndoor.FogStart, 1e-4f);
            Assert.AreEqual(2000f, defaultIndoor.FogEnd, 1e-4f);
            Assert.AreEqual(0xAA / 255f, defaultIndoor.FogColor.X, 1e-4f);
            Assert.AreEqual(0xAA / 255f, defaultIndoor.FogColor.Y, 1e-4f);
            Assert.AreEqual(0xAA / 255f, defaultIndoor.FogColor.Z, 1e-4f);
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
            Assert.AreEqual(2, result.Openings.FindAll(o => o.CellId == result.VisibleCells[1].CellId).Count, "Each opening counts by itself, not the wall between them.");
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

        [TestMethod]
        public void SkyState_OverrideLerpAndGameTimeCalendarMatchRetail()
        {
            var ov = SkyOverrideState.FromEnvironChange(1); // RedFog
            Assert.IsTrue(ov.HasValue && ov.Value.Enabled);
            var state = ov.Value;
            state.Advance();
            Assert.AreEqual(0.04f, state.Transition, 1e-4f);
            state.Transition = 0.5f;

            var sky = new SkyState
            {
                AmbientLevel = 1.0f,
                AmbientColor = Vector3.One,
                FogStart = 100f,
                FogEnd = 250f,
                FogColor = Vector3.One,
                FogEnabled = false
            };
            // retail: no override fog where the time of day has no fog of its own
            sky.ApplyFogOverride(in state);
            Assert.AreEqual(100f, sky.FogStart);
            Assert.IsFalse(sky.FogEnabled);
            sky.HasWorldFog = true;
            sky.ApplyFogOverride(in state);
            Assert.IsTrue(sky.FogEnabled);
            Assert.AreEqual(1f, sky.AmbientLevel, 1e-4f);
            sky.ApplyAmbientOverride(in state);
            Assert.AreEqual(0.7f, sky.AmbientLevel, 1e-4f);
            Assert.AreEqual(50f, sky.FogStart, 1e-4f);
            Assert.AreEqual(150f, sky.FogEnd, 1e-4f);

            var bf2 = SkyOverrideState.FromEnvironChange(6);
            Assert.IsTrue(bf2.HasValue && bf2.Value.RadarBlank);
            Assert.IsNull(SkyOverrideState.FromEnvironChange(105));

            var dats = FindDatsFolder();
            if (dats != null)
            {
                if (DatManager.PortalDat == null || DatManager.CellDat == null)
                    DatManager.Initialize(dats, true);
                var dtInfo = SkyState.FormatGameDateTime(DatManager.PortalDat.RegionDesc, 0.0);
                Assert.IsFalse(string.IsNullOrWhiteSpace(dtInfo.DateString));
                Assert.IsFalse(string.IsNullOrWhiteSpace(dtInfo.TimeString));
                Assert.IsFalse(string.IsNullOrWhiteSpace(dtInfo.SeasonName));
                Assert.IsTrue(dtInfo.Year > 0 && dtInfo.DayOfSeason >= 1);
            }
        }

        [TestMethod]
        public void BuildBlockBuildings_ExtractsHoltburgPortalsAndExcludesOutdoorEnvCells()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not found in workspace.");

            if (DatManager.PortalDat == null || DatManager.CellDat == null)
                DatManager.Initialize(dats, true);

            var terrain = new TerrainBuilder();
            var builder = new ObjectBuilder(terrain);
            var outdoorDraws = builder.BuildBlockPayload(0xA9, 0xB4, localToBlock: false).Draws;
            foreach (var d in outdoorDraws)
                Assert.IsFalse(d.Indoor, "Outdoor static block batch must not bake unclipped indoor EnvCell draws.");

            var buildings = builder.BuildBlockBuildings(0xA9, 0xB4);
            Assert.IsNotNull(buildings);
            Assert.IsTrue(buildings.Portals.Count > 0, "Holtburg buildings must expose DrawingBSP portal openings.");
            Assert.IsTrue(buildings.Cells.Count > 0, "Holtburg buildings must load their reachable EnvCells.");

            var terrainBlock = terrain.Build(0xA9, 0xB4);
            Assert.IsTrue(terrainBlock.Vertices.Length >= TerrainBlock.FloatsPerVertex);
            for (var i = 0; i < terrainBlock.Vertices.Length; i += TerrainBlock.FloatsPerVertex)
            {
                Assert.IsTrue(terrainBlock.Vertices[i] >= 0f && terrainBlock.Vertices[i] <= TerrainBuilder.BlockLength);
                Assert.IsTrue(terrainBlock.Vertices[i + 1] >= 0f && terrainBlock.Vertices[i + 1] <= TerrainBuilder.BlockLength);
            }

            var localOutdoorDraws = builder.BuildBlockPayload(0xA9, 0xB4).Draws;
            Assert.IsTrue(localOutdoorDraws.Count > 0);
            Assert.IsTrue(localOutdoorDraws[0].Vertices[0] > -500f && localOutdoorDraws[0].Vertices[0] < 700f, "localToBlock draws must be landblock-local, not ~32,500 m world coords.");

            // Landblock 0x1568 has a hut connected directly to an 878-cell dungeon; outdoor building portals must only load their StabList PVS (20 cells), not the underground dungeon.
            var dungeonHutBuildings = builder.BuildBlockBuildings(0x15, 0x68, localToBlock: true);
            Assert.IsNotNull(dungeonHutBuildings);
            Assert.AreEqual(6, dungeonHutBuildings.Portals.Count);
            Assert.AreEqual(20, dungeonHutBuildings.Cells.Count);

            // A house whose distant levels of detail have a painted door and no openings.
            var house = builder.BuildBlockBuildings(0xB2, 0xB3).Portals.First(p => p.Shell?.Bands[0].GfxId == 0x0100222F);
            CollectionAssert.AreEquivalent(new[] { 0x0100222Fu }, house.Shell.GfxWithOpenings.ToArray());
        }

        [TestMethod]
        public void AnimatedObject_ScaledSetupDoesNotSquarePartOrChildScale()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not found in workspace.");

            if (DatManager.PortalDat == null || DatManager.CellDat == null)
                DatManager.Initialize(dats, true);

            const float scale = 1.5f;
            var drudge = new AnimatedObject(0x020007DDu, 0x09000008u) { Scale = scale };
            drudge.Update(0.016);

            var (handPos, _) = drudge.GetPartWorldPose(7, Vector3.Zero, Quaternion.Identity, drudge.Scale);
            var (childPos, _) = drudge.GetChildWorldTransform(ParentLocation.RightHand, Vector3.Zero, Quaternion.Identity, drudge.Scale);
            Assert.IsTrue(Vector3.Distance(handPos, childPos) < 0.25f, $"Held weapon must sit at the scaled hand ({handPos}), not squared-scale ({childPos}).");

            var partMat = drudge.GetPartWorldMatrix(7, Vector3.Zero, Quaternion.Identity, drudge.Scale);
            var row0Len = new Vector3(partMat.M11, partMat.M12, partMat.M13).Length();
            Assert.AreEqual(scale, row0Len, 1e-4f, "Part mesh scale must equal effective scale, not scale^2.");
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

        [TestMethod]
        public void TeleportAnim_FollowsRetailTunnelSpinAndFovCollapseLifecycle()
        {
            var table = TeleportAnim.BuildLevelArray();
            Assert.AreEqual(100, table.Length);
            Assert.AreEqual(0, table[0]);
            Assert.AreEqual(1024, table[99]);

            Assert.IsFalse(TeleportAnim.InExitWindow(68));
            Assert.IsTrue(TeleportAnim.InExitWindow(69));
            Assert.IsTrue(TeleportAnim.InExitWindow(72));
            Assert.IsTrue(TeleportAnim.InExitWindow(75));
            Assert.IsFalse(TeleportAnim.InExitWindow(76));
            Assert.IsFalse(TeleportAnim.InExitWindow(121));

            var (collapsedFov, collapsedNear) = TeleportAnim.SetViewDistanceProjection(TeleportAnim.CollapsedViewDistance);
            Assert.IsTrue(collapsedFov > 3.13f, $"Collapsed FOV should approach pi rad, got {collapsedFov}");
            Assert.AreEqual(0.00025f, collapsedNear, 1e-6f);

            var anim = new TeleportAnim(seed: 1);
            var gameVdist = TeleportAnim.ViewDistanceFromFov(1.2736f);

            // Enter tunnel while loading / teleporting.
            anim.Update(0.0, new TeleportInputs { WorldTeleportInProgress = true, GameViewDistance = gameVdist, PortalAnimFrame = 1 });
            Assert.AreEqual(TeleportAnimState.Tunnel, anim.State);
            Assert.IsTrue(anim.PortalSpaceVisible);
            Assert.IsTrue(anim.WorldHidden);
            var enterEffects = anim.TakeEffects();
            CollectionAssert.Contains(new List<TeleportEffect>(enterEffects), TeleportEffect.PlayEnterPortalSound);
            CollectionAssert.Contains(new List<TeleportEffect>(enterEffects), TeleportEffect.StartPortalAnimation);

            // Lateral camera roll spins during tunnel.
            anim.Update(0.3, new TeleportInputs { WorldTeleportInProgress = true, GameViewDistance = gameVdist, PortalAnimFrame = 12 });
            var angleMid = anim.RotationAngleDegrees;
            Assert.IsTrue(angleMid > 0.0 && angleMid <= 360.0, $"Expected active portal roll angle, got {angleMid}");

            // Once loading completes, enters TunnelContinue and waits >= 2.0 s before exit window.
            anim.Update(1.0, new TeleportInputs { WorldTeleportInProgress = false, GameViewDistance = gameVdist, PortalAnimFrame = 40 });
            Assert.AreEqual(TeleportAnimState.TunnelContinue, anim.State);
            Assert.IsTrue(anim.PortalSpaceVisible);

            anim.Update(2.5, new TeleportInputs { WorldTeleportInProgress = false, GameViewDistance = gameVdist, PortalAnimFrame = 72 });
            Assert.AreEqual(TeleportAnimState.TunnelContinue, anim.State, "Must wait at least 2.0 s in TunnelContinue.");

            anim.Update(3.05, new TeleportInputs { WorldTeleportInProgress = false, GameViewDistance = gameVdist, PortalAnimFrame = 72 });
            Assert.AreEqual(TeleportAnimState.TunnelFadeOut, anim.State);
            Assert.IsTrue(anim.PortalSpaceVisible);

            // Halfway through TunnelFadeOut, view distance collapses below gameVdist.
            anim.Update(3.55, new TeleportInputs { WorldTeleportInProgress = false, GameViewDistance = gameVdist, PortalAnimFrame = 92 });
            Assert.IsNotNull(anim.ViewDistanceOverride);
            Assert.IsTrue(anim.ViewDistanceOverride.Value < gameVdist && anim.ViewDistanceOverride.Value > TeleportAnim.CollapsedViewDistance);

            // End of TunnelFadeOut switches to WorldFadeIn at collapsed FOV and plays exit sound.
            anim.Update(4.1, new TeleportInputs { WorldTeleportInProgress = false, GameViewDistance = gameVdist, PortalAnimFrame = 114 });
            Assert.AreEqual(TeleportAnimState.WorldFadeIn, anim.State);
            Assert.IsFalse(anim.PortalSpaceVisible);
            Assert.IsFalse(anim.WorldHidden);
            var exitEffects = anim.TakeEffects();
            CollectionAssert.Contains(new List<TeleportEffect>(exitEffects), TeleportEffect.PlayExitPortalSound);
            CollectionAssert.Contains(new List<TeleportEffect>(exitEffects), TeleportEffect.ClearPortalAnimation);

            // End of WorldFadeIn restores normal projection and clears override.
            anim.Update(5.15, new TeleportInputs { WorldTeleportInProgress = false, GameViewDistance = gameVdist, PortalAnimFrame = 1 });
            Assert.AreEqual(TeleportAnimState.Off, anim.State);
            Assert.IsNull(anim.ViewDistanceOverride);
            Assert.IsFalse(anim.TeleportInProgress);
        }

        [TestMethod]
        public void TeleportAnim_LogOffStartsWithWorldFadeOutIntoTunnel()
        {
            var anim = new TeleportAnim(seed: 1);
            var gameVdist = 1.35f;

            anim.Update(0.0, new TeleportInputs { LogOffDue = true, WorldTeleportInProgress = true, GameViewDistance = gameVdist, PortalAnimFrame = 1 });
            Assert.AreEqual(TeleportAnimState.WorldFadeOut, anim.State);
            Assert.IsFalse(anim.PortalSpaceVisible);

            anim.Update(1.05, new TeleportInputs { WorldTeleportInProgress = true, GameViewDistance = gameVdist, PortalAnimFrame = 1 });
            Assert.AreEqual(TeleportAnimState.TunnelFadeIn, anim.State);

            anim.Update(1.1, new TeleportInputs { WorldTeleportInProgress = true, GameViewDistance = gameVdist, PortalAnimFrame = 1 });
            Assert.IsTrue(anim.PortalSpaceVisible);
            Assert.IsTrue(anim.WorldHidden);

            anim.Update(2.1, new TeleportInputs { WorldTeleportInProgress = true, GameViewDistance = gameVdist, PortalAnimFrame = 40 });
            Assert.AreEqual(TeleportAnimState.Tunnel, anim.State);
        }

        [TestMethod]
        public void AppearanceSpec_CompositePaletteAppliesExpandedEightColorSubPaletteRanges()
        {
            var baseColors = new uint[2048];
            var skinColors = new uint[2048];
            var hairColors = new uint[2048];
            Array.Fill(baseColors, 0xFF111111u);
            Array.Fill(skinColors, 0xFFDDAA88u);
            Array.Fill(hairColors, 0xFFFFDD44u);

            // Wire SubPaletteChange(Offset=0, Length=0x18) expands to FirstColor=0, ColorCount=192; hair (Offset=0x18, Length=8) -> 192..255.
            var subs = new[]
            {
                new SubPaletteSpec(1, 0 * 8, 0x18 * 8),
                new SubPaletteSpec(2, 0x18 * 8, 8 * 8)
            };

            var composite = AppearanceSpec.CompositePalette(baseColors, subs, id => id == 1 ? skinColors : hairColors);
            Assert.IsNotNull(composite);
            Assert.AreEqual(0xFFDDAA88u, composite[0]);
            Assert.AreEqual(0xFFDDAA88u, composite[191]);
            Assert.AreEqual(0xFFFFDD44u, composite[192]);
            Assert.AreEqual(0xFFFFDD44u, composite[255]);
            Assert.AreEqual(0xFF111111u, composite[256]);
        }

        [TestMethod]
        public void BakeStaticPointLights_MatchesRetailCalcPointLightWithNoEightLightCap()
        {
            // Single vertex at (0,0,0) with normal +Z; place 12 lights at (0,0,2) with intensity 0.5, falloff 10 (range 13).
            // Exact retail calc_point_light per light:
            //   dist = 2, d2 = 4 (> 1 -> denom = 8), ndot = (2 + 1) * (2/3) = 2
            //   s = (1 - 2/13) * 0.5 * (2 / 8) = (11/13) * 0.125 = 0.10576923
            // 12 lights with color (0.05, 0.04, 0.02) accumulate 12 * min(s * c, c) without any 8-light cap.
            var draw = new ObjectDraw
            {
                Vertices = new float[] { 0f, 0f, 0f, 0f, 0f, 1f, 0f, 0f },
                Indoor = true
            };
            var lights = new List<PointLight>();
            for (var i = 0; i < 12; i++)
                lights.Add(new PointLight
                {
                    Position = new Vector3(192f, 192f, 2f),
                    Color = new Vector3(0.05f, 0.04f, 0.02f),
                    Intensity = 0.5f,
                    Falloff = 10f
                });

            ObjectBuilder.BakeStaticPointLights(draw, lights, new Vector3(192f, 192f, 0f), localToBlock: true);

            Assert.IsNotNull(draw.BakedLights);
            Assert.AreEqual(3, draw.BakedLights.Length);
            var expectedS = (1f - 2f / 13f) * 0.5f * (2f / 8f);
            Assert.AreEqual(12f * expectedS * 0.05f, draw.BakedLights[0], 1e-4f);
            Assert.AreEqual(12f * expectedS * 0.04f, draw.BakedLights[1], 1e-4f);
            Assert.AreEqual(12f * expectedS * 0.02f, draw.BakedLights[2], 1e-4f);
        }

        [TestMethod]
        public void BakeStaticPointLights_ADarkLightTakesLightAway()
        {
            var draw = new ObjectDraw
            {
                Vertices = new float[] { 0f, 0f, 0f, 0f, 0f, 1f, 0f, 0f },
                Indoor = true
            };
            var light = new PointLight { Position = new Vector3(0f, 0f, 2f), Color = Vector3.One, Intensity = 2f, Falloff = 10f };
            var dark = light with { Intensity = -0.5f };
            var s = (1f - 2f / 13f) * (2f / 8f);

            ObjectBuilder.BakeStaticPointLights(draw, new[] { light, dark }, Vector3.Zero, localToBlock: false);
            Assert.AreEqual(1.5f * s, draw.BakedLights[0], 1e-4f);

            // the sum is kept in 0..1
            ObjectBuilder.BakeStaticPointLights(draw, new[] { dark }, Vector3.Zero, localToBlock: false);
            Assert.AreEqual(0f, draw.BakedLights[0]);
        }

        [TestMethod]
        public void SkyBuilder_ASkyObjectKeepsWhatItWasLastSetTo()
        {
            var group = new DayGroup();
            group.SkyObjects.Add(new SkyObject { DefaultGFXObjectId = 0x01000001u });
            foreach (var (begin, luminosity, model) in new[] { (0f, 50f, 0u), (0.25f, 50f, 0u), (0.5f, 0f, 0u), (0.75f, 0f, 0x01000002u) })
            {
                var time = new SkyTimeOfDay { Begin = begin };
                time.SkyObjReplace.Add(new SkyObjectReplace { GFXObjId = model, Luminosity = luminosity, Transparent = -1f });
                group.SkyTime.Add(time);
            }
            var region = new RegionDesc();
            region.SkyInfo.DayGroups.Add(group);

            var looks = new List<SkyObjectLook>();
            Assert.AreEqual(50f, SkyBuilder.Get(region, 0, 0.1f, looks)[0].Luminosity);
            Assert.AreEqual(50f, SkyBuilder.Get(region, 0, 0.6f, looks)[0].Luminosity);
            Assert.AreEqual(-1f, SkyBuilder.Get(region, 0, 0.6f)[0].Luminosity);
            // another model is another object
            Assert.AreEqual(-1f, SkyBuilder.Get(region, 0, 0.8f, looks)[0].Luminosity);
        }

        [TestMethod]
        public void OutdoorPayloadHasNoPointLights_AndBuildingCellsCarryTheirOwnAndBuildingDetail()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not present in workspace.");

            DatManager.Initialize(dats, keepOpen: true, loadCell: true);
            var terrain = new TerrainBuilder();
            var textures = terrain.GetTextures();
            Assert.IsNotNull(textures.BuildingDetail);
            Assert.AreEqual(4f, textures.BuildingDetailTiling, 1e-4f);

            var objects = new ObjectBuilder(terrain);
            var payload = objects.BuildBlockPayload(0xA9, 0xB4, includeBuildings: true, localToBlock: true);
            Assert.AreEqual(0, payload.Lights.Count, "Retail outdoors uses sun + ambient only (zero outdoor point lights).");
            Assert.IsTrue(payload.Draws.Exists(d => d.IsBuilding) || payload.DynamicObjects.Exists(d => d.IsBuilding), "Expected Holtburg building geometry marked IsBuilding for detail texturing.");
            Assert.IsFalse(payload.Draws.Exists(d => !d.IsBuilding && d.Surface.Flags.HasFlag(SurfaceType.Base1ClipMap)), "Clip-mapped parts are sorted by distance, so they can't be merged.");
            Assert.IsNotNull(payload.Buildings);
            foreach (var cell in payload.Buildings.Cells.Values)
                foreach (var draw in cell.Draws)
                    Assert.IsTrue(draw.IsEnvCell, "A cell's surfaces are lit by the static lights, which needs them marked.");
        }

        [TestMethod]
        public void ObjectDraws_FollowPolygonStipplingForClampedFacesAndTiledWalls()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not present in workspace.");

            DatManager.Initialize(dats, keepOpen: true, loadCell: true);
            var objects = new ObjectBuilder(new TerrainBuilder());

            var headDraws = objects.BuildGfxDraws(0x0100005Au);
            Assert.IsTrue(headDraws.Count > 0);
            foreach (var d in headDraws)
                Assert.IsFalse(d.Tiled, "Non-stippled character face surfaces must clamp to edge to prevent seam bleed.");

            var mixedDraws = objects.BuildGfxDraws(0x010000D7u);
            Assert.IsTrue(mixedDraws.Exists(d => d.Tiled));
            Assert.AreEqual(mixedDraws.Count, mixedDraws.Select(d => d.Surface.Id).Distinct().Count(), "One stippled polygon makes its surface wrap for all its polygons.");

            var lowDetail = objects.BuildGfxDraws(0x01000510u, null, 0, null).Sum(d => d.Vertices.Length);
            Assert.AreNotEqual(objects.BuildGfxDraws(0x0100189Du).Sum(d => d.Vertices.Length), lowDetail, "A detail level is drawn as itself, not as the first level of its own table.");

            var skyDomeDraws = objects.BuildModel(0x010015F2u);
            Assert.IsTrue(skyDomeDraws.Count > 0);
            foreach (var d in skyDomeDraws)
                Assert.IsFalse(d.Tiled, "Non-stippled sky dome surfaces must clamp to edge.");

            var starDraws = objects.BuildModel(0x010015EFu);
            Assert.IsTrue(starDraws.Count > 0);
            foreach (var d in starDraws)
                Assert.IsTrue(d.Tiled, "Stippled star layer must wrap (Repeat).");

            var cloudDraws = objects.BuildModel(0x01004C37u);
            Assert.IsTrue(cloudDraws.Count > 0);
            foreach (var d in cloudDraws)
                Assert.IsTrue(d.Tiled, "Stippled cloud deck must wrap (Repeat).");

            var tavern = objects.BuildIndoorScene(0xA9B40162u, localToBlock: true);
            Assert.IsNotNull(tavern);
            Assert.IsTrue(tavern.Cells[0xA9B40162u].Draws.Exists(d => d.Tiled), "Stippled EnvCell walls/floors must wrap (Repeat).");
            Assert.IsTrue(tavern.Cells.Values.All(c => c.Draws.TrueForAll(d => d.IsEnvCell)), "Only the cell's own mesh has its light baked in.");
            Assert.IsTrue(tavern.Cells.Values.Any(c => c.DynamicObjects.Exists(o => o.Bands.Length == 1 && o.Indoor)), "Props without levels of detail are drawn and lit on their own too.");
        }

        [TestMethod]
        public void PortalVisibility_ReenteringCellViaSecondPortal_TraversesPriorEntryPortalOutward()
        {
            // Camera at origin looking +Y; room A (0x0100) sees room B (0x0101) through wide near portal pA0 (y=2),
            // and also sees room C (0x0102) through narrow side portal pA1 (y=3), which links back into B via pC0 (y=4).
            // B's original entry portal pB0 points into room D (0x0103) (modeled as a distinct target for pB0 when entered from pB1).
            // First arrival at B uses wide view via entryPortal=0 (skipping pB0); second arrival via entryPortal=1 has a smaller view
            // strictly inside the first view and must still traverse pB0 to reach D.
            var view = Matrix4x4.CreateLookAt(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ);
            var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2f, 1f, 0.1f, 100f);
            var viewProj = view * proj;

            IndoorPortalPoly MakeQuadPortal(int portalIndex, ushort otherCell, int otherPortal, float x0, float x1, float y, float z0, float z1)
            {
                var verts = new[]
                {
                    new Vector3(x0, y, z0),
                    new Vector3(x1, y, z0),
                    new Vector3(x1, y, z1),
                    new Vector3(x0, y, z1)
                };
                var (n, d, c) = PortalVisibility.ComputePortalPlane(verts);
                return new IndoorPortalPoly
                {
                    PortalIndex = portalIndex,
                    OtherCellIndex = otherCell,
                    OtherPortalIndex = otherPortal,
                    ExactMatch = true,
                    OutgoingFromPositiveSide = Vector3.Dot(Vector3.Zero, n) + d >= 0f,
                    WorldVertices = verts,
                    PlaneNormal = n,
                    PlaneD = d,
                    Center = c
                };
            }

            var scene = new IndoorScene
            {
                RootCellId = 0x00010100u,
                BlockPrefix = 0x00010000u,
                Cells =
                {
                    [0x00010100u] = new IndoorCellData
                    {
                        CellId = 0x00010100u,
                        Portals =
                        {
                            MakeQuadPortal(0, 0x0101, 0, -2f, 2f, 2f, -2f, 2f),
                            MakeQuadPortal(1, 0x0102, 0, -1f, 1f, 3f, -1f, 1f)
                        }
                    },
                    [0x00010101u] = new IndoorCellData
                    {
                        CellId = 0x00010101u,
                        Portals =
                        {
                            MakeQuadPortal(0, 0x0103, 0, -0.5f, 0.5f, 5f, -0.5f, 0.5f)
                        }
                    },
                    [0x00010102u] = new IndoorCellData
                    {
                        CellId = 0x00010102u,
                        Portals =
                        {
                            MakeQuadPortal(1, 0x0101, 1, -0.8f, 0.8f, 4f, -0.8f, 0.8f)
                        }
                    },
                    [0x00010103u] = new IndoorCellData { CellId = 0x00010103u }
                }
            };

            var vis = PortalVisibility.Compute(scene, Vector3.Zero, in viewProj);
            Assert.IsTrue(vis.ContainsCell(0x00010101u), "Expected cell B to be visible.");
            Assert.IsTrue(vis.ContainsCell(0x00010102u), "Expected cell C to be visible.");
            Assert.IsTrue(vis.ContainsCell(0x00010103u), "Expected re-entry into B through portal 1 to traverse prior entry portal 0 into cell D.");
        }

        // Stock ground at Very High, High and Medium detail and in the distance, then sizes only custom dats have.
        [TestMethod]
        [DataRow(16, 8, 2)]
        [DataRow(8, 8, 2)]
        [DataRow(4, 8, 2)]
        [DataRow(2, 8, 2)]
        [DataRow(8, 8, 1)]
        [DataRow(16, 8, 4)]
        [DataRow(8, 4, 3)]
        public void TerrainBuilder_Tile_CopiesAsRetailDoes(int size, int width, int tiling)
        {
            var source = new uint[width * width];
            for (var i = 0; i < source.Length; i++)
                source[i] = (uint)i + 1;

            // retail: ImgTex::TileCSI, into a buffer with room for every tile
            var expected = new uint[(tiling * width + 1) * size + 2 * tiling * width];
            for (var across = 0; across < tiling; across++)
                for (var down = 0; down < tiling; down++)
                    for (var y = 0; y < width; y++)
                        for (var x = 0; x < width; x++)
                            expected[(down * width + y) * size + across * width + x] = source[y * width + x];

            var merged = new byte[size * size * 4];
            TerrainBuilder.Tile(merged, size, MemoryMarshal.AsBytes(source.AsSpan()).ToArray(), width, width, tiling);
            CollectionAssert.AreEqual(expected.AsSpan(0, size * size).ToArray(), MemoryMarshal.Cast<byte, uint>(merged).ToArray());
        }

        [TestMethod]
        public void TerrainBuilder_FiveEntryTextureShiftsAndEnvironmentDetail_AndIndoorStaticPropsSkipEnvDetail()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not present in workspace.");

            DatManager.Initialize(dats, keepOpen: true, loadCell: true);
            var terrain = new TerrainBuilder { TextureDetail = 4 };
            Assert.AreEqual(8, terrain.MergeSize, "5th ImageShift entry (8) should clamp merged size to minimum 8.");
            terrain.TextureDetail = 0;

            var textures = terrain.GetTextures();
            Assert.IsNotNull(textures.EnvironmentDetail);
            Assert.AreEqual(4f, textures.EnvironmentDetailTiling, 1e-4f);

            var objects = new ObjectBuilder(terrain);
            var buildings = objects.BuildBlockBuildings(0xA9, 0xB4, localToBlock: true);
            Assert.IsNotNull(buildings);
            var hasEnvCellDraw = false;
            var hasStaticPropDraw = false;
            var hasIndoorDynamic = false;
            foreach (var c in buildings.Cells.Values)
            {
                if (c.Draws.Exists(d => d.IsEnvCell && !d.IsBuilding))
                    hasEnvCellDraw = true;
                if (c.Draws.Exists(d => !d.IsEnvCell && !d.IsBuilding))
                    hasStaticPropDraw = true;
                foreach (var dyn in c.DynamicObjects)
                {
                    hasIndoorDynamic = true;
                    Assert.IsFalse(dyn.IsBuilding, "Indoor StaticObjects DynamicObjects must not carry IsBuilding detail flag.");
                }
            }
            Assert.IsTrue(hasEnvCellDraw, "Expected EnvCell geometry marked IsEnvCell.");
            Assert.IsTrue(hasStaticPropDraw || hasIndoorDynamic, "Expected indoor StaticObjects draws or dynamic props without IsEnvCell/IsBuilding detail flags.");
        }

        [TestMethod]
        public void PortalVisibility_ConvexPolygonRejectsDiagonalAabbLeakAndOrdersMultiPathCells()
        {
            // Portal 1 is a lower-left triangle in [-0.8..+0.8]^2; Portal 2 is an upper-right triangle whose AABB overlaps Portal 1's AABB
            // even though the two convex polygons are completely disjoint across the diagonal.
            var scene = new IndoorScene
            {
                RootCellId = 0x00660100,
                BlockPrefix = 0x00660000,
                RootSeenOutside = false,
                RootOrigin = Vector3.Zero
            };

            var room0 = new IndoorCellData { CellId = 0x00660100, Origin = Vector3.Zero };
            room0.Portals.Add(new IndoorPortalPoly
            {
                PortalIndex = 0,
                OtherCellIndex = 0x0101,
                OtherPortalIndex = 0,
                ExactMatch = true,
                OutgoingFromPositiveSide = true,
                WorldVertices = new[]
                {
                    new Vector3(-2f, 5f, -2f),
                    new Vector3(1.5f, 5f, -2f),
                    new Vector3(-2f, 5f, 1.5f)
                },
                PlaneNormal = -Vector3.UnitY,
                PlaneD = 5f,
                Center = new Vector3(-0.8f, 5f, -0.8f)
            });

            var room1 = new IndoorCellData { CellId = 0x00660101, Origin = new Vector3(0f, 7f, 0f) };
            room1.Portals.Add(new IndoorPortalPoly
            {
                PortalIndex = 1,
                OtherCellIndex = 0x0102,
                OtherPortalIndex = 0,
                ExactMatch = true,
                OutgoingFromPositiveSide = true,
                WorldVertices = new[]
                {
                    new Vector3(4f, 10f, 4f),
                    new Vector3(0.5f, 10f, 4f),
                    new Vector3(4f, 10f, 0.5f)
                },
                PlaneNormal = -Vector3.UnitY,
                PlaneD = 10f,
                Center = new Vector3(2.8f, 10f, 2.8f)
            });

            var room2 = new IndoorCellData { CellId = 0x00660102, Origin = new Vector3(0f, 12f, 0f) };
            scene.Cells[room0.CellId] = room0;
            scene.Cells[room1.CellId] = room1;
            scene.Cells[room2.CellId] = room2;

            var eye = Vector3.Zero;
            var viewProj = Matrix4x4.CreateLookAt(eye, new Vector3(0f, 1f, 0f), Vector3.UnitZ)
                * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2f, 1f, 0.1f, 100f);

            // Confirm their screen-space AABBs do overlap, proving an AABB-only clipper would falsely admit room2.
            var rect1 = PortalVisibility.ProjectPolygonNdc(room0.Portals[0].WorldVertices, in viewProj);
            var rect2 = PortalVisibility.ProjectPolygonNdc(room1.Portals[0].WorldVertices, in viewProj);
            Assert.IsFalse(rect1.Intersect(rect2).IsEmpty, "Test setup requires overlapping AABBs.");

            var vis = PortalVisibility.Compute(scene, eye, in viewProj);
            Assert.IsTrue(vis.ContainsCell(0x00660100u));
            Assert.IsTrue(vis.ContainsCell(0x00660101u));
            Assert.IsFalse(vis.ContainsCell(0x00660102u), "Convex polygon portal clipping must reject disjoint diagonal portals.");
        }

        [TestMethod]
        public void PortalVisibility_CollectShadowCells_AdmitsOnlyDoorwayStraddlingSpheres()
        {
            const uint Block = 0x00660000u;
            var room0 = new IndoorCellData { CellId = Block | 0x0100u };
            room0.Portals.Add(MakeQuadPortal(0, 0x0101, 0, true, true, -Vector3.UnitY,
                new Vector3(-1f, 5f, 0f), new Vector3(1f, 5f, 0f), new Vector3(1f, 5f, 2.5f), new Vector3(-1f, 5f, 2.5f)));
            var room1 = new IndoorCellData { CellId = Block | 0x0101u };
            var cells = new Dictionary<uint, IndoorCellData> { [room0.CellId] = room0, [room1.CellId] = room1 };
            var shadows = new List<uint>();

            // Straddling doorway at Y = 5 inside X in [-1, 1]: admitted into adjacent cell.
            PortalVisibility.CollectShadowCells(room0, cells, new Vector3(0f, 4.4f, 1f), 1.0f, shadows);
            Assert.AreEqual(1, shadows.Count);
            Assert.AreEqual(room1.CellId, shadows[0]);

            // Far from doorway plane: not admitted.
            PortalVisibility.CollectShadowCells(room0, cells, new Vector3(0f, 1.0f, 1f), 0.8f, shadows);
            Assert.AreEqual(0, shadows.Count);

            // Near the doorway plane (Y = 4.4) but beside the wall outside X in [-1, 1]: not admitted.
            PortalVisibility.CollectShadowCells(room0, cells, new Vector3(4.0f, 4.4f, 1f), 1.0f, shadows);
            Assert.AreEqual(0, shadows.Count);
        }

        [TestMethod]
        public void SkyBuilder_ResolveSetupScript_FindsWeatherDefaultScriptWhenDatsPresent()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not found in workspace.");

            if (DatManager.PortalDat == null || DatManager.CellDat == null)
                DatManager.Initialize(dats, true);

            var region = DatManager.PortalDat?.RegionDesc;
            Assert.IsNotNull(region);

            var foundWeatherScript = false;
            for (var dg = 0; dg < region.SkyInfo.DayGroups.Count && !foundWeatherScript; dg++)
            {
                foreach (var obj in region.SkyInfo.DayGroups[dg].SkyObjects)
                {
                    if ((obj.DefaultGFXObjectId & 0xFF000000u) == 0x02000000u)
                    {
                        var (scriptId, _, _) = SkyBuilder.ResolveSetupScript(obj.DefaultGFXObjectId);
                        if (scriptId != 0)
                        {
                            foundWeatherScript = true;
                            break;
                        }
                    }
                }
            }
            Assert.IsTrue(foundWeatherScript, "Expected at least one retail weather Setup sky object with a DefaultScript.");
        }

        [TestMethod]
        public void CursorResolver_MapsRetailStatesAndDecodesDatCursorTexture()
        {
            var peace = CursorResolver.ResolveState(false, false, CursorTargetMode.None, false, CursorCombatCategory.Peace);
            Assert.AreEqual(1u, peace.EnumId);
            Assert.AreEqual(0, peace.HotspotX);

            var meleeHover = CursorResolver.ResolveState(true, false, CursorTargetMode.None, false, CursorCombatCategory.MeleeOrMissile);
            Assert.AreEqual(4u, meleeHover.EnumId);

            var magic = CursorResolver.ResolveState(false, false, CursorTargetMode.None, false, CursorCombatCategory.Magic);
            Assert.AreEqual(5u, magic.EnumId);

            var useTargetValid = CursorResolver.ResolveState(true, false, CursorTargetMode.UseWithTarget, true, CursorCombatCategory.Peace);
            Assert.AreEqual(40u, useTargetValid.EnumId);
            Assert.AreEqual(14, useTargetValid.HotspotX);
            Assert.AreEqual(14, useTargetValid.HotspotY);

            var useTargetInvalid = CursorResolver.ResolveState(true, false, CursorTargetMode.UseWithTarget, false, CursorCombatCategory.Peace);
            Assert.AreEqual(41u, useTargetInvalid.EnumId);

            var busyHover = CursorResolver.ResolveState(true, true, CursorTargetMode.UseWithTarget, true, CursorCombatCategory.Magic);
            Assert.AreEqual(15u, busyHover.EnumId);

            var dats = FindDatsFolder();
            if (dats == null)
                return;

            if (DatManager.PortalDat == null)
                DatManager.Initialize(dats, true);

            var defaultTexId = CursorResolver.ResolveCursorTextureId(1u);
            Assert.AreEqual(0x06004D68u, defaultTexId, "Expected DidMapper 0x2500000F (UICURSOR) to resolve default cursor enum 1.");
            var (rgba, w, h) = CursorResolver.DecodeCursorRgba(defaultTexId);
            Assert.IsNotNull(rgba);
            Assert.IsTrue(w > 0 && h > 0 && rgba.Length == w * h * 4);
        }

        [TestMethod]
        public void DatPatchApplier_WritesCompressedRecordsPurgesAndAdvancesIteration()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "mag-acclient-ddd-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var portalPath = Path.Combine(tempDir, "client_portal.dat");
                var header = new DatDatabaseHeader
                {
                    BlockSize = 0x400,
                    DataSet = DatDatabaseType.Portal,
                    DataSubset = 1,
                    EnginePackVersion = 1,
                    GamePackVersion = 1
                };
                var keepBytes = new byte[] { 0x10, 0x20, 0x30, 0x40, 0x50 };
                var purgeBytes = new byte[] { 0xAA, 0xBB, 0xCC };
                using (var writer = new DatDatabaseWriter(portalPath, header))
                {
                    writer.Add(new DatFile { ObjectId = 0x06000001u, Iteration = 10 }, purgeBytes);
                    writer.Add(new DatFile { ObjectId = 0x06000002u, Iteration = 10 }, keepBytes);
                    writer.Add(new DatFile { ObjectId = Iteration.FILE_ID, Iteration = 10 }, new Iteration
                    {
                        TotalIterations = 10,
                        Ints = new Dictionary<int, int> { [1] = -10 }
                    });
                }

                var applier = new DatPatchApplier();
                var newRecordBytes = new byte[128];
                for (var i = 0; i < newRecordBytes.Length; i++)
                    newRecordBytes[i] = (byte)(i * 3);

                applier.StageBeginDDD(new (int, int, uint, IReadOnlyList<uint>, IReadOnlyList<uint>)[]
                {
                    (DatPatchApplier.PortalFileType, DatPatchApplier.PortalFileId, 11u, new[] { 0x06000003u }, new[] { 0x06000001u })
                });
                Assert.IsFalse(applier.IsBeginDddComplete);

                var compressed = DatPatchApplier.CompressPayload(newRecordBytes);
                Assert.IsTrue(applier.StageData(DatPatchApplier.PortalFileType, DatPatchApplier.PortalFileId, 0x06000003u, 11u, version: 3, isCompressed: true, compressed));
                Assert.IsTrue(applier.IsBeginDddComplete);

                var result = applier.ApplyToDatsFolder(tempDir, reopenDatManager: false);
                Assert.AreEqual(1, result.FilesUpdated);
                Assert.AreEqual(1, result.RecordsWritten);
                Assert.AreEqual(1, result.RecordsPurged);

                var reloaded = new DatDatabase(portalPath, keepOpen: false);
                Assert.AreEqual(11, reloaded.Iteration);
                Assert.AreEqual(3u << 16, reloaded.AllFiles[0x06000003u].BitFlags, "The record keeps the version it was sent with.");
                Assert.AreEqual(1u << 16, reloaded.AllFiles[Iteration.FILE_ID].BitFlags, "Retail refuses a dat whose iteration record has another version.");
                Assert.IsFalse(reloaded.AllFiles.ContainsKey(0x06000001u), "Purged record must be removed.");
                Assert.IsTrue(reloaded.AllFiles.ContainsKey(0x06000002u));
                Assert.IsTrue(reloaded.AllFiles.ContainsKey(0x06000003u));
                CollectionAssert.AreEqual(keepBytes, reloaded.GetReaderForFile(0x06000002u).Buffer);
                CollectionAssert.AreEqual(newRecordBytes, reloaded.GetReaderForFile(0x06000003u).Buffer);

                // Verify TrimFileCache bounds and clears parsed DAT cache cleanly while preserving subsequent reads.
                Assert.IsTrue(reloaded.FileCache.Count >= 1);
                Assert.AreEqual(0, reloaded.TrimFileCache(100));
                Assert.IsTrue(reloaded.TrimFileCache(0) >= 1);
                Assert.AreEqual(0, reloaded.FileCache.Count);
                Assert.AreEqual(11, reloaded.Iteration);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestMethod]
        public void DatPatchApplier_PurgesTheCellDatInPlace()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "mag-acclient-ddd-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var cellPath = Path.Combine(tempDir, "client_cell_1.dat");
                DatWriter.CreateEmpty(cellPath, DatContainerSpec.Cell);
                using (var writer = new DatWriter(cellPath))
                {
                    // purging any record of a landblock takes all of them
                    foreach (var id in new[] { 0xA9B40100u, 0xA9B40101u, 0xA9B4FFFEu, 0xA9B4FFFFu })
                        writer.Save(id, new byte[] { 1 });
                    writer.Save(0xA9B3FFFFu, new byte[] { 2 });
                    writer.Save(0xA9B5FFFFu, new byte[] { 2 });
                    // an iteration record stamped with its total, as a rewrite that did not follow retail left it
                    writer.Save(DatWriter.IterationRecordId, new byte[] { 0xD6, 3, 0, 0, 0x2A, 0xFC, 0xFF, 0xFF, 1, 0, 0, 0 }, 982, 1);
                }

                var applier = new DatPatchApplier();
                applier.StageBeginDDD(new (int, int, uint, IReadOnlyList<uint>, IReadOnlyList<uint>)[]
                {
                    (DatPatchApplier.CellFileType, DatPatchApplier.CellFileId, 983u, Array.Empty<uint>(), new[] { 0xA9B40101u })
                });
                Assert.IsTrue(applier.IsBeginDddComplete);

                var result = applier.ApplyToDatsFolder(tempDir, reopenDatManager: false);
                Assert.AreEqual(1, result.FilesUpdated);
                Assert.AreEqual(4, result.RecordsPurged);

                var reloaded = new CellDatDatabase(cellPath);
                Assert.AreEqual(983, reloaded.Iteration);
                CollectionAssert.AreEqual(new[] { 0xA9B3FFFFu, 0xA9B5FFFFu, Iteration.FILE_ID }, reloaded.AllFiles.Keys.Order().ToArray());
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestMethod]
        public void DatPatchApplier_KeepsWhatArrivedOfAPatchEndedEarly()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "mag-acclient-ddd-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var cellPath = Path.Combine(tempDir, "client_cell_1.dat");
                DatWriter.CreateEmpty(cellPath, DatContainerSpec.Cell);
                using (var writer = new DatWriter(cellPath))
                    writer.SaveIterationRecord(982);

                var applier = new DatPatchApplier();
                applier.StageBeginDDD(new (int, int, uint, IReadOnlyList<uint>, IReadOnlyList<uint>)[]
                {
                    (DatPatchApplier.CellFileType, DatPatchApplier.CellFileId, 983u, new[] { 0xA9B4FFFFu, 0xA9B5FFFFu }, Array.Empty<uint>()),
                    (DatPatchApplier.CellFileType, DatPatchApplier.CellFileId, 984u, new[] { 0xA9B6FFFFu }, Array.Empty<uint>())
                });
                foreach (var (id, iteration) in new[] { (0xA9B4FFFFu, 983u), (0xA9B6FFFFu, 984u) })
                    Assert.IsTrue(applier.StageData(DatPatchApplier.CellFileType, DatPatchApplier.CellFileId, id, iteration, version: 3, isCompressed: false, new byte[] { 1 }));

                applier.GiveUpOnMissing();
                Assert.AreEqual(2, applier.ApplyToDatsFolder(tempDir, reopenDatManager: false).RecordsWritten);

                var reloaded = new CellDatDatabase(cellPath);
                CollectionAssert.AreEqual(new[] { -982, 1, 984 }, reloaded.ReadFromDat<Iteration>(Iteration.FILE_ID).GetSet(), "The first iteration is not whole.");
                Assert.IsTrue(reloaded.Contains(0xA9B4FFFFu));
                Assert.IsTrue(reloaded.Contains(0xA9B6FFFFu));
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestMethod]
        [DataRow(DatPatchApplier.PortalFileType, DatPatchApplier.PortalFileId, 0x06000000u)]
        [DataRow(DatPatchApplier.CellFileType, DatPatchApplier.CellFileId, 0xA9B40100u)]
        public void DatPatchApplier_KeepsTheNewerRecordAndPurgesFirst(int fileType, int fileId, uint firstId)
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "mag-acclient-ddd-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var datPath = Path.Combine(tempDir, DatPatchApplier.ResolveDatFileName(fileType, fileId));
                uint older = firstId, newer = firstId + 1, unnumbered = firstId + 2, purged = firstId + 0x10000;
                DatWriter.CreateEmpty(datPath, fileId == DatPatchApplier.CellFileId ? DatContainerSpec.Cell : DatContainerSpec.Portal);
                using (var writer = new DatWriter(datPath))
                {
                    foreach (var id in new[] { older, newer, unnumbered, purged })
                        writer.Save(id, new byte[] { 1 }, 20);
                    writer.SaveIterationRecord(10);
                }

                var applier = new DatPatchApplier();
                applier.StageBeginDDD(new (int, int, uint, IReadOnlyList<uint>, IReadOnlyList<uint>)[]
                {
                    (fileType, fileId, 11u, new[] { older, newer, unnumbered, purged }, Array.Empty<uint>()),
                    (fileType, fileId, 13u, Array.Empty<uint>(), new[] { purged })
                });

                void Send(uint id, uint iteration, byte value) => applier.StageData(fileType, fileId, id, iteration, version: 2, isCompressed: false, new[] { value });
                Send(older, 11, 2);
                Send(newer, 22, 3);
                Send(newer, 21, 4);
                Send(unnumbered, 0, 5);
                Send(purged, 11, 6);
                Assert.IsTrue(applier.IsBeginDddComplete);
                applier.ApplyToDatsFolder(tempDir, reopenDatManager: false);

                var reloaded = new DatDatabase(datPath);
                byte Value(uint id) => reloaded.GetReaderForFile(id).Buffer[0];
                Assert.AreEqual(1, Value(older), "The dat's own record is newer.");
                Assert.AreEqual(3, Value(newer), "The one that came first is newer.");
                Assert.AreEqual(5, Value(unnumbered), "One without an iteration replaces any.");
                Assert.AreEqual(0u, reloaded.AllFiles[unnumbered].Iteration);
                Assert.AreEqual(6, Value(purged), "A purge comes before every write, even of an earlier iteration.");
                CollectionAssert.AreEqual(new[] { -11, 1, 13 }, reloaded.ReadFromDat<Iteration>(Iteration.FILE_ID).GetSet());

                Assert.ThrowsExactly<InvalidDataException>(() => applier.StageData(fileType, fileId, older, 14, version: 0x10000, isCompressed: false, new byte[] { 1 }));
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestMethod]
        public void DatPatchApplier_KeepsTheIterationRecordWhenACellPatchFails()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "mag-acclient-ddd-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var cellPath = Path.Combine(tempDir, "client_cell_1.dat");
                DatWriter.CreateEmpty(cellPath, DatContainerSpec.Cell);
                using (var writer = new DatWriter(cellPath))
                {
                    writer.Save(0xFFFF0000u, new byte[] { 1 });
                    writer.Save(0xFFFFFFFFu, new byte[] { 1 });
                    writer.SaveIterationRecord(982);
                }

                var applier = new DatPatchApplier();
                applier.StageBeginDDD(new (int, int, uint, IReadOnlyList<uint>, IReadOnlyList<uint>)[]
                {
                    (DatPatchApplier.CellFileType, DatPatchApplier.CellFileId, 983u, new[] { 0xA9B4FFFFu }, new[] { Iteration.FILE_ID })
                });
                // the writer refuses a record without data, after the purge
                applier.StageData(DatPatchApplier.CellFileType, DatPatchApplier.CellFileId, 0xA9B4FFFFu, 983u, version: 3, isCompressed: false, Array.Empty<byte>());
                Assert.ThrowsExactly<ArgumentException>(() => applier.ApplyToDatsFolder(tempDir, reopenDatManager: false));

                var reloaded = new CellDatDatabase(cellPath);
                Assert.AreEqual(982, reloaded.Iteration);
                CollectionAssert.AreEqual(new[] { Iteration.FILE_ID }, reloaded.AllFiles.Keys.ToArray());
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestMethod]
        public void CellDatDatabase_AwaitsALandblockUntilEveryPartArrives()
        {
            var cellPath = Path.Combine(Path.GetTempPath(), "mag-acclient-ddd-test-" + Guid.NewGuid().ToString("N") + ".dat");
            DatWriter.CreateEmpty(cellPath, DatContainerSpec.Cell);
            try
            {
                var cellDat = new CellDatDatabase(cellPath);
                Assert.IsFalse(cellDat.AwaitsLandblock(0xA9B4FFFFu), "Nothing is awaited where nothing downloads records.");

                var asked = new List<(DatFileType, uint)>();
                cellDat.RequestRecord = (type, id) =>
                {
                    asked.Add((type, id));
                    return true;
                };

                static byte[] Pack(FileType record)
                {
                    using var stream = new MemoryStream();
                    using (var writer = new BinaryWriter(stream))
                        record.Pack(writer);
                    return stream.ToArray();
                }

                Assert.IsTrue(cellDat.AwaitsLandblock(0xA9B4FFFFu));
                cellDat.AddRecord(0xA9B4FFFFu, Pack(new CellLandblock { HasObjects = true, Terrain = new List<ushort>(new ushort[81]), Height = new List<byte>(new byte[81]) }));
                Assert.IsTrue(cellDat.AwaitsLandblock(0xA9B4FFFFu));
                var hut = new BuildInfo { Portals = new List<CBldPortal> { new CBldPortal { OtherCellId = 0x100, StabList = new List<ushort> { 0x100 } } } };
                cellDat.AddRecord(0xA9B4FFFEu, Pack(new LandblockInfo { NumCells = 1, Buildings = new List<BuildInfo> { hut } }));
                Assert.IsTrue(cellDat.AwaitsLandblock(0xA9B4FFFFu));
                cellDat.AddRecord(0xA9B40100u, new byte[] { 0 });
                Assert.IsTrue(cellDat.HasLandblock(0xA9B4FFFFu));

                CollectionAssert.AreEqual(new[]
                {
                    (DatFileType.LandBlock, 0xA9B4FFFFu),
                    (DatFileType.LandBlockInfo, 0xA9B4FFFEu),
                    (DatFileType.EnvCell, 0xA9B40100u)
                }, asked);

                // outdoors only the rooms a building's portals name are awaited, indoors all of them
                asked.Clear();
                var house = new BuildInfo { Portals = new List<CBldPortal> { new CBldPortal { OtherCellId = 0x101, StabList = new List<ushort> { 0x101 } } } };
                cellDat.AddRecord(0xAAB4FFFFu, Pack(new CellLandblock { HasObjects = true, Terrain = new List<ushort>(new ushort[81]), Height = new List<byte>(new byte[81]) }));
                cellDat.AddRecord(0xAAB4FFFEu, Pack(new LandblockInfo { NumCells = 3, Buildings = new List<BuildInfo> { house } }));
                Assert.IsTrue(cellDat.AwaitsLandblock(0xAAB4FFFFu));
                cellDat.AddRecord(0xAAB40101u, new byte[] { 0 });
                Assert.IsTrue(cellDat.IsWhole(0xAAB4FFFFu));
                Assert.IsTrue(cellDat.AwaitsLandblock(0xAAB40101u));
                CollectionAssert.AreEquivalent(new[] { 0xAAB40101u, 0xAAB40100u, 0xAAB40102u }, asked.ConvertAll(a => a.Item2).Distinct().ToArray());

                cellDat.RequestRecord = (type, id) => false;
                cellDat.AddRecord(0xABB4FFFFu, Pack(new CellLandblock { HasObjects = true, Terrain = new List<ushort>(new ushort[81]), Height = new List<byte>(new byte[81]) }));
                Assert.IsFalse(cellDat.HasLandblock(0xABB4FFFFu), "A landblock whose info was given up is not loaded.");
                Assert.IsFalse(cellDat.HasLandblock(0xA9B5FFFFu), "A record given up is not awaited, and the landblock is still not there.");
                Assert.IsFalse(cellDat.IsWhole(0xA9B5FFFFu));

                // one that was given up is asked for again the next time
                cellDat.RequestRecord = (type, id) => true;
                Assert.IsTrue(cellDat.AwaitsLandblock(0xA9B5FFFFu));
            }
            finally
            {
                File.Delete(cellPath);
            }
        }

        [TestMethod]
        public void DatPatchApplier_ReplacesNoDatWhenOneIsHeldElsewhere()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "mag-acclient-ddd-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                foreach (var name in new[] { "client_portal.dat", "client_local_English.dat" })
                    using (var writer = new DatDatabaseWriter(Path.Combine(tempDir, name), new DatDatabaseHeader { BlockSize = 0x400, DataSubset = 1 }))
                        writer.Add(new DatFile { ObjectId = 0x06000001u, Iteration = 10 }, new byte[] { 1 });

                var portalBefore = File.ReadAllBytes(Path.Combine(tempDir, "client_portal.dat"));
                var applier = new DatPatchApplier();
                applier.StageData(DatPatchApplier.PortalFileType, DatPatchApplier.PortalFileId, 0x06000002u, 11u, version: 3, isCompressed: false, new byte[] { 2 });
                applier.StageData(DatPatchApplier.LanguageFileType, DatPatchApplier.LanguageFileId, 0x06000002u, 11u, version: 3, isCompressed: false, new byte[] { 2 });

                using (new FileStream(Path.Combine(tempDir, "client_local_English.dat"), FileMode.Open, FileAccess.Read, FileShare.Read))
                    Assert.ThrowsExactly<IOException>(() => applier.ApplyToDatsFolder(tempDir, reopenDatManager: false));

                CollectionAssert.AreEqual(portalBefore, File.ReadAllBytes(Path.Combine(tempDir, "client_portal.dat")));
                Assert.AreEqual(0, Directory.GetFiles(tempDir, "*.tmp").Length);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestMethod]
        public void DatPatchApplier_ReplacesTheOpenDatsInSteps()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "mag-acclient-ddd-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var portalPath = Path.Combine(tempDir, "client_portal.dat");
            var cellPath = Path.Combine(tempDir, "client_cell_1.dat");
            try
            {
                foreach (var (path, spec) in new[] { (portalPath, DatContainerSpec.Portal), (cellPath, DatContainerSpec.Cell) })
                {
                    DatWriter.CreateEmpty(path, spec);
                    using var writer = new DatWriter(path);
                    writer.Save(0x06000001u, new byte[] { 1 });
                    writer.SaveIterationRecord(10);
                }
                DatPatchApplier.OpenDats(tempDir);

                static DatPatchApplier Stage()
                {
                    var applier = new DatPatchApplier();
                    applier.StageBeginDDD(new (int, int, uint, IReadOnlyList<uint>, IReadOnlyList<uint>)[]
                    {
                        (DatPatchApplier.PortalFileType, DatPatchApplier.PortalFileId, 11u, new[] { 0x06000002u }, Array.Empty<uint>()),
                        (DatPatchApplier.CellFileType, DatPatchApplier.CellFileId, 11u, new[] { 0xA9B4FFFFu }, Array.Empty<uint>())
                    });
                    applier.StageData(DatPatchApplier.PortalFileType, DatPatchApplier.PortalFileId, 0x06000002u, 11u, version: 3, isCompressed: false, new byte[] { 2 });
                    applier.StageData(DatPatchApplier.CellFileType, DatPatchApplier.CellFileId, 0xA9B4FFFFu, 11u, version: 3, isCompressed: false, new byte[] { 3 });
                    return applier;
                }

                // a cell dat held elsewhere stops the patch, and the dats stay as they were
                var held = Stage();
                held.WriteCopies(tempDir);
                using (new FileStream(cellPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    Assert.ThrowsExactly<IOException>(() => held.SwapIn());
                Assert.AreEqual(10, DatManager.PortalDat.Iteration);
                Assert.AreEqual(10, DatManager.CellDat.Iteration);
                Assert.AreEqual(0, Directory.GetFiles(tempDir, "*.tmp").Length);

                var applier = Stage();
                var portalBefore = DatManager.PortalDat;
                applier.WriteCopies(tempDir);
                Assert.AreSame(portalBefore, DatManager.PortalDat);
                CollectionAssert.AreEqual(new byte[] { 1 }, DatManager.PortalDat.GetReaderForFile(0x06000001u).Buffer);

                applier.SwapIn();
                Assert.AreEqual(portalPath, DatManager.PortalDat.FilePath);
                Assert.AreEqual(11, DatManager.PortalDat.Iteration);
                CollectionAssert.AreEqual(new byte[] { 1 }, DatManager.PortalDat.GetReaderForFile(0x06000001u).Buffer);
                CollectionAssert.AreEqual(new byte[] { 2 }, DatManager.PortalDat.GetReaderForFile(0x06000002u).Buffer);
                Assert.IsNull(DatManager.CellDat);

                // one opened elsewhere since then stops the write, and the dat is opened again as it was
                using (new FileStream(cellPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    Assert.ThrowsExactly<IOException>(() => applier.PatchCellDat());
                Assert.AreEqual(10, DatManager.CellDat.Iteration);

                DatManager.RemoveCellDat();
                Assert.AreEqual(2, applier.PatchCellDat().FilesUpdated);
                Assert.AreEqual(11, DatManager.CellDat.Iteration);
                CollectionAssert.AreEqual(new byte[] { 3 }, DatManager.CellDat.GetReaderForFile(0xA9B4FFFFu).Buffer);
                Assert.IsFalse(applier.HasPendingChanges);
                Assert.AreEqual(0, Directory.GetFiles(tempDir, "*.tmp").Length);
            }
            finally
            {
                DatManager.CloseAll();
                if (FindDatsFolder() is { } dats)
                    DatManager.Initialize(dats, true);
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestMethod]
        public void OpenDats_FinishesAWriteCutShortInAnyDat()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "mag-acclient-ddd-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var paths = new[] { "client_cell_1.dat", "client_portal.dat", "client_highres.dat", "client_local_English.dat" }.Select(name => Path.Combine(tempDir, name)).ToArray();
            try
            {
                foreach (var path in paths)
                {
                    DatWriter.CreateEmpty(path, DatContainerSpec.Portal);
                    using (var writer = new DatWriter(path))
                    {
                        writer.Save(0x06000001u, new byte[] { 1 });
                        writer.SaveIterationRecord(10);
                    }

                    // the journal of a delete, whose node is the root
                    using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
                    using var reader = new BinaryReader(file);
                    file.Position = 0x140 + 0x20;
                    var root = reader.ReadUInt32();
                    file.Position = 0x100;
                    file.WriteByte(2);
                    file.Position = 0x105;
                    foreach (var field in new[] { 0x06000001u, root, 0u })
                        file.Write(BitConverter.GetBytes(field));
                }

                DatPatchApplier.OpenDats(tempDir);
                foreach (var path in paths)
                    Assert.IsFalse(DatWriter.HasPendingTransaction(path), path);
                foreach (var dat in new DatDatabase[] { DatManager.CellDat, DatManager.PortalDat, DatManager.HighResDat, DatManager.LanguageDat })
                    Assert.IsFalse(dat.Contains(0x06000001u), dat.FilePath);
            }
            finally
            {
                DatManager.CloseAll();
                if (FindDatsFolder() is { } dats)
                    DatManager.Initialize(dats, true);
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestMethod]
        public void ObjectBuilder_TrimAndClearTransientCaches_BoundsCachedMeshes()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not found in workspace.");

            if (DatManager.PortalDat == null || DatManager.CellDat == null)
                DatManager.Initialize(dats, true);

            var terrain = new TerrainBuilder();
            var builder = new ObjectBuilder(terrain);
            _ = builder.BuildBlockPayload(0xA9, 0xB4, localToBlock: false).Draws;
            Assert.IsTrue(builder.CachedGfxMeshCount > 0);

            builder.TrimCaches(maxCustomSurfaces: 0, maxGfxMeshes: 1);
            Assert.AreEqual(0, builder.CachedGfxMeshCount);
            Assert.AreEqual(0, builder.CachedCustomSurfaceCount);

            _ = builder.BuildBlockPayload(0xA9, 0xB4, localToBlock: false).Draws;
            Assert.IsTrue(builder.CachedGfxMeshCount > 0);
            builder.ClearTransientCaches();
            Assert.AreEqual(0, builder.CachedGfxMeshCount);
            Assert.AreEqual(0, builder.CachedEnvironmentCount);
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

        [TestMethod]
        public void PortalVisibility_ComputeFromOutdoorPortal_CullsSubPixelOpeningAndReusesResult()
        {
            var cellId = 0xA9B40100u;
            var cells = new Dictionary<uint, IndoorCellData>
            {
                [cellId] = new IndoorCellData { CellId = cellId }
            };
            var view = Matrix4x4.CreateLookAt(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ);
            var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, 16f / 9f, 0.1f, 2000f);
            var viewProj = view * proj;

            var nearPortal = new OutdoorBuildingPortal
            {
                OtherCellId = cellId,
                OtherPortalIndex = 0,
                WorldVertices = new[]
                {
                    new Vector3(-1f, 10f, -1f),
                    new Vector3(1f, 10f, -1f),
                    new Vector3(1f, 10f, 1f),
                    new Vector3(-1f, 10f, 1f)
                }
            };
            var tinyFarPortal = new OutdoorBuildingPortal
            {
                OtherCellId = cellId,
                OtherPortalIndex = 0,
                WorldVertices = new[]
                {
                    new Vector3(-0.05f, 1500f, -0.05f),
                    new Vector3(0.05f, 1500f, -0.05f),
                    new Vector3(0.05f, 1500f, 0.05f),
                    new Vector3(-0.05f, 1500f, 0.05f)
                }
            };

            var reusable = new PortalVisibilityResult();
            Assert.IsTrue(PortalVisibility.ComputeFromOutdoorPortal(cells, 0xA9B40000u, nearPortal, Vector3.Zero, in viewProj, 1280, 720, reusable, out var nearClip));
            Assert.AreEqual(1, reusable.VisibleCells.Count);
            Assert.IsFalse(nearClip.IsEmpty);

            Assert.IsFalse(PortalVisibility.ComputeFromOutdoorPortal(cells, 0xA9B40000u, tinyFarPortal, Vector3.Zero, in viewProj, 1280, 720, reusable, out _));
            Assert.AreEqual(0, reusable.VisibleCells.Count);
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
