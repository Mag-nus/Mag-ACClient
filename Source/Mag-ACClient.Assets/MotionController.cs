using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// Drives an <see cref="AnimSequencer"/> from a retail <see cref="MotionTable"/> (0x09): resolves stances, cycles, links, modifiers, and queued actions.
    /// </summary>
    public sealed class MotionController
    {
        public const int MaxQueuedActions = 6;
        private const uint CommandMaskAction = 0x10000000u;

        private readonly MotionTable table;
        private readonly AnimSequencer sequencer;
        private readonly Func<uint, Animation> loadAnimation;
        private MotionCommand activeCycleCommand = MotionCommand.Ready;
        private float activeCycleSpeed = 1f;

        public MotionStance CurrentStance { get; private set; } = MotionStance.NonCombat;
        public MotionCommand CurrentForward { get; private set; } = MotionCommand.Ready;
        public float CurrentForwardSpeed { get; private set; } = 1f;
        public MotionCommand CurrentSidestep { get; private set; }
        public float CurrentSidestepSpeed { get; private set; } = 1f;
        public MotionCommand CurrentTurn { get; private set; }
        public float CurrentTurnSpeed { get; private set; } = 1f;
        public Vector3 Velocity { get; private set; }
        public Vector3 Omega { get; private set; }

        public MotionController(MotionTable table, AnimSequencer sequencer, Func<uint, Animation> loadAnimation = null)
        {
            this.table = table;
            this.sequencer = sequencer;
            this.loadAnimation = loadAnimation ?? LoadDatAnimation;
            if (table != null && table.DefaultStyle != 0)
            {
                CurrentStance = (MotionStance)table.DefaultStyle;
                CurrentForward = GetDefaultMotion(CurrentStance);
                activeCycleCommand = CurrentForward;
                activeCycleSpeed = 1f;
                ApplyCycle(CurrentStance, CurrentForward, 1f);
            }
        }

        public static uint MotionKey(MotionStance style, MotionCommand command) =>
            ((uint)style << 16) | ((uint)command & 0x00FFFFFFu);

        public MotionCommand GetDefaultMotion(MotionStance style)
        {
            if (table == null)
                return MotionCommand.Ready;

            if (table.StyleDefaults.TryGetValue((uint)style, out var cmd))
                return (MotionCommand)cmd;

            if (table.StyleDefaults.TryGetValue(table.DefaultStyle, out cmd))
                return (MotionCommand)cmd;

            return MotionCommand.Ready;
        }

        /// <summary>
        /// Applies an interpreted movement state (stance, forward, sidestep, turn, and optional queued actions) matching retail CMotionInterp::apply_interpreted_movement.
        /// </summary>
        public void ApplyInterpretedState(
            MotionStance stance,
            MotionCommand forward,
            float forwardSpeed = 1f,
            MotionCommand sidestep = MotionCommand.Invalid,
            float sidestepSpeed = 1f,
            MotionCommand turn = MotionCommand.Invalid,
            float turnSpeed = 1f,
            IReadOnlyList<(MotionCommand Command, float Speed)> actions = null)
        {
            if (table == null)
                return;

            var targetStance = stance == MotionStance.Invalid ? (MotionStance)table.DefaultStyle : stance;
            var defaultMotion = GetDefaultMotion(targetStance);

            List<(MotionCommand Command, float Speed)> effectiveActions = null;
            MotionCommand targetForward;
            var effectiveForwardSpeed = forwardSpeed;

            // Server attack/emote motions can arrive in ForwardCommand with the Action bit set (0x10000000); play as a one-shot action and return to the cyclic substate.
            if (forward != MotionCommand.Invalid && IsActionCommand(forward))
            {
                effectiveActions = new List<(MotionCommand, float)>(1 + (actions?.Count ?? 0)) { (forward, forwardSpeed) };
                if (actions != null)
                    for (var i = 0; i < actions.Count; i++)
                        effectiveActions.Add(actions[i]);
                targetForward = targetStance == CurrentStance && CurrentForward != MotionCommand.Invalid && !IsActionCommand(CurrentForward)
                    ? CurrentForward
                    : defaultMotion;
                effectiveForwardSpeed = targetStance == CurrentStance && targetForward == CurrentForward ? CurrentForwardSpeed : 1f;
            }
            else
            {
                targetForward = forward == MotionCommand.Invalid ? defaultMotion : forward;
                CanonicalizeCommand(ref targetForward, ref effectiveForwardSpeed);
                if (actions != null && actions.Count > 0)
                {
                    effectiveActions = new List<(MotionCommand, float)>(actions.Count);
                    for (var i = 0; i < actions.Count; i++)
                        effectiveActions.Add(actions[i]);
                }
            }

            var canonSidestep = sidestep;
            var canonSidestepSpeed = sidestepSpeed;
            CanonicalizeCommand(ref canonSidestep, ref canonSidestepSpeed);

            var canonTurn = turn;
            var canonTurnSpeed = turnSpeed;
            CanonicalizeCommand(ref canonTurn, ref canonTurnSpeed);

            // Retail CMotionTable::GetObjectSequence plays sidestep/turn cycles when standing in the style's default substate.
            var targetCycle = targetForward;
            var targetCycleSpeed = effectiveForwardSpeed;
            if (targetForward == defaultMotion)
            {
                if (canonSidestep != MotionCommand.Invalid && FindCycle(targetStance, canonSidestep) != null)
                {
                    targetCycle = canonSidestep;
                    targetCycleSpeed = canonSidestepSpeed;
                }
                else if (canonTurn != MotionCommand.Invalid && FindCycle(targetStance, canonTurn) != null)
                {
                    targetCycle = canonTurn;
                    targetCycleSpeed = canonTurnSpeed;
                }
            }

            var hasActions = effectiveActions != null && effectiveActions.Count > 0;
            var sameCycle = targetStance == CurrentStance && targetCycle == activeCycleCommand && !hasActions;
            if (sameCycle && sequencer.QueueCount > 0 && (targetCycleSpeed >= 0f) == (activeCycleSpeed >= 0f) && MathF.Abs(activeCycleSpeed) > 1e-4f)
            {
                if (MathF.Abs(targetCycleSpeed - activeCycleSpeed) > 1e-4f)
                    sequencer.MultiplyCyclicFramerate(targetCycleSpeed / activeCycleSpeed);
                activeCycleSpeed = targetCycleSpeed;
                CurrentForward = targetForward;
                CurrentForwardSpeed = effectiveForwardSpeed;
            }
            else
            {
                var prevStance = CurrentStance;
                var prevCycle = activeCycleCommand;
                var prevCycleSpeed = activeCycleSpeed;
                sequencer.RemoveCyclic();

                if (prevStance == targetStance && (prevCycle != targetCycle || (prevCycleSpeed >= 0f) != (targetCycleSpeed >= 0f)))
                {
                    var linkSpeed = prevCycleSpeed < 0f && targetCycleSpeed >= 0f ? -targetCycleSpeed : targetCycleSpeed;
                    if (!AppendLink(targetStance, prevCycle, prevCycleSpeed, targetCycle, targetCycleSpeed, linkSpeed))
                    {
                        if (prevCycle != defaultMotion && targetCycle != defaultMotion)
                        {
                            AppendLink(targetStance, prevCycle, prevCycleSpeed, defaultMotion, 1f, prevCycleSpeed);
                            AppendLink(targetStance, defaultMotion, 1f, targetCycle, targetCycleSpeed, targetCycleSpeed);
                        }
                    }
                }
                else if (prevStance != targetStance)
                {
                    var prevDef = GetDefaultMotion(prevStance);
                    if (prevCycle != prevDef)
                        AppendLink(prevStance, prevCycle, prevCycleSpeed, prevDef, 1f, prevCycleSpeed < 0f ? prevCycleSpeed : 1f);

                    // Retail style transition: prevDef -> targetStance, or two-hop through table.DefaultStyle if direct link is absent.
                    if (!AppendLink(prevStance, prevDef, 1f, (MotionCommand)targetStance, 1f, 1f))
                    {
                        var tableDefStyle = (MotionStance)table.DefaultStyle;
                        if (prevStance != tableDefStyle && targetStance != tableDefStyle)
                        {
                            AppendLink(prevStance, prevDef, 1f, (MotionCommand)tableDefStyle, 1f, 1f);
                            var tableDefMotion = GetDefaultMotion(tableDefStyle);
                            AppendLink(tableDefStyle, tableDefMotion, 1f, (MotionCommand)targetStance, 1f, 1f);
                        }
                    }

                    if (targetCycle != defaultMotion)
                        AppendLink(targetStance, defaultMotion, 1f, targetCycle, targetCycleSpeed, targetCycleSpeed);
                }

                // Splice queued one-shot actions (FIFO, capped at 6 per retail); actions do not alter the cyclic substate.
                if (hasActions)
                {
                    var count = Math.Min(effectiveActions.Count, MaxQueuedActions);
                    for (var i = 0; i < count; i++)
                    {
                        var (cmd, speed) = effectiveActions[i];
                        if (!AppendLink(targetStance, targetCycle, 1f, cmd, speed, speed) && targetCycle != defaultMotion)
                        {
                            AppendLink(targetStance, targetCycle, 1f, defaultMotion, 1f, 1f);
                            AppendLink(targetStance, defaultMotion, 1f, cmd, speed, speed);
                            AppendLink(targetStance, defaultMotion, 1f, targetCycle, targetCycleSpeed, targetCycleSpeed);
                        }
                    }
                }

                ApplyCycle(targetStance, targetCycle, targetCycleSpeed);
                CurrentStance = targetStance;
                CurrentForward = targetForward;
                CurrentForwardSpeed = effectiveForwardSpeed;
                activeCycleCommand = targetCycle;
                activeCycleSpeed = targetCycleSpeed;
            }

            CurrentSidestep = canonSidestep;
            CurrentSidestepSpeed = canonSidestepSpeed;
            CurrentTurn = canonTurn;
            CurrentTurnSpeed = canonTurnSpeed;
            RecomputeVelocityAndOmega();
        }

        private static bool IsActionCommand(MotionCommand command) =>
            ((uint)command & CommandMaskAction) != 0;

        private static void CanonicalizeCommand(ref MotionCommand command, ref float speed)
        {
            switch (command)
            {
                case MotionCommand.WalkBackwards:
                    command = MotionCommand.WalkForward;
                    speed = -speed;
                    break;
                case MotionCommand.SideStepLeft:
                    command = MotionCommand.SideStepRight;
                    speed = -speed;
                    break;
                case MotionCommand.TurnLeft:
                    command = MotionCommand.TurnRight;
                    speed = -speed;
                    break;
            }
        }

        private void ApplyCycle(MotionStance stance, MotionCommand command, float speed)
        {
            var data = FindCycle(stance, command);
            if (data == null || data.Anims.Count == 0)
                return;

            // Retail CMotionTable::GetObjectSequence plays Anims[0..N-2] once as lead-ins and loops only Anims[N-1].
            for (var i = 0; i < data.Anims.Count; i++)
                AppendAnimData(data.Anims[i], speed, cyclic: i == data.Anims.Count - 1);
        }

        private bool AppendLink(MotionStance stance, MotionCommand from, float fromSpeed, MotionCommand to, float toSpeed, float playSpeed)
        {
            var data = FindLink(stance, from, fromSpeed, to, toSpeed);
            if (data == null || data.Anims.Count == 0)
                return false;

            foreach (var animData in data.Anims)
                AppendAnimData(animData, playSpeed, cyclic: false);
            return true;
        }

        private MotionData FindCycle(MotionStance stance, MotionCommand command)
        {
            if (table.Cycles.TryGetValue(MotionKey(stance, command), out var data))
                return data;

            var defStance = (MotionStance)table.DefaultStyle;
            if (defStance != stance && table.Cycles.TryGetValue(MotionKey(defStance, command), out data))
                return data;

            return null;
        }

        private MotionData FindModifier(MotionStance stance, MotionCommand command)
        {
            if (command == MotionCommand.Invalid)
                return null;

            if (table.Modifiers.TryGetValue(MotionKey(stance, command), out var data))
                return data;

            if (table.Modifiers.TryGetValue((uint)command & 0x00FFFFFFu, out data))
                return data;

            return null;
        }

        private MotionData FindLink(MotionStance stance, MotionCommand from, float fromSpeed, MotionCommand to, float toSpeed)
        {
            if (toSpeed < 0f || fromSpeed < 0f)
            {
                if (table.Links.TryGetValue(MotionKey(stance, to), out var revMap) && revMap.TryGetValue((uint)from, out var revData))
                    return revData;

                var def = GetDefaultMotion(stance);
                if (table.Links.TryGetValue(MotionKey(stance, from), out revMap) && revMap.TryGetValue((uint)def, out revData))
                    return revData;

                return null;
            }

            if (table.Links.TryGetValue(MotionKey(stance, from), out var map) && map.TryGetValue((uint)to, out var data))
                return data;

            if (table.Links.TryGetValue((uint)stance << 16, out map) && map.TryGetValue((uint)to, out data))
                return data;

            return null;
        }

        private void RecomputeVelocityAndOmega()
        {
            var vel = Vector3.Zero;
            var omega = Vector3.Zero;

            var cycle = FindCycle(CurrentStance, CurrentForward);
            if (cycle != null)
            {
                if ((cycle.Flags & MotionDataFlags.HasVelocity) != 0)
                    vel += cycle.Velocity * CurrentForwardSpeed;
                if ((cycle.Flags & MotionDataFlags.HasOmega) != 0)
                    omega += cycle.Omega * CurrentForwardSpeed;
            }

            var sidestep = FindModifier(CurrentStance, CurrentSidestep);
            if (sidestep != null)
            {
                if ((sidestep.Flags & MotionDataFlags.HasVelocity) != 0)
                    vel += sidestep.Velocity * CurrentSidestepSpeed;
                if ((sidestep.Flags & MotionDataFlags.HasOmega) != 0)
                    omega += sidestep.Omega * CurrentSidestepSpeed;
            }

            var turn = FindModifier(CurrentStance, CurrentTurn);
            if (turn != null)
            {
                if ((turn.Flags & MotionDataFlags.HasVelocity) != 0)
                    vel += turn.Velocity * CurrentTurnSpeed;
                if ((turn.Flags & MotionDataFlags.HasOmega) != 0)
                    omega += turn.Omega * CurrentTurnSpeed;
            }

            Velocity = vel;
            Omega = omega;
        }

        private void AppendAnimData(AnimData animData, float speedScale, bool cyclic)
        {
            if (animData == null || animData.AnimId == 0)
                return;

            var anim = loadAnimation(animData.AnimId);
            if (anim == null || anim.PartFrames.Count == 0)
                return;

            sequencer.Append(new AnimSequenceNode(animData.AnimId, anim.PartFrames, anim.PosFrames, animData.LowFrame, animData.HighFrame, animData.Framerate * speedScale, cyclic));
        }

        private static Animation LoadDatAnimation(uint animId) =>
            DatManager.PortalDat.AllFiles.ContainsKey(animId) ? DatManager.PortalDat.ReadFromDat<Animation>(animId) : null;
    }
}
