using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.Json;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader.Entity.AnimationHooks;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Tests.Helpers;

using Landblock = ACE.Physics.Common.Landblock;
using PhysicsObj = ACE.Physics.Common.PhysicsObj;

namespace Mag_ACClient.Core.Tests.Movement
{
    [TestClass]
    public class GraphicalWorldParityTests
    {
        private const uint Character = 0x50000001;
        private const uint Other = 0x80000010;
        private const uint HeldSword = 0x80000020;
        private const uint UnloadedNpc = 0x80000030;
        private const uint Holtburg = 0xA9B40019;
        private const uint Human = 0x02000001;
        private const uint HumanMotions = 0x09000001;
        private const PhysicsState Solid = PhysicsState.ReportCollisions | PhysicsState.Gravity | PhysicsState.EdgeSlide;

        private static readonly Lazy<ClientPhysics> LocalPhysics = new Lazy<ClientPhysics>(LoadPhysics);

        [TestMethod]
        public void ObjectTableAndWorld_ApplyPositionAndMovementVectorClampAndObjDescParts()
        {
            var table = new ObjectTable(ObjectTracking.All);
            table.Reset(Character);

            SendToTable(table, CreateMessage(Character, new WorldPosition(Holtburg, new Vector3(84f, 7.1f, 94.005f), Quaternion.Identity)));
            SendToTable(table, CreateMessage(Other, new WorldPosition(Holtburg, new Vector3(86f, 8f, 94.005f), Quaternion.Identity)));

            // 0xF74E VectorUpdate clamps velocity magnitude to 50 m/s in KnownObject.WithVectors and rejects stale sequences.
            SendToTable(table, new GameMessageVectorUpdate(Other, new Vector3(0f, 100f, 0f), new Vector3(0f, 0f, 2f), InstanceSequence: 1, VectorSequence: 2));
            Assert.IsTrue(table.TryGet(Other, out var vectorized));
            Assert.AreEqual(50f, vectorized.Velocity.Length(), 1e-3f);
            Assert.AreEqual(2f, vectorized.AngularVelocity.Z, 1e-4f);
            Assert.AreEqual((ushort)2, vectorized.VectorSequence);

            SendToTable(table, new GameMessageVectorUpdate(Other, Vector3.Zero, Vector3.Zero, InstanceSequence: 1, VectorSequence: 1));
            Assert.IsTrue(table.TryGet(Other, out vectorized));
            Assert.AreEqual(50f, vectorized.Velocity.Length(), 1e-3f);

            // Local player VectorUpdate advances VectorSequence only without overwriting autonomous velocity.
            SendToTable(table, new GameMessageVectorUpdate(Character, new Vector3(0f, 30f, 0f), new Vector3(0f, 0f, 1f), InstanceSequence: 1, VectorSequence: 2));
            Assert.IsTrue(table.TryGet(Character, out var ownVec));
            Assert.AreEqual((ushort)2, ownVec.VectorSequence);
            Assert.AreEqual(Vector3.Zero, ownVec.Velocity);

            // 0xF619 PositionAndMovement updates both pose and interpreted motion atomically.
            var movedPos = new WorldPosition(Holtburg, new Vector3(88f, 12f, 94.005f), Quaternion.Identity);
            var posUpdate = new GameMessageUpdatePosition(Other, movedPos, null, null, IsGrounded: true, InstanceSequence: 1, PositionSequence: 2, TeleportSequence: 1, ForcePositionSequence: 1);
            var moveData = new MovementData
            {
                CurrentStyle = MotionStance.HandCombat,
                State = new InterpretedMotionState
                {
                    CurrentStyle = MotionStance.HandCombat,
                    ForwardCommand = MotionCommand.RunForward,
                    ForwardSpeed = 1.5f
                }
            };
            SendToTable(table, new GameMessagePositionAndMovement(posUpdate, MovementSequence: 2, ServerControlSequence: 1, IsAutonomous: false, moveData));
            Assert.IsTrue(table.TryGet(Other, out var combined));
            Assert.AreEqual(movedPos.Frame.Origin, combined.Position.Frame.Origin);
            Assert.IsNotNull(combined.Motion);
            Assert.AreEqual(MotionStance.HandCombat, combined.Motion.Value.CurrentStyle);
            Assert.AreEqual(MotionCommand.RunForward, combined.Motion.Value.State.ForwardCommand);

            var physics = RequirePhysics();
            var clock = new ManualTimeProvider();
            var queue = new RecordingQueue(new ListLogger());
            using var world = new CharacterWorld(queue, physics, new CharacterState(), table, clock, manualTick: true);
            var motion = new Motion(world);

            world.EnterWorld(Character);
            SendToWorld(world, CreateMessage(Character, new WorldPosition(Holtburg, new Vector3(84f, 7.1f, 94.005f), Quaternion.Identity)));
            SendToWorld(world, CreateMessage(Other, new WorldPosition(Holtburg, new Vector3(86f, 8f, 94.005f), Quaternion.Identity)));
            SendToWorld(world, new GameMessagePositionAndMovement(posUpdate, MovementSequence: 2, ServerControlSequence: 1, IsAutonomous: false, moveData));
            var replacedParts = new[]
            {
                new AnimPartChange(0, 0x01000001u)
            };
            SendToWorld(world, new GameMessageObjDescEvent(
                Other,
                new ObjectAppearance(0, Array.Empty<SubPaletteChange>(), Array.Empty<TextureChange>(), replacedParts),
                InstanceSequence: 1,
                AppearanceSequence: 2));
            // A subsequent palette-only ObjDescEvent must not wipe previously applied part replacements.
            SendToWorld(world, new GameMessageObjDescEvent(
                Other,
                new ObjectAppearance(0x04000001u, Array.Empty<SubPaletteChange>(), Array.Empty<TextureChange>(), Array.Empty<AnimPartChange>()),
                InstanceSequence: 1,
                AppearanceSequence: 3));

            clock.Advance(0.04);
            Assert.IsTrue(motion.Tick());

            var snapshots = new Dictionary<uint, WorldObjectSnapshot>();
            motion.CopySnapshots(snapshots);
            Assert.IsTrue(snapshots.TryGetValue(Other, out var snap));
            Assert.IsTrue(snap.HasMotionState);
            Assert.AreEqual(MotionStance.HandCombat, snap.Stance);
            Assert.AreEqual(MotionCommand.RunForward, snap.ForwardCommand);
            Assert.IsTrue(snap.Position.Frame.Origin.Y > 8.1f, "CharacterWorld must advance Other after PositionAndMovement.");
        }

