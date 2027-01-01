using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.Entity.AnimationHooks;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// One timed scalar ramp driven by an animation hook (Scale, Transparent, Luminous, Diffuse).
    /// </summary>
    public struct HookRamp
    {
        public float Start;
        public float End;
        public float Duration;
        public float Elapsed;
        public bool Active;

        public float Value => !Active || Duration < 0.0002f ? End : Start + (End - Start) * Math.Clamp(Elapsed / Duration, 0f, 1f);

        public void Begin(float start, float end, float duration)
        {
            Start = start;
            End = end;
            Duration = duration;
            Elapsed = 0f;
            Active = true;
        }

        public void Advance(float dt)
        {
            if (Active && Duration >= 0.0002f)
                Elapsed = MathF.Min(Elapsed + dt, Duration);
        }
    }

    /// <summary>
    /// Visual state mutated by animation hooks during playback (NoDraw, scale, translucency, luminosity, diffuse, UV velocity).
    /// </summary>
    public sealed class VisualHookState
    {
        // retail: CPhysicsPart's draw_state and curTranslucency. The last write to a part wins, whatever it came from.
        private struct PartVisibility
        {
            public bool NoDraw;
            public float Translucency;

            // retail: CPhysicsPart::SetTranslucency
            public void SetTranslucency(float value)
            {
                NoDraw = value == 1f;
                if (!NoDraw)
                    Translucency = value;
            }
        }

        // retail: CPhysicsPart's luminosity and diffusion, written the same way
        private sealed class PartScalar
        {
            private float? whole;
            private readonly Dictionary<int, float> parts = new Dictionary<int, float>();

            public float? Get(int part) => parts.TryGetValue(part, out var own) ? own : whole;

            public void Set(int? part, float value)
            {
                if (part is int index)
                    parts[index] = value;
                else
                {
                    whole = value;
                    parts.Clear();
                }
            }

            public void Clear()
            {
                whole = null;
                parts.Clear();
            }
        }

        private enum Ramped
        {
            Translucency,
            Luminosity,
            Diffusion
        }

        private readonly PartScalar luminosity = new PartScalar();
        private readonly PartScalar diffusion = new PartScalar();
        private PartVisibility visibility;
        private readonly Dictionary<int, PartVisibility> partVisibility = new Dictionary<int, PartVisibility>();
        private readonly List<(Ramped Kind, int? Part, HookRamp Ramp)> ramps = new List<(Ramped, int?, HookRamp)>();

        public bool? LightsEnabledOverride;
        public bool IsCloaked;
        public float BaseScale = 1f;
        public HookRamp Scale;
        /// <summary>The object's turning speed about the axes of the world, from a SetOmega hook.</summary>
        public Vector3 Omega;
        /// <summary>The least translucency a hook can set for the whole object, from its description.</summary>
        public float OriginalTranslucency;

        public const int AllParts = -1;
        /// <summary>
        /// Texture velocities by part, for the renderer to take over: retail keeps the scroll with the GfxObj, shared by everything that shows it.
        /// </summary>
        public Dictionary<int, Vector2> NewTexVelocities { get; } = new Dictionary<int, Vector2>();

        public float CurrentScale => Scale.Active ? Scale.Value : BaseScale;

        /// <summary>The luminosity a hook has left a part with, if any has.</summary>
        public float? GetPartLuminosity(int part) => luminosity.Get(part);

        public float? GetPartDiffusion(int part) => diffusion.Get(part);

        /// <summary>Whether the object as a whole isn't drawn. Single parts can differ: <see cref="IsPartHidden"/>.</summary>
        public bool NoDraw => visibility.NoDraw;

        public bool IsPartHidden(int part) => GetPartVisibility(part).NoDraw;

        public float GetPartTranslucency(int part) => GetPartVisibility(part).Translucency;

        private PartVisibility GetPartVisibility(int part) => partVisibility.TryGetValue(part, out var own) ? own : visibility;

        public void SetNoDraw(bool noDraw)
        {
            visibility.NoDraw = noDraw;
            foreach (var part in partVisibility.Keys)
                partVisibility[part] = partVisibility[part] with { NoDraw = noDraw };
        }

        public void SetTranslucency(float value)
        {
            if (IsCloaked)
                return;

            value = MathF.Max(value, OriginalTranslucency);
            visibility.SetTranslucency(value);
            foreach (var part in partVisibility.Keys)
                SetPartTranslucency(part, value);
        }

        private void SetPartTranslucency(int part, float value)
        {
            if (IsCloaked)
                return;

            var own = GetPartVisibility(part);
            own.SetTranslucency(value);
            partVisibility[part] = own;
        }

        private void BeginRamp(Ramped kind, int? part, float start, float end, float duration)
        {
            var ramp = new HookRamp();
            ramp.Begin(start, end, duration);
            if (duration < 0.0002f)
                Write(kind, part, ramp.Value);
            else
                ramps.Add((kind, part, ramp));
        }

        private void Write(Ramped kind, int? part, float value)
        {
            if (kind == Ramped.Luminosity)
                luminosity.Set(part, value);
            else if (kind == Ramped.Diffusion)
                diffusion.Set(part, value);
            else if (part is int index)
                SetPartTranslucency(index, value);
            else
                SetTranslucency(value);
        }

        public void Reset()
        {
            visibility = default;
            partVisibility.Clear();
            ramps.Clear();
            SetTranslucency(OriginalTranslucency);
            LightsEnabledOverride = null;
            Scale = default;
            luminosity.Clear();
            diffusion.Clear();
        }

        public bool IsFading => ramps.Exists(r => r.Kind == Ramped.Translucency);

        public void Advance(float dt)
        {
            Scale.Advance(dt);

            // retail: CPhysicsObj::process_hooks goes through them newest first
            for (var i = ramps.Count - 1; i >= 0; i--)
            {
                var (kind, part, ramp) = ramps[i];
                ramp.Advance(dt);
                Write(kind, part, ramp.Value);
                if (ramp.Elapsed >= ramp.Duration)
                    ramps.RemoveAt(i);
                else
                    ramps[i] = (kind, part, ramp);
            }
        }

        public void Apply(AnimationHook hook)
        {
            switch (hook)
            {
                case NoDrawHook nd:
                    SetNoDraw(nd.NoDraw != 0);
                    break;
                case SetLightHook sl:
                    LightsEnabledOverride = sl.LightsOn != 0;
                    break;
                case ScaleHook sc:
                    Scale.Begin(CurrentScale, sc.End, sc.Time);
                    break;
                case SetOmegaHook so:
                    Omega = so.Axis;
                    break;
                case TransparentHook tr:
                    BeginRamp(Ramped.Translucency, null, tr.Start, tr.End, tr.Time);
                    break;
                case TransparentPartHook trp:
                    BeginRamp(Ramped.Translucency, (int)trp.Part, trp.Start, trp.End, trp.Time);
                    break;
                case LuminousHook lum:
                    BeginRamp(Ramped.Luminosity, null, lum.Start, lum.End, lum.Time);
                    break;
                case LuminousPartHook lump:
                    BeginRamp(Ramped.Luminosity, (int)lump.Part, lump.Start, lump.End, lump.Time);
                    break;
                case DiffuseHook diff:
                    BeginRamp(Ramped.Diffusion, null, diff.Start, diff.End, diff.Time);
                    break;
                case DiffusePartHook diffp:
                    BeginRamp(Ramped.Diffusion, (int)diffp.Part, diffp.Start, diffp.End, diffp.Time);
                    break;
                case TextureVelocityHook tv:
                    NewTexVelocities.Clear();
                    NewTexVelocities[AllParts] = new Vector2(tv.USpeed, tv.VSpeed);
                    break;
                case TextureVelocityPartHook tvp:
                    NewTexVelocities[(int)tvp.PartIndex] = new Vector2(tvp.USpeed, tvp.VSpeed);
                    break;
            }
        }
    }

    /// <summary>
    /// One queued animation segment in an <see cref="AnimSequencer"/> (retail AnimSequenceNode).
    /// </summary>
    public sealed class AnimSequenceNode
    {
        public uint AnimId { get; }
        public IReadOnlyList<AnimationFrame> PartFrames { get; }
        public IReadOnlyList<Frame> PosFrames { get; }
        public int LowFrame { get; private set; }
        public int HighFrame { get; private set; }
        public float Framerate { get; private set; }
        public bool Cyclic { get; set; }

        public AnimSequenceNode(uint animId, IReadOnlyList<AnimationFrame> partFrames, IReadOnlyList<Frame> posFrames, int lowFrame, int highFrame, float framerate, bool cyclic = false)
        {
            AnimId = animId;
            PartFrames = partFrames ?? Array.Empty<AnimationFrame>();
            PosFrames = posFrames ?? Array.Empty<Frame>();
            Framerate = framerate;
            Cyclic = cyclic;

            var maxIdx = Math.Max(0, PartFrames.Count - 1);
            LowFrame = Math.Clamp(lowFrame, 0, maxIdx);
            HighFrame = highFrame < 0 || highFrame > maxIdx ? maxIdx : highFrame;
            if (HighFrame < LowFrame)
                HighFrame = LowFrame;
        }

        public double StartingFrame() => Framerate < 0f ? HighFrame + 1.0 - 0.0002 : LowFrame;

        public void MultiplyFramerate(float factor)
        {
            Framerate *= factor;
        }
    }

    /// <summary>
    /// Retail CSequence animation queue: steps discrete keyframes without interpolation, fires directional hooks on frame exits, and loops cyclic nodes.
    /// </summary>
    public sealed class AnimSequencer
    {
        private readonly List<AnimSequenceNode> nodes = new List<AnimSequenceNode>();
        private int currentIndex;
        private int firstCyclicIndex = -1;
        private double frameNumber;
        private bool finished;
        private IReadOnlyList<Frame> placementFrames;
        private Frame[] interpolatedFrames;

        public VisualHookState Hooks { get; } = new VisualHookState();
        public Action<AnimationHook> HookTriggered { get; set; }
        public int CurrentFrameIndex => currentIndex < nodes.Count ? Math.Clamp((int)Math.Floor(frameNumber), 0, Math.Max(0, nodes[currentIndex].PartFrames.Count - 1)) : 0;
        public double FrameNumber => frameNumber;
        public int QueueCount => nodes.Count;
        public bool IsPlaying => !finished && currentIndex < nodes.Count;

        public void SetPlacementFrames(IReadOnlyList<Frame> frames)
        {
            placementFrames = frames;
        }

        /// <summary>
        /// Applies an authoritative frame computed externally by the physics sequence, clearing any local queue without resetting visual hook ramps.
        /// </summary>
        public void ApplyExternalFrame(AnimationFrame frame, AnimationHookDir dir = AnimationHookDir.Forward, bool applyHooks = true)
        {
            ApplyExternalFrame(null, frame, 1f, dir, applyHooks);
        }

        /// <summary>
        /// Applies an authoritative physics sequence frame interpolated from <paramref name="previousFrame"/> to <paramref name="frame"/> at render-frame alpha,
        /// keeping skeletal animation in phase with interpolated world translation across 30 Hz physics ticks.
        /// </summary>
        public void ApplyExternalFrame(AnimationFrame previousFrame, AnimationFrame frame, float alpha, AnimationHookDir dir = AnimationHookDir.Forward, bool applyHooks = true)
        {
            if (nodes.Count > 0)
            {
                nodes.Clear();
                currentIndex = 0;
                firstCyclicIndex = -1;
                frameNumber = 0.0;
                finished = false;
            }

            if (previousFrame != null
                && frame != null
                && !ReferenceEquals(previousFrame, frame)
                && previousFrame.Frames != null
                && frame.Frames != null
                && previousFrame.Frames.Count == frame.Frames.Count
                && frame.Frames.Count > 0)
            {
                var t = Math.Clamp(alpha, 0f, 1f);
                if (t <= 0.001f)
                    placementFrames = previousFrame.Frames;
                else if (t >= 0.999f)
                    placementFrames = frame.Frames;
                else
                {
                    var count = frame.Frames.Count;
                    if (interpolatedFrames == null || interpolatedFrames.Length != count)
                    {
                        interpolatedFrames = new Frame[count];
                        for (var i = 0; i < count; i++)
                            interpolatedFrames[i] = new Frame();
                    }
                    for (var i = 0; i < count; i++)
                    {
                        var a = previousFrame.Frames[i];
                        var b = frame.Frames[i];
                        interpolatedFrames[i].Origin = Vector3.Lerp(a.Origin, b.Origin, t);
                        interpolatedFrames[i].Orientation = Quaternion.Slerp(a.Orientation, b.Orientation, t);
                    }
                    placementFrames = interpolatedFrames;
                }
            }
            else
                placementFrames = frame?.Frames;

            if (!applyHooks || frame?.Hooks == null)
                return;

            foreach (var hook in frame.Hooks)
                if (hook.Direction == AnimationHookDir.Both || hook.Direction == dir)
                {
                    Hooks.Apply(hook);
                    HookTriggered?.Invoke(hook);
                }
        }

        public void Clear()
        {
            nodes.Clear();
            currentIndex = 0;
            firstCyclicIndex = -1;
            frameNumber = 0.0;
            finished = false;
            Hooks.Reset();
        }

        /// <summary>
        /// Removes trailing cyclic nodes while letting any in-flight non-cyclic transition or action nodes finish (retail CSequence::remove_cyclic_anims).
        /// </summary>
        public void RemoveCyclic()
        {
            if (firstCyclicIndex < 0)
                return;

            nodes.RemoveRange(firstCyclicIndex, nodes.Count - firstCyclicIndex);
            if (currentIndex >= firstCyclicIndex)
            {
                currentIndex = nodes.Count;
                frameNumber = 0.0;
                finished = false;
            }
            firstCyclicIndex = -1;
        }

        /// <summary>
        /// Drops queued non-cyclic link animations and jumps straight to the cyclic node if present (retail CPhysicsObj::RemoveLinkAnimations).
        /// </summary>
        public void RemoveLinkAnimations()
        {
            if (nodes.Count == 0)
                return;

            if (firstCyclicIndex > 0)
            {
                nodes.RemoveRange(0, firstCyclicIndex);
                firstCyclicIndex = 0;
                currentIndex = 0;
                frameNumber = nodes[0].StartingFrame();
                finished = false;
            }
            else if (firstCyclicIndex < 0)
            {
                nodes.Clear();
                currentIndex = 0;
                frameNumber = 0.0;
                finished = false;
            }
        }

        public void Append(AnimSequenceNode node)
        {
            if (node == null || node.PartFrames.Count == 0)
                return;

            var wasEmpty = currentIndex >= nodes.Count || finished;
            if (finished && nodes.Count > 0)
            {
                nodes.Clear();
                currentIndex = 0;
                firstCyclicIndex = -1;
                finished = false;
            }

            var idx = nodes.Count;
            nodes.Add(node);
            if (node.Cyclic && firstCyclicIndex < 0)
                firstCyclicIndex = idx;

            if (wasEmpty)
            {
                currentIndex = idx;
                frameNumber = node.StartingFrame();
                finished = false;
            }
        }

        public bool AppendFromDat(AnimData animData, float speedScale = 1f, bool cyclic = false)
        {
            if (animData == null || animData.AnimId == 0 || !DatManager.PortalDat.AllFiles.ContainsKey(animData.AnimId))
                return false;

            var anim = DatManager.PortalDat.ReadFromDat<Animation>(animData.AnimId);
            if (anim.PartFrames.Count == 0)
                return false;

            Append(new AnimSequenceNode(animData.AnimId, anim.PartFrames, anim.PosFrames, animData.LowFrame, animData.HighFrame, animData.Framerate * speedScale, cyclic));
            return true;
        }

        /// <summary>
        /// Scales the framerate of currently queued cyclic nodes (retail same-sign speed retime without restarting).
        /// </summary>
        public void MultiplyCyclicFramerate(float factor)
        {
            if (firstCyclicIndex < 0)
                return;

            for (var i = firstCyclicIndex; i < nodes.Count; i++)
                nodes[i].MultiplyFramerate(factor);
        }

        /// <summary>
        /// Advances the sequence by <paramref name="dt"/> seconds, firing directional hooks on each exited frame and returning the accumulated root-motion delta (PosFrames).
        /// </summary>
        public Vector3 Update(double dt)
        {
            if (dt <= 0.0)
                return Vector3.Zero;

            Hooks.Advance((float)dt);
            if (finished || currentIndex >= nodes.Count)
                return Vector3.Zero;

            var rootDelta = Vector3.Zero;
            var remaining = dt;
            var safety = 0;

            while (remaining > 1e-7 && !finished && currentIndex < nodes.Count && safety++ < 64)
            {
                var node = nodes[currentIndex];
                if (MathF.Abs(node.Framerate) < 1e-6f)
                    break;

                var prevFrame = Math.Clamp((int)Math.Floor(frameNumber), node.LowFrame, node.HighFrame);
                var stepDir = node.Framerate > 0f ? 1 : -1;
                // Retail converts framerate * (float)dt to double before adding to frame_number.
                var delta = (double)(node.Framerate * (float)remaining);
                var nextNumber = frameNumber + delta;

                if (stepDir > 0)
                {
                    var limit = node.HighFrame + 1.0;
                    if (nextNumber < limit)
                    {
                        var newFrame = Math.Clamp((int)Math.Floor(nextNumber), node.LowFrame, node.HighFrame);
                        rootDelta += FireRange(node, prevFrame, newFrame, 1);
                        frameNumber = nextNumber;
                        remaining = 0.0;
                    }
                    else
                    {
                        rootDelta += FireRange(node, prevFrame, node.HighFrame, 1);
                        remaining = (nextNumber - limit) / node.Framerate;
                        AdvanceNode();
                    }
                }
                else
                {
                    double limit = node.LowFrame;
                    if (nextNumber >= limit)
                    {
                        var newFrame = Math.Clamp((int)Math.Floor(nextNumber), node.LowFrame, node.HighFrame);
                        rootDelta += FireRange(node, prevFrame, newFrame, -1);
                        frameNumber = nextNumber;
                        remaining = 0.0;
                    }
                    else
                    {
                        rootDelta += FireRange(node, prevFrame, node.LowFrame, -1);
                        remaining = (limit - nextNumber) / (-node.Framerate);
                        AdvanceNode();
                    }
                }
            }

            return rootDelta;
        }

        /// <summary>
        /// Current SetupModel-local part frames (snapped to floor(frameNumber) as retail does), or placement frames if idle.
        /// </summary>
        public IReadOnlyList<Frame> GetCurrentFrames()
        {
            if (currentIndex < nodes.Count)
            {
                var node = nodes[currentIndex];
                if (node.PartFrames.Count > 0)
                {
                    var idx = Math.Clamp((int)Math.Floor(frameNumber), 0, node.PartFrames.Count - 1);
                    return node.PartFrames[idx].Frames;
                }
            }

            return placementFrames;
        }

        private void AdvanceNode()
        {
            if (currentIndex + 1 < nodes.Count)
            {
                currentIndex++;
                frameNumber = nodes[currentIndex].StartingFrame();
                PruneCompletedLinks();
            }
            else if (firstCyclicIndex >= 0 && firstCyclicIndex < nodes.Count)
            {
                currentIndex = firstCyclicIndex;
                frameNumber = nodes[currentIndex].StartingFrame();
                PruneCompletedLinks();
            }
            else
            {
                // Hold the last frame of a non-cyclic sequence (open doors, pulled levers, fallen corpses) instead of snapping back to placementFrames.
                var last = nodes[currentIndex];
                frameNumber = last.Framerate >= 0f ? last.HighFrame : last.LowFrame;
                finished = true;
            }
        }

        private void PruneCompletedLinks()
        {
            if (currentIndex <= 0)
                return;

            var pruneCount = firstCyclicIndex >= 0 ? Math.Min(currentIndex, firstCyclicIndex) : currentIndex;
            if (pruneCount <= 0)
                return;

            nodes.RemoveRange(0, pruneCount);
            currentIndex -= pruneCount;
            if (firstCyclicIndex >= 0)
                firstCyclicIndex -= pruneCount;
        }

        private Vector3 FireRange(AnimSequenceNode node, int fromFrame, int toFrame, int stepDir)
        {
            var delta = Vector3.Zero;
            for (var f = fromFrame; f != toFrame; f += stepDir)
            {
                if (f < 0 || f >= node.PartFrames.Count)
                    continue;

                var animFrame = node.PartFrames[f];
                foreach (var hook in animFrame.Hooks)
                    if (hook.Direction == AnimationHookDir.Both || (int)hook.Direction == stepDir)
                    {
                        Hooks.Apply(hook);
                        HookTriggered?.Invoke(hook);
                    }

                if (f < node.PosFrames.Count)
                    delta += stepDir > 0 ? node.PosFrames[f].Origin : -node.PosFrames[f].Origin;
            }

            return delta;
        }
    }
}
