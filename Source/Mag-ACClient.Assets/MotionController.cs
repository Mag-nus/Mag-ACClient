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

        private readonly MotionTable table;
        private readonly AnimSequencer sequencer;
        private readonly Func<uint, Animation> loadAnimation;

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
            var targetForward = forward == MotionCommand.Invalid ? GetDefaultMotion(targetStance) : forward;
            var hasActions = actions != null && actions.Count > 0;

            var sameCycle = targetStance == CurrentStance && targetForward == CurrentForward && !hasActions;
            if (sameCycle && (forwardSpeed >= 0f) == (CurrentForwardSpeed >= 0f) && MathF.Abs(CurrentForwardSpeed) > 1e-4f)
            {
                if (MathF.Abs(forwardSpeed - CurrentForwardSpeed) > 1e-4f)
                    sequencer.MultiplyCyclicFramerate(forwardSpeed / CurrentForwardSpeed);
                CurrentForwardSpeed = forwardSpeed;
            }
            else
            {
                var prevStance = CurrentStance;
                var prevForward = CurrentForward;
                var prevSpeed = CurrentForwardSpeed;
                sequencer.RemoveCyclic();

                if (prevStance == targetStance && prevForward != targetForward)
                {
                    var linkSpeed = prevSpeed < 0f && forwardSpeed >= 0f ? prevSpeed : forwardSpeed;
                    if (!AppendLink(targetStance, prevForward, prevSpeed, targetForward, forwardSpeed, linkSpeed))
                    {
                        var def = GetDefaultMotion(targetStance);
                        if (prevForward != def && targetForward != def)
                        {
                            AppendLink(targetStance, prevForward, prevSpeed, def, 1f, prevSpeed < 0f ? prevSpeed : 1f);
                            AppendLink(targetStance, def, 1f, targetForward, forwardSpeed, forwardSpeed);
                        }
                    }
                }
                else if (prevStance != targetStance)
                {
                    var prevDef = GetDefaultMotion(prevStance);
                    if (prevForward != prevDef)
                        AppendLink(prevStance, prevForward, prevSpeed, prevDef, 1f, prevSpeed < 0f ? prevSpeed : 1f);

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

                    var targetDef = GetDefaultMotion(targetStance);
                    if (targetForward != targetDef)
                        AppendLink(targetStance, targetDef, 1f, targetForward, forwardSpeed, forwardSpeed);
                }

                // Splice queued one-shot actions (FIFO, capped at 6 per retail); actions do not alter the cyclic substate.
                if (hasActions)
                {
                    var def = GetDefaultMotion(targetStance);
                    var count = Math.Min(actions.Count, MaxQueuedActions);
                    for (var i = 0; i < count; i++)
                    {
                        var (cmd, speed) = actions[i];
                        if (!AppendLink(targetStance, targetForward, 1f, cmd, speed, speed) && targetForward != def)
                        {
                            AppendLink(targetStance, targetForward, 1f, def, 1f, 1f);
                            AppendLink(targetStance, def, 1f, cmd, speed, speed);
                        }
                    }
                }

                ApplyCycle(targetStance, targetForward, forwardSpeed);
                CurrentStance = targetStance;
                CurrentForward = targetForward;
                CurrentForwardSpeed = forwardSpeed;
            }

            CurrentSidestep = sidestep;
            CurrentSidestepSpeed = sidestepSpeed;
            CurrentTurn = turn;
            CurrentTurnSpeed = turnSpeed;
            RecomputeVelocityAndOmega();
        }

        private void ApplyCycle(MotionStance stance, MotionCommand command, float speed)
        {
            var data = FindCycle(stance, command);
            if (data == null)
                return;

            foreach (var animData in data.Anims)
                AppendAnimData(animData, speed, cyclic: true);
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
