using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.GameEvents;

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

using GfxObj = ACE.Physics.Common.GfxObj;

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
        private const uint Third = 0x80000030;

        // The middle of Holtburg, and a human's model and animations.
        private const uint Holtburg = 0xA9B40019;
        private const uint Human = 0x02000001;
        private const uint HumanMotions = 0x09000001;

        private const PhysicsState Solid = PhysicsState.ReportCollisions | PhysicsState.Gravity | PhysicsState.EdgeSlide;

        private static readonly WorldPosition start = new WorldPosition(Holtburg, new Vector3(84, 7.1f, 94.005f), Quaternion.Identity);

        // A dungeon of two floors. A ramp goes up from its first room, and the room behind that one's wall is reached over the floor above.
        private const float FloorAbove = -24;
        private static readonly WorldPosition inTheDungeon = new WorldPosition(0x00150100, new Vector3(14, -11, -29.995f), Quaternion.Identity);
        private static readonly WorldPosition behindItsWall = new WorldPosition(0x00150102, new Vector3(19, -14, -29.995f), Quaternion.Identity);
        private static readonly WorldPosition besideTheRamp = new WorldPosition(0x00150100, new Vector3(9, -10, -29.995f), Quaternion.Identity);
        private static readonly WorldPosition beforeTheRamp = new WorldPosition(0x00150100, new Vector3(14, -9, -29.995f), Quaternion.Identity);
        private static readonly WorldPosition onTheRamp = new WorldPosition(0x00150100, new Vector3(9.03f, -9, -26.89f), Quaternion.Identity);

        // The house 27 m north of where the tests begin: its two doors, as a retail server has them, and a place in its room.
        private const uint WestDoor = 0x7A9B401E;
        private const uint EastDoor = 0x7A9B401F;
        private const PhysicsState Closed = PhysicsState.ReportCollisions | PhysicsState.HasPhysicsBSP;
        private static readonly WorldPosition westDoorAt =
            new WorldPosition(0xA9B4001A, new Vector3(75.7347f, 33.7347f, 94.082f), new Quaternion(0, 0, -0.38268292f, 0.92387974f));
        private static readonly WorldPosition eastDoorAt =
            new WorldPosition(0xA9B4001A, new Vector3(81.6744f, 33.6286f, 94.082f), new Quaternion(0, 0, 0.38268408f, 0.92387927f));
        private static readonly WorldPosition inTheHouse = new WorldPosition(0xA9B4016A, new Vector3(78.7f, 37, 94.005f), Quaternion.Identity);

        // A model for a part of an object that nothing collides with.
        private const uint PartToWalkThrough = 0x01000055;

        private readonly ManualTimeProvider clock = new ManualTimeProvider();
        private readonly RecordingQueue queue = new RecordingQueue(new ListLogger());
        private readonly ObjectTable table = new ObjectTable(ObjectTracking.All);

        // The doors that the character has had the server use.
        private readonly List<uint> used = new List<uint>();

        private CharacterWorld world;
        private Motion motion;

        [TestInitialize]
        public void EnterTheWorld()
        {
            EnterTheWorldAt(start);
        }

        private void EnterTheWorldAt(WorldPosition place)
        {
            world?.Dispose();
            world = new CharacterWorld(queue, DatFiles.Physics, new CharacterState(), table, clock) { Use = used.Add };
            motion = new Motion(world);

            table.Reset(Character);
            world.EnterWorld(Character);
            Create(Character, place);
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
        public void AHouseThatKeepsAPlayerOut_TellsItsScript()
        {
            var house = new DescribedWeenie(Other, new WeenieDescription
            {
                HouseOwnerId = Other,
                HouseRestrictions = new HouseRestrictions(0, 0, Array.Empty<HouseGuest>()),
                Script = (ushort)PlayScript.RestrictionEffectBlue,
            });
            var refused = 0u;
            var script = PlayScript.Invalid;
            house.Refused = (mover, played) => (refused, script) = (mover, played);

            Assert.IsFalse(house.CanMoveInto(new DescribedWeenie(Character, default)));

            Assert.AreEqual(Character, refused);
            Assert.AreEqual(PlayScript.RestrictionEffectBlue, script);
        }

        [TestMethod]
        public void AHouseBoughtAfterItAppeared_KeepsAStrangerOut()
        {
            Create(Other, start);
            var objects = (System.Collections.IDictionary)typeof(CharacterWorld)
                .GetField("objects", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .GetValue(world);
            var entry = objects[Other];
            var house = (DescribedWeenie)entry.GetType().GetField("Weenie").GetValue(entry);
            var stranger = new DescribedWeenie(Character, default);
            Assert.IsTrue(house.CanMoveInto(stranger));

            Send(new GameMessagePublicUpdateInstanceId(1, Other, PropertyInstanceId.HouseOwner, Other));
            var restrictions = new GameEventHouseUpdateRestrictions(1, Other, new HouseRestrictions(0, 0, Array.Empty<HouseGuest>()));
            world.Process(new InboundMessage(GameMessageGroup.UIQueue, RecordingSender.WriteEvent(Character, 1, restrictions)));

            Assert.IsFalse(house.CanMoveInto(stranger));
        }

        [TestMethod]
        [DataRow(false, DisplayName = "On land seen for the first time")]
        [DataRow(true, DisplayName = "On land it has been on before")]
        public void ACharacterTeleportedToAHousesLand_IsThere_AndComesInOnceTheHouseIsKnown(bool known)
        {
            // retail's own captures have such an arrival: the client reports the new place before the house has come
            var land = new WorldPosition(0x4B980034, new Vector3(144.862f, 77.782f, 38.005f), Quaternion.Identity);
            const uint House = 0x74B98040;
            var barrierHits = 0;
            world.HouseBarrierHit += (_, _, _) => barrierHits++;

            ushort sequence = 2;
            if (known)
            {
                Teleport(land with { Cell = 0x4B980001, Frame = new WorldFrame(new Vector3(12, 12, 40), Quaternion.Identity) });
                Teleport(start);
            }

            Teleport(land);
            Assert.AreEqual(land, motion.Position.Value);
            Assert.IsFalse(IsInACell());

            clock.Advance(1);
            Assert.AreEqual(land, motion.Position.Value);
            Assert.IsFalse(IsInACell(), "The house is not known.");

            CreateHouse(null);
            clock.Advance(0.1);
            Assert.IsTrue(IsInACell());
            Assert.AreEqual(0, motion.Position.Value.Distance(land), 0.1f);

            // Somebody else's now, and closed: a step is refused on the land itself, not only at its edge.
            Send(new GameMessageObjectDelete(House, 1));
            CreateHouse(Other);
            var before = motion.Position.Value;
            world.Do(commands =>
            {
                commands.HandleKeyboardCommand((uint)MotionCommand.WalkForward, true);
                return true;
            });
            clock.Advance(1);
            Assert.AreEqual(0, motion.Position.Value.Distance(before), 0.01f);
            Assert.AreNotEqual(0, barrierHits);

            // Kept out from the start, it shows no barrier while it waits.
            Teleport(start);
            barrierHits = 0;
            Teleport(land);
            clock.Advance(1);
            Assert.IsFalse(IsInACell());
            Assert.AreEqual(0, barrierHits);

            bool IsInACell() => world.Read(body => body.CurCell != null);

            void Teleport(WorldPosition place)
            {
                Assert.IsTrue(Send(new GameMessageUpdatePosition(Character, place, null, null, true, 1, sequence, sequence, ForcePositionSequence: 1)));
                sequence++;
            }

            void CreateHouse(uint? owner)
            {
                Send(new GameMessageObjectCreate
                {
                    ObjectId = House,
                    Physics = new PhysicsDescription { SetupId = Human, Position = land, State = PhysicsState.Ethereal, Sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, owner == null ? (ushort)1 : (ushort)2) },
                    Weenie = new WeenieDescription { Name = "House", Type = ItemType.Misc, Script = (ushort)PlayScript.RestrictionEffectBlue, HouseOwnerId = owner, HouseRestrictions = owner == null ? null : new HouseRestrictions(0, 0, Array.Empty<HouseGuest>()) },
                });
            }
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

        /// <summary>
        /// The server has the character strike, and says no more about its motion after the blow.
        /// </summary>
        [TestMethod]
        public void ACharacterThatStrikes_DoesNotMove()
        {
            Send(new GameMessageMovementEvent(Character, 1, MovementSequence: 2, ServerControlSequence: 2, IsAutonomous: false, new MovementData
            {
                CurrentStyle = MotionStance.SwordCombat,
                State = new InterpretedMotionState { CurrentStyle = MotionStance.SwordCombat, ForwardCommand = MotionCommand.ThrustMed },
            }));
            Assert.IsFalse(motion.IsMoving);
            clock.Advance(5);
            Assert.IsFalse(motion.IsMoving);

            Assert.IsTrue(motion.Start(MotionCommand.WalkForward));
            clock.Advance(1);
            Assert.IsTrue(motion.IsMoving);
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
        public void ACombatModeSwitch_WaitsForTheMotionsToEnd_NotForTheCharacterToStand()
        {
            Assert.IsTrue(motion.IsPlayerInReadyPosition(CombatMode.NonCombat, considerAttackingReady: false));
            Assert.IsTrue(motion.IsPlayerInReadyPosition(CombatMode.Magic, considerAttackingReady: false));

            motion.Start(MotionCommand.WalkForward);
            Assert.IsFalse(motion.IsPlayerInReadyPosition(CombatMode.NonCombat, considerAttackingReady: false), "It is still setting off.");

            clock.Advance(3);
            Assert.IsTrue(motion.IsMoving);
            Assert.IsTrue(motion.IsPlayerInReadyPosition(CombatMode.NonCombat, considerAttackingReady: false));
            Assert.IsTrue(motion.IsPlayerInReadyPosition(CombatMode.Melee, considerAttackingReady: false));
            Assert.IsFalse(motion.IsPlayerInReadyPosition(CombatMode.Missile), "It holds no bow.");
        }

        [TestMethod]
        public void TheRunKeyAlone_SaysNothing_AndAnAttackStopsTheRun()
        {
            motion.Start(MotionCommand.WalkForward);
            clock.Advance(1);
            queue.Sent.Clear();

            Assert.IsTrue(motion.HoldRunKey(true));
            Assert.IsFalse(queue.Sent.OfType<GameActionMoveToState>().Any());

            Assert.IsTrue(motion.MaybeStopCompletely());
            Assert.IsFalse(((GameActionMoveToState)queue.Sent.Last()).State.HasMovement);
            clock.Advance(2);
            Assert.IsTrue(motion.IsStandingStill);
        }

        [TestMethod]
        public void AMoveThatMayCharge_RunsAtAnyDistance()
        {
            var movement = new ACE.Physics.Common.MovementParameters { CanWalk = true, CanCharge = true, MoveTowards = true, DistanceToObject = 1f };
            var motionCommand = 0u;
            var holdKey = HoldKey.Invalid;
            var movingAway = false;
            movement.GetCommand(2f, 0f, ref motionCommand, ref holdKey, ref movingAway);

            Assert.AreEqual(HoldKey.Run, holdKey);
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

        /// <summary>
        /// The character is made anew where the update says, at its new size, and goes on with the keys that are held.
        /// </summary>
        [TestMethod]
        public void AnUpdateOfTheCharacter_MakesItAnew()
        {
            float Radius() => world.Read(body => body.GetRadius());

            var radius = Radius();
            Assert.IsTrue(motion.Start(MotionCommand.WalkForward));
            clock.Advance(1);

            var there = start with { Frame = new WorldFrame(start.Frame.Origin + new Vector3(0, -3, 0), Quaternion.Identity) };
            Send(new GameMessageUpdateObject(Character, default, new PhysicsDescription
            {
                State = Solid,
                SetupId = Human,
                MotionTableId = HumanMotions,
                Position = there,
                Scale = 2f,
                Movement = new MovementData { CurrentStyle = MotionStance.NonCombat },
                IsMovementAutonomous = true,
                Sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1),
            }, new WeenieDescription { Name = "Someone", Type = ItemType.Creature, ObjectFlags = ObjectDescriptionFlag.Player }));

            Assert.AreEqual(radius * 2, Radius(), 0.01f);
            Assert.AreEqual(0, motion.Position.Value.Distance(there), 0.1f);

            clock.Advance(1);
            var walked = motion.Position.Value.Frame.Origin.Y;
            Assert.IsTrue(walked > there.Frame.Origin.Y + 1);

            // With a model that the dat doesn't have, it keeps the body it has.
            Send(new GameMessageUpdateObject(Character, default, new PhysicsDescription
            {
                State = Solid,
                SetupId = 0x02FFFFFF,
                Sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 2),
            }, new WeenieDescription { Name = "Someone", Type = ItemType.Creature, ObjectFlags = ObjectDescriptionFlag.Player }));
            clock.Advance(1);
            Assert.AreEqual(radius * 2, Radius(), 0.01f);
            Assert.IsTrue(motion.Position.Value.Frame.Origin.Y > walked + 1);
        }

        [TestMethod]
        public void ObjectsAttachedInACircle_StayAsTheyWere()
        {
            // The first lists itself, and then is told to hang on what hangs on it.
            Create(Other, At(84, 20), children: new[] { new ChildObject(Other, ParentLocation.RightHand) });
            Create(Item, null, parent: Other);
            Send(new GameMessageParentEvent(Item, Other, ParentLocation.RightHand, Placement.RightHandCombat, ParentInstanceSequence: 1, ChildPositionSequence: 2));
            Send(new GameMessageParentEvent(Other, Other, ParentLocation.RightHand, Placement.RightHandCombat, ParentInstanceSequence: 1, ChildPositionSequence: 3));
            clock.Advance(1);

            var bodies = new List<SceneBody>();
            world.ReadBodies(bodies);
            Assert.AreEqual(2, bodies.Count);
        }

        [TestMethod]
        public void AnObjectHungWhereTheModelHasNoPlace_StaysWhereItWas()
        {
            // A portal has no hands.
            CreatePortal(Item, At(84, 14));
            Create(Other, At(84, 20));
            Send(new GameMessageParentEvent(Item, Other, ParentLocation.RightHand, Placement.RightHandCombat, ParentInstanceSequence: 1, ChildPositionSequence: 2));
            clock.Advance(1);

            var bodies = new List<SceneBody>();
            world.ReadBodies(bodies);
            Assert.AreEqual(1, bodies.Count(body => body.Id == Other));
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void AnItemThatItsHolderNoLongerLists_KeepsItsPlace(bool isMadeAnew)
        {
            Create(Other, At(84, 20), children: new[] { new ChildObject(Item, ParentLocation.RightHand) });
            if (isMadeAnew)
                Create(Other, At(84, 20), instance: 2);
            else
                Send(new GameMessageObjectDelete(Other, 1));

            var there = At(84, 14);
            Create(Item, there);
            clock.Advance(1);

            Assert.IsTrue(table.TryGet(Item, out var known));
            Assert.AreEqual(0u, known.ParentId);
            Assert.AreEqual(0, world.PositionOf(Item).Value.Distance(there), 0.5f);
        }

        /// <summary>
        /// The held object is told of by its own description, by an update, or by its holder's description before it exists itself.
        /// </summary>
        [TestMethod]
        [DataRow("own description")]
        [DataRow("update")]
        [DataRow("holder's description")]
        public void AMoveToAnObjectThatAnotherHolds_GoesToTheHolder(string toldBy)
        {
            var there = start with { Frame = new WorldFrame(new Vector3(84, 20, 94.005f), Quaternion.Identity) };

            Create(Other, there, children: toldBy == "holder's description" ? new[] { new ChildObject(Item, ParentLocation.RightHand) } : null);
            Create(Item, toldBy == "update" ? start : null, parent: toldBy == "own description" ? Other : 0);

            if (toldBy == "update")
                Send(new GameMessageParentEvent(Other, Item, ParentLocation.RightHand, Placement.RightHandCombat, ParentInstanceSequence: 1, ChildPositionSequence: 2));

            Assert.IsTrue(table.TryGet(Item, out var held));
            Assert.AreEqual(Other, held.ParentId);
            Assert.AreEqual(ParentLocation.RightHand, held.ParentLocation);

            Send(new GameMessageMovementEvent(Character, 1, MovementSequence: 2, ServerControlSequence: 2, IsAutonomous: false, new MovementData
            {
                Type = MovementType.MoveToObject,
                CurrentStyle = MotionStance.NonCombat,
                TargetId = Item,
                TargetCell = Holtburg,
                TargetOrigin = Vector3.Zero,
                Parameters = MovementParams.CanWalk | MovementParams.CanRun | MovementParams.CanCharge | MovementParams.MoveTowards | MovementParams.UseSpheres |
                    MovementParams.SetHoldKey | MovementParams.ModifyRawState | MovementParams.ModifyInterpretedState | MovementParams.CancelMoveTo,
                DistanceToObject = 0.6f,
                FailDistance = float.MaxValue,
                Speed = 1,
                WalkRunThreshold = 15,
                RunRate = 1.5f,
            }));

            clock.Advance(9);
            Assert.AreEqual(20, motion.Position.Value.Frame.Origin.Y, 2);

            // Put down, it has a place of its own again, and stays there when its former holder goes.
            Send(new GameMessageUpdatePosition(Item, start, null, null, true, 1, PositionSequence: 3, TeleportSequence: 1, ForcePositionSequence: 1));
            Send(new GameMessageObjectDelete(Other, 1));
            clock.Advance(1);
            Assert.AreEqual(0, world.PositionOf(Item).Value.Distance(start), 0.5f);

            // A holder that goes leaves nothing behind.
            Create(Other, there, instance: 2);
            Send(new GameMessageParentEvent(Other, Item, ParentLocation.RightHand, Placement.RightHandCombat, ParentInstanceSequence: 2, ChildPositionSequence: 4));
            Send(new GameMessageObjectDelete(Other, 2));
            clock.Advance(1);
            var bodies = new List<SceneBody>();
            world.ReadBodies(bodies);
            Assert.AreEqual(1, bodies.Count);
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
        [DataRow(false)]
        [DataRow(true)]
        public void ABlow_DrawsTheCharacterToItsTarget_UnlessItHoldsItsGround(bool holds)
        {
            // Three meters to the east, while the character faces north.
            Create(Other, start with { Frame = new WorldFrame(new Vector3(87, 7.1f, 94.005f), Quaternion.Identity) });

            // Raising its fists alone moves it by some centimeters.
            Send(new GameMessageMovementEvent(Character, 1, MovementSequence: 2, ServerControlSequence: 1, IsAutonomous: false, new MovementData
            {
                CurrentStyle = MotionStance.HandCombat,
                State = new InterpretedMotionState { CurrentStyle = MotionStance.HandCombat },
            }));
            clock.Advance(3);

            var before = motion.Position.Value;
            world.HoldAgainst(holds ? Other : 0);

            Send(new GameMessageMovementEvent(Character, 1, MovementSequence: 3, ServerControlSequence: 2, IsAutonomous: false, new MovementData
            {
                CurrentStyle = MotionStance.HandCombat,
                State = new InterpretedMotionState { CurrentStyle = MotionStance.HandCombat },
                StickyObjectId = Other,
            }));
            clock.Advance(2);

            var moved = motion.Position.Value.Distance(before);
            Assert.IsTrue(holds ? moved < 0.01f : moved > 1, $"{moved} m");
            Assert.AreEqual(90, motion.Position.Value.Frame.GetHeading(), 3);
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
        public void AnItemTakenOutOfAPack_IsForgottenAfter25Seconds_UnlessItTurnsUpAgain()
        {
            Create(Item, null, holder: Character);
            Create(Item + 1, null, holder: Character);
            Send(new GameMessageInventoryRemoveObject(Item));
            Send(new GameMessageInventoryRemoveObject(Item + 1));

            clock.Advance(20);
            Assert.AreEqual(3, world.ObjectCount);
            Assert.IsNull(world.GetGapTo(Item), "It has no place in the world.");

            Send(new GameMessageUpdatePosition(Item + 1, At(90, 7), null, null, true, 1, PositionSequence: 2, TeleportSequence: 1, ForcePositionSequence: 1));
            clock.Advance(20);
            Assert.AreEqual(2, world.ObjectCount);
            Assert.IsNotNull(world.GetGapTo(Item + 1));
        }

        [TestMethod]
        public void AnObjectThatCollidesByItsParts_CollidesByTheOnesPutInTheirPlace()
        {
            const uint NoSuchPart = 0x0100FFFF;
            Assert.IsNull(DatFiles.Physics.Data.GetGfxObj(PartToWalkThrough).PhysicsBsp);
            Assert.IsFalse(DatFiles.Physics.Data.PortalDat.AllFiles.ContainsKey(NoSuchPart));

            CloseTheHouse();
            var inTheWay = PartsOf(EastDoor);
            Assert.IsTrue(inTheWay.Any(part => part.PhysicsBsp != null));

            // One that the dat doesn't have, and one that comes late, change nothing.
            Send(new GameMessageObjDescEvent(EastDoor, Look(NoSuchPart, inTheWay.Count), 1, AppearanceSequence: 3));
            Send(new GameMessageObjDescEvent(EastDoor, Look(PartToWalkThrough, inTheWay.Count), 1, AppearanceSequence: 2));
            CollectionAssert.AreEqual(inTheWay, PartsOf(EastDoor));

            Send(new GameMessageObjDescEvent(EastDoor, Look(PartToWalkThrough, inTheWay.Count), 1, AppearanceSequence: 4));
            Assert.IsTrue(PartsOf(EastDoor).All(part => part.Id == PartToWalkThrough));

            // A change of colors leaves the parts as they are.
            Send(new GameMessageObjDescEvent(EastDoor, default, 1, AppearanceSequence: 5));
            Assert.IsTrue(PartsOf(EastDoor).All(part => part.Id == PartToWalkThrough));

            WalkIntoTheHouse_ThroughWhatWasADoor();
        }

        [TestMethod]
        public void AnObjectThatArrivesWithOtherParts_CollidesByThose()
        {
            CloseTheHouse(look: Look(PartToWalkThrough, 1));

            WalkIntoTheHouse_ThroughWhatWasADoor();
        }

        private void WalkIntoTheHouse_ThroughWhatWasADoor()
        {
            Create(Other, inTheHouse);
            var going = motion.GoToAsync(Other, 1.5f, TimeSpan.FromSeconds(60));
            WaitFor(() => going.IsCompleted, seconds: 30);
            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.AreEqual(0, used.Count);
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
        public void TheCharacter_TurnsToAnObject()
        {
            Create(Other, At(94, 7.1f));
            Create(Item, null, holder: Other);

            Assert.AreEqual(PursuitOutcome.Done, motion.Face(Other));
            clock.Advance(2);

            Assert.AreEqual(90, WorldGeometry.GetHeading(motion.Position.Value), 1);
            Assert.IsFalse(motion.IsMoving);

            // Not to itself, to what somebody holds, or to what it has never heard of.
            Assert.AreEqual(PursuitOutcome.NoObject, motion.Face(Character));
            Assert.AreEqual(PursuitOutcome.NoObject, motion.Face(Item));
            Assert.AreEqual(PursuitOutcome.NoObject, motion.Face(Third));
        }

        [TestMethod]
        public void TheCharacter_GoesToAnObject_AsAPlayerWouldRunThere()
        {
            Create(Other, At(96, 20));
            queue.Sent.Clear();

            var going = motion.GoToAsync(Other, 2, TimeSpan.FromSeconds(30));
            clock.Advance(6);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.IsTrue(DistanceTo(Other) <= 2, $"{DistanceTo(Other)} m");

            // It lets go of the key at 2 m, and comes to a stand within a meter of there.
            Assert.IsTrue(DistanceTo(Other) > 1, "It went on after it was near enough.");
            Assert.IsFalse(motion.IsMoving);

            // The server is told that it runs, and then that it stands. It turned to the object before it set off, so no key had to steer it.
            var states = queue.Sent.OfType<GameActionMoveToState>().ToList();
            Assert.AreEqual(2, states.Count);
            Assert.AreEqual(MotionCommand.WalkForward, states[0].State.ForwardCommand);
            Assert.AreEqual(HoldKey.Run, states[0].State.CurrentHoldKey);
            Assert.IsNull(states[0].State.TurnCommand);
            Assert.IsFalse(states[1].State.HasMovement);
            Assert.IsTrue(queue.Sent.OfType<GameActionAutonomousPosition>().Count() >= 3);
        }

        [TestMethod]
        public void AnObjectThatTouches_IsAsNearAsItGets()
        {
            Create(Other, At(84, 12));

            var going = motion.GoToAsync(Other, 0, TimeSpan.FromSeconds(30));
            clock.Advance(4);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.IsFalse(motion.IsMoving);
        }

        [TestMethod]
        public void SomethingInTheWay_EndsTheWay()
        {
            Create(Other, At(84, 12));
            Create(Third, At(84, 20));

            var going = motion.GoToAsync(Third, 2, TimeSpan.FromSeconds(30), PathFinding.Straight);
            clock.Advance(3);
            Assert.IsFalse(going.IsCompleted);

            clock.Advance(3);
            Assert.AreEqual(PursuitOutcome.Blocked, Outcome(going));
            Assert.IsFalse(((GameActionMoveToState)queue.Sent.Last(sent => sent is GameActionMoveToState)).State.HasMovement, "It still holds the key.");
            Assert.IsTrue(motion.Position.Value.Frame.Origin.Y < 12);
        }

        [TestMethod]
        [DataRow(PathFinding.Walk)]
        [DataRow(PathFinding.Sweep)]
        public void SomethingInTheWay_IsGoneAround(PathFinding finding)
        {
            Create(Other, At(84, 12));
            Create(Third, At(84, 20));

            var going = motion.GoToAsync(Third, 2, TimeSpan.FromSeconds(30), finding);
            var aside = 0f;

            for (var i = 0; i < 150 && !going.IsCompleted; i++)
            {
                clock.Advance(0.1);
                aside = Math.Max(aside, Math.Abs(motion.Position.Value.Frame.Origin.X - 84));
            }

            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.IsTrue(DistanceTo(Third) <= 2, $"{DistanceTo(Third)} m");

            // The two bodies are 0.96 m across together, so that is how far to one side the character has to pass.
            Assert.IsTrue(aside > 0.9f, $"{aside} m to one side");

            // The server is told what it is told of a player who holds the keys.
            Assert.IsTrue(queue.Sent.Skip(2).All(sent => sent is GameActionMoveToState || sent is GameActionAutonomousPosition));
            Assert.IsFalse(queue.Sent.OfType<GameActionMoveToState>().Last().State.HasMovement);
        }

        [TestMethod]
        [DataRow(PathFinding.Walk)]
        [DataRow(PathFinding.Sweep)]
        public void APortalInTheWay_IsKeptClearOf(PathFinding finding)
        {
            // Nothing holds a body up at a portal: the server takes whoever touches it.
            CreatePortal(Third, At(84, 14));

            var going = motion.GoToPlaceAsync(At(84, 21), true, 1, TimeSpan.FromSeconds(30), finding);
            var nearest = float.MaxValue;

            for (var i = 0; i < 150 && !going.IsCompleted; i++)
            {
                clock.Advance(0.1);
                nearest = Math.Min(nearest, DistanceTo(Third));
            }

            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.IsTrue(nearest > 1, $"It came within {nearest} m of the portal.");

            // One that it is sent to is gone to.
            going = motion.GoToAsync(Third, 0, TimeSpan.FromSeconds(30), finding);
            WaitFor(() => going.IsCompleted, 20);
            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.IsTrue(DistanceTo(Third) < nearest, $"{DistanceTo(Third)} m");

            // And from beside one it goes away.
            going = motion.GoToPlaceAsync(At(84, 21), true, 1, TimeSpan.FromSeconds(30), finding);
            WaitFor(() => going.IsCompleted, 20);
            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
        }

        [TestMethod]
        public void AHouseInTheWay_IsGoneAround()
        {
            // A house stands 28 m north of the character, and the object behind it.
            Create(Other, At(84, 45));

            var going = motion.GoToAsync(Other, 2, TimeSpan.FromSeconds(60));
            var aside = AsideAt(28, () => going.IsCompleted, seconds: 30);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.IsTrue(DistanceTo(Other) <= 2, $"{DistanceTo(Other)} m");

            // Straight at it, the character meets the house at y 34 and slides along its wall, which here takes it around too.
            // On a way around it has left that line long before.
            Assert.IsTrue(aside > 1, $"It passed y 28 {aside} m from the straight line.");

            EnterTheWorldAt(start);
            Create(Other, At(84, 45));

            going = motion.GoToAsync(Other, 2, TimeSpan.FromSeconds(60), PathFinding.Straight);
            aside = AsideAt(28, () => going.IsCompleted, seconds: 30);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.AreEqual(0f, aside.Value, 0.01f);
        }

        [TestMethod]
        [DataRow(PathFinding.Walk)]
        [DataRow(PathFinding.Sweep)]
        public void WithNoWayToAnObject_TheCharacterStaysWhereItIs(PathFinding finding)
        {
            Create(Third, At(84, 20));
            Surround(84, 20);

            var stood = motion.Position.Value;
            var sent = queue.Sent.Count;
            var going = motion.GoToAsync(Third, 0.5f, TimeSpan.FromSeconds(60), finding);
            clock.Advance(10);

            Assert.AreEqual(PursuitOutcome.Blocked, Outcome(going));
            Assert.AreEqual(stood, motion.Position.Value);
            Assert.AreEqual(sent, queue.Sent.Count, "It pressed no key.");
        }

        [TestMethod]
        public void AFollowerWithNoWay_Stands_AndLooksAgainLaterAndLater()
        {
            Create(Other, At(84, 20));
            Surround(84, 20);

            var stood = motion.Position.Value;
            var sent = queue.Sent.Count;

            Assert.AreEqual(PursuitOutcome.Done, world.Pursue(Other, 0.5f, follows: true, timeout: null, PathFinding.Walk, out var pursuit));

            // A search that finds nothing takes 6 seconds here. The next begins 5 seconds after it, and the one after that 10 seconds later.
            clock.Advance(10);
            Assert.AreEqual(1, pursuit.Searches);

            clock.Advance(3);
            Assert.AreEqual(2, pursuit.Searches);

            clock.Advance(12);
            Assert.AreEqual(2, pursuit.Searches);

            clock.Advance(4);
            Assert.AreEqual(3, pursuit.Searches);

            Assert.IsTrue(motion.IsFollowing);
            Assert.AreEqual(stood, motion.Position.Value);
            Assert.AreEqual(sent, queue.Sent.Count, "It pressed no key.");

            // Once the object is out from among them, the character goes to it.
            MoveOther(90, 20, sequence: 2);
            clock.Advance(8);

            Assert.IsTrue(DistanceTo(Other) < 1.6f, $"{DistanceTo(Other)} m");
            Assert.IsTrue(motion.IsFollowing);
            Assert.IsFalse(motion.IsMoving);
        }

        [TestMethod]
        public void AWayThatASweepFinds_IsCheckedByTheBodysOwnWalk()
        {
            // From here to there the sweep finds a way that the body can't walk. It is one of three such among 240 pairs of places around Holtburg.
            EnterTheWorldAt(new WorldPosition(0xA9B40022, new Vector3(100.970566f, 24.070562f, 94.005005f), Quaternion.Identity));
            Create(Other, new WorldPosition(0xA9B40022, new Vector3(50.93f, 75.19f, 80), Quaternion.Identity));
            clock.Advance(3);

            var swept = world.Read(body =>
            {
                Assert.IsTrue(Footing.TryStand(body, out var from));

                var goal = world.PositionOf(Other).Value;
                var search = new PathSearch(new SweepProbe(body), from, goal, 1.3f, place => place.To(goal).Length() <= 1.31f);
                Assert.AreEqual(true, search.Advance(float.MaxValue));

                var walk = new WalkProbe(body);
                var at = from;

                foreach (var place in search.Way)
                {
                    if (!PathSearch.TryLine(walk, at, place, out at))
                        return false;
                }

                return true;
            });

            Assert.IsFalse(swept, "The walk can follow the sweep's way here, so this place no longer shows what it is to show.");

            Assert.AreEqual(PursuitOutcome.Done, world.Pursue(Other, 1.5f, follows: false, timeout: 60, PathFinding.Sweep, out var pursuit));

            // Followed unchecked, the sweep's way takes the character against the corner of a house, where it stands until it looks again.
            var setOff = false;
            var stood = 0;

            for (var i = 0; i < 400 && !pursuit.Completion.IsCompleted; i++)
            {
                var was = motion.Position.Value;
                clock.Advance(0.1);
                var moved = was.Distance(motion.Position.Value);

                setOff |= moved > 0.2f;

                if (setOff && moved < 0.05f)
                    stood++;
            }

            Assert.AreEqual(PursuitOutcome.Done, Outcome(pursuit.Completion));
            Assert.IsTrue(DistanceTo(Other) <= 1.5f, $"{DistanceTo(Other)} m");
            Assert.AreEqual(2, pursuit.Searches, "The sweep's search, and the walk's after it.");
            Assert.IsTrue(stood < 10, $"It stood for {stood / 10.0} s on the way.");
        }

        [TestMethod]
        public void AnObjectThatGoesBehindAHouse_IsFollowedAroundIt()
        {
            Create(Other, At(84, 20));

            Assert.AreEqual(PursuitOutcome.Done, world.Pursue(Other, 3, follows: true, timeout: null, PathFinding.Walk, out var pursuit));
            clock.Advance(5);

            Assert.IsTrue(DistanceTo(Other) <= 3, $"{DistanceTo(Other)} m");
            Assert.AreEqual(0, pursuit.Searches, "Nothing was in the way.");

            MoveOther(84, 45, sequence: 2);
            clock.Advance(20);

            Assert.IsTrue(DistanceTo(Other) <= 3, $"{DistanceTo(Other)} m");
            Assert.IsTrue(motion.IsFollowing);
            Assert.IsFalse(motion.IsMoving);
            Assert.AreEqual(1, pursuit.Searches);
        }

        [TestMethod]
        public void AWay_IsKept_WhileItsEndHasTheObjectInAFreeLine()
        {
            // The object stands behind the house, and goes on north while the character is on its way around.
            Create(Other, At(84, 45));

            Assert.AreEqual(PursuitOutcome.Done, world.Pursue(Other, 3, follows: true, timeout: null, PathFinding.Walk, out var pursuit));
            clock.Advance(3);

            Assert.AreEqual(1, pursuit.Searches);
            Assert.IsTrue(motion.IsMoving);
            Assert.IsTrue(motion.Position.Value.Frame.Origin.Y < 30);

            MoveOther(84, 50, sequence: 2);
            clock.Advance(15);

            Assert.IsTrue(DistanceTo(Other) <= 3, $"{DistanceTo(Other)} m");
            Assert.IsFalse(motion.IsMoving);
            Assert.AreEqual(1, pursuit.Searches, "From where it was, the house is in the way: it would have had to stand and look again.");
        }

        [TestMethod]
        [DataRow(PathFinding.Walk, 1)]
        [DataRow(PathFinding.Sweep, 2)]
        public void InADungeon_SomebodyBehindAWall_IsReachedOverTheFloorAbove(PathFinding finding, int searches)
        {
            // The two stand 5.8 m apart with a wall between. The way is 53 m: up a ramp, along the floor above and down into the next room.
            EnterTheWorldAt(inTheDungeon);
            Create(Other, behindItsWall);
            clock.Advance(1);

            Assert.AreEqual(PursuitOutcome.Done, world.Pursue(Other, 1.5f, follows: false, timeout: 120, finding, out var pursuit));
            var highest = Highest(() => pursuit.Completion.IsCompleted, seconds: 60);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(pursuit.Completion));
            Assert.IsTrue(DistanceTo(Other) <= 1.5f, $"{DistanceTo(Other)} m");
            Assert.IsTrue(highest > FloorAbove - 0.5f, $"It got as high as {highest}.");

            // Indoors a sweep goes level, so it gets up no ramp and finds no way. Then the walk looks.
            Assert.AreEqual(searches, pursuit.Searches);
        }

        [TestMethod]
        public void WithAWallBetween_BeingNearIsNotBeingThere()
        {
            // Six meters are asked for, and the two stand 5.8 m apart, but with a wall between.
            EnterTheWorldAt(inTheDungeon);
            Create(Other, behindItsWall);
            clock.Advance(1);

            var stood = motion.Position.Value;
            var going = motion.GoToAsync(Other, 6, TimeSpan.FromSeconds(120));
            var highest = Highest(() => going.IsCompleted, seconds: 60);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.IsTrue(DistanceTo(Other) <= 6, $"{DistanceTo(Other)} m");
            Assert.IsTrue(highest > FloorAbove - 0.5f, $"It got as high as {highest}.");
            Assert.IsTrue(stood.Distance(motion.Position.Value) > 3, $"It ended {stood.Distance(motion.Position.Value)} m from where it stood.");
        }

        [TestMethod]
        public void SomebodyOnTheRampAbove_IsGoneUpTo()
        {
            // The other stands on the ramp, 3.1 m above the floor that the character is on and 1 m from it on the map.
            EnterTheWorldAt(besideTheRamp);
            Create(Other, onTheRamp);
            clock.Advance(1);

            Assert.AreEqual(PursuitOutcome.Done, world.Pursue(Other, 2, follows: false, timeout: 120, PathFinding.Walk, out var pursuit));
            clock.Advance(0.5);

            // On the map the other is as near as the character has to come. It isn't there, so it looks for a way before it takes a step.
            Assert.AreEqual(1, pursuit.Searches);

            Highest(() => pursuit.Completion.IsCompleted, seconds: 60);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(pursuit.Completion));
            Assert.IsTrue(DistanceTo(Other) <= 2, $"{DistanceTo(Other)} m");
            Assert.IsTrue(motion.Position.Value.Frame.Origin.Z > besideTheRamp.Frame.Origin.Z + 1, "It is still on the floor below.");
        }

        [TestMethod]
        public void SomebodyUpARamp_IsGoneStraightTo()
        {
            // The character stands before the foot of the ramp and the other 5 m up it. Three meters are asked for.
            // Where a straight walk gets within those on the map, it is 3.5 m from the other, who is 2 m higher up. It has to be tried further.
            EnterTheWorldAt(beforeTheRamp);
            Create(Other, onTheRamp);
            clock.Advance(1);

            Assert.AreEqual(PursuitOutcome.Done, world.Pursue(Other, 3, follows: false, timeout: 60, PathFinding.Walk, out var pursuit));
            Highest(() => pursuit.Completion.IsCompleted, seconds: 30);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(pursuit.Completion));
            Assert.IsTrue(DistanceTo(Other) <= 3, $"{DistanceTo(Other)} m");
            Assert.AreEqual(0, pursuit.Searches);
        }

        [TestMethod]
        public void ThePlaceItIsSentTo_IsWhereTheCharacterGoes()
        {
            var going = motion.GoToPlaceAsync(At(96, 20), isHeightKnown: true, 1, TimeSpan.FromSeconds(30));
            WaitFor(() => going.IsCompleted, seconds: 10);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.IsTrue(motion.Position.Value.Distance(At(96, 20)) <= 1);

            // As near as can be is half a meter: a frame may take the character past anything less.
            going = motion.GoToPlaceAsync(start, isHeightKnown: true, 0, TimeSpan.FromSeconds(30));
            WaitFor(() => going.IsCompleted, seconds: 10);
            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.IsTrue(motion.Position.Value.Distance(start) <= 0.5f);

            // A house is in between.
            going = motion.GoToPlaceAsync(At(84, 45), isHeightKnown: true, 2, TimeSpan.FromSeconds(60));
            WaitFor(() => going.IsCompleted, seconds: 30);
            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));

            going = motion.GoToPlaceAsync(start, isHeightKnown: true, 2, TimeSpan.FromSeconds(2));
            clock.Advance(3);
            Assert.AreEqual(PursuitOutcome.TimedOut, Outcome(going));
            Assert.IsFalse(motion.IsMoving);
        }

        [TestMethod]
        [DataRow(0x2581u, 30, DisplayName = "Over an edge that holds a frame's stride and not a longer one")]
        [DataRow(0xE64Eu, 0, DisplayName = "From Hebian-to, along the edge of deep water")]
        [DataRow(0xDA55u, 270, DisplayName = "From Shoushi, along a face too steep to climb")]
        public void AFarPlaceOnTheMap_IsGoneToInLegs(uint landblock, int heading)
        {
            TeleportTo(landblock, 2);
            var place = OnTheMapFrom(motion.Position.Value, units: 8, heading);

            Assert.AreEqual(PursuitOutcome.Done, world.Pursue(place, isHeightKnown: false, 2, 1200, PathFinding.Walk, out var pursuit));
            TravelUntil(() => pursuit.Completion.IsCompleted, seconds: 600);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(pursuit.Completion));

            var left = motion.Position.Value.GetOffset(place);
            Assert.IsTrue(new Vector2(left.X, left.Y).Length() <= 2, $"{left} is left.");
            Assert.IsFalse(motion.IsMoving);
        }

        [TestMethod]
        public void APlaceBeyondTheSea_IsGivenUp()
        {
            TeleportTo(0x7D64, 2);
            var place = OnTheMapFrom(motion.Position.Value, units: 8, heading: 180);

            Assert.AreEqual(PursuitOutcome.Done, world.Pursue(place, isHeightKnown: false, 2, 1200, PathFinding.Walk, out var pursuit));
            TravelUntil(() => pursuit.Completion.IsCompleted, seconds: 600);

            Assert.AreEqual(PursuitOutcome.Blocked, Outcome(pursuit.Completion));
            Assert.IsFalse(motion.IsMoving);
        }

        [TestMethod]
        public void InADungeon_APlaceBehindAWall_IsReachedOverTheFloorAbove()
        {
            EnterTheWorldAt(inTheDungeon);

            var going = motion.GoToPlaceAsync(behindItsWall, isHeightKnown: true, 1.5f, TimeSpan.FromSeconds(120));
            var highest = Highest(() => going.IsCompleted, seconds: 60);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.IsTrue(motion.Position.Value.Distance(behindItsWall) <= 1.5f);
            Assert.IsTrue(highest > FloorAbove - 0.5f, $"It got as high as {highest}.");
        }

        [TestMethod]
        public void APlaceThatCantBeWalkedTo_IsOutOfReach()
        {
            // A dungeon from outdoors, a place off the map, and none at all.
            Assert.AreEqual(PursuitOutcome.OutOfReach, GoTo(inTheDungeon));
            Assert.AreEqual(PursuitOutcome.OutOfReach, GoTo(new WorldPosition(0xFFFF0001, Vector3.One, Quaternion.Identity)));
            Assert.AreEqual(PursuitOutcome.OutOfReach, GoTo(default));

            // The land and another dungeon from a dungeon.
            EnterTheWorldAt(inTheDungeon);
            Assert.AreEqual(PursuitOutcome.OutOfReach, GoTo(start));
            Assert.AreEqual(PursuitOutcome.OutOfReach, GoTo(new WorldPosition(0x01E50123, new Vector3(30, -40, 0), Quaternion.Identity)));
            Assert.IsFalse(motion.IsMoving);
        }

        private PursuitOutcome GoTo(WorldPosition place)
        {
            return Outcome(motion.GoToPlaceAsync(place, isHeightKnown: true, 2, TimeSpan.FromSeconds(60)));
        }

        /// <summary>
        /// The place so many units of the map's coordinates from another, in a direction.
        /// </summary>
        private static WorldPosition OnTheMapFrom(WorldPosition from, double units, int heading)
        {
            Assert.IsTrue(WorldGeometry.TryGetMapCoordinates(from, out var north, out var east));

            var angle = heading * Math.PI / 180;
            Assert.IsTrue(WorldGeometry.TryGetPlace(north + units * Math.Cos(angle), east + units * Math.Sin(angle), out var place));

            return place;
        }

        /// <summary>
        /// Lets time pass, and has the server confirm every second where the character is, as a server does.
        /// Without that a character gets no further than 50 m from the last place that the server had it in.
        /// </summary>
        private void TravelUntil(Func<bool> isOver, int seconds)
        {
            for (var i = 0; i < seconds && !isOver(); i++)
            {
                clock.Advance(1);
                Send(new GameMessageUpdatePosition(Character, motion.Position.Value, null, null, true, 1, PositionSequence: (ushort)(i + 3), TeleportSequence: 2, ForcePositionSequence: 1));
            }
        }

        [TestMethod]
        public void ACreatureInBetween_HidesNothing()
        {
            // Somebody stands halfway to the object, which is 4 m away. Five are asked for.
            Create(Third, At(84, 9.1f));
            Create(Other, At(84, 11.1f));

            var sent = queue.Sent.Count;
            var going = motion.GoToAsync(Other, 5, TimeSpan.FromSeconds(30));
            clock.Advance(0.2);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.AreEqual(sent, queue.Sent.Count, "It pressed a key.");
        }

        [TestMethod]
        public void AThingInBetween_Hides()
        {
            // What stands halfway to the object is no creature. The character goes aside until it has the object in a free line.
            Create(Third, At(84, 9.1f), type: ItemType.Misc);
            Create(Other, At(84, 11.1f));

            var going = motion.GoToAsync(Other, 5, TimeSpan.FromSeconds(30));
            var aside = 0f;

            for (var i = 0; i < 150 && !going.IsCompleted; i++)
            {
                clock.Advance(0.1);
                aside = Math.Max(aside, Math.Abs(motion.Position.Value.Frame.Origin.X - 84));
            }

            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.IsTrue(DistanceTo(Other) <= 5, $"{DistanceTo(Other)} m");
            Assert.IsTrue(aside > 0.2f, $"{aside} m to one side");
        }

        [TestMethod]
        [DataRow(PathFinding.Walk)]
        [DataRow(PathFinding.Sweep)]
        public void AClosedDoorInTheWay_IsOpened(PathFinding finding)
        {
            CloseTheHouse();
            Create(Other, inTheHouse);

            var going = motion.GoToAsync(Other, 1.5f, TimeSpan.FromSeconds(60), finding);

            // It stands before a door, and only then has the server use it.
            WaitFor(() => used.Count > 0 || going.IsCompleted, seconds: 30);
            Assert.AreEqual(1, used.Count);
            Assert.IsFalse(((GameActionMoveToState)queue.Sent.Last(sent => sent is GameActionMoveToState)).State.HasMovement, "It still holds a key.");
            Assert.IsFalse(motion.IsMoving, "It used the door on the run.");

            var stood = motion.Position.Value;
            clock.Advance(2);
            Assert.IsFalse(going.IsCompleted);
            Assert.AreEqual(0, stood.Distance(motion.Position.Value), 0.05, "It didn't wait for the door.");

            // A retail server opens a door with a motion and says nothing else of it. The motion's animation makes the door ethereal.
            Open(used[0]);
            WaitFor(() => going.IsCompleted, seconds: 20);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.IsTrue(DistanceTo(Other) <= 1.5f, $"{DistanceTo(Other)} m");
            Assert.IsTrue(motion.Position.Value.IsIndoors);
            Assert.AreEqual(1, used.Count, "A door that is open is closed by using it.");
        }

        [TestMethod]
        public void WhileADoorOpens_TheServerMayMoveTheCharacter()
        {
            CloseTheHouse();
            Create(Other, inTheHouse);

            var going = motion.GoToAsync(Other, 1.5f, TimeSpan.FromSeconds(60));
            WaitFor(() => used.Count > 0 || going.IsCompleted, seconds: 30);
            Assert.AreEqual(1, used.Count);

            // A server takes the character to what it uses, or turns it there, before it has the use happen.
            TakeTheCharacterTo(used[0]);

            var sent = queue.Sent.OfType<GameActionMoveToState>().Count();
            clock.Advance(1);
            Assert.IsFalse(going.IsCompleted, "The server's move ended the way.");
            Assert.AreEqual(sent, queue.Sent.OfType<GameActionMoveToState>().Count(), "A key pressed meanwhile would end the server's move, and the use with it.");

            Open(used[0]);
            WaitFor(() => going.IsCompleted, seconds: 20);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.IsTrue(motion.Position.Value.IsIndoors);
        }

        [TestMethod]
        public void AFollowerThatWaitsForADoor_GoesOnFollowing_WhenTheOtherComesToIt()
        {
            CloseTheHouse();
            Create(Other, inTheHouse);

            Assert.AreEqual(PursuitOutcome.Done, motion.Follow(Other, 1.5f));
            WaitFor(() => used.Count > 0, seconds: 30);
            Assert.AreEqual(1, used.Count);

            TakeTheCharacterTo(used[0]);
            clock.Advance(0.5);

            // The other is beside the character now, and the door stays shut.
            var beside = motion.Position.Value.Frame.Origin;
            MoveOther(beside.X + 0.7f, beside.Y - 0.7f, sequence: 2);
            clock.Advance(1);

            Assert.IsTrue(motion.IsFollowing, "The server's move to the door ended the following.");

            // It follows again, with its own keys.
            MoveOther(beside.X + 0.7f, beside.Y - 12, sequence: 3);
            clock.Advance(4);

            Assert.IsTrue(motion.IsFollowing);
            Assert.IsTrue(DistanceTo(Other) <= 2.5f, $"{DistanceTo(Other)} m");
        }

        [TestMethod]
        public void ADoorThatStaysShut_IsLeftForAnother_AndThenTheWayIsGivenUp()
        {
            CloseTheHouse();
            Create(Other, inTheHouse);

            // Neither door opens, as a locked one doesn't. The server answers the use of such a one like any other.
            var going = motion.GoToAsync(Other, 1.5f, TimeSpan.FromSeconds(120));
            WaitFor(() => going.IsCompleted, seconds: 90);

            Assert.AreEqual(PursuitOutcome.Blocked, Outcome(going));
            CollectionAssert.AreEquivalent(new[] { WestDoor, EastDoor }, used, "Each door is tried once.");
            Assert.IsFalse(motion.Position.Value.IsIndoors);
        }

        [TestMethod]
        public void ALockedDoor_IsLeftAtOnce_WhenTheServerSaysItIsLocked()
        {
            CloseTheHouse();
            Create(Other, inTheHouse);

            var going = motion.GoToAsync(Other, 1.5f, TimeSpan.FromSeconds(120));
            WaitFor(() => used.Count == 1, seconds: 30);

            // Another door's sound is not this one's.
            Send(new GameMessageSound(used[0] == WestDoor ? EastDoor : WestDoor, Sound.OpenFailDueToLock, 1));
            clock.Advance(1);
            Assert.IsFalse(motion.IsMoving, "It didn't wait for the door that it used.");

            Send(new GameMessageSound(used[0], Sound.OpenFailDueToLock, 1));
            WaitFor(() => motion.IsMoving, seconds: 1.5);
            Assert.IsTrue(motion.IsMoving, "It waited for a door that it knew to be locked.");

            WaitFor(() => used.Count == 2, seconds: 30);
            Open(used[1]);
            WaitFor(() => going.IsCompleted, seconds: 20);
            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
        }

        [TestMethod]
        public void ALockedDoor_IsUnlocked_WhenThatIsAskedFor()
        {
            var unlocked = new List<uint>();
            var unlocking = new TaskCompletionSource<bool>();
            world.Unlock = (door, _) =>
            {
                unlocked.Add(door);
                return unlocking.Task;
            };

            CloseTheHouse();
            Create(Other, inTheHouse);

            var going = motion.GoToAsync(Other, 1.5f, TimeSpan.FromSeconds(120), unlocks: true);
            WaitFor(() => used.Count == 1, seconds: 30);
            Assert.AreEqual(0, unlocked.Count, "It tried a key before it knew the door to be locked.");

            Send(new GameMessageSound(used[0], Sound.OpenFailDueToLock, 1));
            clock.Advance(0.5);
            CollectionAssert.AreEqual(used, unlocked);

            // A lockpick may take its time, and the character stands there meanwhile.
            clock.Advance(20);
            Assert.AreEqual(1, used.Count);
            Assert.IsFalse(motion.IsMoving);

            // It uses the door again once that is unlocked, and goes through.
            unlocking.SetResult(true);
            SpinWait.SpinUntil(() => { clock.Advance(0.1); return used.Count == 2; }, TimeSpan.FromSeconds(5));
            CollectionAssert.AreEqual(new[] { unlocked[0], unlocked[0] }, used);

            Open(used[0]);
            WaitFor(() => going.IsCompleted, seconds: 20);
            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.AreEqual(1, unlocked.Count);
        }

        [TestMethod]
        public void ALockedDoorThatNothingOpens_IsLeftForAnother_AndAWayThatEndsEndsTheUnlocking()
        {
            var unlocked = new List<uint>();
            var given = new List<CancellationToken>();
            world.Unlock = (door, cancellationToken) =>
            {
                unlocked.Add(door);
                given.Add(cancellationToken);
                return unlocked.Count == 1 ? Task.FromResult(false) : new TaskCompletionSource<bool>().Task.WaitAsync(cancellationToken);
            };

            CloseTheHouse();
            Create(Other, inTheHouse);

            var going = motion.GoToAsync(Other, 1.5f, TimeSpan.FromSeconds(120), unlocks: true);
            WaitFor(() => used.Count == 1, seconds: 30);
            Send(new GameMessageSound(used[0], Sound.OpenFailDueToLock, 1));

            WaitFor(() => used.Count == 2, seconds: 30);
            Assert.AreEqual(2, used.Distinct().Count(), "It went back to the door that nothing opened.");
            Send(new GameMessageSound(used[1], Sound.OpenFailDueToLock, 1));
            WaitFor(() => unlocked.Count == 2, seconds: 2);
            CollectionAssert.AreEqual(used, unlocked);
            Assert.IsFalse(given[1].IsCancellationRequested);

            motion.StopAll();
            Assert.AreEqual(PursuitOutcome.Stopped, Outcome(going));
            Assert.IsTrue(SpinWait.SpinUntil(() => given[1].IsCancellationRequested, TimeSpan.FromSeconds(5)), "It went on trying keys.");
        }

        [TestMethod]
        public void ADoorThatStayedShut_IsTriedAgainAfterAMinute()
        {
            CloseTheHouse();
            Create(Other, inTheHouse);

            // A follower doesn't give up, and looks for a way again and again.
            Assert.AreEqual(PursuitOutcome.Done, motion.Follow(Other, 1.5f));

            WaitFor(() => used.Count == 2, seconds: 60);
            CollectionAssert.AreEquivalent(new[] { WestDoor, EastDoor }, used);

            clock.Advance(40);
            Assert.AreEqual(2, used.Count, "It tried a door again that had just stayed shut.");

            WaitFor(() => used.Count > 2, seconds: 120);
            Assert.IsTrue(used.Count > 2, "It never tried a door again.");
        }

        [TestMethod]
        public void AnOpenDoor_IsWalkedThrough()
        {
            // A door that is open when the character first sees it is described as ethereal.
            CloseTheHouse(Closed | PhysicsState.Ethereal);
            Create(Other, inTheHouse);

            var going = motion.GoToAsync(Other, 1.5f, TimeSpan.FromSeconds(60));
            WaitFor(() => going.IsCompleted, seconds: 30);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.AreEqual(0, used.Count);
        }

        /// <summary>
        /// Whether a walk from square to square goes through a doorway depends on where the squares lie, which is where the character stands.
        /// Over the first squares of a search no way is found from any of these places.
        /// </summary>
        [TestMethod]
        [DataRow(103.98f, 16.14f)]
        [DataRow(107.99f, 13.51f)]
        [DataRow(116.12f, 13.51f)]
        [DataRow(122.99f, 19.97f)]
        public void ADoorwayThatNoSquareLiesBefore_IsFound(float x, float y)
        {
            EnterTheWorldAt(At(x, y) with { Cell = 0xA9B40001u + (uint)(x / 24) * 8 + (uint)(y / 24) });

            // Holtburg's barkeeper, where a retail server has them: three doorways in.
            Create(Other, new WorldPosition(0xA9B40155, new Vector3(106.23f, 36.18f, 94.005f), Quaternion.Identity));

            var going = motion.GoToAsync(Other, 1.5f, TimeSpan.FromSeconds(60));
            WaitFor(() => going.IsCompleted, seconds: 60);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.IsTrue(motion.Position.Value.IsIndoors);
        }

        /// <summary>
        /// Holtburg's shopkeeper stands behind a counter. The server lets the shop be used from 5 m.
        /// </summary>
        [TestMethod]
        public void SomebodyBehindACounter_IsReachedFromWhereTheServerLetsThemBeUsed()
        {
            Create(Other, new WorldPosition(0xA9B40141, new Vector3(139.23f, 18.33f, 94.005f), Quaternion.Identity));

            var going = motion.GoToAsync(Other, 1.5f, TimeSpan.FromSeconds(60));
            WaitFor(() => going.IsCompleted, seconds: 60);
            Assert.AreEqual(PursuitOutcome.Blocked, Outcome(going));

            going = motion.GoToAsync(Other, 5, TimeSpan.FromSeconds(60));
            WaitFor(() => going.IsCompleted, seconds: 60);
            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
        }

        [TestMethod]
        public void ADoorThatAPlayerCantUse_IsAWall()
        {
            // Such a door opens by a lever, or not at all.
            CloseTheHouse(usable: Usable.No);
            Create(Other, inTheHouse);

            var going = motion.GoToAsync(Other, 1.5f, TimeSpan.FromSeconds(60));
            WaitFor(() => going.IsCompleted, seconds: 30);

            Assert.AreEqual(PursuitOutcome.Blocked, Outcome(going));
            Assert.AreEqual(0, used.Count);
        }

        [TestMethod]
        public void ACharacterThatGoesStraight_OpensNoDoor()
        {
            CloseTheHouse();
            Create(Other, inTheHouse);

            var going = motion.GoToAsync(Other, 1.5f, TimeSpan.FromSeconds(60), PathFinding.Straight);
            WaitFor(() => going.IsCompleted, seconds: 30);

            Assert.AreEqual(PursuitOutcome.Blocked, Outcome(going));
            Assert.AreEqual(0, used.Count);
        }

        [TestMethod]
        public void ALineThroughAClosedDoor_NeedsNoSearch()
        {
            // The east door faces south-east, and the two are on a line through its doorway.
            EnterTheWorldAt(At(84.5f, 30.8f));
            CloseTheHouse();
            Create(Other, new WorldPosition(0xA9B4016A, new Vector3(79.7f, 35.6f, 94.005f), Quaternion.Identity));

            Assert.AreEqual(PursuitOutcome.Done, world.Pursue(Other, 1.5f, follows: false, timeout: 60, PathFinding.Walk, out var pursuit));

            WaitFor(() => used.Count > 0 || pursuit.Completion.IsCompleted, seconds: 30);
            CollectionAssert.AreEqual(new[] { EastDoor }, used);

            Open(EastDoor);
            WaitFor(() => pursuit.Completion.IsCompleted, seconds: 20);

            Assert.AreEqual(PursuitOutcome.Done, pursuit.Completion.Result);
            Assert.AreEqual(0, pursuit.Searches);
        }

        [TestMethod]
        public void SomebodyJustBehindADoor_IsThereOnceItOpens()
        {
            CloseTheHouse();
            Create(Other, new WorldPosition(0xA9B4016A, new Vector3(81.2f, 35, 94.005f), Quaternion.Identity));

            // Near enough from before the door, but for the door.
            var going = motion.GoToAsync(Other, 2.5f, TimeSpan.FromSeconds(60));
            WaitFor(() => used.Count > 0 || going.IsCompleted, seconds: 30);
            Assert.AreEqual(1, used.Count);
            Assert.IsTrue(DistanceTo(Other) < 2.5f, $"{DistanceTo(Other)} m");

            clock.Advance(1);
            Assert.IsFalse(going.IsCompleted);

            var stood = motion.Position.Value;
            Open(used[0]);
            WaitFor(() => going.IsCompleted, seconds: 20);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.AreEqual(stood, motion.Position.Value, "It turned or took a step that it didn't have to.");
        }

        [TestMethod]
        public void ADoorThatTheCharacterIsSentTo_IsNotOpened()
        {
            EnterTheWorldAt(At(82, 28));
            CloseTheHouse();

            // At a walk, because a runner that lets go of its keys where it would open a door goes on until it touches that door.
            Assert.IsTrue(motion.Run(false));

            var going = motion.GoToAsync(EastDoor, 0.1f, TimeSpan.FromSeconds(60));
            WaitFor(() => going.IsCompleted, seconds: 30);

            Assert.AreEqual(PursuitOutcome.Done, Outcome(going));
            Assert.AreEqual(0, used.Count);
        }

        [TestMethod]
        public void TheWayToAnObject_EndsWhenItCantGoOn()
        {
            // The object goes away.
            Create(Other, At(84, 60));
            var going = motion.GoToAsync(Other, 2, TimeSpan.FromSeconds(30), PathFinding.Straight);
            clock.Advance(1);
            Assert.IsTrue(motion.IsMoving);

            Send(new GameMessageObjectDelete(Other, 1));
            clock.Advance(0.5);
            Assert.AreEqual(PursuitOutcome.NoObject, Outcome(going));
            Assert.IsFalse(motion.IsMoving);

            // Time runs out.
            Create(Third, At(84, 100));
            going = motion.GoToAsync(Third, 2, TimeSpan.FromSeconds(2), PathFinding.Straight);
            clock.Advance(1.5);
            Assert.IsFalse(going.IsCompleted);
            clock.Advance(1);
            Assert.AreEqual(PursuitOutcome.TimedOut, Outcome(going));
            Assert.IsFalse(motion.IsMoving);

            // The caller stops waiting.
            using (var cancel = new CancellationTokenSource())
            {
                going = motion.GoToAsync(Third, 2, TimeSpan.FromSeconds(30), PathFinding.Straight, cancel.Token);
                clock.Advance(1);
                cancel.Cancel();

                Assert.AreEqual(PursuitOutcome.Stopped, Outcome(going));
                clock.Advance(0.1);
                Assert.IsFalse(motion.IsMoving);
            }

            // The character is told to do something else.
            going = motion.GoToAsync(Third, 2, TimeSpan.FromSeconds(30), PathFinding.Straight);
            clock.Advance(1);
            motion.Start(MotionCommand.WalkBackwards);
            Assert.AreEqual(PursuitOutcome.Stopped, Outcome(going));
            Assert.AreEqual(MotionCommand.WalkBackwards, ((GameActionMoveToState)queue.Sent.Last()).State.ForwardCommand);
            motion.StopAll();

            // The server moves the character itself.
            going = motion.GoToAsync(Third, 2, TimeSpan.FromSeconds(30), PathFinding.Straight);
            clock.Advance(1);
            queue.Sent.Clear();

            Send(new GameMessageMovementEvent(Character, 1, MovementSequence: 2, ServerControlSequence: 2, IsAutonomous: false,
                new MovementData { Type = MovementType.Invalid, CurrentStyle = MotionStance.NonCombat }));
            clock.Advance(0.1);

            Assert.AreEqual(PursuitOutcome.Interrupted, Outcome(going));
            Assert.AreEqual(0, queue.Sent.OfType<GameActionMoveToState>().Count(), "The server has the character: a key let go says nothing.");

            // What isn't there can't be gone to.
            Assert.AreEqual(PursuitOutcome.NoObject, Outcome(motion.GoToAsync(Other, 2, TimeSpan.FromSeconds(30), PathFinding.Straight)));
        }

        [TestMethod]
        public void AnObjectThatMovesAbout_IsFollowed()
        {
            Create(Other, At(84, 20));

            Assert.AreEqual(PursuitOutcome.Done, motion.Follow(Other, 3, PathFinding.Straight));
            clock.Advance(5);

            Assert.IsTrue(DistanceTo(Other) <= 3, $"{DistanceTo(Other)} m");
            Assert.IsFalse(motion.IsMoving);
            Assert.IsTrue(motion.IsFollowing);

            // Half a meter past the distance doesn't set it off again.
            var stood = motion.Position.Value;
            MoveOther(84, 20 + 3.5f - DistanceTo(Other), sequence: 2);
            clock.Advance(2);

            Assert.AreEqual(3.5f, DistanceTo(Other), 0.1f);
            Assert.AreEqual(stood, motion.Position.Value);

            // Further off does, and the object's turn to one side on the way is followed with the turn key.
            MoveOther(84, 45, sequence: 3);
            clock.Advance(2);
            Assert.IsTrue(motion.IsMoving);

            queue.Sent.Clear();
            MoveOther(92, 45, sequence: 4);
            clock.Advance(8);

            Assert.IsTrue(DistanceTo(Other) <= 3, $"{DistanceTo(Other)} m");
            Assert.IsFalse(motion.IsMoving);
            Assert.IsTrue(queue.Sent.OfType<GameActionMoveToState>().Any(state => state.State.TurnCommand == MotionCommand.TurnRight));
            Assert.IsFalse(queue.Sent.OfType<GameActionMoveToState>().Last().State.HasMovement);

            // Told to stop, it follows no longer.
            Assert.IsTrue(motion.StopAll());
            Assert.IsFalse(motion.IsFollowing);

            MoveOther(84, 20, sequence: 5);
            clock.Advance(3);
            Assert.IsFalse(motion.IsMoving);

            // It follows until the object goes.
            Assert.AreEqual(PursuitOutcome.Done, motion.Follow(Other, 3, PathFinding.Straight));
            clock.Advance(1);
            Send(new GameMessageObjectDelete(Other, 1));
            clock.Advance(0.5);

            Assert.IsFalse(motion.IsFollowing);
            Assert.IsFalse(motion.IsMoving);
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

        /// <summary>
        /// A place on the ground of Holtburg, by its distance from the landblock's west and south edges.
        /// </summary>

        private static WorldPosition At(float x, float y)
        {
            return start with { Frame = new WorldFrame(new Vector3(x, y, 94.005f), Quaternion.Identity) };
        }

        /// <summary>
        /// Eight others stand around a place shoulder to shoulder, so that no body gets to its middle.
        /// </summary>
        private void Surround(float x, float y)
        {
            for (var i = 0; i < 8; i++)
                Create(0x80000100 + (uint)i, At(x + 1.3f * MathF.Sin(i * MathF.PI / 4), y + 1.3f * MathF.Cos(i * MathF.PI / 4)));
        }

        /// <summary>
        /// Lets time pass, and says how far east or west of where it began the character was when it first got as far north as <paramref name="y"/>.
        /// </summary>
        private float? AsideAt(float y, Func<bool> isOver, double seconds)
        {
            float? aside = null;

            for (var i = 0; i < seconds * 10 && !isOver(); i++)
            {
                clock.Advance(0.1);

                var at = motion.Position.Value.Frame.Origin;
                if (aside == null && at.Y >= y)
                    aside = Math.Abs(at.X - start.Frame.Origin.X);
            }

            return aside;
        }

        /// <summary>
        /// The server describes the two doors of the house.
        /// </summary>
        private void CloseTheHouse(PhysicsState state = Closed, Usable usable = Usable.Remote, ObjectAppearance look = default)
        {
            foreach (var (id, place) in new[] { (WestDoor, westDoorAt), (EastDoor, eastDoorAt) })
            {
                Send(new GameMessageObjectCreate
                {
                    ObjectId = id,
                    Appearance = look,
                    Physics = new PhysicsDescription
                    {
                        State = state,
                        SetupId = 0x020019FF,
                        MotionTableId = 0x09000202,
                        Position = place,
                        Movement = new MovementData { CurrentStyle = MotionStance.NonCombat },
                        IsMovementAutonomous = false,
                        Sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1),
                    },
                    Weenie = new WeenieDescription
                    {
                        Name = "Door",
                        Type = ItemType.Misc,
                        ObjectFlags = ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Attackable | ObjectDescriptionFlag.Door,
                        Usable = usable,
                        UseRadius = 2,
                    },
                });
            }
        }

        /// <summary>
        /// A look in which every part of an object is this one.
        /// </summary>
        private static ObjectAppearance Look(uint partId, int count)
        {
            return new ObjectAppearance(0, null, null, Enumerable.Range(0, count).Select(index => new AnimPartChange((byte)index, partId)).ToArray());
        }

        private List<GfxObj> PartsOf(uint objectId)
        {
            return world.Read(self => self.World.GetObject(objectId).PartArray.Parts.Select(part => part.GfxObj).ToList());
        }

        /// <summary>
        /// The server moves the character to a door, as it does for one that uses it.
        /// </summary>
        private void TakeTheCharacterTo(uint doorId)
        {
            var door = doorId == WestDoor ? westDoorAt : eastDoorAt;

            Send(new GameMessageMovementEvent(Character, 1, MovementSequence: 2, ServerControlSequence: 2, IsAutonomous: false, new MovementData
            {
                Type = MovementType.MoveToObject,
                CurrentStyle = MotionStance.NonCombat,
                TargetId = doorId,
                TargetCell = door.Cell,
                TargetOrigin = door.Frame.Origin,
                Parameters = MovementParams.CanWalk | MovementParams.CanRun | MovementParams.CanCharge | MovementParams.MoveTowards | MovementParams.UseSpheres |
                    MovementParams.SetHoldKey | MovementParams.ModifyRawState | MovementParams.ModifyInterpretedState | MovementParams.CancelMoveTo,
                DistanceToObject = 2,
                FailDistance = float.MaxValue,
                Speed = 1,
                WalkRunThreshold = 15,
                RunRate = 1.5f,
            }));
        }

        /// <summary>
        /// The server opens a door, as a retail server does: with the motion alone.
        /// </summary>
        private void Open(uint doorId)
        {
            Send(new GameMessageMovementEvent(doorId, 1, MovementSequence: 2, ServerControlSequence: 1, IsAutonomous: false, new MovementData
            {
                CurrentStyle = MotionStance.NonCombat,
                State = new InterpretedMotionState { CurrentStyle = MotionStance.NonCombat, ForwardCommand = MotionCommand.On },
            }));
        }

        private void WaitFor(Func<bool> isOver, double seconds)
        {
            for (var i = 0; i < seconds * 10 && !isOver(); i++)
                clock.Advance(0.1);
        }

        /// <summary>
        /// Lets time pass, and says how high the character got.
        /// </summary>
        private float Highest(Func<bool> isOver, double seconds)
        {
            var highest = motion.Position.Value.Frame.Origin.Z;

            for (var i = 0; i < seconds * 10 && !isOver(); i++)
            {
                clock.Advance(0.1);
                highest = Math.Max(highest, motion.Position.Value.Frame.Origin.Z);
            }

            return highest;
        }

        private float DistanceTo(uint objectId)
        {
            return motion.Position.Value.Distance(world.PositionOf(objectId).Value);
        }

        /// <summary>
        /// The server says that the other object is somewhere else now.
        /// </summary>
        private void MoveOther(float x, float y, ushort sequence)
        {
            Send(new GameMessageUpdatePosition(Other, At(x, y), null, null, true, 1, PositionSequence: sequence, TeleportSequence: 1, ForcePositionSequence: 1));
        }

        private static PursuitOutcome Outcome(Task<PursuitOutcome> going)
        {
            Assert.IsTrue(going.Wait(TimeSpan.FromSeconds(5)), "It never ended.");
            return going.Result;
        }

        private void Create(uint id, WorldPosition? place, ushort position = 1, ushort instance = 1, uint holder = 0, uint motions = HumanMotions, uint setup = Human,
            ItemType type = ItemType.Creature, uint parent = 0, IReadOnlyList<ChildObject> children = null)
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
                    ParentId = parent != 0 ? parent : null,
                    ParentLocation = parent != 0 ? ParentLocation.RightHand : ParentLocation.None,
                    Children = children,
                    Movement = new MovementData { CurrentStyle = MotionStance.NonCombat },
                    IsMovementAutonomous = false,
                    Sequences = new ObjectSequences(position, 1, 1, 1, 1, 1, 1, 1, instance),
                },
                Weenie = new WeenieDescription
                {
                    Name = "Someone",
                    Type = type,
                    ObjectFlags = id == Character ? ObjectDescriptionFlag.Player : ObjectDescriptionFlag.None,
                    WielderId = holder != 0 ? holder : null,
                },
            });
        }

        private void CreatePortal(uint id, WorldPosition place)
        {
            Send(new GameMessageObjectCreate
            {
                ObjectId = id,
                Physics = new PhysicsDescription
                {
                    State = PhysicsState.Ethereal | PhysicsState.ReportCollisions,
                    SetupId = 0x020001B3,
                    Position = place,
                    Sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1),
                },
                Weenie = new WeenieDescription { Name = "Portal", Type = ItemType.Portal, ObjectFlags = ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Portal },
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
