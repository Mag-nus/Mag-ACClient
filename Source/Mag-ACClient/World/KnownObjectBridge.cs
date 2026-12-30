using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Assets;
using Mag_ACClient.Core;

namespace Mag_ACClient
{
    /// <summary>
    /// Synchronizes <see cref="KnownObject"/> snapshots from <see cref="ObjectTable"/> into renderable <see cref="AnimatedObject"/> instances with smooth position interpolation.
    /// </summary>
    public sealed class KnownObjectBridge
    {
        private sealed class Tracked
        {
            public KnownObject LastKnownObject;
            public AnimatedObject Visual;
            public EntityInterpolator Interpolator;
            public ObjectAppearance LastAppearance;
            public MovementData? LastMotion;
            public ushort? LastActionStamp;
            public uint ParentId;
            public ParentLocation ParentLocation;
            /// <summary>The object this one is attached to now. It outlives the holder's own entry.</summary>
            public Tracked Holder;
            public Placement? LastPlacement;
            public bool DrivenByPhysics;
            public bool LostCellHidden;
            public MotionStance LastSnapStance;
            public MotionCommand LastSnapFwd;
            public float LastSnapFwdSpeed;
            public MotionCommand LastSnapSide;
            public float LastSnapSideSpeed;
            public MotionCommand LastSnapTurn;
            public float LastSnapTurnSpeed;
            public bool HasSnapMotion;
            // retail: the part of a new CPhysicsObj's state that SyncState looks at
            public PhysicsState LastPhysicsState = PhysicsState.LightingOn;
            public ACE.DatLoader.Entity.AnimationFrame LastStaticFrame;
        }

        /// <summary>Called with a visual as it is made, before anything of it runs, for what has to hear its first hooks.</summary>
        public Action<AnimatedObject> VisualMade { get; set; }

        private readonly Dictionary<uint, Tracked> tracked = new Dictionary<uint, Tracked>();
        private readonly HashSet<uint> seenScratch = new HashSet<uint>();
        private readonly List<uint> removedScratch = new List<uint>();

        public IEnumerable<AnimatedObject> RootObjects
        {
            get
            {
                foreach (var entry in tracked.Values)
                    if (entry.ParentId == 0 && !entry.LostCellHidden)
                        yield return entry.Visual;
            }
        }

        public IReadOnlyList<AnimatedObject> CopyRootObjects(List<AnimatedObject> target)
        {
            target.Clear();
            foreach (var entry in tracked.Values)
                if (entry.ParentId == 0 && !entry.LostCellHidden)
                    target.Add(entry.Visual);
            return target;
        }

        public IEnumerable<(uint ObjectId, AnimatedObject Visual)> TrackedRootObjects
        {
            get
            {
                foreach (var (id, entry) in tracked)
                    if (entry.ParentId == 0 && !entry.LostCellHidden)
                        yield return (id, entry.Visual);
            }
        }

        public void Clear() => tracked.Clear();

        public bool TryGetVisual(uint objectId, out AnimatedObject visual)
        {
            if (tracked.TryGetValue(objectId, out var entry))
            {
                visual = entry.Visual;
                return true;
            }
            visual = null;
            return false;
        }

        public static AppearanceSpec ToAppearanceSpec(ObjectAppearance appearance)
        {
            var subCount = appearance.SubPalettes?.Count ?? 0;
            var texCount = appearance.TextureChanges?.Count ?? 0;
            var partCount = appearance.AnimPartChanges?.Count ?? 0;
            if (appearance.PaletteId == 0 && subCount == 0 && texCount == 0 && partCount == 0)
                return AppearanceSpec.Empty;

            var subPalettes = new SubPaletteSpec[subCount];
            for (var i = 0; i < subPalettes.Length; i++)
            {
                var sp = appearance.SubPalettes[i];
                subPalettes[i] = new SubPaletteSpec(sp.PaletteId, sp.FirstColor, sp.ColorCount);
            }

            var texSwaps = new TextureSwapSpec[texCount];
            for (var i = 0; i < texSwaps.Length; i++)
            {
                var tc = appearance.TextureChanges[i];
                texSwaps[i] = new TextureSwapSpec(tc.PartIndex, tc.OldTextureId, tc.NewTextureId);
            }

            var partSwaps = new PartSwapSpec[partCount];
            for (var i = 0; i < partSwaps.Length; i++)
            {
                var pc = appearance.AnimPartChanges[i];
                partSwaps[i] = new PartSwapSpec(pc.PartIndex, pc.PartId);
            }

            return new AppearanceSpec
            {
                PaletteId = appearance.PaletteId,
                SubPalettes = subPalettes,
                TextureSwaps = texSwaps,
                PartSwaps = partSwaps
            };
        }

