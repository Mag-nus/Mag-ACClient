using System;
using System.Collections.Generic;

namespace Mag_ACClient.Assets
{
    public enum TeleportAnimState
    {
        Off = 0,
        WorldFadeOut = 1,
        TunnelFadeIn = 2,
        Tunnel = 3,
        TunnelContinue = 4,
        TunnelFadeOut = 5,
        WorldFadeIn = 6
    }

    public enum TeleportEffect
    {
        PlayEnterPortalSound,
        PlayExitPortalSound,
        StartPortalAnimation,
        ClearPortalAnimation,
        SendLoginComplete,
        ConsumeTeleportOccurred,
        SetLogOffStarted,
        ShowPortalMessage
    }

    public readonly struct TeleportInputs
    {
        public bool WorldTeleportInProgress { get; init; }
        public bool LogOffDue { get; init; }
        public bool TeleportOccurred { get; init; }
        public float GameViewDistance { get; init; }
        public uint PortalAnimFrame { get; init; }
    }

    /// <summary>
    /// Retail WorldView teleport / portal-space transition state machine: holds the spinning portal tunnel while loading,
    /// waits out the minimum/exit-frame window, collapses the projection to 0.001 (~179.9 deg FOV), and opens back out onto the loaded world.
    /// </summary>
    public sealed class TeleportAnim
    {
        public const double FadeSeconds = 1.0;
        public const double TunnelMinSeconds = 2.0;
        public const double TunnelCapSeconds = 5.0;
        public const float PortalFramerate = 40f;
        public const uint PortalExitFrame = 120;
        public const float PortalExitWindowMin = 1.1f;
        public const float PortalExitWindowMax = 1.3f;
        public const double RotationMinSeconds = 0.6;
        public const double RotationMaxSeconds = 1.8;
        public const double RotationMinDegrees = 0.0;
        public const double RotationMaxDegrees = 360.0;
        public const float CollapsedViewDistance = 0.001f;
        public const float DefaultZNear = 0.1f;

        private const double OneOverRandMax = 3.051850947599719e-5;
        private static readonly short[] LevelTable = BuildLevelArray();

        private uint rngState;
        private double gameVdist;
        private float curVdist;
        private double transitionStart;
        private double rotationStart;
        private double rotationDuration;
        private double rotationStartAngle;
        private double rotationEndAngle;
        private readonly List<TeleportEffect> effects = new List<TeleportEffect>();

        public TeleportAnimState State { get; private set; } = TeleportAnimState.Off;
        public bool TeleportInProgress { get; private set; }
        public bool WorldHidden { get; private set; }
        public bool PortalSpaceVisible { get; private set; }
        public bool VividTargetIndicator { get; private set; } = true;
        public float? ViewDistanceOverride { get; private set; }
        public double RotationAngleDegrees { get; private set; }
        public float CurrentViewDistance => curVdist;

        public static bool IsTunnelState(TeleportAnimState state) =>
            state == TeleportAnimState.TunnelFadeIn
            || state == TeleportAnimState.Tunnel
            || state == TeleportAnimState.TunnelContinue
            || state == TeleportAnimState.TunnelFadeOut;

        public static bool IsWorldFadeState(TeleportAnimState state) =>
            state == TeleportAnimState.WorldFadeOut || state == TeleportAnimState.WorldFadeIn;

        public TeleportAnim(uint seed = 1)
        {
            rngState = seed;
        }

        public void Reset()
        {
            State = TeleportAnimState.Off;
            TeleportInProgress = false;
            WorldHidden = false;
            PortalSpaceVisible = false;
            VividTargetIndicator = true;
            ViewDistanceOverride = null;
            RotationAngleDegrees = 0.0;
            gameVdist = 0.0;
            curVdist = 0f;
            transitionStart = 0.0;
            rotationStart = 0.0;
            rotationDuration = 0.0;
            rotationStartAngle = 0.0;
            rotationEndAngle = 0.0;
            effects.Clear();
        }

