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
        public const int DefaultPlacement = (int)Placement.Default;

        private const double CrossfadeDurationSeconds = 10.0 / 30.0;

        private readonly SetupModel setup;
        private readonly uint bareGfxId;
        private readonly List<ResolvedPart> resolvedParts = new List<ResolvedPart>();
        private uint[] compositePalette;
        private (Vector3 Origin, Quaternion Orientation)[] crossfadeOldPose;
        private double crossfadeRemainingSeconds;
        private PhysicsScriptRunner scriptRunner;
        private uint defaultScriptTableId;
        private PlayScript defaultPlayScript;
        private float defaultScriptIntensity;

        public uint SetupId { get; }
        public uint SoundTableId { get; set; }
        public AppearanceSpec Appearance { get; private set; } = AppearanceSpec.Empty;
        public int AppearanceVersion { get; private set; }
        public AnimSequencer Sequencer { get; } = new AnimSequencer();
        public MotionController Motion { get; }
        public PhysicsScriptRunner ScriptRunner => scriptRunner;
        public Vector3 WorldOrigin { get; set; }
        public Vector3 LocalOrigin { get; set; }
        public bool HasLocalOrigin { get; set; }
        public Quaternion WorldOrientation { get; set; } = Quaternion.Identity;
        public float Scale
        {
            get => scale;
            set
            {
                scale = value;
                Sequencer.Hooks.BaseScale = value;
            }
        }
        private float scale = 1f;
        public float Translucency { get; set; }
        public float LocalFadeAlpha { get; set; } = 1f;
        public bool Indoor { get; set; }
        public uint CellId { get; set; }
        public bool Hidden { get; set; }
        public bool NoDraw { get; set; }
        public bool LightsEnabled { get; set; } = true;
        public bool IsLocalPlayer { get; set; }
        public List<AttachedChild> Children { get; } = new List<AttachedChild>();
        public Action<uint, float, Vector3> SoundTriggered { get; set; }
        public Action<uint, Sound, Vector3> SoundTableTriggered { get; set; }
        public bool IsCrossfading => crossfadeRemainingSeconds > 0.0;
        public float EffectiveScale => Sequencer.Hooks.Scale.Active ? Sequencer.Hooks.Scale.Value : scale;
        public bool EffectiveNoDraw => Hidden || (Sequencer.Hooks.NoDrawOverride ?? NoDraw);
        public bool EffectiveLightsEnabled => Sequencer.Hooks.LightsEnabledOverride ?? LightsEnabled;

        public IReadOnlyList<ResolvedPart> Parts => resolvedParts;
        public uint[] CompositePalette => compositePalette;
        public IReadOnlyCollection<LightInfo> SetupLights => setup != null && setup.Lights.Count > 0 ? setup.Lights.Values : null;

        public AnimatedObject(
            uint setupId,
            uint motionTableId = 0,
            AppearanceSpec appearance = null,
            int placementId = DefaultPlacement,
            uint defaultScriptId = 0,
            uint scriptTableId = 0,
            PlayScript? defaultPlayScript = null,
            float defaultScriptIntensity = 0f)
        {
            SetupId = setupId;
            if (setupId >> 24 == 0x01)
                bareGfxId = setupId;
            else if (setupId >> 24 == 0x02 && DatManager.PortalDat.AllFiles.ContainsKey(setupId))
                setup = DatManager.PortalDat.ReadFromDat<SetupModel>(setupId);

            // Retail CPhysicsObj::set_description (0x518330): store PhysicsDesc default script for DefaultScriptHook (0x513DB0) without playing on spawn.
            defaultScriptTableId = scriptTableId;
            this.defaultPlayScript = defaultPlayScript ?? PlayScript.Invalid;
            this.defaultScriptIntensity = defaultScriptIntensity;

            if (setup != null)
            {
                SoundTableId = setup.DefaultSoundTable;
                if (defaultScriptTableId == 0)
                    defaultScriptTableId = setup.DefaultScriptTable;
                SetPlacement(placementId);

                var mtableId = motionTableId != 0 ? motionTableId : setup.DefaultMotionTable;
                if (mtableId != 0 && DatManager.PortalDat.AllFiles.ContainsKey(mtableId))
                    Motion = new MotionController(DatManager.PortalDat.ReadFromDat<MotionTable>(mtableId), Sequencer);
                else if (setup.DefaultAnimation != 0 && DatManager.PortalDat.AllFiles.ContainsKey(setup.DefaultAnimation))
                {
                    var anim = DatManager.PortalDat.ReadFromDat<Animation>(setup.DefaultAnimation);
                    if (anim.PartFrames.Count > 0)
                        Sequencer.Append(new AnimSequenceNode(setup.DefaultAnimation, anim.PartFrames, anim.PosFrames, 0, -1, 30f, cyclic: true));
                }

                if (setup.DefaultScript != 0)
                    QueueScript(setup.DefaultScript);
            }

            if (defaultScriptId != 0)
                QueueScript(defaultScriptId);

            Sequencer.HookTriggered = OnAnimationHook;
            SetAppearance(appearance ?? AppearanceSpec.Empty);
        }

        /// <summary>
        /// Retail CPartArray::SetPlacementFrame (0x519F00): applies the requested placement frame, falling back to Default (0), or clearing to null if absent.
        /// </summary>
        public void SetPlacement(int placementId)
        {
            if (setup == null)
                return;

            if (!setup.PlacementFrames.TryGetValue(placementId, out var placement) && placementId != 0)
                setup.PlacementFrames.TryGetValue(0, out placement);
            Sequencer.SetPlacementFrames(placement?.AnimFrame.Frames);
        }

        public PhysicsScriptRunner EnsureScriptRunner()
        {
            if (scriptRunner == null)
            {
                // Share Sequencer.Hooks so animation and script visual hooks (NoDraw, Translucency, Scale, Luminous, Diffuse, UV) overwrite one state as in retail CPhysicsObj.
                scriptRunner = new PhysicsScriptRunner(sharedHooks: Sequencer.Hooks);
                scriptRunner.SoundTriggered = (waveId, vol) => SoundTriggered?.Invoke(waveId, vol, WorldOrigin);
                scriptRunner.SoundTableTriggered = st =>
                {
                    if (SoundTableId != 0)
                        SoundTableTriggered?.Invoke(SoundTableId, st, WorldOrigin);
                };
            }
            return scriptRunner;
        }

        public bool QueueScript(uint scriptId, double delay = 0.0) =>
            scriptId != 0 && EnsureScriptRunner().QueueScript(scriptId, delay);

        public bool QueueScriptFromTable(uint scriptTableId, PlayScript scriptType, float modIntensity = 0f) =>
            scriptTableId != 0 && EnsureScriptRunner().QueueFromTable(scriptTableId, scriptType, modIntensity);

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

        /// <summary>
        /// Snapshots the current part pose to blend over 10 updates (CustomDM part_crossfade patch: old pose weight 0.70 down to 0.07).
        /// </summary>
        public void BeginPartCrossfade()
        {
            var frames = Sequencer.GetCurrentFrames();
            if (frames == null || frames.Count == 0)
                return;

            crossfadeOldPose = new (Vector3, Quaternion)[frames.Count];
            for (var i = 0; i < frames.Count; i++)
                crossfadeOldPose[i] = (frames[i].Origin, frames[i].Orientation);
            crossfadeRemainingSeconds = CrossfadeDurationSeconds;
        }

        public void Update(double dt)
        {
            Sequencer.Update(dt);
            if (crossfadeRemainingSeconds > 0.0)
            {
                crossfadeRemainingSeconds = Math.Max(0.0, crossfadeRemainingSeconds - Math.Max(0.0, dt));
                if (crossfadeRemainingSeconds <= 0.0)
                    crossfadeOldPose = null;
            }
            scriptRunner?.Update(dt, WorldOrigin, WorldOrientation, Indoor, CellId, GetPartWorldPose);
            foreach (var child in Children)
            {
                var (childOrigin, childRot) = GetChildWorldTransform(child.Location, WorldOrigin, WorldOrientation, Scale);
                child.Child.WorldOrigin = childOrigin;
                child.Child.WorldOrientation = childRot;
                child.Child.Indoor = Indoor;
                child.Child.CellId = CellId;
                child.Child.Update(dt);
            }
        }

        public void ApplyPhysicsHook(AnimationHook hook)
        {
            if (hook == null)
                return;

            Sequencer.Hooks.Apply(hook);
            OnAnimationHook(hook);
        }

        public bool PlayDefaultScript()
        {
            if (defaultScriptTableId != 0 && defaultPlayScript != PlayScript.Invalid)
                return QueueScriptFromTable(defaultScriptTableId, defaultPlayScript, defaultScriptIntensity);
            if (setup != null && setup.DefaultScript != 0)
                return QueueScript(setup.DefaultScript);
            return false;
        }

        private void OnAnimationHook(AnimationHook hook)
        {
            switch (hook)
            {
                case SoundHook s:
                    SoundTriggered?.Invoke(s.Id, 1f, WorldOrigin);
                    break;
                case SoundTweakedHook st:
                    // ACE.DatLoader unpacks retail Probability into Priority.
                    var prob = st.Priority;
                    if (prob > 0f && (prob >= 1f || Random.Shared.NextDouble() < prob))
                        SoundTriggered?.Invoke(st.SoundID, st.Volume, WorldOrigin);
                    break;
                case SoundTableHook stb:
                    if (SoundTableId != 0)
                        SoundTableTriggered?.Invoke(SoundTableId, (Sound)stb.SoundType, WorldOrigin);
                    break;
                case DefaultScriptPartHook dsp:
                    if (setup != null)
                        foreach (var attached in Children)
                            if (setup.HoldingLocations.TryGetValue((int)attached.Location, out var loc) && loc.PartId == dsp.PartIndex)
                                attached.Child.PlayDefaultScript();
                    break;
                case CreateParticleHook:
                case DestroyParticleHook:
                case StopParticleHook:
                case CallPESHook:
                    EnsureScriptRunner().ApplyHook(hook, Indoor, CellId);
                    break;
                default:
                    if (hook.HookType == AnimationHookType.DefaultScript)
                        PlayDefaultScript();
                    break;
            }
        }

        /// <summary>
        /// Computes the world-space rigid pose (origin and orientation) of <paramref name="partIndex"/> for particle attachment and billboarding.
        /// </summary>
        public (Vector3 Origin, Quaternion Orientation)? GetPartWorldPose(int partIndex)
        {
            if (partIndex < 0 || partIndex >= resolvedParts.Count)
                return null;

            return GetPartWorldPose(partIndex, WorldOrigin, WorldOrientation, Scale);
        }

        public (Vector3 Origin, Quaternion Orientation) GetPartWorldPose(int partIndex, Vector3 rootOrigin, Quaternion rootOrientation, float rootScale)
        {
            var frames = Sequencer.GetCurrentFrames();
            var partFrame = frames != null && partIndex < frames.Count ? frames[partIndex] : null;
            var effectiveScale = Sequencer.Hooks.Scale.Active ? Sequencer.Hooks.Scale.Value : rootScale;
            var rawOrigin = partFrame != null ? partFrame.Origin : Vector3.Zero;
            var localOrientation = partFrame != null ? partFrame.Orientation : Quaternion.Identity;

            if (crossfadeRemainingSeconds > 0.0 && crossfadeOldPose != null && partIndex < crossfadeOldPose.Length)
            {
                var oldWeight = Math.Clamp((float)(0.70 * (crossfadeRemainingSeconds / CrossfadeDurationSeconds)), 0f, 0.70f);
                var (oldOrigin, oldRot) = crossfadeOldPose[partIndex];
                rawOrigin = Vector3.Lerp(rawOrigin, oldOrigin, oldWeight);
                localOrientation = Quaternion.Lerp(localOrientation, oldRot, oldWeight);
            }

            var worldPos = Vector3.Transform(rawOrigin * effectiveScale, rootOrientation) + rootOrigin;
            var worldRot = Quaternion.Concatenate(localOrientation, rootOrientation);
            return (worldPos, worldRot);
        }

        /// <summary>
        /// Computes the world-space model matrix for <paramref name="partIndex"/> using the current animation pose (flat SetupModel-local frames).
        /// </summary>
        public Matrix4x4 GetPartWorldMatrix(int partIndex, Vector3 rootOrigin, Quaternion rootOrientation, float rootScale)
        {
            var part = resolvedParts[partIndex];
            var effectiveScale = rootScale * Sequencer.Hooks.CurrentScale;
            var (worldPos, worldRot) = GetPartWorldPose(partIndex, rootOrigin, rootOrientation, rootScale);
            var meshScale = part.DefaultScale * effectiveScale;

            return Matrix4x4.CreateScale(meshScale) * Matrix4x4.CreateFromQuaternion(worldRot) * Matrix4x4.CreateTranslation(worldPos);
        }

        /// <summary>
        /// Transforms the SetupModel's retail SelectionSphere into world space (used for Vivid Targeting Indicator bounds and offscreen arrows).
        /// </summary>
        public void SetCellPose(uint cellId, Vector3 localOrigin, Quaternion orientation)
        {
            CellId = cellId;
            LocalOrigin = localOrigin;
            HasLocalOrigin = true;
            WorldOrientation = orientation;
            Indoor = (cellId & 0xFFFFu) >= 0x0100u;
            var bx = (int)(cellId >> 24);
            var by = (int)(cellId >> 16 & 0xFFu);
            WorldOrigin = new Vector3(bx * TerrainBuilder.BlockLength + localOrigin.X, by * TerrainBuilder.BlockLength + localOrigin.Y, localOrigin.Z);
        }

        public (Vector3 Center, float Radius) GetWorldSelectionSphere() =>
            GetSelectionSphere(WorldOrigin);

        public (Vector3 Center, float Radius) GetSelectionSphere(Vector3 rootOrigin)
        {
            var effScale = EffectiveScale;
            if (setup?.SelectionSphere is Sphere sphere && sphere.Radius > 0f)
            {
                var center = Vector3.Transform(sphere.Origin * effScale, WorldOrientation) + rootOrigin;
                return (center, sphere.Radius * effScale);
            }

            return (rootOrigin + new Vector3(0f, 0f, 0.8f * effScale), 0.5f * effScale);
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
            var effectiveScale = rootScale * Sequencer.Hooks.CurrentScale;
            // Retail attaches HoldingLocation to the parent part's rigid animated frame (with parent ObjScale * hook scale, without DefaultScale), with unscaled holding.Frame.
            var partOrigin = partFrame != null ? partFrame.Origin * effectiveScale : Vector3.Zero;
            var partRot = partFrame != null ? partFrame.Orientation : Quaternion.Identity;

            var combinedLocalOrigin = Vector3.Transform(holding.Frame.Origin, partRot) + partOrigin;
            var combinedLocalRot = Quaternion.Concatenate(holding.Frame.Orientation, partRot);

            var childOrigin = Vector3.Transform(combinedLocalOrigin, rootOrientation) + rootOrigin;
            var childRot = Quaternion.Concatenate(combinedLocalRot, rootOrientation);
            return (childOrigin, childRot);
        }
    }
}
