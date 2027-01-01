using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.Entity.Enum;
using ACE.Physics.Common;
using System.Linq;

namespace Mag_ACClient.Physics.Tests
{
    [TestClass]
    public class PhysicsTests
    {
        [AssemblyInitialize]
        public static void AssemblyInitialize(TestContext context) =>
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        private sealed class FakeWorld : IWorldCollision
        {
            public Func<int, int, float, float, GroundSample> GroundFunc { get; set; } = (_, _, _, _) => new GroundSample { Height = 0f, Normal = Vector3.UnitZ };
            public Func<uint, Vector3, float, List<SphereHit>> IndoorFunc { get; set; } = (_, _, _) => new List<SphereHit>();
            public float? RaycastHitFraction { get; set; }

            public GroundSample SampleGround(int blockX, int blockY, float localX, float localY) => GroundFunc(blockX, blockY, localX, localY);
            public uint ResolveCell(uint currentCellId, Vector3 origin, float radius) => currentCellId;
            public List<SphereHit> CollideIndoorSphere(uint cellId, Vector3 origin, float radius) => IndoorFunc(cellId, origin, radius);

            public bool RaycastWorld(uint startCellId, Vector3 from, Vector3 to, float radius, out float hitFraction)
            {
                if (RaycastHitFraction.HasValue)
                {
                    hitFraction = RaycastHitFraction.Value;
                    return true;
                }
                hitFraction = 1f;
                return false;
            }
        }

        [TestMethod]
        public void MovementRules_MatchesRetailRunRateAndJumpFormulas()
        {
            // Skill 0 -> 4/4 = 1.0; Skill 200 -> (0.5 * 11 + 4) / 4 = 2.375; Skill 800 -> hardcoded 4.5 spike.
            Assert.AreEqual(1.0f, MovementRules.GetRunRate(0f, 0), 1e-5f);
            Assert.AreEqual(2.375f, MovementRules.GetRunRate(0f, 200), 1e-5f);
            Assert.AreEqual(4.5f, MovementRules.GetRunRate(0f, 800), 1e-5f);
            // Overburdened (load >= 2.0): loadMod = 0 -> base 1.0 run rate.
            Assert.AreEqual(1.0f, MovementRules.GetRunRate(2.0f, 300), 1e-5f);

            // Minimum jump height floor is 0.35 m -> sqrt(0.35 * 19.6) = 2.61916 m/s.
            Assert.AreEqual(0.35, MovementRules.GetJumpHeight(0f, 0, 0.001f), 1e-6);
            Assert.AreEqual(MathF.Sqrt(0.35f * 19.6f), MovementRules.GetJumpVelocity(0f, 0, 0.001f), 1e-4f);
            Assert.AreEqual(14, MovementRules.GetJumpStaminaCost(1.0f, 1.0f));

            // Diagonal run+strafe clamped to 4.0 * runRate.
            var (fwd, strafe, omega) = MovementRules.ComputeLocalSpeeds(1, 1, 1, running: true, runRate: 3.0f);
            Assert.AreEqual(12.0f, MathF.Sqrt(fwd * fwd + strafe * strafe), 1e-4f);
            Assert.AreEqual(-2.25f, omega, 1e-4f);
        }

        [TestMethod]
        public void WrapOutdoorCell_CrossesLandblockBoundaries()
        {
            var startCell = 0xA9B40001u;
            var (cell, origin) = DatWorldCollision.WrapOutdoorCell(startCell, new Vector3(195f, -5f, 10f));
            Assert.AreEqual(0xAAu, cell >> 24);
            Assert.AreEqual(0xB3u, cell >> 16 & 0xFF);
            Assert.AreEqual(3f, origin.X, 1e-4f);
            Assert.AreEqual(187f, origin.Y, 1e-4f);
            // cx = 0, cy = 7 -> lcell = 1 + 0*8 + 7 = 8.
            Assert.AreEqual(8u, cell & 0xFFFFu);
        }