        [TestMethod]
        public void Motion_CopySnapshotsOmitsHeldAndUnloadedObjects_AndIdleMouseKeepsServerMoveTo()
        {
            var physics = RequirePhysics();
            var clock = new ManualTimeProvider();
            var queue = new RecordingQueue(new ListLogger());
            var table = new ObjectTable(ObjectTracking.All);
            using var world = new CharacterWorld(queue, physics, new CharacterState(), table, clock, manualTick: true);
            var motion = new Motion(world);

            table.Reset(Character);
            world.EnterWorld(Character);
            var start = new WorldPosition(Holtburg, new Vector3(84f, 7.1f, 94.005f), Quaternion.Identity);
            SendBoth(table, world, CreateMessage(Character, start));
            SendBoth(table, world, CreateMessage(Other, start with { Frame = new WorldFrame(new Vector3(84f, 18f, 94.005f), Quaternion.Identity) }));
            SendBoth(table, world, CreateMessage(HeldSword, null, holder: Character));
            SendBoth(table, world, CreateMessage(UnloadedNpc, new WorldPosition(0xFEFE0001u, new Vector3(10f, 10f, 0f), Quaternion.Identity)));

            clock.Advance(0.05);
            motion.Tick();

            var snapshots = new Dictionary<uint, WorldObjectSnapshot>();
            motion.CopySnapshots(snapshots);
            Assert.IsTrue(snapshots.ContainsKey(Character));
            Assert.IsTrue(snapshots.ContainsKey(Other));
            Assert.IsFalse(snapshots.ContainsKey(HeldSword), "Held items must not appear as world physics snapshots.");
            Assert.IsFalse(snapshots.ContainsKey(UnloadedNpc), "Objects in missing/unloaded cells (CurCell == null) must be omitted.");

            // Start a server-directed MoveToObject on Character; idle mouse-look (0 rad) must NOT cancel it.
            SendBoth(table, world, new GameMessageMovementEvent(Character, 1, MovementSequence: 2, ServerControlSequence: 2, IsAutonomous: false, new MovementData
            {
                Type = MovementType.MoveToObject,
                CurrentStyle = MotionStance.NonCombat,
                TargetId = Other,
                TargetCell = Holtburg,
                TargetOrigin = new Vector3(84f, 18f, 94.005f),
                Parameters = MovementParams.CanWalk | MovementParams.CanRun | MovementParams.MoveTowards | MovementParams.UseSpheres |
                    MovementParams.SetHoldKey | MovementParams.ModifyRawState | MovementParams.ModifyInterpretedState | MovementParams.CancelMoveTo,
                DistanceToObject = 0.6f,
                FailDistance = float.MaxValue,
                Speed = 1f,
                WalkRunThreshold = 15f,
                RunRate = 1.5f
            }));

            Assert.IsFalse(motion.SetMouseLook(false, MotionCommand.Invalid, 0f, true));
            for (var i = 0; i < 20; i++)
            {
                clock.Advance(0.04);
                motion.Tick();
            }

            Assert.IsTrue(motion.Position.Value.Frame.Origin.Y > 8.0f, "Zero-delta SetMouseLook must not break active server MoveToObject.");
            motion.CopySnapshots(snapshots);
            Assert.AreNotEqual(MotionCommand.Ready, snapshots[Character].ForwardCommand);

            // Releasing right-click mouse-look while holding TurnLeft converts left sidestep (SideStepRight at negative speed) back to left turn (TurnRight at negative speed).
            Assert.IsTrue(motion.SetKey(MotionCommand.TurnLeft, true));
            Assert.IsTrue(motion.SetMouseLook(true, MotionCommand.Invalid, 0f, true));
            motion.CopySnapshots(snapshots);
            Assert.AreEqual(MotionCommand.SideStepRight, snapshots[Character].SidestepCommand);
            Assert.IsTrue(snapshots[Character].SidestepSpeed < 0f);
            Assert.IsTrue(motion.SetMouseLook(false, MotionCommand.Invalid, 0f, true));
            motion.CopySnapshots(snapshots);
            Assert.AreEqual(MotionCommand.Invalid, snapshots[Character].SidestepCommand);
            Assert.AreEqual(MotionCommand.TurnRight, snapshots[Character].TurnCommand);
            Assert.IsTrue(snapshots[Character].TurnSpeed < 0f);
            Assert.IsTrue(motion.SetKey(MotionCommand.TurnLeft, false));
        }