        public static Vector3 ToWorldOrigin(WorldPosition position)
        {
            var blockX = (int)(position.Cell >> 24);
            var blockY = (int)(position.Cell >> 16 & 0xFF);
            var origin = position.Frame.Origin;
            return new Vector3(blockX * TerrainBuilder.BlockLength + origin.X, blockY * TerrainBuilder.BlockLength + origin.Y, origin.Z);
        }

        /// <summary>
        /// Interpolates a physics-driven entity in cell-local space to avoid float32 precision loss at large Dereth world coordinates.
        /// </summary>
        public static (uint CellId, Vector3 LocalOrigin, Quaternion Orientation) InterpolateCellPose(in WorldPosition previous, in WorldPosition current, float alpha)
        {
            var currRot = Quaternion.Normalize(current.Frame.Orientation);
            if (alpha >= 1f || !previous.IsInWorld)
                return (current.Cell, current.Frame.Origin, currRot);

            var dxBlock = ((int)(current.Cell >> 24) - (int)(previous.Cell >> 24)) * TerrainBuilder.BlockLength;
            var dyBlock = ((int)(current.Cell >> 16 & 0xFFu) - (int)(previous.Cell >> 16 & 0xFFu)) * TerrainBuilder.BlockLength;
            var delta = new Vector3(
                dxBlock + (current.Frame.Origin.X - previous.Frame.Origin.X),
                dyBlock + (current.Frame.Origin.Y - previous.Frame.Origin.Y),
                current.Frame.Origin.Z - previous.Frame.Origin.Z);
            if (delta.LengthSquared() > 25f)
                return (current.Cell, current.Frame.Origin, currRot);

            var t = Math.Clamp(alpha, 0f, 1f);
            var localOrigin = delta == Vector3.Zero ? current.Frame.Origin : current.Frame.Origin - delta * (1f - t);

            var prevRot = Quaternion.Normalize(previous.Frame.Orientation);
            if (Quaternion.Dot(prevRot, currRot) < 0f)
                currRot = -currRot;
            var rot = prevRot == currRot ? currRot : Quaternion.Normalize(Quaternion.Slerp(prevRot, currRot, t));
            return (current.Cell, localOrigin, rot);
        }

        /// <summary>
        /// Interpolates a physics-driven entity's world origin and shortest-arc orientation between consecutive 30 Hz steps, snapping on large jumps.
        /// </summary>
        public static (Vector3 WorldOrigin, Quaternion Orientation) InterpolatePose(in WorldPosition previous, in WorldPosition current, float alpha)
        {
            var (cellId, localOrigin, rot) = InterpolateCellPose(previous, current, alpha);
            var blockX = (int)(cellId >> 24);
            var blockY = (int)(cellId >> 16 & 0xFFu);
            return (new Vector3(blockX * TerrainBuilder.BlockLength + localOrigin.X, blockY * TerrainBuilder.BlockLength + localOrigin.Y, localOrigin.Z), rot);
        }