        [TestMethod]
        public void PhysicsBody_FallsUnderGravityAndLandsOnGround()
        {
            var world = new FakeWorld();
            var body = new PhysicsBody();
            body.Teleport(0xA9B40001u, new Vector3(50, 50, 4.9f), Quaternion.Identity, grounded: false);

            // Step 0.5 s: still airborne; step another 1.0 s: lands cleanly at z = 0.
            body.Step(0.5f, world);
            Assert.IsFalse(body.OnWalkable);
            Assert.IsTrue(body.Origin.Z > 0f && body.Origin.Z < 4.9f);

            body.Step(1.0f, world);
            Assert.IsTrue(body.OnWalkable);
            Assert.IsTrue(body.InContact);
            Assert.AreEqual(0f, body.Origin.Z, 1e-4f);
            Assert.AreEqual(0f, body.Velocity.Z, 1e-4f);
        }

        [TestMethod]
        public void PhysicsBody_FrictionDecaysAndZeroesSmallVelocity()
        {
            var world = new FakeWorld();
            var body = new PhysicsBody();
            body.Teleport(0xA9B40001u, new Vector3(50, 50, 0), Quaternion.Identity, grounded: true);
            body.Velocity = new Vector3(0, 2f, 0);

            body.Step(1.0f, world);
            // After 1s with friction 0.95, 2 * 0.05 = 0.1 < SmallVelocity (0.25) -> zeroed.
            Assert.AreEqual(0f, body.Velocity.Y, 1e-5f);
        }

        [TestMethod]
        public void PhysicsBody_BlocksEntirelyWaterAndSteepCliffs()
        {
            var world = new FakeWorld
            {
                GroundFunc = (_, _, x, y) => y > 55f
                    ? new GroundSample { Height = 0f, Normal = Vector3.UnitZ, Water = WaterType.EntirelyWater, WaterDepth = PhysicsConstants.WaterDepthEntirely, LandblockEntirelyWater = true }
                    : new GroundSample { Height = 0f, Normal = Vector3.UnitZ }
            };

            var body = new PhysicsBody();
            body.Teleport(0xA9B40001u, new Vector3(50, 54.5f, 0), Quaternion.Identity, grounded: true);
            body.Step(0.5f, world, new Vector3(0, 4f, 0));
            // Must never cross into the EntirelyWater landblock at y > 55.
            Assert.IsTrue(body.Origin.Y <= 55.0f);
        }

        [TestMethod]
        public void PhysicsBody_ResolvesIndoorFloorAndWallSpheres()
        {
            var world = new FakeWorld
            {
                IndoorFunc = (_, center, radius) =>
                {
                    var hits = new List<SphereHit>();
                    if (center.Z < radius)
                        hits.Add(new SphereHit { Hit = true, Normal = Vector3.UnitZ, Penetration = radius - center.Z });
                    if (center.X > 5f - radius)
                        hits.Add(new SphereHit { Hit = true, Normal = -Vector3.UnitX, Penetration = center.X - (5f - radius) });
                    return hits;
                }
            };

            var body = new PhysicsBody();
            body.Teleport(0x00660100u, new Vector3(4.5f, 0f, 0f), Quaternion.Identity, grounded: true);
            body.Step(0.2f, world, new Vector3(5f, 0f, 0f));
            Assert.IsTrue(body.OnWalkable);
            Assert.IsTrue(body.Origin.X <= 5f - body.Radius + 1e-3f);
        }

        [TestMethod]
        public void FollowCamera_PullsInOnWallHitAndTogglesFirstPerson()
        {
            var world = new FakeWorld { RaycastHitFraction = 0.5f };
            var body = new PhysicsBody();
            body.Teleport(0xA9B40001u, new Vector3(50, 50, 0), Quaternion.Identity, grounded: true);

            var cam = new FollowCamera();
            cam.Update(body, world, 0f);
            var pivot = body.WorldOrigin + FollowCamera.PivotOffset;
            Assert.AreEqual(FollowCamera.DefaultThirdPersonOffset.Length() * 0.5f, Vector3.Distance(cam.Position, pivot), 1e-3f);

            cam.EnterInHead();
            world.RaycastHitFraction = 1f;
            cam.Update(body, world, 0.016f);
            Assert.AreEqual(FollowCamera.InHeadOffset.Y, Vector3.Distance(cam.Position, pivot), 1e-3f);
            Assert.IsTrue(cam.HideLocalRig);
        }