        [TestMethod]
        public void TurnInHead_TurnsAtWalkingSpeedWhileCalled()
        {
            var physics = RequirePhysics();
            var clock = new ManualTimeProvider();
            var queue = new RecordingQueue(new ListLogger());
            var table = new ObjectTable(ObjectTracking.All);
            using var world = new CharacterWorld(queue, physics, new CharacterState(), table, clock, manualTick: true);
            var motion = new Motion(world);
            var snapshots = new Dictionary<uint, WorldObjectSnapshot>();

            table.Reset(Character);
            world.EnterWorld(Character);
            SendBoth(table, world, CreateMessage(Character, new WorldPosition(0xA9B40024u, new Vector3(96f, 96f, 80.005f), Quaternion.Identity)));
            clock.Advance(0.05);
            motion.Tick();

            var before = motion.Position.Value.Frame.Orientation;
            for (var i = 0; i < 10; i++)
            {
                Assert.IsTrue(motion.TurnInHead(true));
                clock.Advance(0.04);
                motion.Tick();
            }

            motion.CopySnapshots(snapshots);
            Assert.AreEqual(MotionCommand.TurnRight, snapshots[Character].TurnCommand);
            Assert.AreEqual(1f, snapshots[Character].TurnSpeed);
            Assert.AreNotEqual(before, motion.Position.Value.Frame.Orientation);
        }

