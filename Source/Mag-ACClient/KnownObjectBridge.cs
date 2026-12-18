using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.Entity.Enum;
using ACE.Networking.Client.Messages;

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
            public MotionData LastMotion;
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
            if (appearance == null)
                return AppearanceSpec.Empty;

            var subPalettes = new SubPaletteSpec[appearance.SubPalettes.Count];
            for (var i = 0; i < subPalettes.Length; i++)
            {
                var sp = appearance.SubPalettes[i];
                subPalettes[i] = new SubPaletteSpec(sp.PaletteId, sp.Offset, sp.Length);
            }

            var texSwaps = new TextureSwapSpec[appearance.TextureChanges.Count];
            for (var i = 0; i < texSwaps.Length; i++)
            {
                var tc = appearance.TextureChanges[i];
                texSwaps[i] = new TextureSwapSpec(tc.PartIndex, tc.OldTextureId, tc.NewTextureId);
            }

            var partSwaps = new PartSwapSpec[appearance.AnimPartChanges.Count];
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
            return new Vector3(blockX * TerrainBuilder.BlockLength + position.Origin.X, blockY * TerrainBuilder.BlockLength + position.Origin.Y, position.Origin.Z);
        }

        /// <summary>
        /// Syncs the tracked visual objects against the current <paramref name="objects"/> snapshot and wires parent/child attachments.
        /// </summary>
        public void Sync(IEnumerable<KnownObject> objects)
        {
            var seen = new HashSet<uint>();
            foreach (var obj in objects)
            {
                if (obj.Physics == null || obj.Physics.SetupId == 0)
                    continue;
                if (!obj.Position.IsInWorld && obj.ParentId == 0)
                    continue;

                seen.Add(obj.Id);
                if (!tracked.TryGetValue(obj.Id, out var entry))
                {
                    var visual = new AnimatedObject(obj.Physics.SetupId, obj.Physics.MotionTableId, ToAppearanceSpec(obj.Appearance));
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
                    if (!ReferenceEquals(entry.LastAppearance, obj.Appearance))
                    {
                        entry.LastAppearance = obj.Appearance;
                        entry.Visual.SetAppearance(ToAppearanceSpec(obj.Appearance));
                    }
                    if (!ReferenceEquals(entry.LastMotion, obj.Motion))
                    {
                        entry.LastMotion = obj.Motion;
                        ApplyMotion(entry, obj.Motion);
                    }
                }

                entry.Visual.Scale = obj.Physics.Scale > 0f ? obj.Physics.Scale : 1f;
                entry.Visual.Translucency = obj.Physics.Translucency;
                entry.Visual.NoDraw = obj.State.HasFlag(PhysicsState.Hidden);
                entry.ParentId = obj.ParentId;
                entry.ParentLocation = obj.ParentLocation;

                if (obj.Position.IsInWorld)
                {
                    entry.Visual.Indoor = (obj.Position.Cell & 0xFFFF) >= 0x0100;
                    entry.Interpolator.SetTarget(ToWorldOrigin(obj.Position), obj.Position.Orientation, obj.PositionSequence, obj.TeleportSequence);
                    entry.Interpolator.Velocity = entry.Visual.Motion != null
                        ? Vector3.Transform(entry.Visual.Motion.Velocity, obj.Position.Orientation)
                        : obj.Physics.Velocity;
                    entry.Interpolator.AngularVelocity = entry.Visual.Motion?.Omega ?? obj.Physics.AngularVelocity;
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

        private static void ApplyMotion(Tracked entry, MotionData motion)
        {
            if (entry.Visual.Motion == null || motion == null || motion.Type != MovementType.Invalid)
                return;

            List<(MotionCommand, float)> actions = null;
            if (motion.Actions.Count > 0)
            {
                foreach (var a in motion.Actions)
                {
                    if (entry.LastActionStamp.HasValue && (short)(a.Stamp - entry.LastActionStamp.Value) <= 0)
                        continue;

                    actions ??= new List<(MotionCommand, float)>();
                    actions.Add((a.Command, a.Speed));
                    entry.LastActionStamp = a.Stamp;
                }
            }

            entry.Visual.Motion.ApplyInterpretedState(
                motion.Stance,
                motion.ForwardCommand,
                motion.ForwardSpeed,
                motion.SidestepCommand,
                motion.SidestepSpeed,
                motion.TurnCommand,
                motion.TurnSpeed,
                actions);
        }
    }
}