        [TestMethod]
        public void FollowCamera_UsesRetailStiffnessCollisionOrderModesAndZoom()
        {
            var body = new PhysicsBody();
            body.Teleport(0xA9B40001u, new Vector3(50, 50, 0), Quaternion.Identity, grounded: true);

            // Retail stiffness blend is min(1, 10 * 0.45 * dt) = 0.15 at 30 Hz (dt = 1/30).
            var cam = new FollowCamera();
            cam.Reseed(body); // starts at player origin
            cam.Update(body, null, 1f / 30f);
            var pivot = body.WorldOrigin + FollowCamera.PivotOffset;
            var sought = pivot + FollowCamera.DefaultThirdPersonOffset;
            var expected = Vector3.Lerp(body.WorldOrigin, sought, 0.15f);
            Assert.AreEqual(expected.X, cam.Position.X, 1e-3f);
            Assert.AreEqual(expected.Y, cam.Position.Y, 1e-3f);
            Assert.AreEqual(expected.Z, cam.Position.Z, 1e-3f);

            // Collision resolves AFTER interpolation so the realized position never exceeds hitFrac.
            var wallWorld = new FakeWorld { RaycastHitFraction = 0.05f };
            cam.Update(body, wallWorld, 1f / 30f);
            Assert.IsTrue(cam.DistanceToPivot <= FollowCamera.LocalRigHideDistance);
            Assert.IsTrue(cam.HideLocalRig);

            // LookDown mode places camera above the player (~3.63 m above origin) looking down, and restores previous mode.
            cam.ResetToDefault();
            cam.ToggleLookDown();
            Assert.AreEqual(CameraMode.LookDown, cam.Mode);
            cam.Update(body, null, 0f);
            Assert.IsTrue(cam.Position.Z > body.WorldOrigin.Z + 3.0f, "LookDown must lift camera above player in the downward view frame.");
            cam.ToggleLookDown();
            Assert.AreEqual(CameraMode.Follow, cam.Mode);

            // Zooming stops short of MinDistance without entering first person; zooming out of first person goes to the close follow view.
            for (var i = 0; i < 40; i++)
                cam.Zoom(-1f);
            Assert.IsFalse(cam.FirstPerson);
            Assert.IsTrue(cam.Offset.Length() >= FollowCamera.MinDistance && cam.Offset.Length() < FollowCamera.MinDistance / 0.8f);
            cam.EnterInHead();
            Assert.IsTrue(cam.FirstPerson);
            cam.Zoom(1f);
            Assert.IsFalse(cam.FirstPerson);
            Assert.AreEqual(FollowCamera.CloseFollowOffset, cam.Offset);
        }

        [TestMethod]
        public void FollowCamera_MapModeAndAlignToSlopeAdjustCamera()
        {
            var body = new PhysicsBody();
            body.Teleport(0xA9B40001u, new Vector3(50, 50, 0), Quaternion.Identity, grounded: true);

            // MapMode lifts the camera high overhead and restores the previous mode on second toggle.
            var cam = new FollowCamera();
            cam.ToggleMapMode();
            Assert.AreEqual(CameraMode.MapMode, cam.Mode);
            cam.Update(body, null, 0f);
            Assert.IsTrue(cam.Position.Z > body.WorldOrigin.Z + 12f, "MapMode should pull straight up overhead.");
            cam.ToggleMapMode();
            Assert.AreEqual(CameraMode.Follow, cam.Mode);

            // AlignToSlope pitches camera along uphill/downhill terrain when enabled, and stays flat when disabled.
            var normal = Vector3.Normalize(new Vector3(0f, -0.5f, 1f));
            var flatCam = new FollowCamera { AlignToSlope = false };
            var slopeCam = new FollowCamera { AlignToSlope = true };
            body.SyncFromWorld(0xA9B40001u, new Vector3(50f, 50f, 0f), Quaternion.Identity, grounded: true, normal, new Vector3(0.5f, 4f, 2f));
            for (var i = 0; i < 30; i++)
            {
                flatCam.Update(body, null, 0.05f);
                slopeCam.Update(body, null, 0.05f);
            }
            // Facing +Y uphill: pitch goes positive so the behind-player camera drops lower in Z to look up the hill.
            Assert.IsTrue(slopeCam.Position.Z < flatCam.Position.Z - 0.5f,
                $"Expected uphill AlignToSlope to tilt camera upward (lower behind-player Z); flatZ={flatCam.Position.Z}, slopeZ={slopeCam.Position.Z}");
        }