        [TestMethod]
        public void AScriptsHook_TurnsAndSizesTheObjectItself()
        {
            var physics = RequirePhysics();
            var clock = new ManualTimeProvider();
            var table = new ObjectTable(ObjectTracking.All);
            using var world = new CharacterWorld(new RecordingQueue(new ListLogger()), physics, new CharacterState(), table, clock, manualTick: true);
            var motion = new Motion(world);

            table.Reset(Character);
            world.EnterWorld(Character);
            SendBoth(table, world, CreateMessage(Character, new WorldPosition(Holtburg, new Vector3(84f, 7.1f, 94.005f), Quaternion.Identity)));
            SendBoth(table, world, CreateMessage(Other, new WorldPosition(Holtburg, new Vector3(84f, 12.1f, 94.005f), Quaternion.Identity)));
            clock.Advance(0.05);
            motion.Tick();
            var gap = world.GetGapTo(Other).Value;

            motion.ApplyScriptHook(Other, new SetOmegaHook { Axis = new Vector3(0f, 0f, 1f) });
            motion.ApplyScriptHook(Other, new ScaleHook { End = 2f });
            for (var i = 0; i < 10; i++)
            {
                clock.Advance(0.05);
                motion.Tick();
            }

            var turned = world.PositionOf(Other).Value.Frame.Orientation;
            Assert.AreEqual(0.5f, 2f * MathF.Atan2(turned.Z, turned.W), 0.01f);
            Assert.IsTrue(world.GetGapTo(Other).Value < gap - 0.1f);
        }

        // retail: CPhysicsObj::animate_static_object
        [TestMethod]
        public void AStaticObjectOfTheDat_TurnsByItsAnimationsHook()
        {
            var physics = RequirePhysics();
            var clock = new ManualTimeProvider();
            var table = new ObjectTable(ObjectTracking.All);
            using var world = new CharacterWorld(new RecordingQueue(new ListLogger()), physics, new CharacterState(), table, clock, manualTick: true);
            var motion = new Motion(world);

            // 0x02000494 stands there, and its animation turns it by -0.0268 a step
            table.Reset(Character);
            world.EnterWorld(Character);
            SendBoth(table, world, CreateMessage(Character, new WorldPosition(0xB54A0002u, new Vector3(16f, 34f, 118.005f), Quaternion.Identity)));
            clock.Advance(0.05);
            motion.Tick();

            const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var landblocks = (Dictionary<uint, Landblock>)typeof(CharacterWorld).GetField("landblocks", Hidden).GetValue(world);
            var animated = (List<PhysicsObj>)typeof(Landblock).GetField("animatedObjects", Hidden).GetValue(landblocks[0xB54AFFFF]);
            var mill = animated.First(o => Vector3.Distance(o.Position.Frame.Origin, new Vector3(12.053f, 30.4146f, 118.005f)) < 0.01f);

            var before = mill.Position.Frame.Orientation;
            for (var i = 0; i < 10; i++)
            {
                clock.Advance(0.05);
                motion.Tick();
            }

            var turned = mill.Position.Frame.Orientation * Quaternion.Inverse(before);
            Assert.AreEqual(-0.26797784f, 2f * MathF.Atan(turned.Z / turned.W), 0.03f);
        }

