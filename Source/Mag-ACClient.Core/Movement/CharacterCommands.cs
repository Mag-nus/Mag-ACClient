using System;
using System.Numerics;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Physics.Client;
using ACE.Physics.Common;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// Takes what the character is told to do, and tells the server what it does.
    /// retail: ACCmdInterp
    /// </summary>
    internal sealed class CharacterCommands : CommandInterpreter
    {
        private readonly IActionQueue session;
        private readonly CharacterState character;
        private readonly Combat combat;

        // Where the character arrives on land that the retail client wouldn't have read yet, and whether it stood on the ground before that.
        private WorldPosition? newLand;
        private bool stoodOnGround;

        private bool startsJump;
        private float jumpPower;

        /// <param name="combat">The character's attack, which ends when the character sets off by itself, or null.</param>
        public CharacterCommands(PhysicsWorld world, IActionQueue session, CharacterState character, Combat combat)
            : base(world)
        {
            this.session = session;
            this.character = character;
            this.combat = combat;
        }

        /// <summary>
        /// Why the character last refused to move or to jump.
        /// </summary>
        public WeenieError LastRefusal { get; private set; }

        /// <summary>
        /// The character's option to run without the run key held.
        /// </summary>
        public bool RunsByItself => character.HasOption(CharacterOptions1.ToggleRun);

        /// <summary>
        /// The character has come to another place, which the server is told at once.
        /// </summary>
        /// <param name="place">Where the server put it.</param>
        /// <param name="isNewLand">
        /// Whether the land there had to be read first.
        /// The retail client reads it in the background, so what it says is where the server put the character, and whether it stood on the ground before.
        /// </param>
        /// <param name="stood">Whether the character stood on the ground before it came here.</param>
        public void PlayerArrived(in WorldPosition place, bool isNewLand, bool stood)
        {
            newLand = isNewLand ? place : null;
            stoodOnGround = stood;
            PlayerTeleported();
            newLand = null;
        }

        public override void TakeControlFromServer()
        {
            combat?.CancelAttack();
            base.TakeControlFromServer();
        }

        /// <summary>
        /// Starts to gather power for a jump.
        /// </summary>
        /// <param name="power">The power at which the caller means to jump, from 0 to 1, which is as far as it goes.</param>
        public bool CommenceJump(float power)
        {
            if (JumpPending)
                return false;

            jumpPower = power;
            startsJump = true;
            CommenceJump();
            startsJump = false;

            return JumpPending;
        }

        public override void FinishJump()
        {
            combat?.FinishJump();
            base.FinishJump();
        }

        /// <summary>
        /// Presses the key of a posture, or the one that gets the character to its feet.
        /// </summary>
        /// <returns>None, or why the character won't.</returns>
        public WeenieError TakePosture(MotionCommand posture)
        {
            LastRefusal = WeenieError.None;
            HandleKeyboardCommand((uint)posture, start: true);

            return LastRefusal;
        }

        /// <summary>
        /// The time, in seconds, that a jump takes to gather its power.
        /// </summary>
        public double GetJumpChargeTime(float power)
        {
            return power * (Player.InqInterpretedMotionState()?.CurrentStyle == (uint)MotionCommand.DualWieldCombat ? 0.8 : 1.0);
        }

        protected override float GetJumpExtent()
        {
            return Math.Min(base.GetJumpExtent(), jumpPower);
        }

        protected override bool UITogglesRun()
        {
            return RunsByItself;
        }

        protected override void HandleNewForwardMovement()
        {
            combat?.CancelAttack();
            base.HandleNewForwardMovement();
        }

        public Action<bool> AutoRunChanged;
        public Action<WeenieError> MovementRefused;

        protected override void OnAutoRunChanged(bool on)
        {
            AutoRunChanged?.Invoke(on);
        }

        protected override void OnMovementRefused(WeenieError error)
        {
            LastRefusal = error;
            MovementRefused?.Invoke(error);
        }

        protected override void SendMoveToState(RawMotionState rawState, in WorldPosition position, bool contact, bool standingLongJump, in MovementStamps stamps)
        {
            // retail: ClientCombatSystem::CommenceJump, which tells the server so whether or not there is an attack.
            if (startsJump && combat != null && combat.CommenceJump())
                Queue(new GameActionCancelAttack());

            Queue(new GameActionMoveToState(MotionConversion.ToMessage(rawState), newLand ?? position, stamps.Instance, stamps.ServerControlledMove, stamps.Teleport,
                stamps.ForcePosition, newLand == null ? contact : stoodOnGround, standingLongJump));
        }

        protected override void SendAutonomousPosition(in WorldPosition position, bool contact, in MovementStamps stamps)
        {
            Queue(new GameActionAutonomousPosition(position, stamps.Instance, stamps.ServerControlledMove, stamps.Teleport, stamps.ForcePosition, contact));
        }

        protected override void SendJump(float extent, Vector3 velocity, in WorldPosition position, in MovementStamps stamps)
        {
            Queue(new GameActionJump(extent, velocity, position, stamps.Instance, stamps.ServerControlledMove, stamps.Teleport, stamps.ForcePosition));
        }

        private void Queue<T>(in T action) where T : IGameAction<T>
        {
            try
            {
                session.QueueAction(action);
            }
            catch (InvalidOperationException)
            {
                // The connection has closed. The session ends the character's stay in the world.
            }
        }
    }
}