        [TestMethod]
        public void FollowCamera_AlignToSlope_StaysLevelWhileStandingStill()
        {
            var body = new PhysicsBody();
            var normal = Vector3.Normalize(new Vector3(0f, -0.5f, 1f));
            body.SyncFromWorld(0xC98C0018u, new Vector3(68f, 180f, 22f), Quaternion.Identity, grounded: true, contactPlaneNormal: normal);

            var flatCam = new FollowCamera { AlignToSlope = false };
            var slopeCam = new FollowCamera { AlignToSlope = true };
            for (var i = 0; i < 30; i++)
            {
                flatCam.Update(body, null, 0.05f);
                slopeCam.Update(body, null, 0.05f);
            }

            Assert.AreEqual(flatCam.Position.Z, slopeCam.Position.Z, 1e-3f, "A still player on a slope leaves the camera level.");

            Vector3 capturedPivot = default;
            var cam = new FollowCamera
            {
                CustomViewerSweep = (Vector3 pivot, Vector3 sought, Quaternion _, float _, out Vector3 realized, out uint cellId) =>
                {
                    capturedPivot = pivot;
                    realized = Vector3.Lerp(pivot, sought, 0.75f);
                    cellId = 0xA9B4001Cu;
                    return true;
                }
            };

            cam.Update(body, null, 0f);
            Assert.AreEqual(0xA9B4001Cu, cam.ViewerCellId);
            Assert.AreEqual(body.WorldOrigin.Z + FollowCamera.PivotOffset.Z, capturedPivot.Z, 1e-4f);
            Assert.AreEqual(FollowCamera.DefaultThirdPersonOffset.Length() * 0.75f, cam.DistanceToPivot, 1e-3f);
        }

        [TestMethod]
        public void ClientWorld_AStaticTakesTheSizeItsDefaultScriptSets()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("EoR Dats folder was not found.");

            EnsureDatsInitialized(dats);
            var world = new PhysicsWorld(new PhysicsData(DatManager.PortalDat, DatManager.CellDat), PhysicsRole.Client);
            world.CreateLandblock(0x5655FFFFu).PostInit();

            // The one placed static whose DefaultScript has a scale hook.
            var cell = (EnvCell)world.GetLandCell(0x5655010Du);
            Assert.AreEqual(2f, cell.StaticObjects.Single().Scale);
        }

        [TestMethod]
        public void DatWorldCollision_ResolvesIndoorCellsBspWallsAndViewerSweep()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("EoR Dats folder was not found.");

            EnsureDatsInitialized(dats);
            var collision = new DatWorldCollision();

            // Outdoor Holtburg hill sample and cell lookup.
            var sample = collision.SampleGround(0xA9, 0xB4, 96f, 96f);
            Assert.AreEqual(80f, sample.Height, 0.1f);
            var outdoorCell = collision.ResolveCell(0xA9B40024u, new Vector3(96f, 93.25f, 82.33f), 0.3f);
            Assert.AreEqual(0xA9B4u, outdoorCell >> 16);
            Assert.IsFalse(DatWorldCollision.IsIndoor(outdoorCell));

