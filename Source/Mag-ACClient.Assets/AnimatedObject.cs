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
    /// One resolved part of an <see cref="AnimatedObject"/> after applying ObjDesc part swaps and texture maps.
    /// </summary>
    public sealed class ResolvedPart
    {
        public int Index { get; init; }
        public uint GfxId { get; init; }
        public Vector3 DefaultScale { get; init; } = Vector3.One;
        public Dictionary<uint, uint> TextureMap { get; init; }
    }

    /// <summary>
    /// A child <see cref="AnimatedObject"/> attached to a parent's <see cref="SetupModel.HoldingLocations"/> slot (e.g. a held weapon or shield).
    /// </summary>
    public readonly record struct AttachedChild(ParentLocation Location, AnimatedObject Child);

    /// <summary>
    /// A dynamic/animated world object (character, monster, held item): holds its SetupModel, ObjDesc appearance, AnimSequencer, MotionController, and attached children.
    /// </summary>
    public sealed class AnimatedObject
    {
        private const int DefaultPlacement = 0x65;

        private readonly SetupModel setup;
        private readonly uint bareGfxId;
        private readonly List<ResolvedPart> resolvedParts = new List<ResolvedPart>();
        private uint[] compositePalette;

        public uint SetupId { get; }
        public AppearanceSpec Appearance { get; private set; } = AppearanceSpec.Empty;
        public int AppearanceVersion { get; private set; }
        public AnimSequencer Sequencer { get; } = new AnimSequencer();
        public MotionController Motion { get; }
        public Vector3 WorldOrigin { get; set; }
        public Quaternion WorldOrientation { get; set; } = Quaternion.Identity;
        public float Scale { get; set; } = 1f;
        public float Translucency { get; set; }
        public bool Indoor { get; set; }
        public bool NoDraw { get; set; }
        public List<AttachedChild> Children { get; } = new List<AttachedChild>();

        public IReadOnlyList<ResolvedPart> Parts => resolvedParts;
        public uint[] CompositePalette => compositePalette;

        public AnimatedObject(uint setupId, uint motionTableId = 0, AppearanceSpec appearance = null)
        {
            SetupId = setupId;
            if (setupId >> 24 == 0x01)
                bareGfxId = setupId;
            else if (setupId >> 24 == 0x02 && DatManager.PortalDat.AllFiles.ContainsKey(setupId))
                setup = DatManager.PortalDat.ReadFromDat<SetupModel>(setupId);

            if (setup != null)
            {
                if (!setup.PlacementFrames.TryGetValue(DefaultPlacement, out var placement))
                    setup.PlacementFrames.TryGetValue(0, out placement);
                if (placement != null)
                    Sequencer.SetPlacementFrames(placement.AnimFrame.Frames);

                var mtableId = motionTableId != 0 ? motionTableId : setup.DefaultMotionTable;
                if (mtableId != 0 && DatManager.PortalDat.AllFiles.ContainsKey(mtableId))
                    Motion = new MotionController(DatManager.PortalDat.ReadFromDat<MotionTable>(mtableId), Sequencer);
                else if (setup.DefaultAnimation != 0 && DatManager.PortalDat.AllFiles.ContainsKey(setup.DefaultAnimation))
                {
                    var anim = DatManager.PortalDat.ReadFromDat<Animation>(setup.DefaultAnimation);
                    if (anim.PartFrames.Count > 0)
                        Sequencer.Append(new AnimSequenceNode(setup.DefaultAnimation, anim.PartFrames, anim.PosFrames, 0, -1, 30f, cyclic: true));
                }
            }

            SetAppearance(appearance ?? AppearanceSpec.Empty);
        }

        /// <summary>
        /// Replaces the object's ObjDesc appearance and recomputes resolved parts, texture maps, and the composited palette.
        /// </summary>
        public void SetAppearance(AppearanceSpec appearance)
        {
            Appearance = appearance ?? AppearanceSpec.Empty;
            AppearanceVersion++;
            compositePalette = Appearance.BuildCompositePalette();
            resolvedParts.Clear();

            if (bareGfxId != 0)
            {
                Dictionary<uint, uint> bareTexMap = null;
                foreach (var tex in Appearance.TextureSwaps)
                {
                    if (tex.PartIndex != 0)
                        continue;
                    bareTexMap ??= new Dictionary<uint, uint>();
                    bareTexMap[tex.OldTextureId] = tex.NewTextureId;
                }
                resolvedParts.Add(new ResolvedPart { Index = 0, GfxId = bareGfxId, DefaultScale = Vector3.One, TextureMap = bareTexMap });
                return;
            }

            if (setup == null)
                return;

            var partIds = new uint[setup.Parts.Count];
            var texMaps = new Dictionary<uint, uint>[setup.Parts.Count];
            for (var i = 0; i < setup.Parts.Count; i++)
                partIds[i] = setup.Parts[i];

            // Retail applies AnimPartChange first (clearing that part's texture map), then TextureMapChange (last match per old_tex_id wins).
            foreach (var swap in Appearance.PartSwaps)
            {
                if (swap.PartIndex < 0 || swap.PartIndex >= partIds.Length || swap.PartId == 0 || !DatManager.PortalDat.AllFiles.ContainsKey(swap.PartId))
                    continue;

                partIds[swap.PartIndex] = swap.PartId;
                texMaps[swap.PartIndex] = null;
            }

            foreach (var tex in Appearance.TextureSwaps)
            {
                if (tex.PartIndex < 0 || tex.PartIndex >= partIds.Length)
                    continue;

                texMaps[tex.PartIndex] ??= new Dictionary<uint, uint>();
                texMaps[tex.PartIndex][tex.OldTextureId] = tex.NewTextureId;
            }

            for (var i = 0; i < partIds.Length; i++)
            {
                var scale = i < setup.DefaultScale.Count ? setup.DefaultScale[i] : Vector3.One;
                resolvedParts.Add(new ResolvedPart
                {
                    Index = i,
                    GfxId = partIds[i],
                    DefaultScale = scale,
                    TextureMap = texMaps[i]
                });
            }
        }

        public void Update(double dt)
        {
            Sequencer.Update(dt);
            foreach (var child in Children)
                child.Child.Update(dt);
        }

        /// <summary>
        /// Computes the world-space model matrix for <paramref name="partIndex"/> using the current animation pose (flat SetupModel-local frames).
        /// </summary>
        public Matrix4x4 GetPartWorldMatrix(int partIndex, Vector3 rootOrigin, Quaternion rootOrientation, float rootScale)
        {
            var part = resolvedParts[partIndex];
            var frames = Sequencer.GetCurrentFrames();
            var partFrame = frames != null && partIndex < frames.Count ? frames[partIndex] : null;
            var effectiveScale = rootScale * Sequencer.Hooks.CurrentScale;
            var localOrigin = partFrame != null ? partFrame.Origin * effectiveScale : Vector3.Zero;
            var localOrientation = partFrame != null ? partFrame.Orientation : Quaternion.Identity;

            var worldPos = Vector3.Transform(localOrigin, rootOrientation) + rootOrigin;
            var worldRot = Quaternion.Concatenate(localOrientation, rootOrientation);
            var meshScale = part.DefaultScale * effectiveScale;

            return Matrix4x4.CreateScale(meshScale) * Matrix4x4.CreateFromQuaternion(worldRot) * Matrix4x4.CreateTranslation(worldPos);
        }

        /// <summary>
        /// Computes the world-space root origin and orientation of a child attached at <paramref name="location"/> via <see cref="SetupModel.HoldingLocations"/>.
        /// </summary>
        public (Vector3 Origin, Quaternion Orientation) GetChildWorldTransform(ParentLocation location, Vector3 rootOrigin, Quaternion rootOrientation, float rootScale)
        {
            if (setup == null || !setup.HoldingLocations.TryGetValue((int)location, out var holding))
                return (rootOrigin, rootOrientation);

            var frames = Sequencer.GetCurrentFrames();
            var partFrame = frames != null && holding.PartId >= 0 && holding.PartId < frames.Count ? frames[holding.PartId] : null;
            // Retail attaches HoldingLocation to the parent part's rigid animated frame (with parent ObjScale, without DefaultScale), with unscaled holding.Frame.
            var partOrigin = partFrame != null ? partFrame.Origin * rootScale : Vector3.Zero;
            var partRot = partFrame != null ? partFrame.Orientation : Quaternion.Identity;

            var combinedLocalOrigin = Vector3.Transform(holding.Frame.Origin, partRot) + partOrigin;
            var combinedLocalRot = Quaternion.Concatenate(holding.Frame.Orientation, partRot);

            var childOrigin = Vector3.Transform(combinedLocalOrigin, rootOrientation) + rootOrigin;
            var childRot = Quaternion.Concatenate(combinedLocalRot, rootOrientation);
            return (childOrigin, childRot);
        }
    }
}
