using System;

using ACE.DatLoader;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.GameActions;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// An attack as the player asks for it: a key or button is held while the power bar fills, and let go to attack.
    /// The client's frame loop calls <see cref="UpdateAttackRequest"/>, and draws what <see cref="PowerBarMode"/> and <see cref="PowerBarLevel"/> say.
    /// Nothing here holds the gate while it asks the character's physics something, which takes the gate the other way around.
    /// </summary>
    public sealed partial class Combat
    {
        private PowerBarMode powerBarMode;
        private float powerBarLevel;
        private bool buildInProgress;
        private long buildStart;
        // The bar fills by itself between the blows of a repeating attack, and sends nothing when it is full.
        private bool buildIsAutomatic;
        private bool attackCommenced;
        private bool requestInProgress;
        private AttackHeight requestedHeight = AttackHeight.Medium;
        private float requestedPower;
        private float desiredPower = 0.5f;
        private float? powerWhenDone;
        private bool usesAdvancedMode;
        private CombatMode? pendingMode;

        internal Motion Motion { get; set; }

        /// <summary>
        /// Gives the object that an attack is aimed at, or 0.
        /// retail: ClientCombatSystem::GetAttackTarget
        /// </summary>
        public Func<uint> AttackTarget { get; set; }

        /// <summary>
        /// What the retail client tells its player when an attack or a change of mode isn't made. It can come on any thread.
        /// </summary>
        public event Action<string> Refused;

        public PowerBarMode PowerBarMode
        {
            get
            {
                lock (gate)
                    return powerBarMode;
            }
        }

        public float PowerBarLevel
        {
            get
            {
                lock (gate)
                    return powerBarLevel;
            }
        }

        public AttackHeight RequestedHeight
        {
            get
            {
                lock (gate)
                    return requestedHeight;
            }
        }

        /// <summary>
        /// The power that the player has set, from 0 to 1.
        /// </summary>
        public float DesiredPower
        {
            get
            {
                lock (gate)
                    return desiredPower;
            }
            set
            {
                lock (gate)
                    desiredPower = Math.Clamp(value, 0f, 1f);
            }
        }

        /// <summary>
        /// Whether attacks go by the advanced combat interface. The option counts from the next change of combat mode.
        /// </summary>
        public bool UsesAdvancedMode
        {
            get
            {
                lock (gate)
                    return usesAdvancedMode;
            }
        }

        /// <summary>
        /// Whether there is an attack that Escape, a failed movement or another selection ends.
        /// retail: ClientCombatSystem::RepeatAttackInProgress
        /// </summary>
        public bool IsRepeatAttackInProgress
        {
            get
            {
                var repeats = RepeatsAttacks;

                lock (gate)
                    return repeats && (attackCommenced || powerBarMode == PowerBarMode.Combat);
            }
        }

        /// <summary>
        /// An attack key or button goes down.
        /// retail: ClientCombatSystem::SetRequestedAttackHeight
        /// </summary>
        public void PressAttack(AttackHeight height)
        {
            lock (gate)
            {
                if (!IsAttackMode(mode))
                    return;

                var changes = requestedHeight != height;
                requestedHeight = height;

                if (!changes && requestInProgress)
                    return;
            }

            StartAttackRequest();
        }

        /// <summary>
        /// The attack key or button comes up.
        /// </summary>
        public void ReleaseAttack()
        {
            EndAttackRequest(null);
        }

        /// <summary>
        /// Fills the power bar, and sends an attack or a change of mode that waited for it or for the character.
        /// retail: ClientCombatSystem::UseTime
        /// </summary>
        public void UpdateAttackRequest()
        {
            var ready = IsReady(considerAttackingReady: true);
            var fullSeconds = Motion.JumpChargeSeconds;
            var repeats = RepeatsAttacks;
            var cancels = false;
            var executes = false;

            lock (gate)
            {
                if (buildInProgress && powerBarMode is PowerBarMode.Combat or PowerBarMode.AdvancedCombat)
                {
                    var level = GetBuildLevel(fullSeconds);

                    if (!ready)
                    {
                        if (repeats)
                        {
                            cancels = true;
                            repeating = false;
                        }

                        if (requestInProgress)
                        {
                            buildInProgress = false;
                            powerBarLevel = 0f;
                        }
                        else
                            HidePowerBar();
                    }
                    else if (requestInProgress || usesAdvancedMode || level < requestedPower)
                        powerBarLevel = level;
                    else
                    {
                        powerBarLevel = requestedPower;

                        if (buildIsAutomatic)
                            buildInProgress = false;
                        else
                            executes = true;
                    }
                }
            }

            if (cancels)
                session.SendAction(new GameActionCancelAttack());

            if (executes)
                ExecuteAttack(expectsResponse: true);

            if (ready)
            {
                lock (gate)
                {
                    if (requestInProgress && !awaitingDone)
                        AttemptStartBuildingAttack();
                }
            }

            CombatMode? waiting;

            lock (gate)
                waiting = pendingMode;

            if (waiting != null && IsReady(considerAttackingReady: false))
            {
                lock (gate)
                    pendingMode = null;

                if (SetMode(waiting.Value) is string refusal)
                    Refused?.Invoke(refusal);
            }
        }

        /// <summary>
        /// Toggles the mode as the player asks for it, which waits until the character has finished its motions.
        /// Returns null, or what the retail client tells its player when it won't.
        /// retail: ClientCombatSystem::ToggleCombatMode, SetCombatMode
        /// </summary>
        public string RequestToggleMode()
        {
            return ToggleMode(waitsUntilReady: true);
        }

        /// <summary>
        /// A jump takes the power bar over.
        /// retail: ClientCombatSystem::CommenceJump
        /// </summary>
        /// <returns>Whether the server is told to stop the attack, which it is whether or not there is one.</returns>
        internal bool CommenceJump()
        {
            var repeats = RepeatsAttacks;

            lock (gate)
            {
                if (repeats)
                    repeating = false;

                powerBarMode = PowerBarMode.Jump;
                StartPowerBarBuild();
            }

            return repeats;
        }

        /// <summary>
        /// retail: ClientCombatSystem::FinishJump
        /// </summary>
        internal void FinishJump()
        {
            lock (gate)
            {
                if (powerBarMode == PowerBarMode.Jump)
                    HidePowerBar();
            }
        }

        private static bool IsAttackMode(CombatMode combatMode)
        {
            return combatMode is CombatMode.Melee or CombatMode.Missile;
        }

        private bool IsReady(bool considerAttackingReady)
        {
            return (Mode != CombatMode.Melee || HasCombatTable()) && Motion.IsPlayerInReadyPosition(Mode, considerAttackingReady);
        }

        // retail: ClientCombatSystem::PlayerInReadyPosition, which in melee also asks for the character's combat table
        private bool HasCombatTable()
        {
            return character.GetDataId(PropertyDataId.CombatTable) is { } table && DatManager.PortalDat?.AllFiles.ContainsKey(table) != false;
        }

        private uint GetAttackableTarget()
        {
            var target = AttackTarget?.Invoke() ?? 0;
            return IsAttackable(target) ? target : 0;
        }

        /// <summary>
        /// retail: ClientCombatSystem::StartAttackRequest
        /// </summary>
        private void StartAttackRequest()
        {
            // The advanced interface lets the bar fill without a target, and looks for one when the key comes up.
            var hasTarget = GetAttackableTarget() != 0;
            bool starts;

            lock (gate)
            {
                starts = usesAdvancedMode || hasTarget;

                if (starts)
                {
                    requestInProgress = true;
                    requestedPower = 1f;
                }
            }

            if (!starts)
            {
                Refused?.Invoke(NoTarget);
                return;
            }

            Motion.CancelJump();
            Motion.MaybeStopCompletely();

            var ready = IsReady(considerAttackingReady: true);

            lock (gate)
            {
                buildIsAutomatic = false;

                if (ready)
                    AttemptStartBuildingAttack();
            }
        }

        /// <summary>
        /// retail: ClientCombatSystem::EndAttackRequest
        /// </summary>
        /// <param name="power">The power of an attack that has waited for the last one to be done, or null to go by the power bar.</param>
        private void EndAttackRequest(float? power)
        {
            var fullSeconds = Motion.JumpChargeSeconds;
            bool overcharged;

            lock (gate)
            {
                if (!requestInProgress)
                    return;

                requestInProgress = false;

                var level = GetBuildLevel(fullSeconds);
                requestedPower = power ?? (usesAdvancedMode ? level : Math.Max(desiredPower, level));

                if (awaitingDone)
                {
                    powerWhenDone = requestedPower;
                    return;
                }

                // Otherwise the bar goes on filling to the power that was asked for, and UpdateAttackRequest attacks.
                if (!usesAdvancedMode && desiredPower > level && !repeating)
                    return;

                overcharged = !usesAdvancedMode && requestedPower > desiredPower;
            }

            ExecuteAttack(expectsResponse: true);

            // The blows that follow an overcharged one are made with the power the player has set.
            if (overcharged)
            {
                lock (gate)
                    requestedPower = desiredPower;

                ExecuteAttack(expectsResponse: true);
            }
        }

        /// <summary>
        /// retail: ClientCombatSystem::ExecuteAttack
        /// </summary>
        /// <param name="expectsResponse">False for a change of power between the blows of a repeating attack, which the server doesn't answer.</param>
        private void ExecuteAttack(bool expectsResponse)
        {
            var target = GetAttackableTarget();
            var ready = IsReady(considerAttackingReady: true);
            var repeats = RepeatsAttacks;
            CombatMode sentMode;
            AttackHeight height;
            float power;
            bool sends;

            lock (gate)
            {
                buildInProgress = false;
                sentMode = mode;
                height = requestedHeight;
                power = requestedPower;
                sends = ready && target != 0 && IsAttackMode(mode);

                if (sends)
                {
                    repeating |= repeats;
                    awaitingDone = true;
                }

                if (!awaitingDone)
                    HidePowerBar();

                if (!expectsResponse)
                    awaitingDone = false;
            }

            // The player's character goes to its target, whatever a script's attack before this one did.
            if (sends)
                world?.HoldAgainst(0);

            if (target == 0)
                Refused?.Invoke(NoTarget);
            else if (sends && sentMode == CombatMode.Melee)
                session.SendAction(new GameActionTargetedMeleeAttack(target, height, power));
            else if (sends)
                session.SendAction(new GameActionTargetedMissileAttack(target, height, power));
        }

        /// <summary>
        /// The power bar's part in the server's word that a blow begins. The caller holds the gate.
        /// retail: ClientCombatSystem::HandleCommenceAttackEvent
        /// </summary>
        private void ShowCommencedAttack()
        {
            attackCommenced = true;

            if (requestInProgress)
                return;

            if (powerBarMode == PowerBarMode.None)
                powerBarMode = usesAdvancedMode ? PowerBarMode.AdvancedCombat : PowerBarMode.Combat;

            powerBarLevel = requestedPower;
            buildInProgress = false;
        }

        /// <summary>
        /// The power bar's part in the server's word that a blow is done, and the attack that waited for it.
        /// retail: ClientCombatSystem::HandleAttackDoneEvent
        /// </summary>
        /// <param name="isRequested">Whether the player asked for the attack, and not a script, which has a power of its own.</param>
        private void ContinueAttackRequest(bool isRequested)
        {
            bool changesPower;

            lock (gate)
            {
                changesPower = isRequested && repeating && !requestInProgress && !usesAdvancedMode && MathF.Abs(requestedPower - desiredPower) > 0.01f;

                if (changesPower)
                    requestedPower = desiredPower;
            }

            if (changesPower)
                ExecuteAttack(expectsResponse: false);

            float? waiting;

            lock (gate)
            {
                if (!repeating)
                {
                    if (powerBarMode != PowerBarMode.Jump)
                        HidePowerBar();
                }
                else if (!requestInProgress)
                {
                    StartPowerBarBuild();
                    buildIsAutomatic = true;
                }

                waiting = powerWhenDone;
                powerWhenDone = null;
            }

            if (waiting != null)
            {
                StartAttackRequest();
                EndAttackRequest(waiting);
            }
        }

        /// <summary>
        /// The caller holds the gate, and has seen that the character is in the ready position.
        /// retail: ClientCombatSystem::AttemptStartBuildingAttack
        /// </summary>
        private void AttemptStartBuildingAttack()
        {
            if (buildInProgress)
                return;

            powerBarMode = usesAdvancedMode ? PowerBarMode.AdvancedCombat : PowerBarMode.Combat;
            StartPowerBarBuild();
        }

        private void StartPowerBarBuild()
        {
            buildInProgress = true;
            buildStart = timeProvider.GetTimestamp();
            powerBarLevel = 0f;
        }

        private void HidePowerBar()
        {
            buildInProgress = false;
            powerBarMode = PowerBarMode.None;
            powerBarLevel = 0f;
        }

        private float GetBuildLevel(double fullSeconds)
        {
            return buildInProgress ? (float)Math.Clamp(timeProvider.GetElapsedTime(buildStart).TotalSeconds / fullSeconds, 0.0, 1.0) : 0f;
        }

        /// <summary>
        /// Forgets what the player has asked for. The caller holds the gate.
        /// </summary>
        private void ForgetAttackRequest()
        {
            requestInProgress = false;
            powerWhenDone = null;
            HidePowerBar();
        }
    }
}
