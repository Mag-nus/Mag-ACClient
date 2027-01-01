using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using ACE.DatLoader.Entity;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Physics.Common;

using Mag_ACClient.Core.Movement;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Authoritative physics pose and worked-out animation state for one world-placed object in <see cref="Motion"/>.
    /// </summary>
    public readonly record struct WorldObjectSnapshot(
        uint ObjectId,
        WorldPosition Position,
        WorldPosition PreviousPosition,
        uint ResolvedCellId,
        bool Grounded,
        ushort TeleportSequence,
        ushort ForcePositionSequence,
        bool HasMotionState,
        MotionStance Stance,
        MotionCommand ForwardCommand,
        float ForwardSpeed,
        MotionCommand SidestepCommand,
        float SidestepSpeed,
        MotionCommand TurnCommand,
        float TurnSpeed,
        AnimationFrame StaticAnimFrame,
        IReadOnlyList<AnimationHook> ExecutedHooks = null,
        uint[] ShadowCellIds = null,
        AnimationFrame PreviousStaticAnimFrame = null,
        Vector3? ContactPlaneNormal = null,
        Vector3 Velocity = default);

    /// <summary>
    /// Moves the character about, as the retail client's movement keys do.
    /// It takes the dat files (<see cref="GameClientOptions.Physics"/>). Without them the character stands where the server puts it, and everything here
    /// that asks for a movement returns false.<para />
    /// It can be used from any thread.
    /// </summary>
    public sealed class Motion
    {
        // A frame of a character that runs takes it some 0.3 m.
        private const float NearestToPlace = 0.5f;

        private readonly CharacterWorld world;

        internal Motion(CharacterWorld world)
        {
            this.world = world;
        }

        /// <summary>
        /// Whether the client can move its character at all.
        /// </summary>
        public bool IsAvailable => world != null;

        /// <summary>
        /// Where the character is, or null before its object has arrived.
        /// </summary>
        public WorldPosition? Position => world?.Read(body => (WorldPosition?)body.Position);

        /// <summary>
        /// How fast the character runs, in meters a second, with what it carries now.
        /// retail: CMotionInterp::get_max_speed
        /// </summary>
        public float RunSpeed => Math.Max(world?.Read(body => body.GetMotionInterp().GetMaxSpeed()) ?? 0, 1);

        /// <summary>
        /// Adds every object that has a place of its own in the world to a list, as the client's physics has it this moment.
        /// Nothing is added when the client can't move its character: <see cref="ObjectTable"/> then has where the server last put each.
        /// </summary>
        public void ReadBodies(List<SceneBody> into)
        {
            world?.ReadBodies(into);
        }

        /// <summary>
        /// The ground of a landblock, or null if there is none there or the client has no dat files.
        /// It reads the dat file, so ask once for each landblock and keep the answer.
        /// </summary>
        /// <param name="landblock">Its number, as <see cref="WorldPosition.Landblock"/> gives it.</param>
        public TerrainPatch ReadTerrain(uint landblock)
        {
            return world?.ReadTerrain(landblock);
        }

        /// <summary>
        /// Whether the character stands on something it can walk on.
        /// </summary>
        public bool IsOnGround => world != null && world.Read(CharacterWorld.IsOnGround);

        /// <summary>
        /// Whether the character touches something, walkable or not.
        /// False in the air, and also when the client doesn't move its character or the character has no body yet, and so it isn't known.<para />
        /// retail: gmGamePlayUI::UseTime lets a character log off only when this is so.
        /// </summary>
        public bool IsInContact => world != null && world.Read(body => body.TransientState.HasFlag(TransientStateFlags.Contact));

        /// <summary>
        /// Whether the character is doing anything but standing, whoever has it do so.
        /// A blow it strikes where it stands isn't moving: its motion stays the blow until the server or its player gives it another.
        /// Nor is sitting, crouching or lying.
        /// </summary>
        public bool IsMoving => world != null && world.Read(body => body.Velocity != default || body.IsMovingTo() || !body.GetMotionInterp().IsStandingStill() && !StaysInPlace(body));
        public bool IsJumpPending => world != null && world.IsJumpPending;
        public double JumpChargeSeconds => world != null ? world.JumpChargeSeconds : 1.0;

        public event Action<bool> AutoRunChanged
        {
            add { if (world != null) world.AutoRunChanged += value; }
            remove { if (world != null) world.AutoRunChanged -= value; }
        }

        public event Action<WeenieError> MovementRefused
        {
            add { if (world != null) world.MovementRefused += value; }
            remove { if (world != null) world.MovementRefused -= value; }
        }

        /// <summary>
        /// A house's barrier stopped a player, who plays the house's script at this strength.
        /// </summary>
        public event Action<uint, PlayScript, float> HouseBarrierHit
        {
            add { if (world != null) world.HouseBarrierHit += value; }
            remove { if (world != null) world.HouseBarrierHit -= value; }
        }

        /// <summary>
        /// The character's posture: <see cref="MotionCommand.Crouch"/>, <see cref="MotionCommand.Sitting"/>, <see cref="MotionCommand.Sleeping"/>, or
        /// <see cref="MotionCommand.Ready"/> when it is on its feet, whatever it does there.
        /// It is null when the client doesn't move its character or the character has no body yet.
        /// </summary>
        public MotionCommand? Posture => world?.Read(body =>
        {
            var command = (MotionCommand)body.GetMotionInterp().InterpretedState.ForwardCommand;
            return (MotionCommand?)(IsRest(command) ? command : MotionCommand.Ready);
        });

        /// <summary>
        /// Whether the character's weapon is away, as its body has it: the server's word on a change of mode comes a while after the request.
        /// </summary>
        internal bool IsAtPeace => world != null && world.Read(body => body.GetMotionInterp().InterpretedState.CurrentStyle == (uint)MotionCommand.NonCombat);

        private static bool StaysInPlace(PhysicsObj body)
        {
            var state = body.GetMotionInterp().InterpretedState;
            var isInAction = (state.ForwardCommand & (uint)CommandMask.Action) != 0;

            return CharacterWorld.IsOnGround(body) && (isInAction || IsRest((MotionCommand)state.ForwardCommand)) && state.SideStepCommand == 0 && state.TurnCommand == 0;
        }

        private static bool IsRest(MotionCommand command)
        {
            return command == MotionCommand.Crouch || command == MotionCommand.Sitting || command == MotionCommand.Sleeping;
        }

        /// <summary>
        /// Presses the key of a movement, which goes on until it is let go.
        /// </summary>
        /// <param name="command">
        /// Walking forward or backward, turning right or left, or stepping right or left.
        /// Whether it runs or walks is for the character's own option to say, and for <see cref="Run"/>.
        /// </param>
        /// <returns>Whether there is a character to move.</returns>
        public bool Start(MotionCommand command)
        {
            CheckIsMovement(command);
            return world != null && world.Do(commands => HandleKey(commands, command, start: true), endsPursuit: true);
        }

        /// <summary>
        /// Lets go of the key of a movement.
        /// </summary>
        public bool Stop(MotionCommand command)
        {
            CheckIsMovement(command);
            return world != null && world.Do(commands => HandleKey(commands, command, start: false), endsPursuit: true);
        }

        /// <summary>
        /// Lets go of every key, and stops the character.
        /// retail: CommandInterpreter::StopCompletely
        /// </summary>
        public bool StopAll()
        {
            return world != null && world.StopCompletely();
        }

        /// <summary>
        /// Sets whether the character runs or walks when it goes forward, steps aside or turns.
        /// It holds the run key or lets go of it, which of the two depending on the character's option to run by itself.
        /// </summary>
        public bool Run(bool runs)
        {
            return world != null && world.Do(commands => HandleKey(commands, MotionCommand.HoldRun, runs != commands.RunsByItself));
        }

        /// <summary>
        /// The run/walk key goes down or up. Unlike <see cref="Run"/> it takes no control from the server and sends nothing by itself.
        /// retail: ACCmdInterp::OnAction
        /// </summary>
        public bool HoldRunKey(bool pressed) =>
            world != null && world.Do(commands =>
            {
                commands.SetHoldRun(pressed);
                return true;
            });

        /// <summary>
        /// Turns the character to a heading, and returns at once.
        /// retail: CommandInterpreter::TurnToHeading, which is there for plugins
        /// </summary>
        /// <param name="heading">In degrees clockwise from north.</param>
        public bool TurnTo(float heading)
        {
            if (!float.IsFinite(heading))
                throw new ArgumentOutOfRangeException(nameof(heading));

            var normal = heading % 360f;
            if (normal < 0)
                normal += 360f;

            return world != null && world.Do(commands => commands.TurnToHeading(normal, run: true), endsPursuit: true);
        }

        /// <summary>
        /// Turns the character to an object, and returns at once.
        /// </summary>
        public PursuitOutcome Face(uint objectId)
        {
            return world == null ? PursuitOutcome.NoCharacter : world.Face(objectId);
        }

        /// <summary>
        /// Takes the character to an object with the keys a player would hold, around what is in between.
        /// The task ends when the character is there, or can't get there.
        /// </summary>
        /// <param name="within">
        /// How near it is to come, in meters from the character's middle to the object's.
        /// Once the two touch it is there, whatever this says.
        /// </param>
        /// <param name="timeout">How long it may take.</param>
        /// <param name="finding">How it looks for a way around what is in between.</param>
        /// <param name="cancellationToken">Stops the character, and the task then ends with <see cref="PursuitOutcome.Stopped"/>.</param>
        /// <param name="unlocks">Whether it unlocks the doors in its way, with whatever key or lockpick the character has (<see cref="Locks"/>).</param>
        public async Task<PursuitOutcome> GoToAsync(uint objectId, float within, TimeSpan timeout, PathFinding finding = PathFinding.Walk,
            CancellationToken cancellationToken = default, bool unlocks = false)
        {
            CheckIsDistance(within);

            if (timeout <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(timeout));

            if (world == null)
                return PursuitOutcome.NoCharacter;

            var outcome = world.Pursue(objectId, within, follows: false, timeout.TotalSeconds, finding, out var pursuit, unlocks);
            if (outcome != PursuitOutcome.Done)
                return outcome;

            using (cancellationToken.Register(() => world.EndPursuit(pursuit, PursuitOutcome.Stopped)))
                return await pursuit.Completion.ConfigureAwait(false);
        }

        /// <summary>
        /// Takes the character to a place with the keys a player would hold, around what is in between.
        /// The client has no map to plan by: it heads for the place, and finds its way around things as it comes to them.
        /// It gets around a house or a pond, and not around a lake or a range of hills: go by places in between.
        /// </summary>
        /// <param name="isHeightKnown">Whether the place says how high it is, which the map's coordinates don't.</param>
        /// <param name="within">How near it is to come, in meters. Nearer than half a meter is as good as there.</param>
        /// <param name="timeout">How long it may take.</param>
        /// <param name="finding">How it looks for a way around what is in between.</param>
        /// <param name="cancellationToken">Stops the character, and the task then ends with <see cref="PursuitOutcome.Stopped"/>.</param>
        /// <param name="unlocks">Whether it unlocks the doors in its way, with whatever key or lockpick the character has (<see cref="Locks"/>).</param>
        public async Task<PursuitOutcome> GoToPlaceAsync(WorldPosition place, bool isHeightKnown, float within, TimeSpan timeout,
            PathFinding finding = PathFinding.Walk, CancellationToken cancellationToken = default, bool unlocks = false)
        {
            CheckIsDistance(within);

            if (timeout <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(timeout));

            if (world == null)
                return PursuitOutcome.NoCharacter;

            var outcome = world.Pursue(place, isHeightKnown, Math.Max(within, NearestToPlace), timeout.TotalSeconds, finding, out var pursuit, unlocks);
            if (outcome != PursuitOutcome.Done)
                return outcome;

            using (cancellationToken.Register(() => world.EndPursuit(pursuit, PursuitOutcome.Stopped)))
                return await pursuit.Completion.ConfigureAwait(false);
        }

        /// <summary>
        /// Has the character follow an object from now on, and returns at once.
        /// It goes after the object whenever that is further off than <paramref name="within"/>, and stands when it is near.
        /// It follows until it is told to do something else, the object goes away, or the server moves the character.
        /// </summary>
        /// <param name="within">How near it keeps, in meters from the character's middle to the object's.</param>
        /// <param name="finding">How it looks for a way around what is in between.</param>
        public PursuitOutcome Follow(uint objectId, float within, PathFinding finding = PathFinding.Walk)
        {
            CheckIsDistance(within);

            return world == null ? PursuitOutcome.NoCharacter : world.Pursue(objectId, within, follows: true, timeout: null, finding, out _);
        }

        /// <summary>
        /// Whether the character is following an object.
        /// </summary>
        public bool IsFollowing => world != null && world.IsFollowing;

        /// <summary>
        /// Has the character crouch, sit down, lie down or get to its feet, and returns at once.
        /// It stays that way until it moves, or the server has it do something else.
        /// retail: ACCmdInterp::OnAction, whose keys for these only ever start the motion
        /// </summary>
        /// <param name="posture">
        /// <see cref="MotionCommand.Crouch"/>, <see cref="MotionCommand.Sitting"/>, <see cref="MotionCommand.Sleeping"/> or <see cref="MotionCommand.Ready"/>.
        /// </param>
        /// <param name="refusal">Why the character won't, such as <see cref="WeenieError.CantSitInCombat"/>, or None.</param>
        /// <returns>Whether there is a character, and it did.</returns>
        public bool TakePosture(MotionCommand posture, out WeenieError refusal)
        {
            if (posture != MotionCommand.Ready && !IsRest(posture))
                throw new ArgumentOutOfRangeException(nameof(posture));

            var error = WeenieError.None;
            var done = world != null && world.Do(commands =>
            {
                error = commands.TakePosture(posture);
                return error == WeenieError.None;
            }, endsPursuit: true);

            refusal = error;
            return done;
        }

        /// <summary>
        /// Jumps. The character first gathers the power for it, which takes up to a second, and this returns before that.
        /// </summary>
        /// <param name="power">How high, from 0 to 1.</param>
        /// <returns>Whether the character began. It doesn't in the air, lying or sitting down, or with too much of a load.</returns>
        public bool Jump(float power = 1f)
        {
            if (!(power >= 0 && power <= 1))
                throw new ArgumentOutOfRangeException(nameof(power));

            return world != null && world.Jump(power);
        }

        /// <summary>
        /// Advances the client's 30 Hz physics world on the caller's frame loop when <see cref="GameClientOptions.ManualPhysicsTick"/> is enabled.
        /// </summary>
        public bool Tick() => world != null && world.Tick();

        /// <summary>
        /// Forwards a raw keyboard command (<see cref="MotionCommand.WalkForward"/>, <see cref="MotionCommand.HoldRun"/>, <see cref="MotionCommand.HoldSidestep"/>, <see cref="MotionCommand.AutoRun"/>, etc.) directly to <c>CommandInterpreter</c>.
        /// </summary>
        public bool SetKey(MotionCommand command, bool pressed) =>
            world != null && world.Do(commands =>
            {
                commands.HandleKeyboardCommand((uint)command, pressed);
                return true;
            });

        /// <summary>
        /// Begins charging an interactive jump while the jump key is held.
        /// </summary>
        public bool BeginJump() => world != null && world.Do(commands => commands.CommenceJump(1.0f));

        /// <summary>
        /// Releases an interactive jump with the charge accumulated so far.
        /// </summary>
        public bool CompleteJump() =>
            world != null && world.Do(commands =>
            {
                commands.DoJump();
                return true;
            });

        /// <summary>
        /// Cancels an in-progress jump charge (e.g. when Escape is pressed).
        /// </summary>
        public bool CancelJump() =>
            world != null && world.Do(commands =>
            {
                if (!commands.JumpPending)
                    return false;

                commands.FinishJump();
                return true;
            });

        /// <summary>
        /// Updates interactive mouse-look state and mouse body-turn steering on <c>CommandInterpreter</c>.
        /// </summary>
        public bool SetMouseLook(bool active, MotionCommand turnCommand, float speed, bool run) =>
            world != null && world.SetMouseLook(active, turnCommand, speed, run);

        /// <summary>
        /// One step of the first person camera keys, to be called each frame a key is held.
        /// </summary>
        public bool TurnInHead(bool right) => world != null && world.TurnInHead(right);

        public bool SetMouseLeft(bool pressed) =>
            world != null && world.Do(commands => commands.HandleSelectLeft(pressed));

        /// <summary>
        /// Releases held keyboard and mouse-walk commands when chat or another window takes focus, preserving server-controlled approaches.
        /// </summary>
        public bool LoseKeyboardFocus() =>
            world != null && world.Do(commands =>
            {
                if (commands.MouseLeftDown)
                    commands.HandleSelectLeft(false);
                commands.LoseKeyboardFocus();
                return true;
            });

        public void SetUseMouseTurning(bool enabled) => world?.SetUseMouseTurning(enabled);

        public void HandleLogOff() => world?.HandleLogOff();

        public bool IsStandingStill => world == null || !world.Read(body => !body.GetMotionInterp().IsStandingStill());

        /// <summary>
        /// Stops the character, unless the server is moving it.
        /// retail: CommandInterpreter::MaybeStopCompletely
        /// </summary>
        public bool MaybeStopCompletely() => world != null && world.Do(commands => commands.MaybeStopCompletely(), endsPursuit: true);

        public bool IsPlayerInReadyPosition(CombatMode mode, bool considerAttackingReady = true) =>
            world == null || world.IsPlayerInReadyPosition(mode, considerAttackingReady);

        /// <summary>
        /// Runs retail <c>SmartBox::update_viewer</c> (<c>0x5C</c> viewer + perfect-clip sphere sweep) against the live physics world.
        /// </summary>
        public bool SweepViewer(Vector3 pivotWorld, Vector3 soughtWorld, Quaternion soughtOrientation, float radius, out Vector3 realizedWorld, out uint realizedCellId)
        {
            if (world != null)
                return world.SweepViewer(pivotWorld, soughtWorld, soughtOrientation, radius, out realizedWorld, out realizedCellId);

            realizedWorld = soughtWorld;
            realizedCellId = 0;
            return false;
        }

        public bool SweepViewerLocal(uint pivotCellId, Vector3 pivotLocal, Vector3 soughtLocal, Quaternion soughtOrientation, float radius, out Vector3 realizedLocal, out uint realizedCellId)
        {
            if (world != null)
                return world.SweepViewerLocal(pivotCellId, pivotLocal, soughtLocal, soughtOrientation, radius, out realizedLocal, out realizedCellId);

            realizedLocal = soughtLocal;
            realizedCellId = 0;
            return false;
        }

        /// <summary>
        /// Copies the current 30 Hz physics poses and worked-out motion states of all resident world objects and returns the matching sub-tick interpolation fraction [0, 1].
        /// </summary>
        public float CopySnapshots(Dictionary<uint, WorldObjectSnapshot> destination) =>
            world != null ? world.CopySnapshots(destination) : 1f;

        /// <summary>
        /// Carries out a script's hook that changes an object itself, for a host that plays the scripts.
        /// </summary>
        internal void ApplyScriptHook(uint objectId, AnimationHook hook) => world?.ApplyScriptHook(objectId, hook);

        private static bool HandleKey(CharacterCommands commands, MotionCommand command, bool start)
        {
            commands.HandleKeyboardCommand((uint)command, start);
            return true;
        }

        private static void CheckIsDistance(float within)
        {
            if (!(within >= 0) || !float.IsFinite(within))
                throw new ArgumentOutOfRangeException(nameof(within));
        }

        private static void CheckIsMovement(MotionCommand command)
        {
            if (command is not (MotionCommand.WalkForward or MotionCommand.WalkBackwards or MotionCommand.TurnRight or MotionCommand.TurnLeft or
                MotionCommand.SideStepRight or MotionCommand.SideStepLeft))
            {
                throw new ArgumentOutOfRangeException(nameof(command));
            }
        }
    }
}
