using System;
using System.Collections.Generic;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;

using Mag_ACClient.Physics;

namespace Mag_ACClient.Physics.Tests
{
    [TestClass]
    public class PhysicsTests
    {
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
            Assert.AreEqual(FollowCamera.InHeadOffset.Y, Vector3.Distance(cam.Position, pivot), 1e-3f);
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
        public void MovementRules_AppliesCustomDmStrengthBonusAndDivisors()
        {
            // Retail capacity: 150 * 100 = 15000. CustomDM (+40 strength): 150 * 140 = 21000.
            Assert.AreEqual(15000f, MovementRules.GetBurdenCapacity(100), 1e-4f);
            Assert.AreEqual(21000f, MovementRules.GetBurdenCapacity(100, 0, strengthBonus: 40), 1e-4f);

            // CustomDM 1.5 run and jump divisors reduce non-800 run rate and jump height by 1.5x.
            Assert.AreEqual(MovementRules.GetRunRate(0f, 200) / 1.5f, MovementRules.GetRunRate(0f, 200, rateDivisor: 1.5f), 1e-5f);
            Assert.AreEqual(MovementRules.GetJumpHeight(0f, 400, 1.0f) / 1.5, MovementRules.GetJumpHeight(0f, 400, 1.0f, heightDivisor: 1.5f), 1e-5);
        }

        [TestMethod]
        public void PlayerMovementController_RespectsRetailVsCustomDmHoldRunAndLiveRateFlags()
        {
            var world = new FakeWorld();
            var body = new PhysicsBody();
            body.Teleport(0xA9B40001u, new Vector3(50, 50, 0), Quaternion.Identity, grounded: true);

            // Retail default: toggling Shift (Run) while moving does NOT immediately emit MoveToState.
            var retail = new PlayerMovementController();
            retail.Update(body, world, new MovementInput { Forward = 1, Run = false }, 0.1f, 0.1);
            var retailToggle = retail.Update(body, world, new MovementInput { Forward = 1, Run = true }, 0.1f, 0.2);
            Assert.IsFalse(retailToggle.SendMoveToState);

            // CustomDM flags: toggling Shift while moving or changing RunSkill while running immediately emits MoveToState.
            var custom = new PlayerMovementController { ImmediateHoldRunMoveToState = true, LiveRunRateReissue = true };
            custom.Update(body, world, new MovementInput { Forward = 1, Run = false }, 0.1f, 0.1);
            var customToggle = custom.Update(body, world, new MovementInput { Forward = 1, Run = true }, 0.1f, 0.2);
            Assert.IsTrue(customToggle.SendMoveToState);

            custom.RunSkill = 300;
            var liveRate = custom.Update(body, world, new MovementInput { Forward = 1, Run = true }, 0.1f, 0.3);
            Assert.IsTrue(liveRate.SendMoveToState);
        }
    }
}
