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

        private readonly SetupModel setup;
        private readonly uint bareGfxId;
        private readonly List<ResolvedPart> resolvedParts = new List<ResolvedPart>();
        private readonly Func<int, (Vector3 Origin, Quaternion Orientation)?> cachedGetPartWorldPose;
        private readonly LightInfo[] setupLightsArray;
        private uint[] compositePalette;
        private PhysicsScriptRunner scriptRunner;

        public uint SetupId { get; }
        public uint SoundTableId { get; set; }
        public uint ScriptTableId { get; set; }

        /// <summary>
        /// What a DefaultScript hook plays, from the object's description. Retail: CPhysicsObj::play_default_script.
        /// </summary>
        public PlayScript DefaultPlayScript { get; set; }
        public float DefaultScriptIntensity { get; set; }
        public AppearanceSpec Appearance { get; private set; } = AppearanceSpec.Empty;
        public int AppearanceVersion { get; private set; }
        public AnimSequencer Sequencer { get; } = new AnimSequencer();
        public MotionController Motion { get; private set; }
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
        public float LocalFadeAlpha { get; set; } = 1f;
        public double ClickFlashRemaining { get; set; }
        // parts, by their bit, that are lit up bright or dim for a moment
        public uint FlashedParts { get; set; }
        public bool FlashedPartsBright { get; set; }
        public bool Indoor { get; set; }
        public uint CellId { get; set; }
        public uint[] ShadowCellIds { get; set; }
        /// <summary>Set by the host to leave the object out, such as its own character in first person. What hides it in the world is in the hook state.</summary>
        public bool NoDraw { get; set; }
        public bool LightsEnabled { get; set; } = true;
        public bool IsLocalPlayer { get; set; }
        /// <summary>A landblock's building, which animates like any object and is drawn like a building.</summary>
        public bool IsBuilding { get; init; }
        /// <summary>An object the dat places, which retail steps apart from the others (CPhysicsObj::animate_static_object).</summary>
        public bool IsDatStatic { get; init; }
        /// <summary>A world object that was made static: nothing of it moves, sounds or plays out.</summary>
        // retail: CPhysicsObj::set_active refuses a static object, so one made static is never updated
        public bool IsHeldStill { get; set; }
        /// <summary>The world object this shows, or 0.</summary>
        public uint ObjectId { get; set; }
        public List<AttachedChild> Children { get; } = new List<AttachedChild>();
        /// <summary>Wave, volume (null for a plain SoundHook) and origin.</summary>
        public Action<uint, float?, Vector3> SoundTriggered { get; set; }
        public Action<uint, Sound, Vector3> SoundTableTriggered { get; set; }
        /// <summary>A hook of a script that changes the object itself and not only its look, for the physics: its size, its turning speed, whether it is solid.</summary>
        public Action<AnimationHook> ObjectHookTriggered { get; set; }
        public float EffectiveScale => Sequencer.Hooks.Scale.Active ? Sequencer.Hooks.Scale.Value : scale;
        public bool EffectiveNoDraw => NoDraw || Sequencer.Hooks.NoDraw;
        public bool EffectiveLightsEnabled => Sequencer.Hooks.LightsEnabledOverride ?? LightsEnabled;

        public IReadOnlyList<ResolvedPart> Parts => resolvedParts;
        public uint[] CompositePalette => compositePalette;
        public LightInfo[] SetupLights => setupLightsArray;

        /// <param name="motionTableId">The motion table, 0 for none, or null for the setup's own.</param>
        public AnimatedObject(
            uint setupId,
            uint? motionTableId = null,
            AppearanceSpec appearance = null,
            int placementId = DefaultPlacement)
        {
            SetupId = setupId;
            if (setupId >> 24 == 0x01)
                bareGfxId = setupId;
            else if (setupId >> 24 == 0x02 && DatManager.PortalDat.AllFiles.ContainsKey(setupId))
                setup = DatManager.PortalDat.ReadFromDat<SetupModel>(setupId);

            cachedGetPartWorldPose = GetPartWorldPose;

            if (setup != null)
            {
                if (setup.Lights.Count > 0)
                {
                    setupLightsArray = new LightInfo[setup.Lights.Count];
                    var li = 0;
                    foreach (var l in setup.Lights.Values)
                        setupLightsArray[li++] = l;
                }
                SoundTableId = setup.DefaultSoundTable;
                ScriptTableId = setup.DefaultScriptTable;
                SetPlacement(placementId);

                var mtableId = motionTableId ?? setup.DefaultMotionTable;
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
                scriptRunner.ObjectHookTriggered = hook => ObjectHookTriggered?.Invoke(hook);
            }
            return scriptRunner;
        }

        public bool QueueScript(uint scriptId) =>
            scriptId != 0 && EnsureScriptRunner().QueueScript(scriptId);

        public bool QueueScriptFromTable(PlayScript scriptType, float modIntensity) =>
            ScriptTableId != 0 && EnsureScriptRunner().QueueFromTable(ScriptTableId, scriptType, modIntensity);

        public void SetMotionTable(uint motionTableId)
        {
            if (motionTableId != 0 && DatManager.PortalDat != null && DatManager.PortalDat.AllFiles.ContainsKey(motionTableId))
                Motion = new MotionController(DatManager.PortalDat.ReadFromDat<MotionTable>(motionTableId), Sequencer);
        }

        public void DestroyParticles() => scriptRunner?.ClearEmitters();

        /// <summary>Whether a script, a fade or the particles they left are still playing out.</summary>
        public bool HasPassingEffects => Sequencer.Hooks.IsFading || scriptRunner?.IsPlayingOut == true;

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

        public void Update(double dt, Vector3? viewerOrigin = null, bool drawParticles = true, Predicate<Vector3> landInView = null) =>
            Update(dt, viewerOrigin, drawParticles, attached: false, landInView);

        private void Update(double dt, Vector3? viewerOrigin, bool drawParticles, bool attached, Predicate<Vector3> landInView)
        {
            if (ClickFlashRemaining > 0.0)
                ClickFlashRemaining = Math.Max(0.0, ClickFlashRemaining - dt);
            // retail: CPhysicsObj::UpdateChild moves a held object and runs its particles and scripts, not its animation or hooks
            if (!attached && !IsHeldStill)
            {
                Sequencer.Update(dt);
                Turn(dt);
            }
            if (!IsHeldStill)
                scriptRunner?.Update(dt, WorldOrigin, WorldOrientation, Indoor, CellId, cachedGetPartWorldPose, viewerOrigin, drawParticles, attached, landInView);
            foreach (var child in Children)
            {
                var (childOrigin, childRot) = GetChildWorldTransform(child.Location, WorldOrigin, WorldOrientation, Scale);
                child.Child.WorldOrigin = childOrigin;
                child.Child.WorldOrientation = childRot;
                child.Child.Indoor = Indoor;
                child.Child.CellId = CellId;
                if (!IsHeldStill)
                    child.Child.Update(dt, viewerOrigin, drawParticles, attached: true, landInView);
            }
        }

        // The physics turns a world object.
        private void Turn(double dt)
        {
            const float StepsPerSecond = 30f;

            var omega = Sequencer.Hooks.Omega;
            var speed = omega.Length();
            if (ObjectId != 0 || speed < 0.0002f || IsDatStatic && setup?.DefaultAnimation is null or 0)
                return;

            // retail turns a static object by the whole vector in each of its steps, and others by the vector times the time
            var angle = speed * (float)dt * (IsDatStatic ? StepsPerSecond : 1f);
            WorldOrientation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(omega / speed, angle) * WorldOrientation);
        }

        public void ApplyPhysicsHook(AnimationHook hook)
        {
            if (hook == null)
                return;

            Sequencer.Hooks.Apply(hook);
            OnAnimationHook(hook);
        }

        private bool PlayDefaultScript() => QueueScriptFromTable(DefaultPlayScript, DefaultScriptIntensity);

        private void OnAnimationHook(AnimationHook hook)
        {
            switch (hook)
            {
                case SoundHook s:
                    SoundTriggered?.Invoke(s.Id, null, WorldOrigin);
                    break;
                case SoundTweakedHook st:
                    // ACE.DatLoader unpacks retail Probability into Priority and retail Priority into Probability.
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
            var effectiveScale = Sequencer.Hooks.Scale.Active ? Sequencer.Hooks.Scale.Value : rootScale;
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

        public bool HasSelectionSphere => setup?.SelectionSphere is Sphere sphere && sphere.Radius > 0f;

        public (Vector3 Center, float Radius) GetWorldSelectionSphere() =>
            GetSelectionSphere(WorldOrigin);

        /// <summary>
        /// The box around the parts' vertices in the current pose, about the object's own origin, turned to the heading.
        /// retail: CPartArray::GetBoundingBox
        /// </summary>
        public (Vector3 Min, Vector3 Max) GetBoundingBox(float headingDegrees = 0f)
        {
            var heading = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -headingDegrees * (MathF.PI / 180f));
            var min = new Vector3(float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity);
            for (var i = 0; i < resolvedParts.Count; i++)
            {
                var vertices = DatManager.PortalDat.ReadFromDat<GfxObj>(resolvedParts[i].GfxId)?.VertexArray?.Vertices;
                if (vertices == null || vertices.Count == 0)
                    continue;

                var partMin = new Vector3(float.PositiveInfinity);
                var partMax = new Vector3(float.NegativeInfinity);
                foreach (var vertex in vertices.Values)
                {
                    partMin = Vector3.Min(partMin, vertex.Origin);
                    partMax = Vector3.Max(partMax, vertex.Origin);
                }

                var scaling = resolvedParts[i].DefaultScale * EffectiveScale;
                var (origin, orientation) = GetPartWorldPose(i, Vector3.Zero, heading, EffectiveScale);
                for (var corner = 0; corner < 8; corner++)
                {
                    var local = new Vector3((corner & 1) == 0 ? partMin.X : partMax.X, (corner & 2) == 0 ? partMin.Y : partMax.Y, (corner & 4) == 0 ? partMin.Z : partMax.Z);
                    var point = origin + Vector3.Transform(local * scaling, orientation);
                    min = Vector3.Min(min, point);
                    max = Vector3.Max(max, point);
                }
            }

            return min.X <= max.X ? (min, max) : (Vector3.Zero, Vector3.Zero);
        }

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
        /// The selection sphere, widened to where the animation has the parts now, for leaving out what is out of view.
        /// </summary>
        public (Vector3 Center, float Radius) GetDrawSphere(Vector3 rootOrigin)
        {
            var (center, radius) = GetSelectionSphere(rootOrigin);
            var frames = Sequencer.GetCurrentFrames();
            if (frames != null)
                for (var i = 0; i < frames.Count; i++)
                    radius = MathF.Max(radius, Vector3.Distance(center, Vector3.Transform(frames[i].Origin * EffectiveScale, WorldOrientation) + rootOrigin));
            return (center, radius);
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
            var effectiveScale = Sequencer.Hooks.Scale.Active ? Sequencer.Hooks.Scale.Value : rootScale;
            // Retail CPartArray::UpdateParts + CPhysicsObj::UpdateChild (0x512CA0): attaches unscaled holding.Frame to the parent part's rigid animated frame (with parent effective scale, without DefaultScale).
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
