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
            public AnimatedObject Visual;
            public EntityInterpolator Interpolator;
            public ObjectAppearance LastAppearance;
            public MovementData? LastMotion;
            public ushort? LastActionStamp;
            public uint ParentId;
            public ParentLocation ParentLocation;
        }

        private readonly Dictionary<uint, Tracked> tracked = new Dictionary<uint, Tracked>();

        public IEnumerable<AnimatedObject> RootObjects
        {
            get
            {
                foreach (var entry in tracked.Values)
                    if (entry.ParentId == 0)
                        yield return entry.Visual;
            }
        }

        public IEnumerable<(uint ObjectId, AnimatedObject Visual)> TrackedRootObjects
        {
            get
            {
                foreach (var (id, entry) in tracked)
                    if (entry.ParentId == 0)
                        yield return (id, entry.Visual);
            }
        }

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
                subPalettes[i] = new SubPaletteSpec(sp.PaletteId, sp.Offset, sp.Length);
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
        /// Syncs the tracked visual objects against the current <paramref name="objects"/> snapshot and wires parent/child attachments.
        /// </summary>
        public void Sync(IEnumerable<KnownObject> objects)
        {
            var seen = new HashSet<uint>();
            foreach (var obj in objects)
            {
                if (obj.Physics.SetupId is not uint setupId || setupId == 0)
                    continue;
                if (!obj.Position.IsInWorld && obj.ParentId == 0)
                    continue;

                seen.Add(obj.Id);
                if (!tracked.TryGetValue(obj.Id, out var entry))
                {
                    var visual = new AnimatedObject(setupId, obj.Physics.MotionTableId ?? 0, ToAppearanceSpec(obj.Appearance));
                    entry = new Tracked
                    {
                        Visual = visual,
                        Interpolator = new EntityInterpolator(),
                        LastAppearance = obj.Appearance,
                        LastMotion = obj.Motion
                    };
                    tracked[obj.Id] = entry;
                    ApplyMotion(entry, obj.Motion);
                }
                else
                {
                    if (!entry.LastAppearance.Equals(obj.Appearance))
                    {
                        entry.LastAppearance = obj.Appearance;
                        entry.Visual.SetAppearance(ToAppearanceSpec(obj.Appearance));
                    }
                    if (!Nullable.Equals(entry.LastMotion, obj.Motion))
                    {
                        entry.LastMotion = obj.Motion;
                        ApplyMotion(entry, obj.Motion);
                    }
                }

                entry.Visual.Scale = obj.Physics.Scale is float scale && scale > 0f ? scale : 1f;
                entry.Visual.Translucency = obj.Physics.Translucency ?? 0f;
                entry.Visual.NoDraw = obj.State.HasFlag(PhysicsState.Hidden);
                entry.ParentId = obj.ParentId;
                entry.ParentLocation = obj.ParentLocation;

                if (obj.Position.IsInWorld)
                {
                    entry.Visual.Indoor = (obj.Position.Cell & 0xFFFF) >= 0x0100;
                    entry.Interpolator.SetTarget(ToWorldOrigin(obj.Position), obj.Position.Frame.Orientation, obj.PositionSequence, obj.TeleportSequence);
                    entry.Interpolator.Velocity = entry.Visual.Motion != null
                        ? Vector3.Transform(entry.Visual.Motion.Velocity, obj.Position.Frame.Orientation)
                        : (obj.Physics.Velocity ?? Vector3.Zero);
                    entry.Interpolator.AngularVelocity = entry.Visual.Motion?.Omega ?? (obj.Physics.AngularVelocity ?? Vector3.Zero);
                }
            }

            var removed = new List<uint>();
            foreach (var id in tracked.Keys)
                if (!seen.Contains(id))
                    removed.Add(id);
            foreach (var id in removed)
                tracked.Remove(id);

            foreach (var entry in tracked.Values)
                entry.Visual.Children.Clear();

            foreach (var entry in tracked.Values)
                if (entry.ParentId != 0 && tracked.TryGetValue(entry.ParentId, out var parent))
                {
                    entry.Visual.Indoor = parent.Visual.Indoor;
                    parent.Visual.Children.Add(new AttachedChild(entry.ParentLocation, entry.Visual));
                }
        }

        public void Update(double dt)
        {
            foreach (var entry in tracked.Values)
                if (entry.ParentId == 0)
                {
                    entry.Interpolator.Update((float)dt);
                    entry.Visual.WorldOrigin = entry.Interpolator.CurrentOrigin;
                    entry.Visual.WorldOrientation = entry.Interpolator.CurrentOrientation;
                    entry.Visual.Update(dt);
                }
        }

        /// <summary>
        /// Advances position/orientation interpolation for remote root entities without ticking animation (caller ticks <see cref="AnimatedObject.Update"/> once per frame).
        /// </summary>
        public void UpdateInterpolators(double dt, uint excludeObjectId = 0)
        {
            foreach (var (id, entry) in tracked)
                if (entry.ParentId == 0 && id != excludeObjectId)
                {
                    entry.Interpolator.Update((float)dt);
                    entry.Visual.WorldOrigin = entry.Interpolator.CurrentOrigin;
                    entry.Visual.WorldOrientation = entry.Interpolator.CurrentOrientation;
                }
        }

        private static void ApplyMotion(Tracked entry, MovementData? motionData)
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