        /// <summary>
        /// Syncs the tracked visual objects against the current <paramref name="objects"/> snapshot and optional authoritative <paramref name="physicsSnapshots"/>.
        /// </summary>
        public void Sync(IEnumerable<KnownObject> objects, IReadOnlyDictionary<uint, WorldObjectSnapshot> physicsSnapshots = null, float interpolationAlpha = 1f)
        {
            var seen = seenScratch;
            seen.Clear();
            var hierarchyChanged = false;

            if (objects is IReadOnlyList<KnownObject> list)
            {
                for (var i = 0; i < list.Count; i++)
                    SyncOne(list[i], seen, physicsSnapshots, interpolationAlpha, ref hierarchyChanged);
            }
            else
            {
                foreach (var obj in objects)
                    SyncOne(obj, seen, physicsSnapshots, interpolationAlpha, ref hierarchyChanged);
            }

            removedScratch.Clear();
            foreach (var id in tracked.Keys)
                if (!seen.Contains(id))
                    removedScratch.Add(id);
            if (removedScratch.Count > 0)
            {
                hierarchyChanged = true;
                for (var i = 0; i < removedScratch.Count; i++)
                    tracked.Remove(removedScratch[i]);
            }

            if (!hierarchyChanged)
                return;

            foreach (var entry in tracked.Values)
                entry.Visual.Children.Clear();

            foreach (var (id, entry) in tracked)
            {
                Tracked holder = null;
                if (entry.ParentId != 0 && entry.ParentId != id && tracked.TryGetValue(entry.ParentId, out var parent) && !CreatesParentCycle(id, entry.ParentId))
                {
                    holder = parent;
                    entry.Visual.CellId = parent.Visual.CellId;
                    entry.Visual.Indoor = parent.Visual.Indoor;
                    parent.Visual.Children.Add(new AttachedChild(entry.ParentLocation, entry.Visual));
                }

                if (entry.Holder == holder)
                    continue;

                // retail: CPhysicsObj::unset_parent and set_parent. Only a hidden holder changes whether the object is drawn.
                if (entry.Holder != null && entry.Holder.LastPhysicsState.HasFlag(PhysicsState.Hidden))
                    entry.Visual.Sequencer.Hooks.SetNoDraw(false);
                if (holder != null && holder.LastPhysicsState.HasFlag(PhysicsState.Hidden))
                    entry.Visual.Sequencer.Hooks.SetNoDraw(true);
                entry.Holder = holder;
            }
        }