        public IReadOnlyList<TeleportEffect> TakeEffects()
        {
            if (effects.Count == 0)
                return Array.Empty<TeleportEffect>();

            var copy = effects.ToArray();
            effects.Clear();
            return copy;
        }

        /// <summary>
        /// Retail 100-entry UI easing table (truncated pi = 3.141592, scale = 1024, cumulative sum scaled to 1024).
        /// </summary>
        public static short[] BuildLevelArray()
        {
            const double PiLiteral = 3.141592;
            const double OneOver99 = 0.010101010101010102;
            const double Scale = 1024.0;

            var raw = new int[100];
            var total = 0;
            for (var i = 0; i < 100; i++)
            {
                var v = (int)Math.Truncate(Math.Sin(i * PiLiteral * OneOver99) * Scale);
                raw[i] = v;
                total += v;
            }

            var table = new short[100];
            var running = 0;
            for (var i = 0; i < 100; i++)
            {
                running += raw[i];
                table[i] = (short)(unchecked(running * 1024) / total);
            }
            return table;
        }

        public static short AnimLevel(float f)
        {
            var clamped = Math.Clamp(f, 0f, 1f);
            var index = -(int)Math.Truncate((double)clamped * -99.0);
            return LevelTable[Math.Clamp(index, 0, 99)];
        }

        /// <summary>
        /// Retail set_vdst(d): maps view distance d to vertical FOV and near clip plane (collapsing d -> 0.001 warps FOV to ~179.9 deg).
        /// </summary>
        public static (float VerticalFovRadians, float ZNear) SetViewDistanceProjection(float d)
        {
            var safeD = MathF.Max(d, 1e-4f);
            var vfov = 2f * MathF.Atan(1f / safeD);
            var znear = safeD >= 0.4f ? DefaultZNear : safeD * 0.25f;
            return (vfov, znear);
        }

        public static float ViewDistanceFromFov(float verticalFovRadians) =>
            1f / MathF.Tan(verticalFovRadians * 0.5f);

        public static bool InExitWindow(uint frame)
        {
            var remaining = unchecked(PortalExitFrame - frame);
            var seconds = remaining / PortalFramerate;
            return seconds > PortalExitWindowMin && seconds < PortalExitWindowMax;
        }

        public void Begin(TeleportAnimState state, double now, float gameViewDistance)
        {
            if (State == TeleportAnimState.Off)
                gameVdist = gameViewDistance;
            curVdist = (float)gameVdist;
            rotationStart = 0.0;
            rotationDuration = 0.0;
            rotationStartAngle = 0.0;
            rotationEndAngle = 0.0;
            State = state;
            transitionStart = now;
            effects.Add(TeleportEffect.PlayEnterPortalSound);
        }

        public void End(double now)
        {
            if (State == TeleportAnimState.Off)
                return;

            State = TeleportAnimState.TunnelContinue;
            transitionStart = now;
            ViewDistanceOverride = null;
        }

        public void Update(double now, in TeleportInputs inputs)
        {
            if (inputs.LogOffDue)
            {
                Begin(TeleportAnimState.WorldFadeOut, now, inputs.GameViewDistance);
                TeleportInProgress = true;
                effects.Add(TeleportEffect.SetLogOffStarted);
            }

            if (inputs.WorldTeleportInProgress != TeleportInProgress)
            {
                if (inputs.WorldTeleportInProgress)
                {
                    TeleportInProgress = true;
                    Begin(TeleportAnimState.Tunnel, now, inputs.GameViewDistance);
                }
                else if (State == TeleportAnimState.Tunnel)
                    End(now);
            }

            if (State == TeleportAnimState.Off)
            {
                if (inputs.TeleportOccurred)
                    effects.Add(TeleportEffect.SendLoginComplete);
                return;
            }

            if (IsWorldFadeState(State))
                VividTargetIndicator = true;

            if (IsTunnelState(State))
            {
                EnterPortalSpace();
                SpinCamera(now);
            }

            if (State == TeleportAnimState.WorldFadeOut || State == TeleportAnimState.TunnelFadeOut)
            {
                var a = Ease((now - transitionStart) / FadeSeconds);
                SetViewDistance((CollapsedViewDistance - gameVdist) * a + gameVdist);
            }
            else if (State == TeleportAnimState.TunnelFadeIn || State == TeleportAnimState.WorldFadeIn)
            {
                var a = Ease((now - transitionStart) / FadeSeconds);
                SetViewDistance((gameVdist - CollapsedViewDistance) * a + CollapsedViewDistance);
            }

            Advance(now, in inputs);
        }