        [TestMethod]
        public void SweepViewer_ResolvesOutdoorCellCrossingAndClipsDungeonWalls()
        {
            var physics = RequirePhysics();
            var clock = new ManualTimeProvider();
            var queue = new RecordingQueue(new ListLogger());
            var table = new ObjectTable(ObjectTracking.All);
            using var world = new CharacterWorld(queue, physics, new CharacterState(), table, clock, manualTick: true);
            var motion = new Motion(world);

            table.Reset(Character);
            world.EnterWorld(Character);
            SendBoth(table, world, CreateMessage(Character, new WorldPosition(0xA9B40024u, new Vector3(96f, 96f, 80.005f), Quaternion.Identity)));
            clock.Advance(0.05);
            motion.Tick();

            var blockOrigin = new Vector3(0xA9 * 192f, 0xB4 * 192f, 0f);
            var pivotWorld = blockOrigin + new Vector3(96f, 96f, 81.525f);
            var soughtWorld = blockOrigin + new Vector3(96f, 93.2501f, 82.33f);
            Assert.IsTrue(motion.SweepViewer(pivotWorld, soughtWorld, Quaternion.Identity, 0.3f, out var realizedWorld, out var realizedCell));
            Assert.AreEqual(0xA9B4u, realizedCell >> 16);
            Assert.AreEqual(soughtWorld.Y, realizedWorld.Y, 0.05f);

            // Teleport into dungeon 0x00660100 and sweep 40 m across room wall.
            var dungeonPos = new WorldPosition(0x00660100u, new Vector3(0f, 0f, 0.005f), Quaternion.Identity);
            SendBoth(table, world, new GameMessageUpdatePosition(Character, dungeonPos, null, null, IsGrounded: true, InstanceSequence: 1, PositionSequence: 2, TeleportSequence: 2, ForcePositionSequence: 1));
            clock.Advance(0.05);
            motion.Tick();

            var dungeonBlockOrigin = new Vector3(0x00 * 192f, 0x66 * 192f, 0f);
            var dPivot = dungeonBlockOrigin + new Vector3(0f, 0f, 1.525f);
            var dSought = dungeonBlockOrigin + new Vector3(40f, 0f, 1.525f);
            Assert.IsTrue(motion.SweepViewer(dPivot, dSought, Quaternion.Identity, 0.3f, out var dRealized, out var dCell));
            Assert.IsTrue(dRealized.X < dSought.X - 5f, "Dungeon wall must stop viewer sweep well short of 40 m.");
            Assert.IsTrue((dCell & 0xFFFFu) >= 0x0100u);

            // Map view sweeps 450 m from the Sanctum Residential Halls: the ceiling stops it.
            var hallsPos = new WorldPosition(0x53610226u, new Vector3(100.045f, -120.213f, 0.005f), Quaternion.Identity);
            SendBoth(table, world, new GameMessageUpdatePosition(Character, hallsPos, null, null, IsGrounded: true, InstanceSequence: 1, PositionSequence: 3, TeleportSequence: 3, ForcePositionSequence: 1));
            clock.Advance(0.05);
            motion.Tick();

            var mapPivot = new Vector3(0x53 * 192f + 100.045f, 0x61 * 192f - 120.213f, 1.505f);
            Assert.IsTrue(motion.SweepViewer(mapPivot, mapPivot + new Vector3(0f, -112f, 450f), Quaternion.Identity, 0.3f, out var mapRealized, out var mapCell));
            Assert.IsTrue(mapRealized.Z > 2f && mapRealized.Z < 30f, $"Ceiling must stop the map view sweep, got Z {mapRealized.Z:F1} Y {mapRealized.Y - mapPivot.Y:F1} in cell {mapCell:X8}.");
        }

        [TestMethod]
        public void SweepViewer_AgainstIndoorWallSettlesWithoutOscillation()
        {
            var physics = RequirePhysics();
            var clock = new ManualTimeProvider();
            var queue = new RecordingQueue(new ListLogger());
            var table = new ObjectTable(ObjectTracking.All);
            using var world = new CharacterWorld(queue, physics, new CharacterState(), table, clock, manualTick: true);
            var motion = new Motion(world);

            var cellId = 0xA9B40154u;
            var origin = new Vector3(107.4f, 29.6f, 94.0f);
            table.Reset(Character);
            world.EnterWorld(Character);
            SendBoth(table, world, CreateMessage(Character, new WorldPosition(cellId, origin, Quaternion.Identity)));
            clock.Advance(0.05);
            motion.Tick();

            var pivotLocal = origin + new Vector3(0f, 0f, 1.5f);
            var alpha = 10f * 0.45f / 60f;
            foreach (var yawDeg in new[] { -20f, -10f, 0f, 10f, 20f })
            {
                var heading = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, yawDeg * MathF.PI / 180f);
                var soughtLocal = pivotLocal + Vector3.Transform(new Vector3(0f, -2.75f, 0.825f), heading);
                var realized = soughtLocal;
                var maxJump = 0f;
                for (var frame = 0; frame < 30; frame++)
                {
                    var blended = frame == 0 ? soughtLocal : Vector3.Lerp(realized, soughtLocal, alpha);
                    Assert.IsTrue(motion.SweepViewerLocal(cellId, pivotLocal, blended, heading, 0.3f, out var nextLocal, out var nextCell));
                    Assert.IsTrue((nextCell & 0xFFFFu) >= 0x0100u, $"yaw={yawDeg}: camera escaped indoor cell to 0x{nextCell:X8}.");
                    if (frame >= 10)
                    {
                        var jump = Vector3.Distance(nextLocal, realized);
                        if (jump > maxJump)
                            maxJump = jump;
                    }
                    realized = nextLocal;
                }

                Assert.IsTrue(maxJump < 0.02f, $"yaw={yawDeg}: camera oscillated against wall (maxJump={maxJump:F4} m).");
                Assert.IsTrue(Vector3.Distance(realized, pivotLocal) < 2.70f, $"yaw={yawDeg}: wall should pull camera closer than full 2.75 m.");
            }
        }

