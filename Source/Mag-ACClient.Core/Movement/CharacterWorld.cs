using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using ACE.Networking.Common.Messages.GameEvents;

using Microsoft.Extensions.Logging;

using AnimationFrame = ACE.DatLoader.Entity.AnimationFrame;
using AnimationHook = ACE.DatLoader.Entity.AnimationHook;
using ACE.DatLoader.Entity.AnimationHooks;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;
using ACE.Physics.Common;

using Mag_ACClient.Core.Networking;

using AnimationPartChange = ACE.DatLoader.Entity.AnimationPartChange;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// The world around the character, with the retail client's physics: the land, the buildings, and the objects the server has described, each moving
    /// as the server last said.
    /// The character moves in it as it is told to, and the server hears of it when the retail client would say so.<para />
    /// The frame runs on a timer, and the server's messages come from the session.
    /// One lock keeps them apart, and what a frame queues to send goes out after the lock is let go.<para />
    /// retail: SmartBox, CPhysics, CObjectMaint
    /// </summary>
    internal sealed class CharacterWorld : ICharacterMovement
    {
        // retail: CPhysics::UseTime moves the objects on once a thirtieth of a second has passed. A timer counts in whole milliseconds.
        private static readonly TimeSpan framePeriod = TimeSpan.FromMilliseconds(34);

        private const double SweepInterval = 5.0;

        private const TransientStateFlags OnGround = TransientStateFlags.Contact | TransientStateFlags.OnWalkable;

        // How long something out of view is kept, and from how many landblocks away it is out of view.
        // The same as in ObjectTable, which says where they come from.
        private const double KeepOutOfView = 25.0;
        private const int LandblocksInView = 2;

        // How many landblocks are kept before those out of view are dropped.
        // A character that turns back would have them read again, so they aren't dropped eagerly.
        private const int MostLandblocks = 49;

        private readonly IActionQueue session;
        private readonly ClientPhysics physics;
        private readonly CharacterState character;
        private readonly ObjectTable table;
        private readonly TimeProvider timeProvider;
        private readonly long startTimestamp;
        private readonly bool manualTick;
        private readonly Lock gate = new Lock();

        private const double MouseTurnSendInterval = 0.5;
        private const double DrawDelay = 0.05;

        private static readonly ACE.Physics.Common.Sphere[] ViewerSpheres =
        {
            new ACE.Physics.Common.Sphere(Vector3.Zero, 0.3f)
        };
        private const ObjectInfoState ViewerTransitionFlags = ObjectInfoState.IsViewer | ObjectInfoState.PathClipped | ObjectInfoState.FreeRotate | ObjectInfoState.PerfectClip;

        private readonly Dictionary<uint, Landblock> landblocks = new Dictionary<uint, Landblock>();
        private readonly Dictionary<uint, WorldObject> objects = new Dictionary<uint, WorldObject>();
        private readonly Doors doors = new Doors();
        private readonly List<PhysicsObj> portals = new List<PhysicsObj>();
        private readonly WaitingMessages waiting = new WaitingMessages();

        private PhysicsWorld world;
        private CharacterAbilities abilities;
        private CharacterCommands commands;
        private ITimer frames;

        private uint characterId;
        private PhysicsObj player;
        private WorldPosition lastPlace;
        private bool runsByItself;
        private double? jumpAt;
        private Pursuit pursuit;
        private uint heldAgainst;
        private double lastSweep;
        private int recordsSeen;
        private bool objectsCame;
        private double lastStepTime;
        private double prevStepTime;
        private double olderStepTime;
        private MotionCommand activeMouseTurn = MotionCommand.Invalid;
        private double lastMouseTurnSentAt = double.NegativeInfinity;
        private bool hasFailed;

        public CharacterWorld(IActionQueue session, ClientPhysics physics, CharacterState character, ObjectTable table, TimeProvider timeProvider, bool manualTick = false)
        {
            this.session = session;
            this.physics = physics;
            this.character = character;
            this.table = table;
            this.timeProvider = timeProvider;
            this.manualTick = manualTick;
            startTimestamp = timeProvider.GetTimestamp();
        }

        /// <summary>
        /// An object the server has described.
        /// </summary>
        private sealed class WorldObject
        {
            public PhysicsObj Body;
            public DescribedWeenie Weenie;
            public readonly PropertySequences Sequences = new PropertySequences();
            public WorldPosition PrevPosition;
            public bool HasPrevPosition;
            public AnimationFrame PrevAnimFrame;
            public WorldPosition OlderPosition;
            public AnimationFrame OlderAnimFrame;

            // Who carries, wears or wields it, or 0. It goes when its holder goes.
            public uint HolderId;

            // When it was first found to be out of view, or null while it isn't.
            public double? OutOfViewSince;

            public List<AnimationHook> VisualHooks;

            public ushort Instance => (ushort)Body.UpdateTimes[(int)PhysicsTimeStamp.Instance];
        }

        /// <summary>
        /// The character's attack, which ends when the character sets off by itself.
        /// </summary>
        public Combat Combat { get; set; }

        /// <summary>
        /// Asks the server to use an object in the world, as the retail client does when its player double-clicks it.
        /// A character that finds its own way opens the doors in it with this.
        /// It is called after a frame, with no lock held, and nothing waits for the server's answer.
        /// </summary>
        public Action<uint> Use { get; set; }

        /// <summary>
        /// Unlocks a door that is in the character's way, and returns whether it is unlocked now. It is called as <see cref="Use"/> is.
        /// </summary>
        public Func<uint, CancellationToken, Task<bool>> Unlock { get; set; }

        /// <summary>
        /// How many objects the world holds, the character among them.
        /// </summary>
        public int ObjectCount
        {
            get
            {
                lock (gate)
                    return objects.Count;
            }
        }

        /// <summary>
        /// How many landblocks the world holds.
        /// </summary>
        public int LandblockCount
        {
            get
            {
                lock (gate)
                    return landblocks.Count;
            }
        }

        private double Now => timeProvider.GetElapsedTime(startTimestamp).TotalSeconds;

        public void EnterWorld(uint newCharacterId)
        {
            lock (gate)
            {
                Clear();

                characterId = newCharacterId;
                world = new PhysicsWorld(physics.Data, PhysicsRole.Client)
                {
                    CurrentTime = Now,
                    LandblockSource = GetLandblock,
                    HeldLandblockSource = FindLandblock,
                    IsLandInView = cell => player == null || IsInView(cell),
                    UpdateAllParts = manualTick,
                    AnimationHookSink = manualTick ? RecordVisualHook : null,
                    HostPlaysScripts = manualTick,
                };
                abilities = new CharacterAbilities(character, physics.Skills);
                commands = new CharacterCommands(world, session, character, Combat)
                {
                    UseMouseTurning = manualTick
                };
                commands.AutoRunChanged = on => AutoRunChanged?.Invoke(on);
                commands.MovementRefused = err => MovementRefused?.Invoke(err);
            }
        }

        /// <summary>
        /// Nothing changes: the retail client's physics runs from the moment the character's object arrives, behind its portal animation.
        /// </summary>
        public event Action<bool> AutoRunChanged;
        public event Action<WeenieError> MovementRefused;

        /// <summary>
        /// A house's barrier stopped a player, who plays the house's script at this strength.
        /// </summary>
        public event Action<uint, PlayScript, float> HouseBarrierHit;

        // retail: ACCWeenieObject::CanMoveInto, and CPhysicsObj::play_script, which plays nothing for what has no cell
        private void OnRefusedEntry(uint moverId, PlayScript script)
        {
            if (!character.HasOption(CharacterOptions1.DisableHouseRestrictionEffects) && objects.TryGetValue(moverId, out var mover) && mover.Body.CurCell != null)
                HouseBarrierHit?.Invoke(moverId, script, mover.Body.CachedVelocity.Length() * 0.1f);
        }

        public bool IsJumpPending
        {
            get
            {
                lock (gate)
                    return commands != null && commands.JumpPending;
            }
        }

        public double JumpChargeSeconds
        {
            get
            {
                lock (gate)
                    return commands != null && player != null ? commands.GetJumpChargeTime(1.0f) : 1.0;
            }
        }

        public void SetUseMouseTurning(bool enabled)
        {
            lock (gate)
                if (commands != null)
                    commands.UseMouseTurning = enabled;
        }

        public void HandleLogOff()
        {
            lock (gate)
                commands?.HandleLogOff();
            FlushUnlessClosed();
        }

        /// <summary>
        /// Retail ClientCombatSystem::PlayerInReadyPosition (0x56BB30), for the combat mode the player is in.
        /// </summary>
        public bool IsPlayerInReadyPosition(CombatMode combatMode, bool considerAttackingReady = true)
        {
            lock (gate)
            {
                if (player == null)
                    return true;

                switch (combatMode)
                {
                    case CombatMode.NonCombat:
                    case CombatMode.Magic:
                        return !player.MotionsPending();

                    case CombatMode.Melee:
                        // Combat.IsReady asks for the combat table, as retail does here
                        return considerAttackingReady || !player.MotionsPending();

                    case CombatMode.Missile:
                        var state = player.InqInterpretedMotionState();
                        if ((MotionStance?)state?.CurrentStyle is not (MotionStance.BowCombat
                            or MotionStance.CrossbowCombat
                            or MotionStance.SlingCombat
                            or MotionStance.ThrownWeaponCombat
                            or MotionStance.AtlatlCombat
                            or MotionStance.ThrownShieldCombat) || (MotionCommand)state.ForwardCommand != MotionCommand.Ready)
                            return false;

                        return considerAttackingReady || !player.MotionsPending();

                    default:
                        return false;
                }
            }
        }

        public void CompleteEntry()
        {
        }

        public void LeaveWorld()
        {
            lock (gate)
                Clear();
        }

        public void Dispose()
        {
            LeaveWorld();
        }

        public bool Process(ArrivedMessage message)
        {
            if (message.Data.Length < 8)
                return false;

            lock (gate)
            {
                if (world == null)
                    return false;

                try
                {
                    var teleported = Dispatch(message, Now);

                    waiting.DropOld(Now);
                    return teleported;
                }
                catch (Exception e)
                {
                    Failed(e);
                    return false;
                }
            }
        }

        /// <summary>
        /// Has the character do something, if it is in the world.
        /// </summary>
        /// <param name="endsPursuit">Whether the character stops going to an object or following one, as it does when it is told where to go.</param>
        /// <returns>What <paramref name="action"/> returns, or false without a character.</returns>
        public bool Do(Func<CharacterCommands, bool> action, bool endsPursuit = false)
        {
            bool done;

            lock (gate)
            {
                if (player == null)
                    return false;

                if (endsPursuit)
                    EndPursuit(PursuitOutcome.Stopped);

                done = action(commands);
            }

            FlushUnlessClosed();
            return done;
        }

        /// <summary>
        /// Lets go of every key and stops the character, whatever it was doing.
        /// retail: CommandInterpreter::StopCompletely
        /// </summary>
        public bool StopCompletely()
        {
            return StopCompletely(evenIfServerMoves: true);
        }

        /// <summary>
        /// Stops the character unless the server is moving it.
        /// retail: CommandInterpreter::MaybeStopCompletely
        /// </summary>
        public void MaybeStopCompletely()
        {
            StopCompletely(evenIfServerMoves: false);
        }

        private bool StopCompletely(bool evenIfServerMoves)
        {
            bool done;

            lock (gate)
            {
                if (player == null || commands.ControlledByServer && !evenIfServerMoves)
                    return false;

                // Its keys go with all the others, in the one message that says the character stands.
                pursuit?.Abandon(PursuitOutcome.Stopped);
                pursuit = null;

                done = commands.StopCompletely();
            }

            FlushUnlessClosed();
            return done;
        }

        /// <summary>
        /// Names the creature that the character doesn't go to, or 0 for none.
        /// Its blows don't draw it there, and it only turns to face it. When the server sets it off there it doesn't begin to go:
        /// a character that runs takes more than a meter to stop.
        /// </summary>
        public void HoldAgainst(uint objectId)
        {
            lock (gate)
                heldAgainst = objectId;
        }

        /// <summary>
        /// Whether the character is following an object.
        /// </summary>
        public bool IsFollowing
        {
            get
            {
                lock (gate)
                    return pursuit != null && pursuit.Follows;
            }
        }

        /// <summary>
        /// Turns the character to an object, and returns at once.
        /// retail: CommandInterpreter::TurnToHeading, which is there for plugins
        /// </summary>
        public PursuitOutcome Face(uint objectId)
        {
            lock (gate)
            {
                if (player == null)
                    return PursuitOutcome.NoCharacter;

                var target = BodyInWorld(objectId);
                if (target == null)
                    return PursuitOutcome.NoObject;

                EndPursuit(PursuitOutcome.Stopped);
                commands.TurnToHeading(player.Position.Heading(target.Position), run: true);
            }

            FlushUnlessClosed();
            return PursuitOutcome.Done;
        }

        /// <summary>
        /// Sets the character off to an object, in place of whatever it was doing.
        /// </summary>
        /// <param name="within">How near it is to come, in meters.</param>
        /// <param name="follows">Whether it stays after the object once it is there.</param>
        /// <param name="timeout">The seconds it may take, or null for no limit.</param>
        /// <param name="finding">How it looks for a way around what is in between.</param>
        /// <param name="begun">What it does from now on, when the answer is <see cref="PursuitOutcome.Done"/>.</param>
        /// <param name="unlocks">Whether it unlocks the doors in its way.</param>
        public PursuitOutcome Pursue(uint objectId, float within, bool follows, double? timeout, PathFinding finding, out Pursuit begun, bool unlocks = false)
        {
            begun = null;

            lock (gate)
            {
                if (player == null)
                    return PursuitOutcome.NoCharacter;

                if (BodyInWorld(objectId) == null)
                    return PursuitOutcome.NoObject;

                Begin(new Pursuit(objectId, within, follows, world.CurrentTime + timeout, finding) { Unlocks = unlocks, Portals = portals }, ref begun);
            }

            FlushUnlessClosed();
            return begun != null ? PursuitOutcome.Done : PursuitOutcome.Interrupted;
        }

        /// <summary>
        /// Sets the character off to a place, in place of whatever it was doing.
        /// </summary>
        /// <param name="isHeightKnown">Whether the place says how high it is.</param>
        /// <param name="within">How near it is to come, in meters.</param>
        /// <param name="timeout">The seconds it may take.</param>
        /// <param name="finding">How it looks for a way around what is in between.</param>
        /// <param name="begun">What it does from now on, when the answer is <see cref="PursuitOutcome.Done"/>.</param>
        /// <param name="unlocks">Whether it unlocks the doors in its way.</param>
        public PursuitOutcome Pursue(in WorldPosition place, bool isHeightKnown, float within, double timeout, PathFinding finding, out Pursuit begun,
            bool unlocks = false)
        {
            begun = null;

            lock (gate)
            {
                if (player == null)
                    return PursuitOutcome.NoCharacter;

                if (!place.IsInWorld || PeekLandblock(place.Cell | 0xFFFF) is not Landblock there || PeekLandblock(player.Position.Cell | 0xFFFF) is not Landblock here)
                    return PursuitOutcome.OutOfReach;

                // Every dungeon has a landblock of its own, and the only ways out of it are portals.
                var isInDungeon = here.IsDungeon || there.IsDungeon;
                if (isInDungeon && here.Id != there.Id)
                    return PursuitOutcome.OutOfReach;

                var toPlace = new Pursuit(0, within, follows: false, world.CurrentTime + timeout, finding)
                {
                    Place = new Destination(place, isHeightKnown),
                    GoesInLegs = !isInDungeon,
                    Unlocks = unlocks,
                    Portals = portals,
                };

                Begin(toPlace, ref begun);
            }

            FlushUnlessClosed();
            return begun != null ? PursuitOutcome.Done : PursuitOutcome.Interrupted;
        }

        /// <param name="begun">Set to the pursuit when the character is the client's to move.</param>
        private void Begin(Pursuit next, ref Pursuit begun)
        {
            EndPursuit(PursuitOutcome.Stopped);

            // retail: CommandInterpreter::HandleKeyboardCommand. A key takes the character back from the server, unless it is dead.
            commands.TakeControlFromServer();
            if (commands.ControlledByServer)
                return;

            // The keys held are let go, so that the ones pressed from now on are all there is.
            if (!commands.IsStandingStill())
                commands.StopCompletely();

            pursuit = begun = next;
        }

        /// <summary>
        /// Ends what <see cref="Pursue"/> began, unless it is over already or the character has since been sent after something else.
        /// </summary>
        public void EndPursuit(Pursuit begun, PursuitOutcome outcome)
        {
            lock (gate)
            {
                if (!ReferenceEquals(pursuit, begun))
                    return;

                EndPursuit(outcome);
            }

            FlushUnlessClosed();
        }

        private void EndPursuit(PursuitOutcome outcome)
        {
            var ended = pursuit;
            pursuit = null;
            ended?.End(commands, outcome);
        }

        /// <summary>
        /// What the character is on its way to, as it is now, or null when that is an object that is gone.
        /// </summary>
        private Destination? DestinationOf(Pursuit pursued)
        {
            if (pursued.Place != null)
                return pursued.Place;

            return BodyInWorld(pursued.TargetId) is PhysicsObj body ? new Destination(body) : null;
        }

        /// <summary>
        /// The body of an object other than the character that has a place of its own in the world, or null.
        /// </summary>
        private PhysicsObj BodyInWorld(uint objectId)
        {
            if (!objects.TryGetValue(objectId, out var known) || known.HolderId != 0 || ReferenceEquals(known.Body, player))
                return null;

            return known.Body.CurCell != null ? known.Body : null;
        }

        /// <summary>
        /// Reads something of the character's object, if it is in the world.
        /// </summary>
        public T Read<T>(Func<PhysicsObj, T> read)
        {
            lock (gate)
                return player == null ? default : read(player);
        }

        // retail: SetOmegaHook::Execute, ScaleHook::Execute and EtherealHook::Execute
        internal void ApplyScriptHook(uint objectId, AnimationHook hook)
        {
            lock (gate)
            {
                if (!objects.TryGetValue(objectId, out var known))
                    return;

                switch (hook)
                {
                    case SetOmegaHook omega:
                        known.Body.SetOmega(omega.Axis);
                        break;
                    case ScaleHook scale:
                        known.Body.SetScale(scale.End, scale.Time);
                        break;
                    case EtherealHook ethereal:
                        known.Body.SetEthereal(ethereal.Ethereal != 0, false);
                        break;
                }
            }
        }

        /// <summary>
        /// Where an object is as it moves here, or null if it isn't known.
        /// </summary>
        public WorldPosition? PositionOf(uint objectId)
        {
            lock (gate)
                return objects.TryGetValue(objectId, out var known) ? known.Body.Position : null;
        }

        /// <summary>
        /// The gap between the character and an object, in meters, or null when either has no body in the world.
        /// retail: CPhysicsObj::get_distance_to_object, by their radii
        /// </summary>
        public float? GetGapTo(uint objectId)
        {
            lock (gate)
            {
                if (player?.CurCell == null || BodyInWorld(objectId) is not PhysicsObj body)
                    return null;

                return (float)WorldPosition.CylinderDistance(player.GetRadius(), player.GetHeight(), player.Position, body.GetRadius(), body.GetHeight(), body.Position);
            }
        }

        /// <summary>
        /// Lists every object that has a place of its own in the world, the character among them, as it is this moment.
        /// What is carried, worn or wielded is left out.
        /// </summary>
        public void ReadBodies(List<SceneBody> into)
        {
            lock (gate)
            {
                foreach (var pair in objects)
                {
                    var body = pair.Value.Body;

                    if (pair.Value.HolderId == 0 && body.Position.IsInWorld)
                        into.Add(new SceneBody(pair.Key, body.Position, body.GetRadius(), body.GetHeight()));
                }
            }
        }

        /// <summary>
        /// The ground of a landblock, or null if the dat file has none there.
        /// </summary>
        /// <param name="landblock">Its number, as <see cref="WorldPosition.Landblock"/> gives it.</param>
        public TerrainPatch ReadTerrain(uint landblock)
        {
            var landblockId = landblock << 16 | 0xFFFF;

            lock (gate)
            {
                if (world == null)
                    return null;

                return PeekLandblock(landblockId) is Landblock read ? TerrainPatch.From(read) : null;
            }
        }

        /// <summary>
        /// A landblock to look at and not to walk on: one that isn't loaded is made without its buildings and objects, and isn't kept.
        /// Null if the dat file has none there.
        /// </summary>
        private Landblock PeekLandblock(uint landblockId)
        {
            if (landblocks.TryGetValue(landblockId, out var loaded))
                return loaded;

            return physics.Data.CellDat.Contains(landblockId) ? world.CreateLandblock(landblockId) : null;
        }

        /// <summary>
        /// Gathers power for a jump, and jumps when there is enough.
        /// </summary>
        public bool Jump(float power)
        {
            return Do(jumper =>
            {
                if (!jumper.CommenceJump(power))
                    return false;

                jumpAt = world.CurrentTime + jumper.GetJumpChargeTime(power);
                return true;
            });
        }

        /// <summary>
        /// Advances the 30 Hz physics world on the caller's frame loop when <c>ManualPhysicsTick</c> is active.
        /// </summary>
        public bool Tick()
        {
            bool stepped;
            uint doorToUse, doorToUnlock;
            Pursuit unlocking;
            lock (gate)
                stepped = StepLocked(out doorToUse, out doorToUnlock, out unlocking);

            AfterStep(doorToUse, doorToUnlock, unlocking);
            return stepped;
        }

        public bool SetMouseLook(bool active, MotionCommand turnCommand, float speed, bool run)
        {
            bool changed;
            lock (gate)
            {
                if (player == null || commands == null)
                    return false;

                var wasActive = commands.MouseLookActive;
                if (!active && !wasActive)
                    return false;

                // retail: CameraSet::ToggleMouseLook moves the character only with mouse turning
                if (active != wasActive)
                {
                    if (active)
                    {
                        commands.MouseLookActive = true;
                        if (commands.UseMouseTurning)
                        {
                            commands.MovePlayer((uint)MotionCommand.MouseLook, true, 1.0f, true, true);
                            commands.SendMovementEvent();
                        }
                    }
                    else
                    {
                        if (commands.MouseLeftDown)
                            commands.MovePlayer((uint)MotionCommand.WalkForward, false, 1.0f, true, true);
                        commands.MouseLookActive = false;
                        activeMouseTurn = MotionCommand.Invalid;
                        if (commands.UseMouseTurning)
                        {
                            commands.StopDrift();
                            commands.MovePlayer((uint)MotionCommand.MouseLook, false, 1.0f, true, true);
                            commands.ApplyCurrentMovement();
                            commands.SendMovementEvent();
                        }
                    }
                }

                if (active)
                {
                    var turning = (turnCommand == MotionCommand.TurnLeft || turnCommand == MotionCommand.TurnRight) && speed >= 0.02f;
                    if (commands.UseMouseTurning)
                    {
                        if (turning)
                        {
                            if (activeMouseTurn != MotionCommand.Invalid && activeMouseTurn != turnCommand)
                                commands.StopDrift();
                            commands.MovePlayer((uint)turnCommand, true, speed, true, run);
                            activeMouseTurn = turnCommand;
                        }
                        else if (activeMouseTurn != MotionCommand.Invalid)
                        {
                            commands.StopDrift();
                            activeMouseTurn = MotionCommand.Invalid;
                        }

                        // retail: CameraSet reports at most every half second while the mouse looks, turning or not
                        var now = world.CurrentTime;
                        if (now - lastMouseTurnSentAt >= MouseTurnSendInterval)
                        {
                            lastMouseTurnSentAt = now;
                            commands.SendMovementEvent();
                        }
                    }
                    else if (turning)
                        // retail: CameraSet::Rotate, in first person without mouse turning
                        StepHeading(turnCommand == MotionCommand.TurnRight);
                }

                changed = true;
            }

            FlushUnlessClosed();
            return changed;
        }

        // retail: CameraSet::Rotate, the camera keys in first person
        public bool TurnInHead(bool right)
        {
            lock (gate)
            {
                if (player == null || commands == null)
                    return false;

                EndPursuit(PursuitOutcome.Stopped);
                StepHeading(right);
            }

            FlushUnlessClosed();
            return true;
        }

        // retail: TurnToHeading 8 degrees on from where the character faces, at walking speed
        private void StepHeading(bool right) =>
            commands.TurnToHeading((player.GetHeading() + (right ? 8f : 352f)) % 360f, run: false);

        public bool SweepViewer(Vector3 pivotWorld, Vector3 soughtWorld, Quaternion soughtOrientation, float radius, out Vector3 realizedWorld, out uint realizedCellId)
        {
            realizedWorld = soughtWorld;
            realizedCellId = 0;

            uint pivotCellId;
            Vector3 pivotLocal;
            Vector3 soughtLocal;
            lock (gate)
            {
                if (player == null || player.CurCell == null)
                    return false;

                pivotCellId = player.Position.Cell;
                var blockOrigin = new Vector3((pivotCellId >> 24) * WorldPosition.LandblockLength, ((pivotCellId >> 16) & 0xFF) * WorldPosition.LandblockLength, 0f);
                pivotLocal = pivotWorld - blockOrigin;
                soughtLocal = soughtWorld - blockOrigin;
            }

            if (!SweepViewerLocal(pivotCellId, pivotLocal, soughtLocal, soughtOrientation, radius, out var realizedLocal, out realizedCellId))
                return false;

            var outCell = realizedCellId != 0 ? realizedCellId : pivotCellId;
            realizedWorld = new Vector3((outCell >> 24) * WorldPosition.LandblockLength + realizedLocal.X, ((outCell >> 16) & 0xFF) * WorldPosition.LandblockLength + realizedLocal.Y, realizedLocal.Z);
            return true;
        }

        public bool SweepViewerLocal(uint pivotCellId, Vector3 pivotLocal, Vector3 soughtLocal, Quaternion soughtOrientation, float radius, out Vector3 realizedLocal, out uint realizedCellId)
        {
            realizedLocal = soughtLocal;
            realizedCellId = 0;

            lock (gate)
            {
                if (player == null || player.CurCell == null)
                    return false;

                var playerPos = player.Position;
                var dxBlock = ((int)(pivotCellId >> 24) - (int)(playerPos.Cell >> 24)) * WorldPosition.LandblockLength;
                var dyBlock = ((int)(pivotCellId >> 16 & 0xFFu) - (int)(playerPos.Cell >> 16 & 0xFFu)) * WorldPosition.LandblockLength;
                var beginPos = new WorldPosition(playerPos.Cell, new WorldFrame(new Vector3(pivotLocal.X + dxBlock, pivotLocal.Y + dyBlock, pivotLocal.Z), soughtOrientation));
                var startCell = (playerPos.Cell & 0xFFFF) >= 0x100
                    ? ResolveViewerCell(player.CurCell, ref beginPos) ?? player.CurCell
                    : player.CurCell;

                var dxEnd = ((int)(pivotCellId >> 24) - (int)(beginPos.Cell >> 24)) * WorldPosition.LandblockLength;
                var dyEnd = ((int)(pivotCellId >> 16 & 0xFFu) - (int)(beginPos.Cell >> 16 & 0xFFu)) * WorldPosition.LandblockLength;
                var endPos = new WorldPosition(beginPos.Cell, new WorldFrame(new Vector3(soughtLocal.X + dxEnd, soughtLocal.Y + dyEnd, soughtLocal.Z), soughtOrientation));
                ACE.Physics.Common.Sphere[] spheres;
                if (MathF.Abs(radius - 0.3f) < 1e-5f)
                    spheres = ViewerSpheres;
                else
                {
                    spheres = new[]
                    {
                        new ACE.Physics.Common.Sphere(Vector3.Zero, radius)
                    };
                }

                var trans = Transition.MakeTransition();
                try
                {
                    trans.InitObject(player, ViewerTransitionFlags);
                    trans.InitSphere(1, spheres, 1.0f);
                    trans.InitPath(startCell, beginPos, endPos);
                    if (trans.FindValidPosition())
                    {
                        var cur = trans.SpherePath.CurPos;
                        realizedCellId = trans.SpherePath.CurCell?.Id ?? cur.Cell;
                        realizedLocal = cur.Frame.Origin;
                        return true;
                    }
                }
                finally
                {
                    Transition.Release(trans);
                }

                var fallbackPos = endPos;
                var fallbackCell = ResolveViewerCell(startCell, ref fallbackPos);
                if (fallbackCell != null)
                {
                    realizedCellId = fallbackCell.Id;
                    realizedLocal = fallbackPos.Frame.Origin;
                    return true;
                }

                realizedCellId = playerPos.Cell;
                realizedLocal = playerPos.Frame.Origin;
                return true;
            }
        }

        private ObjCell ResolveViewerCell(ObjCell originCell, ref WorldPosition pos)
        {
            if ((pos.Cell & 0xFFFF) < 0x100)
            {
                LandDefs.AdjustToOutside(ref pos);
                return pos.Cell == 0 ? null : world.GetLandCell(pos.Cell);
            }

            var env = originCell as ACE.Physics.Common.EnvCell ?? world.GetLandCell(pos.Cell) as ACE.Physics.Common.EnvCell;
            if (env == null)
                return null;

            var child = env.FindVisibleChildCell(pos.Frame.Origin, searchCells: true);
            if (child != null)
            {
                var blockOffset = WorldPosition.GetBlockOffset(pos.Cell, child.Id);
                pos = new WorldPosition(child.Id, new WorldFrame(pos.Frame.Origin - blockOffset, pos.Frame.Orientation));
                return child;
            }

            if (!env.SeenOutside)
                return null;

            LandDefs.AdjustToOutside(ref pos);
            return pos.Cell == 0 ? null : world.GetLandCell(pos.Cell);
        }

        /// <summary>
        /// Copies authoritative object snapshots and returns the matching sub-tick interpolation fraction [0, 1] atomically under one lock.
        /// </summary>
        public float CopySnapshots(Dictionary<uint, WorldObjectSnapshot> destination)
        {
            ArgumentNullException.ThrowIfNull(destination);

            lock (gate)
            {
                destination.Clear();

                // Steps are as uneven as the frames they fall on. Drawing this far behind, between the two on either side, keeps the pace even.
                var drawTime = Now - DrawDelay;
                var earlier = prevStepTime > 0.0 && drawTime < prevStepTime;
                foreach (var (id, entry) in objects)
                {
                    var body = entry.Body;
                    if (entry.HolderId != 0 || body.Parent != null || body.CurCell == null)
                        continue;

                    var state = body.InqInterpretedMotionState();
                    var animFrame = body.PartArray?.Sequence?.GetCurrAnimFrame();
                    AnimationHook[] executedHooks = null;
                    if (entry.VisualHooks is { Count: > 0 })
                    {
                        executedHooks = entry.VisualHooks.ToArray();
                        entry.VisualHooks.Clear();
                    }
                    uint[] shadowCellIds = null;
                    if (body.ShadowObjects is { Count: > 1 } shadows)
                    {
                        var list = new List<uint>(shadows.Count);
                        for (var si = 0; si < shadows.Count; si++)
                        {
                            var cid = shadows[si].Cell?.Id ?? 0u;
                            if (cid != 0 && cid != body.CurCell.Id && !list.Contains(cid))
                                list.Add(cid);
                        }
                        if (list.Count > 0)
                            shadowCellIds = list.ToArray();
                    }
                    Vector3? contactNormal = (body.TransientState & TransientStateFlags.Contact) != 0 && body.ContactPlane.Normal.LengthSquared() > 1e-4f
                        ? Vector3.Normalize(body.ContactPlane.Normal)
                        : null;
                    destination[id] = new WorldObjectSnapshot(
                        id,
                        earlier ? entry.PrevPosition : body.Position,
                        earlier ? entry.OlderPosition : entry.HasPrevPosition ? entry.PrevPosition : body.Position,
                        // the cell of the pose drawn, or an object between two would be drawn in the one it has yet to enter
                        earlier ? entry.PrevPosition.Cell : body.CurCell.Id,
                        IsOnGround(body),
                        (ushort)body.UpdateTimes[(int)PhysicsTimeStamp.Teleport],
                        (ushort)body.UpdateTimes[(int)PhysicsTimeStamp.ForcePosition],
                        state != null,
                        state != null ? (MotionStance)state.CurrentStyle : MotionStance.NonCombat,
                        state != null ? (MotionCommand)state.ForwardCommand : MotionCommand.Ready,
                        state != null ? state.ForwardSpeed : 1f,
                        state != null ? (MotionCommand)state.SideStepCommand : MotionCommand.Invalid,
                        state != null ? state.SideStepSpeed : 1f,
                        state != null ? (MotionCommand)state.TurnCommand : MotionCommand.Invalid,
                        state != null ? state.TurnSpeed : 1f,
                        earlier ? entry.PrevAnimFrame ?? animFrame : animFrame,
                        executedHooks,
                        shadowCellIds,
                        earlier ? entry.OlderAnimFrame : entry.PrevAnimFrame,
                        contactNormal,
                        body.GetVelocity());
                }

                if (world == null || lastStepTime <= 0.0)
                    return 1f;

                var (from, to) = earlier ? (olderStepTime, prevStepTime) : (prevStepTime, lastStepTime);
                return to > from ? (float)Math.Clamp((drawTime - from) / (to - from), 0.0, 1.0) : 1f;
            }
        }

        private static Vector3 ToWorldOrigin(in WorldPosition pos)
        {
            var bx = (int)(pos.Cell >> 24);
            var by = (int)((pos.Cell >> 16) & 0xFF);
            var o = pos.Frame.Origin;
            return new Vector3(bx * WorldPosition.LandblockLength + o.X, by * WorldPosition.LandblockLength + o.Y, o.Z);
        }

        /// <summary>
        /// One frame: the objects move on, and then the server is told of it if it is time to.
        /// retail: SmartBox::UseTime
        /// </summary>
        private void OnFrame(object state)
        {
            // A frame that takes longer than its time is not followed by another at once.
            if (!gate.TryEnter())
                return;

            uint doorToUse, doorToUnlock;
            Pursuit unlocking;

            try
            {
                StepLocked(out doorToUse, out doorToUnlock, out unlocking);
            }
            finally
            {
                gate.Exit();
            }

            AfterStep(doorToUse, doorToUnlock, unlocking);
        }

        private bool StepLocked(out uint doorToUse, out uint doorToUnlock, out Pursuit unlocking)
        {
            doorToUse = 0;
            doorToUnlock = 0;
            unlocking = null;

            try
            {
                if (player == null || world == null)
                    return false;

                var now = Now;
                var quantum = now - world.LastUpdate;
                if (quantum >= PhysicsGlobals.MinQuantum)
                    foreach (var entry in objects.Values)
                    {
                        entry.OlderPosition = entry.PrevPosition;
                        entry.OlderAnimFrame = entry.PrevAnimFrame;
                        entry.PrevPosition = entry.Body.Position;
                        entry.HasPrevPosition = true;
                        entry.PrevAnimFrame = entry.Body.PartArray?.Sequence?.GetCurrAnimFrame();
                    }

                world.CurrentTime = now;
                PlaceWaiting();
                var stepped = world.UpdateObjects();
                if (stepped)
                {
                    olderStepTime = prevStepTime;
                    prevStepTime = lastStepTime;
                    lastStepTime = now;

                    // retail: CPhysics::UseTime, after the other objects. A copy, as an object that turns solid can load a landblock.
                    if (manualTick)
                        foreach (var landblock in landblocks.Values.ToArray())
                            landblock?.AnimateStaticObjects();
                }

                if (jumpAt is double jumpTime && now >= jumpTime)
                {
                    jumpAt = null;
                    commands.DoJump();
                }

                if (stepped && pursuit != null)
                {
                    var outcome = pursuit.Step(commands, DestinationOf(pursuit), now, doors);
                    doorToUse = pursuit.TakeDoorToUse();
                    doorToUnlock = pursuit.TakeDoorToUnlock();
                    unlocking = pursuit;

                    if (outcome is PursuitOutcome ended)
                        EndPursuit(ended);
                }

                // retail: ACCmdInterp::RecvNotice_PlayerOptionChanged
                var runs = commands.RunsByItself;
                if (runs != runsByItself)
                {
                    runsByItself = runs;
                    commands.SetHoldRun(commands.HoldRun);
                }

                // retail: SmartBox::UseTime gives the interpreter its turn in every frame, whether or not the objects moved on in it.
                commands.UseTime();
                ReportPlace();

                if (now - lastSweep >= SweepInterval)
                    ForgetWhatIsOutOfView(now);

                return stepped;
            }
            catch (Exception e)
            {
                Failed(e);
                return false;
            }
        }

        private void AfterStep(uint doorToUse, uint doorToUnlock, Pursuit unlocking)
        {
            // That the character stands goes out before the use.
            FlushUnlessClosed();

            if (doorToUse != 0)
                Use?.Invoke(doorToUse);

            if (doorToUnlock != 0)
                _ = UnlockAsync(unlocking, doorToUnlock);
        }

        /// <summary>
        /// Has a door unlocked for the character on its way, and gives that up when the character does.
        /// </summary>
        private async Task UnlockAsync(Pursuit unlocking, uint doorId)
        {
            var isOpen = false;

            try
            {
                if (Unlock != null)
                {
                    using (var ended = new CancellationTokenSource())
                    {
                        var work = Unlock(doorId, ended.Token);

                        if (await Task.WhenAny(work, unlocking.Completion).ConfigureAwait(false) != work)
                            ended.Cancel();

                        isOpen = await work.ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // The way is over, or the character has left the world.
            }
            catch (InvalidOperationException)
            {
                // The connection has closed.
            }

            lock (gate)
                unlocking.OnUnlocked(doorId, isOpen);
        }

        private void FlushUnlessClosed()
        {
            try
            {
                session.FlushQueued();
            }
            catch (InvalidOperationException)
            {
                // The connection has closed. The session ends the character's stay in the world.
            }
        }

        /// <summary>
        /// One object's trouble is not to end the session.
        /// </summary>
        private void Failed(Exception e)
        {
            if (hasFailed)
                SessionLog.PhysicsFailedAgain(session.Logger, e);
            else
                SessionLog.PhysicsFailed(session.Logger, e);

            hasFailed = true;
        }

        private void Clear()
        {
            frames?.Dispose();
            frames = null;
            pursuit?.Abandon(PursuitOutcome.Interrupted);
            pursuit = null;
            world = null;
            abilities = null;
            commands = null;
            player = null;
            heldAgainst = 0;
            characterId = 0;
            jumpAt = null;
            lastStepTime = prevStepTime = olderStepTime = 0.0;
            activeMouseTurn = MotionCommand.Invalid;
            lastMouseTurnSentAt = double.NegativeInfinity;
            lastPlace = default;
            hasFailed = false;
            objects.Clear();
            doors.Clear();
            portals.Clear();
            landblocks.Clear();
            waiting.Clear();
        }

        /// <summary>
        /// What the server placed on land that was not here yet has its place and no cell. It is put in once records arrive or are given up.
        /// A player on a house's land is kept out until the house is known: the character tries again at every frame, as in retail
        /// (SmartBox::update_viewer), and the others when objects have come.
        /// </summary>
        private void PlaceWaiting()
        {
            var changes = physics.Data.CellDat.RecordChanges;
            var landCame = changes != recordsSeen;
            var playersTry = objectsCame;

            if (!landCame && !playersTry && player.CurCell != null)
                return;

            recordsSeen = changes;
            objectsCame = false;

            foreach (var entry in objects.Values)
            {
                var body = entry.Body;

                if (entry.HolderId == 0 && body.CurCell == null && body.Position.IsInWorld
                    && (landCame || body == player || playersTry && entry.Weenie.IsPlayer))
                    body.EnterWorld(body.Position);
            }
        }

        /// <summary>
        /// Tells the table of known objects where the character is, whenever that has changed.
        /// </summary>
        private void ReportPlace()
        {
            if (player.Position == lastPlace)
                return;

            lastPlace = player.Position;
            table.SetOwnPlace(lastPlace);
        }

        private bool Dispatch(ArrivedMessage message, double now)
        {
            switch ((GameMessageOpcode)message.Opcode)
            {
                case GameMessageOpcode.ObjectCreate:
                    if (message.TryRead(out GameMessageObjectCreate created))
                        return OnCreated(created, message, now);
                    break;

                case GameMessageOpcode.UpdateObject:
                    if (message.TryRead(out GameMessageUpdateObject updated))
                        return OnCreated(new GameMessageObjectCreate(updated.ObjectId, updated.Appearance, updated.Physics, updated.Weenie), message, now, anew: true);
                    break;

                case GameMessageOpcode.ObjectDelete:
                    if (message.TryRead(out GameMessageObjectDelete deleted))
                        OnDeleted(deleted, message, now);
                    break;

                // The object is taken out of its container at once, and destroyed 25 s later: with no holder and no place it is out of view.
                // retail: UIQueueManager::ProcessNetBlobData, CObjectMaint::AddObjectToBeDestroyed
                case GameMessageOpcode.InventoryRemoveObject:
                    if (message.FirstField() != characterId && objects.TryGetValue(message.FirstField(), out var removed))
                    {
                        removed.HolderId = 0;
                        TakeOutOfWorld(removed);
                    }
                    break;

                case GameMessageOpcode.UpdatePosition:
                    if (message.TryRead(out GameMessageUpdatePosition update) && TryFind(update.ObjectId, update.InstanceSequence, message, now, out var moved))
                        return OnPosition(moved, update);
                    break;

                case GameMessageOpcode.PositionAndMovement:
                    if (message.TryRead(out GameMessagePositionAndMovement posAndMove) && TryFind(posAndMove.Position.ObjectId, posAndMove.Position.InstanceSequence, message, now, out var actor))
                    {
                        var teleported = OnPosition(actor, posAndMove.Position);
                        OnMotion(actor, posAndMove.MovementSequence, posAndMove.ServerControlSequence, posAndMove.IsAutonomous, posAndMove.Movement);
                        return teleported;
                    }
                    break;

                case GameMessageOpcode.Motion:
                    if (message.TryRead(out GameMessageMovementEvent motion) && TryFind(motion.ObjectId, motion.InstanceSequence, message, now, out var mover))
                        OnMotion(mover, motion.MovementSequence, motion.ServerControlSequence, motion.IsAutonomous, motion.Movement);
                    break;

                case GameMessageOpcode.SetState:
                    if (message.TryRead(out GameMessageSetState change) && TryFind(change.ObjectId, change.InstanceSequence, message, now, out var changed))
                        OnState(changed, change.State, change.StateSequence);
                    break;

                case GameMessageOpcode.ObjDescEvent:
                    if (message.TryRead(out GameMessageObjDescEvent look) && TryFind(look.ObjectId, look.InstanceSequence, message, now, out var dressed))
                        OnAppearance(dressed, look.Appearance, look.AppearanceSequence);
                    break;

                case GameMessageOpcode.VectorUpdate:
                    if (message.TryRead(out GameMessageVectorUpdate vector) && TryFind(vector.ObjectId, vector.InstanceSequence, message, now, out var thrown))
                        OnVector(thrown, vector.Velocity, vector.Omega, vector.VectorSequence);
                    break;

                case GameMessageOpcode.PickupEvent:
                    if (message.TryRead(out GameMessagePickupEvent pickup) && TryFind(pickup.ObjectId, pickup.InstanceSequence, message, now, out var picked))
                        OnTakenUp(picked, pickup.PositionSequence, holderId: 0);
                    break;

                // It waits for the parent in the parent's creation, and then for the child.
                case GameMessageOpcode.ParentEvent:
                    if (message.TryRead(out GameMessageParentEvent attached) && TryFind(attached.ParentId, attached.ParentInstanceSequence, message, now, out _))
                    {
                        if (objects.TryGetValue(attached.ChildId, out var child))
                            OnAttached(child, attached.ChildPositionSequence, attached.ParentId, attached.Location, attached.Placement);
                        else
                            waiting.Add(attached.ChildId, message, now);
                    }
                    break;

                // Used, a locked door or chest makes this sound, and stays as it is.
                case GameMessageOpcode.Sound:
                    if (pursuit != null && message.TryRead(out GameMessageSound heard) && heard.Sound == Sound.OpenFailDueToLock)
                        pursuit.OnLocked(heard.ObjectId);
                    break;

                // retail: ACCWeenieObject::OnStatUpdated
                case GameMessageOpcode.PublicUpdatePropertyInt:
                    if (message.TryRead(out GameMessagePublicUpdatePropertyInt number) && number.Property == PropertyInt.PlayerKillerStatus
                        && objects.TryGetValue(number.ObjectId, out var other) && other.Sequences.Accept(PropertyUpdateKind.Int, (uint)number.Property, number.Sequence))
                        other.Weenie.SetKillerStatus((PlayerKillerStatus)number.Value);
                    break;

                case GameMessageOpcode.PrivateUpdatePropertyInt:
                    if (message.TryRead(out GameMessagePrivateUpdatePropertyInt own) && own.Property == PropertyInt.PlayerKillerStatus
                        && objects.TryGetValue(characterId, out var self) && self.Sequences.Accept(PropertyUpdateKind.Int, (uint)own.Property, own.Sequence))
                        self.Weenie.SetKillerStatus((PlayerKillerStatus)own.Value);
                    break;

                // Who holds what decides what goes with whom.
                // retail: ACCWeenieObject::OnStatUpdated
                case GameMessageOpcode.PublicUpdateInstanceId:
                    if (message.TryRead(out GameMessagePublicUpdateInstanceId link) && objects.TryGetValue(link.ObjectId, out var linked)
                        && linked.Sequences.Accept(PropertyUpdateKind.InstanceId, (uint)link.Property, link.Sequence))
                        linked.Weenie.SetInstanceId(link.Property, link.Value);
                    break;

                case GameMessageOpcode.GameEvent:
                    if (ItemMove.TryRead(message, out var move) && objects.TryGetValue(move.ItemId, out var item))
                        item.HolderId = move.IsWielded ? characterId : move.ContainerId;
                    else if (message.TryReadEvent(out GameEventHouseUpdateRestrictions barred))
                        OnRestrictions(barred.ObjectId, barred.Restrictions, barred.Sequence);
                    break;

                case GameMessageOpcode.HouseUpdateRestrictions:
                    if (message.TryRead(out GameMessageHouseUpdateRestrictions alone))
                        OnRestrictions(alone.ObjectId, alone.Restrictions, alone.Sequence);
                    break;

                // retail: ACCWeenieObject::OnStatUpdated
                case GameMessageOpcode.PrivateUpdatePropertyInstanceID:
                    if (message.TryRead(out GameMessagePrivateUpdatePropertyInstanceID ownLink) && objects.TryGetValue(characterId, out var me)
                        && me.Sequences.Accept(PropertyUpdateKind.InstanceId, (uint)ownLink.Property, ownLink.Sequence))
                        me.Weenie.SetInstanceId(ownLink.Property, ownLink.Value);
                    break;

                case GameMessageOpcode.PublicUpdatePropertyBool:
                    if (message.TryRead(out GameMessagePublicUpdatePropertyBool truth) && truth.Property == PropertyBool.IgnoreHouseBarriers
                        && objects.TryGetValue(truth.ObjectId, out var passer) && passer.Sequences.Accept(PropertyUpdateKind.Bool, (uint)truth.Property, truth.Sequence))
                        passer.Weenie.SetIgnoresHouseBarriers(truth.Value);
                    break;

                case GameMessageOpcode.PrivateUpdatePropertyBool:
                    if (message.TryRead(out GameMessagePrivateUpdatePropertyBool ownTruth) && ownTruth.Property == PropertyBool.IgnoreHouseBarriers
                        && objects.TryGetValue(characterId, out var walker) && walker.Sequences.Accept(PropertyUpdateKind.Bool, (uint)ownTruth.Property, ownTruth.Sequence))
                        walker.Weenie.SetIgnoresHouseBarriers(ownTruth.Value);
                    break;

                case GameMessageOpcode.PublicUpdatePropertyDataID:
                    if (message.TryRead(out GameMessagePublicUpdatePropertyDataID data) && data.Property == PropertyDataId.RestrictionEffect
                        && objects.TryGetValue(data.ObjectId, out var shown) && shown.Sequences.Accept(PropertyUpdateKind.DataId, (uint)data.Property, data.Sequence))
                        shown.Weenie.SetRestrictionEffect(data.Value);
                    break;
            }

            return false;
        }

        // retail: ClientHousingSystem::Handle_House__Recv_UpdateRestrictions, which takes none for the player's own object
        private void OnRestrictions(uint houseId, HouseRestrictions restrictions, byte sequence)
        {
            if (houseId != characterId && objects.TryGetValue(houseId, out var house))
                house.Weenie.SetHouseRestrictions(restrictions, sequence);
        }

        /// <summary>
        /// Finds an object in the creation a message is for.
        /// A message for a creation that hasn't come waits for it, and one for an earlier creation is dropped.
        /// </summary>
        private bool TryFind(uint objectId, ushort instance, ArrivedMessage message, double now, out WorldObject found)
        {
            if (!objects.TryGetValue(objectId, out found) || ObjectSequences.IsNewer(found.Instance, instance))
            {
                waiting.Add(objectId, message, now);
                return false;
            }

            return found.Instance == instance;
        }

        /// <summary>
        /// retail: SmartBox::HandleCreateObject
        /// </summary>
        /// <param name="anew">For an update of the object: it is made anew, whichever creation the description is of. retail: SmartBox::HandleUpdateObject</param>
        private bool OnCreated(in GameMessageObjectCreate created, ArrivedMessage message, double now, bool anew = false)
        {
            // An object that is attached to another waits for it.
            var parentId = created.Physics.ParentId ?? 0;
            if (parentId != 0 && !objects.ContainsKey(parentId))
            {
                waiting.Add(parentId, message, now);
                return false;
            }

            var instance = created.Physics.Sequences.Instance;

            if (objects.TryGetValue(created.ObjectId, out var existing))
            {
                if (!anew && existing.Instance == instance)
                    return DescribeAgain(existing, created);

                if (!anew && !ObjectSequences.IsNewer(existing.Instance, instance))
                    return false;
            }

            var made = Make(created);

            // Retail has no character to move from here on. Here it keeps the body it had.
            if (made == null && existing != null && ReferenceEquals(existing.Body, player))
            {
                player.UpdateTimes[(int)PhysicsTimeStamp.Instance] = instance;
                return DescribeAgain(existing, created);
            }

            if (existing != null)
                Remove(existing);

            if (made == null)
                return false;

            // Removing the one before it takes whatever has its ID out of the world's list.
            world.AddObject(made.Body);

            objects[created.ObjectId] = made;

            if (waiting.TakeAttachment(created.ObjectId, now, out var attachedTo, out var location) && parentId == 0 && objects.ContainsKey(attachedTo))
                parentId = attachedTo;
            else
                location = created.Physics.ParentLocation;

            // retail: CObjectMaint::SetChildren
            foreach (var child in created.Physics.Children ?? [])
            {
                if (objects.TryGetValue(child.ObjectId, out var known))
                    Attach(known, created.ObjectId, child.Location);
                else
                    waiting.AddAttachment(child.ObjectId, created.ObjectId, child.Location, now);
            }

            if (made.Weenie.IsDoor)
                doors.Add(made.Body);

            if (made.Weenie.IsPortal)
                portals.Add(made.Body);

            objectsCame = true;

            if (created.ObjectId == characterId)
                OnOwnObject(made.Body, created.Physics);
            else if (parentId != 0)
                Attach(made, parentId, location);
            else if (created.Physics.Position is WorldPosition place && place.IsInWorld)
                made.Body.EnterWorld(place);

            made.OlderPosition = made.PrevPosition = made.Body.Position;
            made.HasPrevPosition = true;

            // What arrived for the object before it did.
            // retail: SmartBox::ProcessObjectNetBlobs
            var teleported = false;
            if (waiting.Take(created.ObjectId, out var messages))
            {
                foreach (var held in messages)
                    teleported |= Dispatch(held.Message, held.Since);
            }

            return teleported;
        }

        /// <summary>
        /// Makes an object as the server describes it. It isn't in the world yet, or attached to another.
        /// retail: ACCObjectMaint::CreateObject, CPhysicsObj::set_description
        /// </summary>
        private void RecordVisualHook(PhysicsObj body, AnimationHook hook)
        {
            const int MaxQueuedVisualHooks = 64;
            if (body == null || hook == null || !objects.TryGetValue(body.Id, out var entry))
                return;

            entry.VisualHooks ??= new List<AnimationHook>();
            if (entry.VisualHooks.Count < MaxQueuedVisualHooks)
                entry.VisualHooks.Add(hook);
        }

        private WorldObject Make(in GameMessageObjectCreate created)
        {
            var description = created.Physics;

            // Without a model there is nothing to move and nothing to run into.
            if (description.SetupId is not uint setupId || setupId == 0)
                return null;

            // Null for a model the dat doesn't have, which a server with content of its own can name.
            var body = PhysicsObj.MakeObject(world, setupId, created.ObjectId, dynamic: true);
            if (body == null || body.PartArray == null)
                return null;

            var weenie = created.ObjectId == characterId
                ? new CharacterWeenie(created.ObjectId, created.Weenie, abilities)
                : new DescribedWeenie(created.ObjectId, created.Weenie);
            weenie.Refused = OnRefusedEntry;

            body.SetObjectId(created.ObjectId);
            body.SetWeenieObj(weenie);
            body.SetMotionTableId(description.MotionTableId ?? 0);

            if (description.Movement is MovementData movement)
            {
                body.LastMoveWasAutonomous = description.IsMovementAutonomous;
                MotionConversion.Apply(body, movement);
            }
            else
            {
                body.SetPlacementFrame((int)(description.Placement ?? Placement.Default));
            }

            body.SetState(description.State, sendEvent: true);
            ReplaceParts(body, created.Appearance);
            body.SetScaleStatic(description.Scale ?? 1.0f);

            if (description.Friction is float friction && friction >= 0.0f && friction <= 1.0f)
                body.Friction = friction;

            if (description.Elasticity is float elasticity)
                body.SetElasticity(elasticity);

            body.SetVelocity(description.Velocity ?? Vector3.Zero, sendEvent: true);
            body.SetOmega(description.AngularVelocity ?? Vector3.Zero);

            var sequences = description.Sequences;
            var times = body.UpdateTimes;
            times[(int)PhysicsTimeStamp.Position] = sequences.Position;
            times[(int)PhysicsTimeStamp.Movement] = sequences.Movement;
            times[(int)PhysicsTimeStamp.State] = sequences.State;
            times[(int)PhysicsTimeStamp.Vector] = sequences.Vector;
            times[(int)PhysicsTimeStamp.Teleport] = sequences.Teleport;
            times[(int)PhysicsTimeStamp.ServerControlledMove] = sequences.ServerControl;
            times[(int)PhysicsTimeStamp.ForcePosition] = sequences.ForcePosition;
            times[(int)PhysicsTimeStamp.ObjDesc] = sequences.Appearance;
            times[(int)PhysicsTimeStamp.Instance] = sequences.Instance;

            return new WorldObject { Body = body, Weenie = weenie, HolderId = HolderOf(created) };
        }

        private static uint HolderOf(in GameMessageObjectCreate created)
        {
            var wielderId = created.Weenie.WielderId ?? 0;
            var containerId = created.Weenie.ContainerId ?? 0;

            return wielderId != 0 ? wielderId : containerId != 0 ? containerId : created.Physics.ParentId ?? 0;
        }

        /// <summary>
        /// The character's own object has come. From here on it moves, and the server is told what it does at once, and where it is once it stands.
        /// retail: SmartBox::init_player, SmartBox::PlayerPositionUpdated
        /// </summary>
        private void OnOwnObject(PhysicsObj body, in PhysicsDescription description)
        {
            player = body;
            world.PlayerObject = body;
            runsByItself = commands.RunsByItself;

            commands.NewPlayer(body, description.IsMovementAutonomous);

            var place = description.Position ?? default;
            var isNewLand = !HasLand(place.Cell);

            if (place.IsInWorld)
                body.EnterWorld(place);

            body.TeleportHook();
            commands.PlayerArrived(place, isNewLand, stood: false);
            ReportPlace();

            // The body that was on its way is gone when the character is made anew.
            EndPursuit(PursuitOutcome.Interrupted);

            if (!manualTick)
                frames ??= timeProvider.CreateTimer(OnFrame, null, framePeriod, framePeriod);
        }

        /// <summary>
        /// The same creation of an object, described again: each part counts as its own update would.
        /// retail: SmartBox::HandleCreateObject
        /// </summary>
        private bool DescribeAgain(WorldObject existing, in GameMessageObjectCreate created)
        {
            var description = created.Physics;
            var sequences = description.Sequences;
            var teleported = false;

            existing.Weenie.Update(created.Weenie);
            existing.HolderId = HolderOf(created);
            OnAppearance(existing, created.Appearance, sequences.Appearance);

            if (description.ParentId is uint parentId && parentId != 0)
            {
                OnAttached(existing, sequences.Position, parentId, description.ParentLocation, description.Placement ?? Placement.Default);
            }
            else if (description.Position is WorldPosition place && place.IsInWorld)
            {
                teleported = OnPosition(existing, new GameMessageUpdatePosition(created.ObjectId, place, null, description.Placement, IsGrounded: true, sequences.Instance,
                    sequences.Position, sequences.Teleport, sequences.ForcePosition));
            }
            else
            {
                OnTakenUp(existing, sequences.Position, existing.HolderId);
            }

            if (description.Movement is MovementData movement)
                OnMotion(existing, sequences.Movement, sequences.ServerControl, description.IsMovementAutonomous, movement);

            OnState(existing, description.State, sequences.State);
            OnVector(existing, description.Velocity ?? Vector3.Zero, description.AngularVelocity ?? Vector3.Zero, sequences.Vector);

            return teleported;
        }

        /// <summary>
        /// retail: SmartBox::HandleReceivedPosition
        /// </summary>
        /// <returns>Whether it teleported the character.</returns>
        private bool OnPosition(WorldObject moved, in GameMessageUpdatePosition update)
        {
            var body = moved.Body;

            if (ReferenceEquals(body, player))
                return OnOwnPosition(update);

            if (ObjectSequences.IsNewer(update.TeleportSequence, (ushort)body.UpdateTimes[(int)PhysicsTimeStamp.Teleport]))
                return false;

            if (!body.NewerEvent(PhysicsTimeStamp.Position, update.PositionSequence))
                return false;

            // In a place of its own, it is held by nobody.
            moved.HolderId = 0;
            moved.OutOfViewSince = null;
            body.UnsetParent();

            if (!body.PartArray.HasAnims())
                body.SetPlacementFrame((int)(update.Placement ?? Placement.Default));

            var from = body.Position;
            if (body.MoveOrTeleport(update.Position, update.TeleportSequence, update.IsGrounded))
            {
                Constrain(body, body.Position);

                // Put there at once, not walked there: nothing is drawn between the two places.
                if (!body.Position.Equals(from))
                    moved.OlderPosition = moved.PrevPosition = body.Position;
            }

            return false;
        }

        /// <summary>
        /// The client says where its character is, and the server's word counts only when it forces a place or teleports it.
        /// Otherwise it only keeps the character from getting too far from where the server has it.
        /// retail: SmartBox::HandleReceivedPosition, SmartBox::BlipPlayer, SmartBox::TeleportPlayer
        /// </summary>
        private bool OnOwnPosition(in GameMessageUpdatePosition update)
        {
            var times = player.UpdateTimes;
            var place = player.Position;
            var before = new ObjectSequences
            {
                Position = (ushort)times[(int)PhysicsTimeStamp.Position],
                Teleport = (ushort)times[(int)PhysicsTimeStamp.Teleport],
                ForcePosition = (ushort)times[(int)PhysicsTimeStamp.ForcePosition],
            };

            var after = before;
            var change = OwnPositionRules.Apply(ref place, ref after, update);

            times[(int)PhysicsTimeStamp.Position] = after.Position;
            times[(int)PhysicsTimeStamp.Teleport] = after.Teleport;
            times[(int)PhysicsTimeStamp.ForcePosition] = after.ForcePosition;

            switch (change)
            {
                case OwnPositionChange.Forced:
                    player.SetPositionSimple(place, sliding: true);
                    if (objects.TryGetValue(characterId, out var forcedPlayer))
                    {
                        forcedPlayer.OlderPosition = forcedPlayer.PrevPosition = player.Position;
                        forcedPlayer.HasPrevPosition = true;
                    }
                    commands.SendPositionEvent();
                    ReportPlace();
                    return false;

                case OwnPositionChange.Teleported:
                    var isNewLand = !HasLand(place.Cell);
                    var stood = IsOnGround(player);

                    jumpAt = null;
                    player.SetPositionSimple(place, sliding: true);
                    player.TeleportHook();
                    commands.PlayerArrived(place, isNewLand, stood);
                    Constrain(player, update.Position);
                    player.SetVelocity(Vector3.Zero, sendEvent: true);
                    if (objects.TryGetValue(characterId, out var teleportedPlayer))
                    {
                        teleportedPlayer.OlderPosition = teleportedPlayer.PrevPosition = player.Position;
                        teleportedPlayer.HasPrevPosition = true;
                    }
                    ReportPlace();

                    // Once the character is there, so that the keys let go are told from the new place.
                    EndPursuit(PursuitOutcome.Interrupted);
                    return true;

                default:
                    if (after.Position != before.Position)
                        Constrain(player, update.Position);

                    return false;
            }
        }

        public static bool IsOnGround(PhysicsObj body)
        {
            return (body.TransientState & OnGround) == OnGround;
        }

        private static void Constrain(PhysicsObj body, in WorldPosition place)
        {
            body.ConstrainTo(place, (float)body.GetStartConstraintDistance(), (float)body.GetMaxConstraintDistance());
        }

        /// <summary>
        /// retail: CPhysics::SetObjectMovement, and the motion update's case in SmartBox's dispatch
        /// </summary>
        private void OnMotion(WorldObject mover, ushort movementSequence, ushort serverControlSequence, bool isAutonomous, in MovementData movement)
        {
            if (!mover.Body.AcceptMovement(movementSequence, serverControlSequence, isAutonomous))
                return;

            var isPlayer = ReferenceEquals(mover.Body, player);
            var isHolding = isPlayer && heldAgainst != 0;

            if (isHolding && movement.Type == MovementType.MoveToObject && movement.TargetId == heldAgainst)
            {
                commands.LoseControlToServer();
                return;
            }

            var holds = isHolding && movement.StickyObjectId == heldAgainst;

            MotionConversion.Apply(mover.Body, movement, sticks: !holds);

            if (holds && BodyInWorld(heldAgainst) is PhysicsObj target)
                player.SetHeading(player.Position.Heading(target.Position), sendEvent: true);

            if (isPlayer)
                commands.LoseControlToServer();
        }

        /// <summary>
        /// retail: SmartBox::DoSetState
        /// </summary>
        private static void OnState(WorldObject changed, PhysicsState state, ushort sequence)
        {
            if (changed.Body.NewerEvent(PhysicsTimeStamp.State, sequence))
                changed.Body.SetState(state, sendEvent: true);
        }

        /// <summary>
        /// retail: SmartBox::UpdateVisualDesc
        /// </summary>
        private void OnAppearance(WorldObject dressed, in ObjectAppearance appearance, ushort sequence)
        {
            if (dressed.Body.NewerEvent(PhysicsTimeStamp.ObjDesc, sequence))
                ReplaceParts(dressed.Body, appearance);
        }

        /// <summary>
        /// Gives an object the models it has in place of its own parts, if the host draws it or it collides by those.
        /// Without a host that draws, anything else, such as a character in its clothes, only takes memory for its parts' models.
        /// retail: CPartArray::SetPart, for every object, since it draws them
        /// </summary>
        private void ReplaceParts(PhysicsObj body, in ObjectAppearance appearance)
        {
            if (appearance.AnimPartChanges is not { Count: > 0 } || body.PartArray == null || !manualTick && (body.State & PhysicsState.HasPhysicsBSP) == 0)
                return;

            var changes = new List<AnimationPartChange>();

            foreach (var change in appearance.AnimPartChanges)
            {
                // retail: CPhysicsPart::SetPart keeps the part it has when there is no such model.
                if (world.Data.PortalDat.AllFiles.ContainsKey(change.PartId))
                    changes.Add(new AnimationPartChange { PartIndex = change.PartIndex, PartID = change.PartId });
            }

            body.PartArray.SetPart(changes);
        }

        /// <summary>
        /// The character's own speed is the client's to say.
        /// retail: SmartBox::DoVectorUpdate
        /// </summary>
        private void OnVector(WorldObject thrown, Vector3 velocity, Vector3 omega, ushort sequence)
        {
            if (!thrown.Body.NewerEvent(PhysicsTimeStamp.Vector, sequence) || ReferenceEquals(thrown.Body, player))
                return;

            thrown.Body.SetVelocity(velocity, sendEvent: true);
            thrown.Body.SetOmega(omega);
        }

        /// <summary>
        /// An object is picked up, and has no place of its own any more.
        /// retail: SmartBox::DoPickupEvent
        /// </summary>
        private void OnTakenUp(WorldObject taken, ushort positionSequence, uint holderId)
        {
            if (!taken.Body.NewerEvent(PhysicsTimeStamp.Position, positionSequence))
                return;

            taken.HolderId = holderId;
            TakeOutOfWorld(taken);
        }

        private void TakeOutOfWorld(WorldObject taken)
        {
            if (ReferenceEquals(taken.Body, player))
                return;

            taken.Body.UnsetParent();
            taken.Body.LeaveWorld();
        }

        /// <summary>
        /// An object is taken in hand, or worn where everyone can see it.
        /// retail: SmartBox::DoParentEvent
        /// </summary>
        private void OnAttached(WorldObject child, ushort positionSequence, uint parentId, ParentLocation location, Placement placement)
        {
            if (!child.Body.NewerEvent(PhysicsTimeStamp.Position, positionSequence))
                return;

            Attach(child, parentId, location);
            child.Body.SetPlacementFrame((int)placement);
        }

        /// <summary>
        /// Puts an object at a place on another, with which it goes from then on: whatever goes after it goes after the other.
        /// retail: CPhysicsObj::set_parent
        /// </summary>
        private void Attach(WorldObject child, uint parentId, ParentLocation location)
        {
            objects.TryGetValue(parentId, out var parent);

            // Neither to itself, nor to what is attached to it: the physics would go around for ever, as retail's does.
            for (var above = parent?.Body; above != null; above = above.Parent)
            {
                if (ReferenceEquals(above, child.Body))
                    return;
            }

            if (ReferenceEquals(child.Body, player) || parent == null)
            {
                child.HolderId = parentId;
                TakeOutOfWorld(child);
            }
            // The other's model may have no such place, which leaves the object where it was.
            else if (child.Body.SetParent(parent.Body, (int)location))
                child.HolderId = parentId;
        }

        /// <summary>
        /// retail: SmartBox::HandleDeleteObject
        /// </summary>
        private void OnDeleted(in GameMessageObjectDelete deleted, ArrivedMessage message, double now)
        {
            // retail: a delete of the player's own object is never acted on.
            if (deleted.ObjectId != characterId && TryFind(deleted.ObjectId, deleted.InstanceSequence, message, now, out var gone))
                Remove(gone);
        }

        private void Remove(WorldObject gone)
        {
            objects.Remove(gone.Weenie.ObjectId);
            waiting.RemoveAttachments(gone.Weenie.ObjectId);
            doors.Remove(gone.Body);
            portals.Remove(gone.Body);
            gone.Body.DestroyObject();

            // retail: CObjectMaint::DeleteObject
            gone.Body.UnsetParent();
            gone.Body.UnparentChildren();
        }

        /// <summary>
        /// Forgets the objects and the land that the character has left behind.
        /// retail: CObjectMaint::AddObjectToBeDestroyed, for what is in none of the cells the client has loaded
        /// </summary>
        private void ForgetWhatIsOutOfView(double now)
        {
            lastSweep = now;

            List<WorldObject> gone = null;

            foreach (var known in objects.Values)
            {
                if (ReferenceEquals(known.Body, player) || !IsOutOfView(known))
                {
                    known.OutOfViewSince = null;
                }
                else if (known.OutOfViewSince is not double since)
                {
                    known.OutOfViewSince = now;
                }
                else if (now - since >= KeepOutOfView)
                {
                    gone ??= new List<WorldObject>();
                    gone.Add(known);
                }
            }

            if (gone != null)
            {
                foreach (var known in gone)
                    Remove(known);
            }

            if (landblocks.Count > MostLandblocks)
                ForgetLand();
        }

        /// <summary>
        /// Whether an object is too far off to be seen, or is held by nobody the client knows.
        /// What somebody else holds goes after its holder does.
        /// </summary>
        private bool IsOutOfView(WorldObject known)
        {
            if (known.HolderId != 0)
                return known.HolderId != characterId && !objects.ContainsKey(known.HolderId);

            return known.Body.CurCell == null || !IsInView(known.Body.Position.Cell);
        }

        private bool IsInView(uint cell)
        {
            var here = player.Position.Cell;

            return Math.Abs((int)(cell >> 24) - (int)(here >> 24)) <= LandblocksInView &&
                Math.Abs((int)((cell >> 16) & 0xFF) - (int)((here >> 16) & 0xFF)) <= LandblocksInView;
        }

        private void ForgetLand()
        {
            var kept = new HashSet<uint>();

            // An object keeps the landblock it is in.
            foreach (var known in objects.Values)
            {
                if (known.Body.CurCell != null)
                    kept.Add(known.Body.Position.Cell | 0xFFFF);
            }

            List<uint> gone = null;

            foreach (var landblockId in landblocks.Keys)
            {
                if (kept.Contains(landblockId) || IsInView(landblockId))
                    continue;

                gone ??= new List<uint>();
                gone.Add(landblockId);
            }

            if (gone == null)
                return;

            // retail: CLandBlock::release_all
            // The objects around a landblock that reach into its cells let go of them first, and its own objects of the cells around it.
            // Otherwise the two sides would stay in each other's cells, and the objects of a landblock that is read again would be there twice.
            foreach (var landblockId in gone)
            {
                landblocks[landblockId].ReleaseShadowObjs();
                landblocks.Remove(landblockId);
            }
        }

        private bool HasLand(uint cell)
        {
            return landblocks.ContainsKey(cell | 0xFFFF);
        }

        /// <summary>
        /// A landblock that the world holds already, or null. Nothing is read.
        /// The physics asks this for the landblocks around one, so that what stands at an edge is in the cells on both sides of it.
        /// </summary>
        private Landblock FindLandblock(uint landblockId)
        {
            return landblocks.GetValueOrDefault(landblockId);
        }

        /// <summary>
        /// The landblocks of this world, each read when something first needs it. Null for one the cell dat doesn't have.
        /// </summary>
        private Landblock GetLandblock(uint landblockId)
        {
            if (landblocks.TryGetValue(landblockId, out var landblock))
                return landblock;

            if (!physics.Data.CellDat.HasLandblock(landblockId))
                return null;

            landblock = world.CreateLandblock(landblockId);
            landblocks.Add(landblockId, landblock);
            landblock.PostInit();

            return landblock;
        }
    }
}