        private void SyncOne(KnownObject obj, HashSet<uint> seen, IReadOnlyDictionary<uint, WorldObjectSnapshot> physicsSnapshots, float interpolationAlpha, ref bool hierarchyChanged)
        {
            if (obj.Physics.SetupId is not uint setupId || setupId == 0)
                return;
            if (!obj.Position.IsInWorld && obj.ParentId == 0)
                return;

            seen.Add(obj.Id);
            WorldObjectSnapshot physSnap = default;
            var hasPhysics = physicsSnapshots != null && physicsSnapshots.TryGetValue(obj.Id, out physSnap);
            var isNew = false;
            var motionChanged = false;

            // An object that is made anew has nothing of the one before it. retail: SmartBox::HandleCreateObject
            if (!tracked.TryGetValue(obj.Id, out var entry) || !entry.LastKnownObject.IsSameMaking(obj))
            {
                var placementId = (int)(obj.Placement ?? Placement.Default);
                var visual = new AnimatedObject(
                    setupId,
                    // retail: CPhysicsObj::set_description, a description without a motion table takes the setup's away
                    obj.Physics.MotionTableId ?? 0,
                    ToAppearanceSpec(obj.Appearance),
                    placementId)
                {
                    ObjectId = obj.Id,
                    Scale = obj.Physics.Scale is float scale && scale > 0f ? scale : 1f,
                    // retail: CPhysicsObj::set_description, which leaves nothing of the setup's own tables
                    SoundTableId = obj.Physics.SoundTableId ?? 0,
                    ScriptTableId = obj.Physics.PhysicsScriptTableId ?? 0,
                    DefaultPlayScript = obj.Physics.DefaultScript ?? PlayScript.Invalid,
                    DefaultScriptIntensity = obj.Physics.DefaultScriptIntensity ?? 0f
                };
                VisualMade?.Invoke(visual);
                entry = new Tracked
                {
                    Visual = visual,
                    Interpolator = new EntityInterpolator(),
                    LastAppearance = obj.Appearance,
                    LastMotion = obj.Motion,
                    LastPlacement = obj.Placement
                };
                tracked[obj.Id] = entry;
                isNew = true;
                hierarchyChanged = true;
            }

            // KnownObject snapshots from ObjectTable are immutable; skip expensive struct comparisons when the reference is unchanged.
            if (isNew || !ReferenceEquals(entry.LastKnownObject, obj))
            {
                entry.LastKnownObject = obj;
                if (!isNew)
                {
                    if (!entry.LastAppearance.Equals(obj.Appearance))
                    {
                        entry.LastAppearance = obj.Appearance;
                        entry.Visual.SetAppearance(ToAppearanceSpec(obj.Appearance));
                    }
                    if (!Nullable.Equals(entry.LastMotion, obj.Motion))
                    {
                        entry.LastMotion = obj.Motion;
                        motionChanged = true;
                    }
                    if (!hasPhysics && entry.LastPlacement != obj.Placement)
                    {
                        entry.LastPlacement = obj.Placement;
                        entry.Visual.SetPlacement((int)(obj.Placement ?? Placement.Default));
                    }
                }

                SyncState(entry, obj.State);
                // retail: CPhysicsObj::set_description doesn't apply a 0, which would show what NoDraw hides
                if (isNew && obj.Physics.Translucency is float translucency && translucency != 0f)
                {
                    entry.Visual.Sequencer.Hooks.OriginalTranslucency = translucency;
                    entry.Visual.Sequencer.Hooks.SetTranslucency(translucency);
                }
                if (entry.ParentId != obj.ParentId || entry.ParentLocation != obj.ParentLocation)
                {
                    entry.ParentId = obj.ParentId;
                    entry.ParentLocation = obj.ParentLocation;
                    hierarchyChanged = true;
                }
            }

            var drivenByPhysicsFrame = false;
            if (hasPhysics)
            {
                entry.DrivenByPhysics = true;
                entry.LostCellHidden = false;
                var (_, interpLocal, interpRot) = InterpolateCellPose(physSnap.PreviousPosition, physSnap.Position, interpolationAlpha);
                var dxBlock = ((int)(physSnap.Position.Cell >> 24) - (int)(physSnap.ResolvedCellId >> 24)) * TerrainBuilder.BlockLength;
                var dyBlock = ((int)(physSnap.Position.Cell >> 16 & 0xFFu) - (int)(physSnap.ResolvedCellId >> 16 & 0xFFu)) * TerrainBuilder.BlockLength;
                entry.Visual.SetCellPose(physSnap.ResolvedCellId, new Vector3(interpLocal.X + dxBlock, interpLocal.Y + dyBlock, interpLocal.Z), interpRot);
                entry.Visual.ShadowCellIds = physSnap.ShadowCellIds;

                // Replay every authoritative animation hook drained on frame exits from ACE.Physics in exact exit order (never dropping skipped frames).
                if (physSnap.ExecutedHooks != null)
                    for (var h = 0; h < physSnap.ExecutedHooks.Count; h++)
                        entry.Visual.ApplyPhysicsHook(physSnap.ExecutedHooks[h]);

                // Prefer the authoritative physics sequence frame for motion-driven creatures (attacks returning to Ready, sidesteps, turns, jumping/falling).
                // retail: one CSequence draws an object and runs its hooks.
                // For an object the physics animates, the visual drops its own default loop, which would sound each hook a second time.
                // The physics leaves a static object alone, so that one keeps the loop.
                var physicsAnimates = physSnap.HasMotionState || entry.Visual.Motion == null && (obj.State & PhysicsState.Static) == 0;
                if (physicsAnimates && physSnap.StaticAnimFrame != null)
                {
                    drivenByPhysicsFrame = true;
                    var prevFrame = physSnap.PreviousStaticAnimFrame;
                    if (prevFrame != null && !ReferenceEquals(prevFrame, physSnap.StaticAnimFrame))
                    {
                        entry.LastStaticFrame = physSnap.StaticAnimFrame;
                        entry.Visual.Sequencer.ApplyExternalFrame(prevFrame, physSnap.StaticAnimFrame, interpolationAlpha, applyHooks: false);
                    }
                    else if (!ReferenceEquals(entry.LastStaticFrame, physSnap.StaticAnimFrame))
                    {
                        entry.LastStaticFrame = physSnap.StaticAnimFrame;
                        entry.Visual.Sequencer.ApplyExternalFrame(physSnap.StaticAnimFrame, applyHooks: false);
                    }
                }
                else if (physSnap.HasMotionState && entry.Visual.Motion != null)
                    ApplySnapshotMotion(entry, physSnap);
                else if (physSnap.StaticAnimFrame != null && !ReferenceEquals(entry.LastStaticFrame, physSnap.StaticAnimFrame))
                {
                    entry.LastStaticFrame = physSnap.StaticAnimFrame;
                    entry.Visual.Sequencer.SetPlacementFrames(physSnap.StaticAnimFrame.Frames);
                }
            }
            else if (physicsSnapshots != null && obj.ParentId == 0)
            {
                // Object targets an unloaded cell (CurCell == null in CharacterWorld): park out of frame until resident,
                // except transient indoor cell-seam frames where the object is already resident in the same dungeon block.
                entry.DrivenByPhysics = true;
                var keepResidentIndoor = entry.Visual.Indoor
                    && entry.Visual.CellId != 0
                    && obj.Position.IsInWorld
                    && (obj.Position.Cell & 0xFFFF0000u) == (entry.Visual.CellId & 0xFFFF0000u);
                if (!keepResidentIndoor)
                    entry.LostCellHidden = true;
            }
            else if (obj.Position.IsInWorld)
            {
                entry.DrivenByPhysics = false;
                entry.LostCellHidden = false;
                entry.Visual.HasLocalOrigin = false;
                entry.Visual.CellId = obj.Position.Cell;
                entry.Visual.ShadowCellIds = null;
                entry.Visual.Indoor =(obj.Position.Cell & 0xFFFF) >= 0x0100;
                entry.Interpolator.SetTarget(ToWorldOrigin(obj.Position), obj.Position.Frame.Orientation, obj.PositionSequence, obj.TeleportSequence);
                entry.Interpolator.Velocity = entry.Visual.Motion != null
                    ? Vector3.Transform(entry.Visual.Motion.Velocity, obj.Position.Frame.Orientation)
                    : obj.Velocity;
                entry.Interpolator.AngularVelocity = entry.Visual.Motion?.Omega ?? obj.AngularVelocity;
            }

            // Apply packet motion only when not already driven frame-for-frame by the authoritative physics sequence.
            if (!drivenByPhysicsFrame && (isNew || motionChanged))
                ApplyMotion(entry, obj.Motion, applyContinuous: !hasPhysics);
        }