        [TestMethod]
        public void ShadowCaptureReplay_MatchesRetailEoRBaseline()
        {
            var capturePath = FindShadowCapture();
            if (capturePath == null)
                Assert.Inconclusive("Shadow capture JSONL was not found.");

            var physics = RequirePhysics();
            var lines = File.ReadAllLines(capturePath);
            Assert.IsTrue(lines.Length > 20);

            uint playerId = 0;
            WorldPosition? startPos = null;
            double firstTickTime = double.NaN;
            double firstUpdateTime = double.NaN;
            var events = new List<(double Time, string Kind, JsonElement Root)>();

            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement.Clone();
                var kind = root.GetProperty("kind").GetString();
                var t = root.GetProperty("t").GetDouble();

                if (kind == "meta")
                {
                    var idStr = root.GetProperty("playerId").GetString();
                    playerId = Convert.ToUInt32(idStr.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? idStr[2..] : idStr, 16);
                    continue;
                }

                if (kind == "tick" && startPos == null)
                {
                    foreach (var obj in root.GetProperty("objs").EnumerateArray())
                    {
                        if (obj.GetProperty("name").GetString() == "@self")
                        {
                            var cell = uint.Parse(obj.GetProperty("cell").GetString(), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                            var p = obj.GetProperty("pos");
                            var q = obj.GetProperty("quat");
                            startPos = new WorldPosition(
                                cell,
                                new Vector3(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle()),
                                new Quaternion(q[1].GetSingle(), q[2].GetSingle(), q[3].GetSingle(), q[0].GetSingle()));
                            firstTickTime = t;
                            firstUpdateTime = obj.GetProperty("ut").GetDouble();
                            break;
                        }
                    }
                }

                events.Add((t, kind, root));
            }

            Assert.AreNotEqual(0u, playerId);
            Assert.IsNotNull(startPos);

            var clock = new ManualTimeProvider();
            var queue = new RecordingQueue(new ListLogger());
            var table = new ObjectTable(ObjectTracking.All);
            var state = new CharacterState();
            using var world = new CharacterWorld(queue, physics, state, table, clock, manualTick: true);
            var motion = new Motion(world);

            table.Reset(playerId);
            state.Reset(playerId);
            state.Process(new InboundMessage(GameMessageGroup.UIQueue, TestMessages.PlayerDescription(playerId)));
            // Run skill 450 (Quickness 100, Coordination 100 -> divisor 2 = 100 + 350 trained ranks) matches captured fwdSpd = 2.903846.
            state.Process(new InboundMessage(GameMessageGroup.UIQueue, RecordingSender.Write(
                new GameMessagePrivateUpdateAttribute(1, PropertyAttribute.Strength, 90, 10, 0))));
            state.Process(new InboundMessage(GameMessageGroup.UIQueue, RecordingSender.Write(
                new GameMessagePrivateUpdateAttribute(1, PropertyAttribute.Quickness, 90, 10, 0))));
            state.Process(new InboundMessage(GameMessageGroup.UIQueue, RecordingSender.Write(
                new GameMessagePrivateUpdateAttribute(1, PropertyAttribute.Coordination, 90, 10, 0))));
            state.Process(new InboundMessage(GameMessageGroup.UIQueue, RecordingSender.Write(
                new GameMessagePrivateUpdateSkill(1, Skill.Run, 350, 1, SkillAdvancementClass.Trained, 0, 0, 0, 0))));

            world.EnterWorld(playerId);
            SendBoth(table, world, CreateMessage(playerId, startPos.Value));

            var errors = new List<float>();
            var currentClock = 0.0;
            foreach (var (t, kind, root) in events)
            {
                var elapsed = Math.Max(currentClock, t - firstTickTime);
                if (kind == "tick")
                {
                    foreach (var obj in root.GetProperty("objs").EnumerateArray())
                    {
                        if (obj.GetProperty("name").GetString() == "@self" && obj.TryGetProperty("ut", out var utProp))
                        {
                            elapsed = Math.Max(currentClock, utProp.GetDouble() - firstUpdateTime);
                            break;
                        }
                    }
                }

                currentClock = elapsed;
                clock.AdvanceTo(TimeSpan.FromSeconds(elapsed));

                if (kind == "net")
                {
                    var dir = root.GetProperty("dir").GetString();
                    var raw = Convert.FromHexString(root.GetProperty("hex").GetString());
                    if (dir == "C" && raw.Length >= MessageHeader.GameActionSize && BitConverter.ToUInt32(raw, 0) == (uint)GameMessageOpcode.GameAction)
                    {
                        var actType = (GameActionType)BitConverter.ToUInt32(raw, 8);
                        if (actType == GameActionType.MoveToState)
                        {
                            var reader = new MessageReader(raw.AsSpan(MessageHeader.GameActionSize));
                            if (GameActionMoveToState.TryRead(ref reader, out var mts))
                            {
                                var fwd = mts.State.ForwardCommand ?? MotionCommand.Ready;
                                motion.SetKey(MotionCommand.WalkForward, fwd == MotionCommand.WalkForward || fwd == MotionCommand.RunForward);
                            }
                        }
                    }
                    else if (dir == "S" && raw.Length >= 4)
                    {
                        var inbound = new InboundMessage(GameMessageGroup.SmartboxQueue, raw);
                        table.Process(inbound, elapsed);
                        state.Process(inbound);
                        world.Process(inbound);
                    }
                }
                else if (kind == "tick")
                {
                    motion.Tick();
                    foreach (var obj in root.GetProperty("objs").EnumerateArray())
                    {
                        if (obj.GetProperty("name").GetString() != "@self")
                            continue;

                        var cell = uint.Parse(obj.GetProperty("cell").GetString(), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        var p = obj.GetProperty("pos");
                        var retailPos = new WorldPosition(cell, new Vector3(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle()), Quaternion.Identity);
                        var ours = motion.Position.Value;
                        errors.Add(ours.Distance(retailPos));
                        break;
                    }
                }
            }

            Assert.AreEqual(0, ((ListLogger)queue.Logger).Entries.Count);
            Assert.IsTrue(errors.Count >= 100, $"Expected >= 100 physics ticks, got {errors.Count}.");
            errors.Sort();
            var medianError = errors[errors.Count / 2];
            var finalOurs = motion.Position.Value;
            Console.WriteLine($"Shadow replay ({Path.GetFileName(capturePath)}): {errors.Count} ticks, median error = {medianError:F3} m, p90 = {errors[errors.Count * 9 / 10]:F3} m, final = 0x{finalOurs.Cell:X8} {finalOurs.Frame.Origin}");
            Assert.IsTrue(medianError < 0.45f, $"Median position error {medianError:F3} m exceeded 0.45 m threshold.");
            Assert.AreEqual(0xA9B40026u, finalOurs.Cell, "Final Holtburg downhill cell must match retail EoR (0xA9B40026).");
            Assert.AreEqual(66.005f, finalOurs.Frame.Origin.Z, 0.25f);
        }

        private static ClientPhysics RequirePhysics()
        {
            if (LocalPhysics.Value == null)
                Assert.Inconclusive("EoR Dats folder was not found.");

            return LocalPhysics.Value;
        }

        private static ClientPhysics LoadPhysics()
        {
            if (DatFiles.Folder != null)
                return DatFiles.Physics;

            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var dats = Path.Combine(dir.FullName, "Dats");
                if (ClientPhysics.IsIn(dats))
                    return ClientPhysics.Load(dats);
            }

            return null;
        }