            // Indoor dungeon 0x00660100: room PhysicsBSP walls clip a 40 m viewer sweep.
            var clipped = collision.SweepViewer(
                0x00660100u,
                new Vector3(0f, 0f, 1.5f),
                new Vector3(40f, 0f, 1.5f),
                Quaternion.Identity,
                PhysicsConstants.ViewerSphereRadius,
                out var realizedLocal,
                out var realizedCell);
            Assert.IsTrue(clipped, "Viewer sweep across 40 m in dungeon 0x00660100 must clip against room geometry.");
            Assert.IsTrue(realizedLocal.X < 40f);
            Assert.IsTrue(DatWorldCollision.IsIndoor(realizedCell));
        }

        [TestMethod]
        public void FollowCamera_UsesSmoothedOrientationWithoutSnappingForwardToPivot()
        {
            var body = new PhysicsBody();
            body.Teleport(0xA9B40001u, new Vector3(50f, 50f, 0f), Quaternion.Identity, grounded: true);

            var cam = new FollowCamera();
            cam.Update(body, null, 0f);
            var initialForward = cam.Forward;

            // Step player straight ahead (+Y) without turning: Forward must stay steady rather than pitching up/down toward the jumped pivot.
            body.SyncFromWorld(0xA9B40001u, new Vector3(50f, 50.3f, 0f), Quaternion.Identity, grounded: true);
            cam.Update(body, null, 1f / 60f);
            Assert.AreEqual(initialForward.X, cam.Forward.X, 1e-4f);
            Assert.AreEqual(initialForward.Y, cam.Forward.Y, 1e-4f);
            Assert.AreEqual(initialForward.Z, cam.Forward.Z, 1e-4f);

            // Rotate player 90 deg left: Forward must slerp smoothly toward the new heading instead of snapping immediately.
            body.SyncFromWorld(0xA9B40001u, new Vector3(50f, 50.3f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI * 0.5f), grounded: true);
            cam.Update(body, null, 1f / 60f);
            Assert.IsTrue(cam.Forward.X < -0.02f && cam.Forward.Y > 0.7f, $"Expected smooth partial turn, got {cam.Forward}");
        }

        [TestMethod]
        public void FollowCamera_MaintainsExactIdleStabilityAndSettleDeadbandAtLargeBlockCoords()
        {
            var body = new PhysicsBody();
            body.Teleport(0xFEFE002Au, new Vector3(128.489136f, 34.856640f, 94.005005f), Quaternion.Normalize(new Quaternion(0f, 0f, -0.795045f, 0.606551f)), grounded: true);

            var cam = new FollowCamera
            {
                LocalViewerSweep = (uint pivotCell, Vector3 _, Vector3 soughtLocal, Quaternion _, float _, out Vector3 realizedLocal, out uint realizedCell) =>
                {
                    realizedLocal = soughtLocal;
                    realizedCell = pivotCell;
                    return true;
                }
            };

            cam.Update(body, null, 0f);
            var baselineLocal = cam.LocalPosition;
            var baselineForward = cam.Forward;

            for (var i = 0; i < 60; i++)
            {
                cam.Update(body, null, 1f / 60f);
                Assert.AreEqual(baselineLocal, cam.LocalPosition, $"Idle camera local position drifted at frame {i}.");
                Assert.AreEqual(baselineForward, cam.Forward, $"Idle camera forward drifted at frame {i}.");
            }

            // Sub-millimeter perturbation below retail SETTLE_DISTANCE must hold camera exactly steady.
            body.SyncFromWorld(0xFEFE002Au, body.Origin + new Vector3(0.0001f, 0f, 0f), body.Orientation, grounded: true);
            cam.Update(body, null, 1f / 60f);
            Assert.AreEqual(baselineLocal, cam.LocalPosition);
        }

        [TestMethod]
        [DataRow(1f / 30f)]
        [DataRow(1f / 60f)]
        [DataRow(1f / 100f)]
        [DataRow(1f / 144f)]
        public void FollowCamera_StaysPutAgainstAWallAtAnyFrameRate(float dt)
        {
            var body = new PhysicsBody();
            body.Teleport(0x536102EAu, new Vector3(159f, -118.5f, 0.005f), Quaternion.Identity, grounded: true);

            // measured at this place: a sweep of up to 0.44 m ends where it was sent, a longer one stops at 0.3 m
            var cam = new FollowCamera
            {
                LocalViewerSweep = (uint pivotCell, Vector3 pivotLocal, Vector3 soughtLocal, Quaternion _, float _, out Vector3 realizedLocal, out uint realizedCell) =>
                {
                    var sweep = soughtLocal - pivotLocal;
                    realizedLocal = sweep.Length() < 0.45f ? soughtLocal : pivotLocal + Vector3.Normalize(sweep) * 0.3f;
                    realizedCell = pivotCell;
                    return true;
                }
            };

            cam.Update(body, null, 0f);
            for (var i = 0; i < 300; i++)
            {
                cam.Update(body, null, dt);
                Assert.AreEqual(0.3f, cam.DistanceToPivot, 1e-3f, $"frame {i}");
            }
        }

        [TestMethod]
        [DataRow(60)]
        [DataRow(150)]
        public void FollowCamera_FollowsATurnAlongAWallAtRetailsPace(int framesPerSecond)
        {
            var retail = TurnAlongWall(30);
            var ours = TurnAlongWall(framesPerSecond);
            Assert.IsTrue(retail is > 0.2f and < 0.8f, $"The camera must be on its way, got {retail}.");
            Assert.AreEqual(retail, ours, 0.05f);
        }

        /// <summary>How much of a quarter turn the camera still has to make after 1/15 s, with walls 1 m away all round.</summary>
        private static float TurnAlongWall(int framesPerSecond)
        {
            var body = new PhysicsBody();
            body.Teleport(0x536102EAu, new Vector3(100f, -100f, 0f), Quaternion.Identity, grounded: true);
            var cam = new FollowCamera
            {
                LocalViewerSweep = (uint pivotCell, Vector3 pivotLocal, Vector3 soughtLocal, Quaternion _, float _, out Vector3 realizedLocal, out uint realizedCell) =>
                {
                    var sweep = soughtLocal - pivotLocal;
                    realizedLocal = sweep.Length() <= 1f ? soughtLocal : pivotLocal + Vector3.Normalize(sweep);
                    realizedCell = pivotCell;
                    return true;
                }
            };
            cam.Update(body, null, 0f);
            for (var i = 0; i < framesPerSecond; i++)
                cam.Update(body, null, 1f / framesPerSecond);

            body.SyncFromWorld(0x536102EAu, body.Origin, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f), grounded: true);
            for (var i = 0; i < framesPerSecond / 15; i++)
                cam.Update(body, null, 1f / framesPerSecond);

            // the turn takes it from behind (-Y) to the side (+X)
            var offset = cam.LocalPosition - body.Origin;
            return 1f - MathF.Atan2(offset.X, -offset.Y) / (MathF.PI / 2f);
        }

        [TestMethod]
        public void FollowCamera_MapModeIs450mAwayAndSnapsThere()
        {
            var body = new PhysicsBody();
            body.SyncFromWorld(0xA9B40001u, new Vector3(10f, 10f, 0f), Quaternion.Identity, grounded: true);

            var cam = new FollowCamera { Stiffness = 0.05f };
            cam.Update(body, null, 0f);
            cam.ToggleMapMode();
            cam.Update(body, null, 1f / 60f);
            var distance = Vector3.Distance(cam.LocalPosition, body.Origin + FollowCamera.PivotOffset);
            Assert.IsTrue(distance > 400f && distance < 460f, $"Expected MapMode ~450 m offset, got {distance:F1} m.");
        }

        [TestMethod]
        public void FollowCamera_LooksStraightAheadOnceLoweredBelowTheLookAtPivotHeight()
        {
            var body = new PhysicsBody();
            body.Teleport(0xA9B40001u, new Vector3(50f, 50f, 0f), Quaternion.Identity, grounded: true);

            var cam = new FollowCamera();
            cam.Update(body, null, 0f);
            Assert.IsTrue(cam.Forward.Z < -0.2f, "The default view looks down at the pivot.");

            cam.AdjustPitch(-FollowCamera.AdjustmentAngle);
            cam.Update(body, null, 0f);
            Assert.IsTrue(cam.Offset.Z < 0.75f);
            Assert.AreEqual(0f, cam.Forward.Z, 1e-4f, "Lowered, the camera looks along the player's forward.");
        }

        [TestMethod]
        public void FollowCamera_TracksATargetAndComesBackBehindThePlayer()
        {
            var body = new PhysicsBody();
            body.Teleport(0xA9B40001u, new Vector3(50f, 50f, 0f), Quaternion.Identity, grounded: true);

            var cam = new FollowCamera();
            var pivot = body.WorldOrigin + FollowCamera.PivotOffset;
            cam.TrackPoint = pivot + new Vector3(10f, 0f, 0f);
            cam.Update(body, null, 0f);
            Assert.IsTrue(cam.Position.X < pivot.X - 2f, "The camera stands behind the player as seen from the target.");
            Assert.IsTrue(cam.Forward.X > 0.9f);

            cam.TrackPoint = null;
            cam.Update(body, null, 0f);
            Assert.AreEqual(pivot.X, cam.Position.X, 1e-3f);
            Assert.AreEqual(FollowCamera.DefaultThirdPersonOffset, cam.Offset);
        }

        [TestMethod]
        public void DatWorldCollision_EvictOutsideRadiusAndClearCaches_AreSafe()
        {
            var collision = new DatWorldCollision();
            collision.EvictOutsideRadius(0xA9, 0xB4, keepRadius: 4);
            collision.ClearCaches();

            var dats = FindDatsFolder();
            if (dats == null)
                return;

            EnsureDatsInitialized(dats);
            var sample1 = collision.SampleGround(0xA9, 0xB4, 96f, 96f);
            collision.EvictOutsideRadius(0x01, 0x01, keepRadius: 2);
            var sample2 = collision.SampleGround(0xA9, 0xB4, 96f, 96f);
            Assert.AreEqual(sample1.Height, sample2.Height, 1e-4f);
            collision.ClearCaches();
        }

        [TestMethod]
        public void FollowCamera_ManualRotatePitchAndZoom_ExitLookDownAndMapMode()
        {
            var cam = new FollowCamera();

            cam.ToggleLookDown();
            Assert.AreEqual(CameraMode.LookDown, cam.Mode);
            cam.AdjustYaw(0.1f);
            Assert.AreEqual(CameraMode.Follow, cam.Mode);
            Assert.IsTrue(cam.Offset.X > 0f, "A positive yaw moves the camera to the player's right.");

            cam.ToggleMapMode();
            Assert.AreEqual(CameraMode.MapMode, cam.Mode);
            cam.AdjustPitch(0.1f);
            Assert.AreEqual(CameraMode.MapMode, cam.Mode);
            cam.Zoom(1f);
            Assert.AreEqual(CameraMode.Follow, cam.Mode);

            cam.ToggleMapMode();
            cam.ToggleLookDown();
            Assert.AreEqual(CameraMode.Follow, cam.Mode, "Look down from the map leaves the map too.");
        }

        internal static string FindDatsFolder()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var direct = Path.Combine(dir.FullName, "Dats");
                if (File.Exists(Path.Combine(direct, "client_portal.dat")) && File.Exists(Path.Combine(direct, "client_cell_1.dat")))
                    return direct;

                var resources = Path.Combine(dir.FullName, "resources", "Dats");
                if (File.Exists(Path.Combine(resources, "client_portal.dat")) && File.Exists(Path.Combine(resources, "client_cell_1.dat")))
                    return resources;
            }
            return null;
        }

        internal static void EnsureDatsInitialized(string folder)
        {
            if (DatManager.PortalDat != null && DatManager.CellDat != null)
                return;

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            DatManager.Initialize(folder, true);
        }
    }
}