        /// <summary>
        /// Only a change of a bit counts, so that what a script or an animation set since then stays. Retail: CPhysicsObj::set_state.
        /// </summary>
        private static void SyncState(Tracked entry, PhysicsState state)
        {
            var visual = entry.Visual;
            var changed = entry.LastPhysicsState ^ state;
            entry.LastPhysicsState = state;
            visual.Sequencer.Hooks.IsCloaked = state.HasFlag(PhysicsState.Cloaked);

            if (changed.HasFlag(PhysicsState.LightingOn))
            {
                visual.LightsEnabled = state.HasFlag(PhysicsState.LightingOn);
                visual.Sequencer.Hooks.LightsEnabledOverride = null;
            }

            if (changed.HasFlag(PhysicsState.NoDraw))
                visual.Sequencer.Hooks.SetNoDraw(state.HasFlag(PhysicsState.NoDraw));

            // retail: CPhysicsObj::set_hidden. The object itself is hidden by its script, and stays in sight when its table has none.
            if (changed.HasFlag(PhysicsState.Hidden))
            {
                var hidden = state.HasFlag(PhysicsState.Hidden);
                visual.QueueScriptFromTable(hidden ? PlayScript.Hidden : PlayScript.UnHide, 1f);
                foreach (var attached in visual.Children)
                    attached.Child.Sequencer.Hooks.SetNoDraw(hidden);
            }
        }

        private bool CreatesParentCycle(uint childId, uint parentId)
        {
            var cur = parentId;
            for (var depth = 0; depth < 16 && cur != 0; depth++)
            {
                if (cur == childId)
                    return true;
                if (!tracked.TryGetValue(cur, out var next))
                    break;
                cur = next.ParentId;
            }
            return false;
        }

        public void Update(double dt)
        {
            foreach (var entry in tracked.Values)
                if (entry.ParentId == 0 && !entry.LostCellHidden)
                {
                    if (!entry.DrivenByPhysics)
                    {
                        entry.Interpolator.Update((float)dt);
                        entry.Visual.HasLocalOrigin = false;
                        entry.Visual.WorldOrigin = entry.Interpolator.CurrentOrigin;
                        entry.Visual.WorldOrientation = entry.Interpolator.CurrentOrientation;
                    }
                    entry.Visual.Update(dt);
                }
        }

