using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.Entity.Enum;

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

            cam.FirstPerson = true;
            cam.Update(body, world, 0.016f);
            Assert.AreEqual(FollowCamera.InHeadForwardOffset, Vector3.Distance(cam.Position, pivot), 1e-3f);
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
            var sought = pivot + new Vector3(0f, -FollowCamera.DefaultThirdPersonOffset.Length() * MathF.Cos(cam.PitchOffset), -FollowCamera.DefaultThirdPersonOffset.Length() * MathF.Sin(cam.PitchOffset));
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

            // Multiplicative zoom in clamps at MinDistance without switching to FirstPerson; zooming out from FirstPerson jumps to close follow.
            for (var i = 0; i < 20; i++)
                cam.ZoomStep(-1f);
            Assert.IsFalse(cam.FirstPerson);
            Assert.AreEqual(FollowCamera.MinDistance, cam.Distance, 1e-4f);
            cam.EnterInHead();
            Assert.IsTrue(cam.FirstPerson);
            cam.ZoomStep(1f);
            Assert.IsFalse(cam.FirstPerson);
            Assert.AreEqual(FollowCamera.CloseFollowOffset.Length(), cam.Distance, 1e-3f);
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
            var uphillWorld = new FakeWorld
            {
                GroundFunc = (_, _, x, y) => new GroundSample { Height = (y - 50f) * 0.5f, Normal = Vector3.Normalize(new Vector3(0f, -0.5f, 1f)) }
            };
            var flatCam = new FollowCamera { AlignToSlope = false };
            var slopeCam = new FollowCamera { AlignToSlope = true };
            for (var i = 0; i < 30; i++)
            {
                flatCam.Update(body, uphillWorld, 0.05f);
                slopeCam.Update(body, uphillWorld, 0.05f);
            }
            // Facing +Y uphill: pitch goes positive so the behind-player camera drops lower in Z to look up the hill.
            Assert.IsTrue(slopeCam.Position.Z < flatCam.Position.Z - 0.5f,
                $"Expected uphill AlignToSlope to tilt camera upward (lower behind-player Z); flatZ={flatCam.Position.Z}, slopeZ={slopeCam.Position.Z}");
        }

        [TestMethod]
        public void FollowCamera_AlignToSlope_UsesContactPlaneNormalOnFlatBridge()
        {
            var body = new PhysicsBody();
            // Standing on a flat bridge (ContactPlaneNormal = UnitZ) above a steep riverbank terrain underneath.
            body.SyncFromWorld(0xC98C0018u, new Vector3(68f, 180f, 22f), Quaternion.Identity, grounded: true, contactPlaneNormal: Vector3.UnitZ);

            var steepRiverbank = new FakeWorld
            {
                GroundFunc = (_, _, _, y) => new GroundSample { Height = 10f - (y - 180f) * 0.8f, Normal = Vector3.Normalize(new Vector3(0f, 0.8f, 1f)) }
            };
            var flatCam = new FollowCamera { AlignToSlope = false };
            var slopeCam = new FollowCamera { AlignToSlope = true };
            for (var i = 0; i < 30; i++)
            {
                flatCam.Update(body, steepRiverbank, 0.05f);
                slopeCam.Update(body, steepRiverbank, 0.05f);
            }

            Assert.AreEqual(flatCam.Position.Z, slopeCam.Position.Z, 1e-3f,
                $"Bridge contact plane (UnitZ) should keep camera level instead of tilting to terrain below; flatZ={flatCam.Position.Z}, slopeZ={slopeCam.Position.Z}");
        }

        [TestMethod]
        public void MovementSystem_GetRunRate_MatchesRetailExact800()
        {
            Assert.AreEqual(4.5, ACE.Physics.Common.MovementSystem.GetRunRate(0f, 800, 1.0f), 1e-5);
            var above800 = ACE.Physics.Common.MovementSystem.GetRunRate(0f, 801, 1.5f);
            Assert.IsTrue(above800 < 3.0, $"Expected Run > 800 to use formula with run scaling, got {above800}");
        }

        [TestMethod]
        public void PlayerMovementController_TriggersMoveToStatePositionReportAndJump()
        {
            var world = new FakeWorld();
            var body = new PhysicsBody();
            body.Teleport(0xA9B40001u, new Vector3(50, 50, 0), Quaternion.Identity, grounded: true);
            var ctrl = new PlayerMovementController();

            // First tick sends initial MoveToState with raw WalkForward + HoldKey.Run (never RunForward on wire).
            var e0 = ctrl.Update(body, world, new MovementInput { Forward = 1, Run = true }, 0.1f, 0.1);
            Assert.IsTrue(e0.SendMoveToState);
            Assert.AreEqual(HoldKey.Run, e0.RawHoldKey);
            Assert.AreEqual(MotionCommand.WalkForward, e0.RawForwardCommand);
            Assert.AreEqual(MotionCommand.RunForward, e0.ForwardCommand);
            Assert.IsFalse(e0.SendPositionReport);

            // Same input at +0.5s: neither MoveToState nor AutonomousPosition.
            var e1 = ctrl.Update(body, world, new MovementInput { Forward = 1, Run = true }, 0.1f, 0.6);
            Assert.IsFalse(e1.SendMoveToState);
            Assert.IsFalse(e1.SendPositionReport);

            // Same input past +1.0s while moving: sends AutonomousPosition.
            var e2 = ctrl.Update(body, world, new MovementInput { Forward = 1, Run = true }, 0.1f, 1.2);
            Assert.IsFalse(e2.SendMoveToState);
            Assert.IsTrue(e2.SendPositionReport);

            // Hold jump then release: triggers SendJump with body-local velocity and launches upward.
            ctrl.Update(body, world, new MovementInput { JumpHeld = true }, 0.2f, 1.4);
            var e3 = ctrl.Update(body, world, new MovementInput { JumpHeld = false }, 0.05f, 1.45);
            Assert.IsTrue(e3.SendJump);
            Assert.IsTrue(e3.JumpLocalVelocity.Z > 0f);
            Assert.IsFalse(body.OnWalkable);
            Assert.IsTrue(body.Velocity.Z > 0f);
        }

        [TestMethod]
        public void MovementRules_MatchesRetailBurdenCapacityAndHoldRunReissue()
        {
            Assert.AreEqual(15000f, MovementRules.GetBurdenCapacity(100), 1e-4f);
            Assert.AreEqual(18000f, MovementRules.GetBurdenCapacity(100, encumberAugs: 1), 1e-4f);

            var world = new FakeWorld();
            var body = new PhysicsBody();
            body.Teleport(0xA9B40001u, new Vector3(50, 50, 0), Quaternion.Identity, grounded: true);

            // Retail (0x6B45D0): toggling Shift (Run/Walk) while moving immediately emits MoveToState.
            var retail = new PlayerMovementController();
            retail.Update(body, world, new MovementInput { Forward = 1, Run = false }, 0.1f, 0.1);
            var retailToggle = retail.Update(body, world, new MovementInput { Forward = 1, Run = true }, 0.1f, 0.2);
            Assert.IsTrue(retailToggle.SendMoveToState);
        }

        [TestMethod]
        public void PlayerMovementController_SendsPreFlightJumpPoseLongJumpAndValidatesBurdenStamina()
        {
            var world = new FakeWorld();
            var body = new PhysicsBody();
            body.Teleport(0xA9B40001u, new Vector3(50, 50, 0), Quaternion.Identity, grounded: true);
            var ctrl = new PlayerMovementController { RunSkill = 150, JumpSkill = 150, CurrentStamina = 50, BurdenLoad = 0.5f };

            // Standing jump charge emits MoveToState with IsLongJump = true.
            var charge = ctrl.Update(body, world, new MovementInput { JumpHeld = true }, 0.25f, 0.25);
            Assert.IsTrue(charge.SendMoveToState);
            Assert.IsTrue(charge.IsLongJump);

            // Release sends Jump with pre-flight Z = 0 while body steps upward into the air.
            var launch = ctrl.Update(body, world, new MovementInput { JumpHeld = false }, 0.1f, 0.35);
            Assert.IsTrue(launch.SendJump);
            Assert.AreEqual(0f, launch.JumpOrigin.Z, 1e-4f);
            Assert.IsTrue(body.Origin.Z > 0f);

            // Overburdened (load >= 2.0) prevents jump.
            body.Teleport(0xA9B40001u, new Vector3(50, 50, 0), Quaternion.Identity, grounded: true);
            ctrl.Reset(body);
            ctrl.BurdenLoad = 2.1f;
            ctrl.Update(body, world, new MovementInput { JumpHeld = true }, 0.2f, 1.0);
            var blocked = ctrl.Update(body, world, new MovementInput { JumpHeld = false }, 0.1f, 1.1);
            Assert.IsFalse(blocked.SendJump);
            Assert.IsTrue(body.OnWalkable);

            // Zero stamina still allows minimum 0.35 m hop (effective JumpSkill = 0) and forces RunSkill = 0.
            ctrl.BurdenLoad = 0f;
            ctrl.CurrentStamina = 0;
            ctrl.Update(body, world, new MovementInput { JumpHeld = true }, 0.5f, 1.5);
            var zeroStamJump = ctrl.Update(body, world, new MovementInput { JumpHeld = false }, 0.05f, 1.55);
            Assert.IsTrue(zeroStamJump.SendJump);
            Assert.AreEqual(MovementRules.GetJumpVelocity(0f, 0u, 0.5f), zeroStamJump.JumpLocalVelocity.Z, 1e-3f);
        }

        [TestMethod]
        public void PhysicsBody_ApplyForcedPositionPreservesHeadingAndWorldSpaceYaw()
        {
            var body = new PhysicsBody();
            var heading = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1.1f);
            body.Teleport(0xA9B40001u, new Vector3(50, 50, 0), heading, grounded: true);
            body.Velocity = new Vector3(4f, 4f, 0f);

            body.ApplyForcedPosition(0xA9B40002u, new Vector3(48, 49, 0));
            Assert.AreEqual(0xA9B40002u, body.CellId);
            Assert.AreEqual(new Vector3(48, 49, 0), body.Origin);
            Assert.AreEqual(Vector3.Zero, body.Velocity);
            Assert.AreEqual(1f, MathF.Abs(Quaternion.Dot(heading, body.Orientation)), 1e-5f);
        }

        [TestMethod]
        public void WrapOutdoorCell_AppliesEpsilonBeforeFloorWithoutUpperEdgeClamp()
        {
            // Retail adjust_to_outside (0x5AAC70): |x| < 0.0002 zeroes before floor so -0.0001 stays in block 0xA9 rather than wrapping to 0xA8 at 191.9999.
            var (nearZeroCell, nearZeroOrigin) = DatWorldCollision.WrapOutdoorCell(0xA9B40001u, new Vector3(-0.0001f, -0.0001f, 5f));
            Assert.AreEqual(0xA9B40001u, nearZeroCell);
            Assert.AreEqual(0f, nearZeroOrigin.X, 1e-6f);
            Assert.AreEqual(0f, nearZeroOrigin.Y, 1e-6f);

            // Upper block edge (191.9999) is not clamped back inside [0, 191.9998].
            var (upperCell, upperOrigin) = DatWorldCollision.WrapOutdoorCell(0xA9B40001u, new Vector3(191.9999f, 50f, 5f));
            Assert.AreEqual(0xA9u, upperCell >> 24);
            Assert.AreEqual(191.9999f, upperOrigin.X, 1e-5f);
        }

        [TestMethod]
        public void PhysicsBody_Preserves30HzRemainderExactGravityWadingAndLandingZ()
        {
            var world = new FakeWorld();
            var gated = new PhysicsBody { UseFixed30HzGate = true };
            gated.Teleport(0xA9B40001u, new Vector3(50f, 50f, 10f), Quaternion.Identity, grounded: false);

            // Two 16 ms frames (< 1/30 s total = 32 ms < 33.33 ms): neither advances yet, third frame crosses MinQuantum and steps 48 ms at once.
            gated.Step(0.016f, world);
            Assert.AreEqual(10f, gated.Origin.Z, 1e-6f);
            gated.Step(0.016f, world);
            Assert.AreEqual(10f, gated.Origin.Z, 1e-6f);
            gated.Step(0.016f, world);
            var q = 0.048f;
            var expectedZ = 10f + 0.5f * PhysicsConstants.Gravity * q * q;
            var expectedVz = PhysicsConstants.Gravity * q;
            Assert.AreEqual(expectedZ, gated.Origin.Z, 1e-4f);
            Assert.AreEqual(expectedVz, gated.Velocity.Z, 1e-4f);

            // Water wading subtracts WaterDepth from surface height.
            var wadingWorld = new FakeWorld
            {
                GroundFunc = (_, _, _, _) => new GroundSample
                {
                    Height = 10f,
                    Normal = Vector3.UnitZ,
                    Water = WaterType.PartiallyWater,
                    WaterDepth = 0.4f
                }
            };
            var wader = new PhysicsBody();
            wader.Teleport(0xA9B40001u, new Vector3(50f, 50f, 10f), Quaternion.Identity, grounded: true);
            wader.Step(0.05f, wadingWorld, new Vector3(1f, 0f, 0f));
            Assert.AreEqual(9.6f, wader.Origin.Z, 1e-4f);

            // Steep indoor slope (LandingZ < normal.Z < FloorZ): sets InContact without OnWalkable.
            var steepNormal = Vector3.Normalize(new Vector3(0.9f, 0f, 0.4f));
            var steepWorld = new FakeWorld
            {
                IndoorFunc = (_, center, radius) => new List<SphereHit>
                {
                    new SphereHit
                    {
                        Hit = true,
                        Normal = steepNormal,
                        Penetration = radius * 0.5f,
                        ContactPoint = center - steepNormal * (radius * 0.5f)
                    }
                }
            };
            var climber = new PhysicsBody();
            climber.Teleport(0x00660100u, new Vector3(0f, 0f, 1f), Quaternion.Identity, grounded: false);
            climber.Step(0.05f, steepWorld);
            Assert.IsTrue(climber.InContact);
            Assert.IsFalse(climber.OnWalkable);
        }

        [TestMethod]
        public void FollowCamera_TracksRealizedViewerCellIdAndFrameRotatedPivot()
        {
            var body = new PhysicsBody();
            var rot90 = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI * 0.5f);
            body.Teleport(0xA9B40024u, new Vector3(96f, 96f, 80.005f), rot90, grounded: true);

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
        public void FollowCamera_Batch6_FirstPersonZeroesYaw_MapModeUses450mLookDownAndStiffnessOne()
        {
            var body = new PhysicsBody();
            body.SyncFromWorld(0xA9B40001u, new Vector3(10f, 10f, 0f), Quaternion.Identity, grounded: true);

            // S7-03: FirstPerson keeps YawOffset zeroed so exiting first-person does not jump yaw.
            var cam = new FollowCamera { YawOffset = 1.25f };
            cam.Mode = CameraMode.FirstPerson;
            cam.Update(body, null, 1f / 60f);
            Assert.AreEqual(0f, cam.YawOffset, 1e-6f);

            // S7-05: MapMode lifts ~450 m along LookDown frame with effective stiffness 1.0 (snaps in one frame even if Stiffness is low).
            cam.Stiffness = 0.05f;
            cam.Mode = CameraMode.MapMode;
            cam.Update(body, null, 1f / 60f);
            var dist = Vector3.Distance(cam.LocalPosition, body.Origin + FollowCamera.PivotOffset);
            Assert.IsTrue(dist > 400f && dist < 460f, $"Expected MapMode ~450 m offset, got {dist:F1} m.");

            // S7-02: Positive ZoomStep zooms out, negative ZoomStep zooms in.
            cam.Mode = CameraMode.Follow;
            var d0 = cam.Distance;
            cam.ZoomStep(2f);
            Assert.IsTrue(cam.Distance > d0, "Positive ZoomStep must zoom out.");
            var dOut = cam.Distance;
            cam.ZoomStep(-2f);
            Assert.IsTrue(cam.Distance < dOut, "Negative ZoomStep must zoom in.");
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

            cam.ToggleMapMode();
            Assert.AreEqual(CameraMode.MapMode, cam.Mode);
            cam.AdjustYaw(-0.1f);
            Assert.AreEqual(CameraMode.Follow, cam.Mode);

            cam.ToggleMapMode();
            Assert.AreEqual(CameraMode.MapMode, cam.Mode);
            cam.AdjustPitch(0.1f);
            Assert.AreEqual(CameraMode.Follow, cam.Mode);

            cam.ToggleMapMode();
            Assert.AreEqual(CameraMode.MapMode, cam.Mode);
            cam.ZoomStep(1f);
            Assert.AreEqual(CameraMode.Follow, cam.Mode);
        }

        private static string FindDatsFolder()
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

        private static void EnsureDatsInitialized(string folder)
        {
            if (DatManager.PortalDat != null && DatManager.CellDat != null)
                return;

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            DatManager.Initialize(folder, true);
        }
    }
}
