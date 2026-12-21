using System;
using System.Linq;
using System.Numerics;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests.Movement
{
    /// <summary>
    /// Moves a character about on the land of the dat files, with a clock that the test moves on.
    /// The tests are inconclusive without the files.
    /// </summary>
    [TestClass]
    public class CharacterWorldTests
    {
        private const uint Character = 0x50000001;
        private const uint Other = 0x80000010;
        private const uint Item = 0x80000020;

        // The middle of Holtburg, and a human's model and animations.
        private const uint Holtburg = 0xA9B40019;
        private const uint Human = 0x02000001;
        private const uint HumanMotions = 0x09000001;

        private const PhysicsState Solid = PhysicsState.ReportCollisions | PhysicsState.Gravity | PhysicsState.EdgeSlide;

        private static readonly WorldPosition start = new WorldPosition(Holtburg, new Vector3(84, 7.1f, 94.005f), Quaternion.Identity);

        private readonly ManualTimeProvider clock = new ManualTimeProvider();
        private readonly RecordingQueue queue = new RecordingQueue(new ListLogger());
        private readonly ObjectTable table = new ObjectTable(ObjectTracking.All);

        private CharacterWorld world;
        private Motion motion;

        [TestInitialize]
        public void EnterTheWorld()
        {
            world = new CharacterWorld(queue, DatFiles.Physics, new CharacterState(), table, clock);
            motion = new Motion(world);

            table.Reset(Character);
            world.EnterWorld(Character);
            Create(Character, start);
            clock.Advance(1);
        }

        [TestCleanup]
        public void NothingFailed()
        {
            world?.Dispose();

            var entries = ((ListLogger)queue.Logger).Entries;
            Assert.AreEqual(0, entries.Count, string.Join(Environment.NewLine, entries));
        }

        [TestMethod]
        public void ACharacterThatArrives_SaysWhatItDoes_AndThenWhereItStands()
        {
            Assert.AreEqual(2, queue.Sent.Count);

            var state = (GameActionMoveToState)queue.Sent[0];
            Assert.AreEqual(start, state.Position);
            Assert.IsFalse(state.Contact, "The retail client hasn't read the land by then.");
            Assert.IsFalse(state.State.HasMovement);

            var place = (GameActionAutonomousPosition)queue.Sent[1];
            Assert.IsTrue(place.Contact);
            Assert.AreEqual(0, place.Position.Distance(start), 0.1f);

            // Standing still, it says no more.
            clock.Advance(30);
            Assert.AreEqual(2, queue.Sent.Count);
            Assert.IsTrue(motion.IsOnGround);
            Assert.IsFalse(motion.IsMoving);
        }

        [TestMethod]
        public void ACharacterThatRuns_SaysSo_AndReportsItsPlaceEverySecond()
        {
            queue.Sent.Clear();

            Assert.IsTrue(motion.Start(MotionCommand.WalkForward));
            var state = (GameActionMoveToState)queue.Sent.Single();
            Assert.AreEqual(MotionCommand.WalkForward, state.State.ForwardCommand);
            Assert.AreEqual(HoldKey.Run, state.State.CurrentHoldKey, "A new character runs without the run key.");
            Assert.IsTrue(state.Contact);

            clock.Advance(3.5);
            Assert.IsTrue(motion.IsMoving);

            var places = queue.Sent.OfType<GameActionAutonomousPosition>().ToList();
            Assert.IsTrue(places.Count >= 3, $"{places.Count} reports");

            // North, as it faces, and as fast as a character that never learned to run.
            var moved = motion.Position.Value.Distance(start);
            Assert.IsTrue(moved > 10 && moved < 20, $"{moved} m");
            Assert.AreEqual(start.Frame.Origin.X, motion.Position.Value.Frame.Origin.X, 0.5f);

            Assert.IsTrue(motion.Stop(MotionCommand.WalkForward));
            Assert.IsFalse(((GameActionMoveToState)queue.Sent.Last()).State.HasMovement);

            clock.Advance(2);
            Assert.IsFalse(motion.IsMoving);

            // The table of known objects has it where it is, whatever the server last said.
            Create(Character, start, position: 2);
            Assert.AreEqual(motion.Position, table.Player.Position);
        }

        [TestMethod]
        public void ACharacterThatWalks_IsSlower()
        {
            Assert.IsTrue(motion.Run(false));
            queue.Sent.Clear();

            motion.Start(MotionCommand.WalkForward);
            Assert.IsNull(((GameActionMoveToState)queue.Sent.Single()).State.CurrentHoldKey);

            clock.Advance(2);
            var walked = motion.Position.Value.Distance(start);

            Assert.IsTrue(motion.Run(true));
            var from = motion.Position.Value;
            clock.Advance(2);

            Assert.IsTrue(motion.Position.Value.Distance(from) > walked * 1.2f, "It runs no faster than it walks.");
        }

        [TestMethod]
        public void ATurn_EndsAtTheHeading()
        {
            Assert.IsTrue(motion.TurnTo(90));
            clock.Advance(3);

            Assert.AreEqual(90, WorldGeometry.GetHeading(motion.Position.Value), 1);
            Assert.IsFalse(motion.IsMoving);
            Assert.AreEqual(90, WorldGeometry.GetHeading(((GameActionAutonomousPosition)queue.Sent.Last()).Position), 1, "The server isn't told how the character faces.");
        }

        [TestMethod]
        public void AJump_IsToldWhenTheCharacterLeavesTheGround_AndEndsOnIt()
        {
            queue.Sent.Clear();
            Assert.IsTrue(motion.Jump(0.5f));
            Assert.IsTrue(((GameActionMoveToState)queue.Sent.Last()).StandingLongJump);
            Assert.IsFalse(motion.Jump(), "It is getting ready for another.");

            clock.Advance(0.6);
            var jump = queue.Sent.OfType<GameActionJump>().Single();
            Assert.AreEqual(0.5f, jump.Extent, 0.001f);
            Assert.IsTrue(jump.Velocity.Z > 0);
            Assert.IsFalse(motion.IsOnGround);

            var places = queue.Sent.OfType<GameActionAutonomousPosition>().Count();
            clock.Advance(0.1);
            Assert.AreEqual(places, queue.Sent.OfType<GameActionAutonomousPosition>().Count(), "A character in the air doesn't say where it is.");

            clock.Advance(3);
            Assert.IsTrue(motion.IsOnGround);
            Assert.AreEqual(0, motion.Position.Value.Distance(start), 0.5f);
        }

        [TestMethod]
        public void ATeleport_PutsTheCharacterThere_AndTellsTheServerOnce()
        {
            motion.Start(MotionCommand.WalkForward);
            clock.Advance(1);
            queue.Sent.Clear();

            var elsewhere = new WorldPosition(0x016C01BC, new Vector3(49.2f, -31.9f, 0.005f), Quaternion.Identity);

            Assert.IsTrue(Send(new GameMessageUpdatePosition(Character, elsewhere, null, null, true, 1, PositionSequence: 2, TeleportSequence: 2, ForcePositionSequence: 1)));
            Assert.AreEqual(elsewhere, ((GameActionMoveToState)queue.Sent.Single()).Position);
            Assert.AreEqual(2, ((GameActionMoveToState)queue.Sent.Single()).TeleportSequence);
            Assert.AreEqual(elsewhere.Cell, table.Player?.Position.Cell ?? elsewhere.Cell);

            // An older one, and an ordinary update, leave it alone.
            Assert.IsFalse(Send(new GameMessageUpdatePosition(Character, start, null, null, true, 1, PositionSequence: 3, TeleportSequence: 1, ForcePositionSequence: 1)));
            Assert.IsFalse(Send(new GameMessageUpdatePosition(Character, start, null, null, true, 1, PositionSequence: 4, TeleportSequence: 2, ForcePositionSequence: 1)));
            Assert.AreEqual(0x016Cu, motion.Position.Value.Landblock);
        }

        [TestMethod]
        public void AForcedPosition_IsAnsweredWithTheCharactersPlace()
        {
            queue.Sent.Clear();

            var near = new WorldPosition(Holtburg, new Vector3(86, 9, 94.005f), new Quaternion(0, 0, 1, 0));
            Assert.IsFalse(Send(new GameMessageUpdatePosition(Character, near, null, null, true, 1, PositionSequence: 2, TeleportSequence: 1, ForcePositionSequence: 2)));

            var place = (GameActionAutonomousPosition)queue.Sent.Single();
            Assert.AreEqual(2, place.ForcePositionSequence);
            Assert.AreEqual(0, place.Position.Distance(near), 0.1f);
            Assert.AreEqual(start.Frame.Orientation, place.Position.Frame.Orientation, "It faces as it did.");
        }

        [TestMethod]
        public void AMoveTheServerGivesTheCharacter_IsMade_AndAKeyEndsIt()
        {
            Create(Other, start with { Frame = new WorldFrame(new Vector3(84, 20, 94.005f), Quaternion.Identity) });

            Send(new GameMessageMovementEvent(Character, 1, MovementSequence: 2, ServerControlSequence: 2, IsAutonomous: false, new MovementData
            {
                Type = MovementType.MoveToObject,
                CurrentStyle = MotionStance.NonCombat,
                TargetId = Other,
                TargetCell = Holtburg,
                TargetOrigin = new Vector3(84, 20, 94.005f),
                Parameters = MovementParams.CanWalk | MovementParams.CanRun | MovementParams.CanCharge | MovementParams.MoveTowards | MovementParams.UseSpheres |
                    MovementParams.SetHoldKey | MovementParams.ModifyRawState | MovementParams.ModifyInterpretedState | MovementParams.CancelMoveTo,
                DistanceToObject = 0.6f,
                FailDistance = float.MaxValue,
                Speed = 1,
                WalkRunThreshold = 15,
                RunRate = 1.5f,
            }));

            clock.Advance(1);
            var underway = motion.Position.Value.Distance(start);
            Assert.IsTrue(underway > 1, $"{underway} m");

            clock.Advance(8);
            Assert.AreEqual(20, motion.Position.Value.Frame.Origin.Y, 2);
            Assert.IsFalse(motion.IsMoving);

            // The client's own movement carries the number of the server's.
            motion.Start(MotionCommand.WalkBackwards);
            Assert.AreEqual(2, ((GameActionMoveToState)queue.Sent.Last()).ServerControlSequence);
        }

        [TestMethod]
        public void TheCharacter_RunsIntoASolidObject()
        {
            Create(Other, start with { Frame = new WorldFrame(new Vector3(84, 12, 94.005f), Quaternion.Identity) });

            motion.Start(MotionCommand.WalkForward);
            clock.Advance(3);

            Assert.IsTrue(motion.Position.Value.Frame.Origin.Y < 12, $"It ran through it, to {motion.Position.Value.Frame.Origin.Y}.");

            // Once it is gone the way is free, for a character that doesn't press straight on.
            // retail: CTransition::find_transitional_position refuses a step that the last collision cancels, and so never forgets that collision.
            Send(new GameMessageObjectDelete(Other, 1));
            motion.Start(MotionCommand.SideStepRight);
            clock.Advance(0.3);
            motion.Stop(MotionCommand.SideStepRight);
            clock.Advance(2);

            Assert.IsTrue(motion.Position.Value.Frame.Origin.Y > 14, $"It is held up by what isn't there, at {motion.Position.Value.Frame.Origin.Y}.");
        }

        [TestMethod]
        public void MessagesAboutAnObject_WaitForIt()
        {
            var first = start with { Frame = new WorldFrame(new Vector3(90, 7, 94.005f), Quaternion.Identity) };
            var second = start with { Frame = new WorldFrame(new Vector3(90, 9, 94.005f), Quaternion.Identity) };

            Send(new GameMessageUpdatePosition(Other, second, null, null, true, 1, PositionSequence: 2, TeleportSequence: 2, ForcePositionSequence: 1));
            Assert.AreEqual(1, world.ObjectCount);

            Create(Other, first);
            Assert.AreEqual(2, world.ObjectCount);
            Assert.AreEqual(0, world.PositionOf(Other).Value.Distance(second), 0.1f);

            // Another creation of it takes its place, and a message for the first is ignored.
            Create(Other, first, instance: 2);
            Assert.AreEqual(2, world.ObjectCount);
            Send(new GameMessageObjectDelete(Other, 1));
            Assert.AreEqual(2, world.ObjectCount);
            Send(new GameMessageObjectDelete(Other, 2));
            Assert.AreEqual(1, world.ObjectCount);
        }

        [TestMethod]
        public void WhatTheCharacterLeavesBehind_IsForgotten_WithWhatItHolds()
        {
            Create(Other, start with { Frame = new WorldFrame(new Vector3(90, 7, 94.005f), Quaternion.Identity) });
            Create(Item, null, holder: Other);
            Create(Item + 1, null, holder: Character);
            clock.Advance(40);
            Assert.AreEqual(4, world.ObjectCount);

            Send(new GameMessageUpdatePosition(Character, new WorldPosition(0x016C01BC, new Vector3(49.2f, -31.9f, 0.005f), Quaternion.Identity), null, null, true, 1,
                PositionSequence: 2, TeleportSequence: 2, ForcePositionSequence: 1));

            clock.Advance(20);
            Assert.AreEqual(4, world.ObjectCount);

            // The holder goes after 25 s, and what it held 25 s after that.
            clock.Advance(15);
            Assert.AreEqual(3, world.ObjectCount);

            clock.Advance(35);
            Assert.AreEqual(2, world.ObjectCount, "Its own item stays.");
        }

        [TestMethod]
        public void AnObjectWhoseModelTheDatLacks_IsLeftOut()
        {
            const uint NoSuchModel = 0x0200FFFF;
            Assert.IsFalse(DatFiles.Physics.Data.PortalDat.AllFiles.ContainsKey(NoSuchModel));

            Create(Other, start with { Frame = new WorldFrame(new Vector3(90, 7, 94.005f), Quaternion.Identity) }, setup: NoSuchModel);

            Assert.AreEqual(1, world.ObjectCount);
            Assert.IsNull(world.PositionOf(Other));
        }

        [TestMethod]
        public void TheLandTheCharacterLeavesBehind_IsDropped_AndReadAgainWhenItComesBack()
        {
            // A row of landblocks to the west of Holtburg, one after the other, so that each stands at the edge of the one before.
            const int First = 0x70;
            const int Count = 55;

            for (var i = 0; i < Count; i++)
                TeleportTo((uint)(First + i) << 8 | 0xB4, (ushort)(i + 2));

            Assert.IsTrue(world.LandblockCount > Count, $"{world.LandblockCount} landblocks are held.");

            // The next sweep finds more than the world keeps, and drops all but the ones around the character.
            clock.Advance(6);
            Assert.IsTrue(world.LandblockCount <= 5, $"{world.LandblockCount} landblocks are held.");

            var held = world.LandblockCount;
            TeleportTo(First << 8 | 0xB4, Count + 2);

            Assert.AreEqual(held + 1, world.LandblockCount);
            Assert.AreEqual((uint)First << 8 | 0xB4, motion.Position.Value.Landblock);
        }

        [TestMethod]
        public void ACreatureThatTurnsAndSidestepsAtOnce_DoesntEndTheProcess()
        {
            // In these tables each of the two motions starts the other again, without end.
            foreach (var motions in new uint[] { 0x090001A9, 0x0900020F, 0x09000230 })
            {
                foreach (var style in new[] { MotionStance.NonCombat, MotionStance.HandCombat })
                {
                    Create(Other, start with { Frame = new WorldFrame(new Vector3(90, 7, 94.005f), Quaternion.Identity) }, motions: motions);

                    Send(new GameMessageMovementEvent(Other, 1, MovementSequence: 2, ServerControlSequence: 1, IsAutonomous: false, new MovementData
                    {
                        CurrentStyle = style,
                        State = new InterpretedMotionState
                        {
                            CurrentStyle = style,
                            ForwardCommand = MotionCommand.RunForward,
                            SidestepCommand = MotionCommand.SideStepRight,
                            TurnCommand = MotionCommand.TurnRight,
                        },
                    }));

                    clock.Advance(0.5);
                    Send(new GameMessageObjectDelete(Other, 1));
                }
            }
        }

        [TestMethod]
        public void AfterTheWorld_NothingMoves()
        {
            world.LeaveWorld();
            queue.Sent.Clear();
            clock.Advance(5);

            Assert.IsFalse(motion.Start(MotionCommand.WalkForward));
            Assert.IsNull(motion.Position);
            Assert.AreEqual(0, queue.Sent.Count);
        }

        [TestMethod]
        public void WithoutTheDatFiles_TheCharacterCantBeMoved()
        {
            var standing = new Motion(null);

            Assert.IsFalse(standing.IsAvailable);
            Assert.IsFalse(standing.Start(MotionCommand.WalkForward));
            Assert.IsFalse(standing.Jump());
            Assert.IsNull(standing.Position);
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => standing.Start(MotionCommand.Dead));
        }

        /// <summary>
        /// Has the server put the character in the middle of a landblock, just above its ground.
        /// </summary>
        /// <param name="landblock">The landblock's number, with its place from the west in the high byte.</param>
        private void TeleportTo(uint landblock, ushort sequence)
        {
            // The square that is fifth from the west and from the south, which is cell 0x25.
            var place = new WorldPosition(landblock << 16 | 0x25, new Vector3(108, 108, DatFiles.HighestGroundIn(landblock, 4, 4) + 0.005f), Quaternion.Identity);

            Assert.IsTrue(Send(new GameMessageUpdatePosition(Character, place, null, null, true, 1, sequence, sequence, ForcePositionSequence: 1)));
            clock.Advance(0.05);
        }

        private void Create(uint id, WorldPosition? place, ushort position = 1, ushort instance = 1, uint holder = 0, uint motions = HumanMotions, uint setup = Human)
        {
            Send(new GameMessageObjectCreate
            {
                ObjectId = id,
                Physics = new PhysicsDescription
                {
                    State = Solid,
                    SetupId = setup,
                    MotionTableId = motions,
                    Position = place,
                    Movement = new MovementData { CurrentStyle = MotionStance.NonCombat },
                    IsMovementAutonomous = false,
                    Sequences = new ObjectSequences(position, 1, 1, 1, 1, 1, 1, 1, instance),
                },
                Weenie = new WeenieDescription
                {
                    Name = "Someone",
                    Type = ItemType.Creature,
                    ObjectFlags = id == Character ? ObjectDescriptionFlag.Player : ObjectDescriptionFlag.None,
                    WielderId = holder != 0 ? holder : null,
                },
            });
        }

        /// <returns>Whether it teleported the character.</returns>
        private bool Send<T>(T message) where T : IGameMessage<T>
        {
            var inbound = new InboundMessage(GameMessageGroup.SmartboxQueue, RecordingSender.Write(message));

            table.Process(inbound, 0);
            return world.Process(inbound);
        }
    }
}