        private static double Ease(double t) => AnimLevel((float)t) / 1024.0;

        private void EnterPortalSpace()
        {
            if (PortalSpaceVisible)
                return;

            VividTargetIndicator = false;
            effects.Add(TeleportEffect.StartPortalAnimation);
            PortalSpaceVisible = true;
            WorldHidden = true;
        }

        private void SpinCamera(double now)
        {
            if (rotationStart + rotationDuration > now)
            {
                var a = Ease((now - rotationStart) / rotationDuration);
                RotationAngleDegrees = (rotationEndAngle - rotationStartAngle) * a + rotationStartAngle;
            }
            else
            {
                RotationAngleDegrees = rotationEndAngle;
                rotationStart = now;
                rotationDuration = NextRandDouble(RotationMinSeconds, RotationMaxSeconds);
                rotationStartAngle = RotationAngleDegrees;
                rotationEndAngle = NextRandDouble(RotationMinDegrees, RotationMaxDegrees);
                effects.Add(TeleportEffect.ShowPortalMessage);
            }
        }

        private void SetViewDistance(double d)
        {
            curVdist = (float)d;
            ViewDistanceOverride = curVdist;
        }

        private void Advance(double now, in TeleportInputs inputs)
        {
            var elapsed = now - transitionStart;

            if (State == TeleportAnimState.TunnelContinue && elapsed >= TunnelMinSeconds)
            {
                if (elapsed >= TunnelCapSeconds || InExitWindow(inputs.PortalAnimFrame))
                {
                    State = TeleportAnimState.TunnelFadeOut;
                    transitionStart = now;
                }
                return;
            }

            if (State == TeleportAnimState.WorldFadeOut && elapsed >= FadeSeconds)
            {
                State = TeleportAnimState.TunnelFadeIn;
                transitionStart = now;
                return;
            }

            if (State == TeleportAnimState.TunnelFadeIn && elapsed >= FadeSeconds)
            {
                State = TeleportAnimState.Tunnel;
                transitionStart = now;
                return;
            }

            if (State == TeleportAnimState.TunnelFadeOut && elapsed >= FadeSeconds)
            {
                ViewDistanceOverride = curVdist;
                PortalSpaceVisible = false;
                WorldHidden = false;
                effects.Add(TeleportEffect.ClearPortalAnimation);
                effects.Add(TeleportEffect.PlayExitPortalSound);
                State = TeleportAnimState.WorldFadeIn;
                transitionStart = now;
                return;
            }

            if (State == TeleportAnimState.WorldFadeIn && elapsed >= FadeSeconds)
            {
                transitionStart = now - FadeSeconds;
                effects.Add(TeleportEffect.SendLoginComplete);
                TeleportInProgress = false;
                State = TeleportAnimState.Off;
                ViewDistanceOverride = null;
                effects.Add(TeleportEffect.ConsumeTeleportOccurred);
            }
        }

        private double NextRandDouble(double a, double b)
        {
            // MSVC CRT LCG matching retail rand().
            rngState = unchecked(rngState * 214013u + 2531011u);
            var r = (rngState >> 16) & 0x7FFFu;
            return (b - a) * r * OneOverRandMax + a;
        }
    }
}