        private static string FindShadowCapture()
        {
            var env = Environment.GetEnvironmentVariable("MAG_ACCLIENT_SHADOW_CAPTURE");
            if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
                return env;

            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var localDir = Path.Combine(dir.FullName, "resources", "shadow");
                if (Directory.Exists(localDir))
                {
                    var latest = Directory.EnumerateFiles(localDir, "eor-parity-baseline-*-shadow.jsonl").Order(StringComparer.Ordinal).LastOrDefault();
                    if (latest != null)
                        return latest;
                }
            }

            const string PluginResultsDir = @"D:\Games\Asheron's Call\Decal\Plugins\ClassicACETester\results";
            if (Directory.Exists(PluginResultsDir))
                return Directory.EnumerateFiles(PluginResultsDir, "eor-parity-baseline-*-shadow.jsonl").Order(StringComparer.Ordinal).LastOrDefault();

            return null;
        }

        [TestMethod]
        public void Snapshots_CarryNoHooksOfTheSetupsScript()
        {
            // The visual plays the scripts, so the physics world must not play them a second time.
            const uint Portal = 0x020001B3u;
            var clock = new ManualTimeProvider();
            using var world = new CharacterWorld(new RecordingQueue(new ListLogger()), RequirePhysics(), new CharacterState(), new ObjectTable(ObjectTracking.All), clock, manualTick: true);
            var motion = new Motion(world);
            world.EnterWorld(Character);
            SendToWorld(world, CreateMessage(Character, new WorldPosition(Holtburg, new Vector3(84f, 7.1f, 94.005f), Quaternion.Identity)));
            var portal = CreateMessage(Other, new WorldPosition(Holtburg, new Vector3(86f, 8f, 94.005f), Quaternion.Identity));
            SendToWorld(world, portal with { Physics = portal.Physics with { SetupId = Portal, MotionTableId = null, Movement = null } });

            var snapshots = new Dictionary<uint, WorldObjectSnapshot>();
            clock.Advance(0.1);
            Assert.IsTrue(motion.Tick());
            motion.CopySnapshots(snapshots);
            Assert.IsNull(snapshots[Other].ExecutedHooks);
        }

        private static GameMessageObjectCreate CreateMessage(uint id, WorldPosition? place, uint holder = 0)
        {
            return new GameMessageObjectCreate
            {
                ObjectId = id,
                Physics = new PhysicsDescription
                {
                    State = Solid,
                    SetupId = Human,
                    MotionTableId = HumanMotions,
                    Position = place,
                    Movement = new MovementData { CurrentStyle = MotionStance.NonCombat },
                    IsMovementAutonomous = false,
                    Sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1)
                },
                Weenie = new WeenieDescription
                {
                    Name = "Actor",
                    Type = ItemType.Creature,
                    ObjectFlags = (id >= 0x50000001 && id <= 0x5FFFFFFF) ? ObjectDescriptionFlag.Player : ObjectDescriptionFlag.None,
                    WielderId = holder != 0 ? holder : null
                }
            };
        }

        private static void SendToTable<T>(ObjectTable table, T message) where T : IGameMessage<T>
        {
            table.Process(new InboundMessage(GameMessageGroup.SmartboxQueue, RecordingSender.Write(message)), 0);
        }

        private static void SendToWorld<T>(CharacterWorld world, T message) where T : IGameMessage<T>
        {
            world.Process(new InboundMessage(GameMessageGroup.SmartboxQueue, RecordingSender.Write(message)));
        }

        private static void SendBoth<T>(ObjectTable table, CharacterWorld world, T message) where T : IGameMessage<T>
        {
            var inbound = new InboundMessage(GameMessageGroup.SmartboxQueue, RecordingSender.Write(message));
            table.Process(inbound, 0);
            world.Process(inbound);
        }
    }
}