        /// <summary>
        /// Advances position/orientation interpolation for non-physics-driven remote root entities without ticking animation.
        /// </summary>
        public void UpdateInterpolators(double dt, uint excludeObjectId = 0)
        {
            foreach (var (id, entry) in tracked)
                if (entry.ParentId == 0 && !entry.DrivenByPhysics && !entry.LostCellHidden && id != excludeObjectId)
                {
                    entry.Interpolator.Update((float)dt);
                    entry.Visual.HasLocalOrigin = false;
                    entry.Visual.WorldOrigin = entry.Interpolator.CurrentOrigin;
                    entry.Visual.WorldOrientation = entry.Interpolator.CurrentOrientation;
                }
        }

        private static void ApplySnapshotMotion(Tracked entry, in WorldObjectSnapshot snap)
        {
            var changed = !entry.HasSnapMotion
                || entry.LastSnapStance != snap.Stance
                || entry.LastSnapFwd != snap.ForwardCommand
                || MathF.Abs(entry.LastSnapFwdSpeed - snap.ForwardSpeed) > 1e-4f
                || entry.LastSnapSide != snap.SidestepCommand
                || MathF.Abs(entry.LastSnapSideSpeed - snap.SidestepSpeed) > 1e-4f
                || entry.LastSnapTurn != snap.TurnCommand
                || MathF.Abs(entry.LastSnapTurnSpeed - snap.TurnSpeed) > 1e-4f;
            if (!changed)
                return;

            entry.HasSnapMotion = true;
            entry.LastSnapStance = snap.Stance;
            entry.LastSnapFwd = snap.ForwardCommand;
            entry.LastSnapFwdSpeed = snap.ForwardSpeed;
            entry.LastSnapSide = snap.SidestepCommand;
            entry.LastSnapSideSpeed = snap.SidestepSpeed;
            entry.LastSnapTurn = snap.TurnCommand;
            entry.LastSnapTurnSpeed = snap.TurnSpeed;

            entry.Visual.Motion.ApplyInterpretedState(
                snap.Stance,
                snap.ForwardCommand,
                snap.ForwardSpeed,
                snap.SidestepCommand,
                snap.SidestepSpeed,
                snap.TurnCommand,
                snap.TurnSpeed);
        }

        private static void ApplyMotion(Tracked entry, MovementData? motionData, bool applyContinuous)
        {
            if (entry.Visual.Motion == null || motionData is not MovementData motion || motion.Type != MovementType.Invalid)
                return;

            var state = motion.State;
            List<(MotionCommand, float)> actions = null;
            if (state.Commands != null && state.Commands.Count > 0)
            {
                foreach (var a in state.Commands)
                {
                    if (entry.LastActionStamp.HasValue && (short)(a.Sequence - entry.LastActionStamp.Value) <= 0)
                        continue;

                    actions ??= new List<(MotionCommand, float)>();
                    actions.Add((a.Command, a.Speed));
                    entry.LastActionStamp = a.Sequence;
                }
            }

            if (!applyContinuous)
            {
                if (actions != null)
                    entry.Visual.Motion.ApplyInterpretedState(
                        entry.HasSnapMotion ? entry.LastSnapStance : (state.CurrentStyle ?? MotionStance.NonCombat),
                        entry.HasSnapMotion ? entry.LastSnapFwd : (state.ForwardCommand ?? MotionCommand.Ready),
                        entry.HasSnapMotion ? entry.LastSnapFwdSpeed : (state.ForwardSpeed ?? 1f),
                        entry.HasSnapMotion ? entry.LastSnapSide : (state.SidestepCommand ?? MotionCommand.Invalid),
                        entry.HasSnapMotion ? entry.LastSnapSideSpeed : (state.SidestepSpeed ?? 1f),
                        entry.HasSnapMotion ? entry.LastSnapTurn : (state.TurnCommand ?? MotionCommand.Invalid),
                        entry.HasSnapMotion ? entry.LastSnapTurnSpeed : (state.TurnSpeed ?? 1f),
                        actions);
                return;
            }

            entry.Visual.Motion.ApplyInterpretedState(
                state.CurrentStyle ?? MotionStance.NonCombat,
                state.ForwardCommand ?? MotionCommand.Ready,
                state.ForwardSpeed ?? 1f,
                state.SidestepCommand ?? MotionCommand.Invalid,
                state.SidestepSpeed ?? 1f,
                state.TurnCommand ?? MotionCommand.Invalid,
                state.TurnSpeed ?? 1f,
                actions);
        }
    }
}
