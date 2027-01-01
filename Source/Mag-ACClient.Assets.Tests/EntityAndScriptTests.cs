using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.Entity.AnimationHooks;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

using Mag_ACClient.Assets;

namespace Mag_ACClient.Assets.Tests
{
    [TestClass]
    public class EntityAndScriptTests
    {
        [TestMethod]
        public void ATextureTheDatsLackIsRefusedInsteadOfThrowing()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not found in workspace.");

            if (DatManager.PortalDat == null || DatManager.CellDat == null)
                DatManager.Initialize(dats, true);

            // a surface texture and a plain texture, neither of which exists
            Assert.IsFalse(TextureDecoder.TryReadRgba(0x05FFFFFF, out _, out _, out _, out _));
            Assert.IsFalse(TextureDecoder.TryReadRgba(0x06FFFFFF, out _, out _, out _, out _));
        }

        // One pixel each. The two 10 bit formats hold red 1023, green 512, blue 0 and alpha 2.
        [TestMethod]
        [DataRow(SurfacePixelFormat.PFID_X4R4G4B4, new byte[] { 0x21, 0x0F }, new byte[] { 255, 34, 17, 255 })]
        [DataRow(SurfacePixelFormat.PFID_A8B8G8R8, new byte[] { 1, 2, 3, 4 }, new byte[] { 1, 2, 3, 4 })]
        [DataRow(SurfacePixelFormat.PFID_CUSTOM_A8B8G8R8, new byte[] { 1, 2, 3, 4 }, new byte[] { 1, 2, 3, 4 })]
        [DataRow(SurfacePixelFormat.PFID_X8B8G8R8, new byte[] { 1, 2, 3, 4 }, new byte[] { 1, 2, 3, 255 })]
        [DataRow(SurfacePixelFormat.PFID_CUSTOM_R8G8B8A8, new byte[] { 1, 2, 3, 4 }, new byte[] { 4, 3, 2, 1 })]
        [DataRow(SurfacePixelFormat.PFID_CUSTOM_B8G8R8, new byte[] { 1, 2, 3 }, new byte[] { 1, 2, 3, 255 })]
        [DataRow(SurfacePixelFormat.PFID_A2B10G10R10, new byte[] { 0xFF, 0x03, 0x08, 0x80 }, new byte[] { 255, 128, 0, 170 })]
        [DataRow(SurfacePixelFormat.PFID_A2R10G10B10, new byte[] { 0x00, 0x00, 0xF8, 0xBF }, new byte[] { 255, 128, 0, 170 })]
        public void TextureDecoder_DecodesTheRarePixelFormats(SurfacePixelFormat format, byte[] source, byte[] expected)
        {
            var texture = new Texture { Width = 1, Height = 1, Format = format, SourceData = source };

            CollectionAssert.AreEqual(expected, TextureDecoder.ToRgba(texture));
        }

        // One block whose pixels are of the third color: red 31 and 0 as the ends, in this order or the other, and an alpha of 8 or 128.
        [TestMethod]
        [DataRow(SurfacePixelFormat.PFID_DXT3, 7u, false, new byte[] { 170, 0, 0, 136 })]
        [DataRow(SurfacePixelFormat.PFID_DXT3, 6u, false, new byte[] { 170, 0, 0, 136 })]
        [DataRow(SurfacePixelFormat.PFID_DXT3, 6u, true, new byte[] { 128, 0, 0, 136 })]
        [DataRow(SurfacePixelFormat.PFID_DXT2, 7u, false, new byte[] { 170, 0, 0, 136 })]
        [DataRow(SurfacePixelFormat.PFID_DXT2, 6u, false, new byte[] { 255, 0, 0, 136 })]
        [DataRow(SurfacePixelFormat.PFID_DXT2, 6u, true, new byte[] { 239, 0, 0, 136 })]
        [DataRow(SurfacePixelFormat.PFID_DXT5, 6u, true, new byte[] { 128, 0, 0, 128 })]
        [DataRow(SurfacePixelFormat.PFID_DXT4, 6u, true, new byte[] { 254, 0, 0, 128 })]
        public void TextureDecoder_ConvertsInterfaceImagesAsD3DX(SurfacePixelFormat format, uint category, bool lesserFirst, byte[] expected)
        {
            byte[] alpha = format is SurfacePixelFormat.PFID_DXT2 or SurfacePixelFormat.PFID_DXT3
                ? [0x88, 0x88, 0x88, 0x88, 0x88, 0x88, 0x88, 0x88]
                : [128, 0, 0, 0, 0, 0, 0, 0];
            byte[] ends = lesserFirst ? [0, 0, 0, 0xF8] : [0, 0xF8, 0, 0];
            var texture = new Texture { Width = 1, Height = 1, DataCategory = category, Format = format, SourceData = [.. alpha, .. ends, 0xAA, 0xAA, 0xAA, 0xAA] };

            CollectionAssert.AreEqual(expected, TextureDecoder.ToRgba(texture));
        }

        [TestMethod]
        [DataRow(true, 30)]
        [DataRow(false, 1)]
        public void SetOmega_TurnsAStaticObjectByStepsAndOthersByTime(bool isStatic, int turnsInASecond)
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not found in workspace.");

            if (DatManager.PortalDat == null || DatManager.CellDat == null)
                DatManager.Initialize(dats, true);

            // its animation turns it by -0.0268 about Z
            var visual = new AnimatedObject(0x02000490) { IsDatStatic = isStatic };
            visual.Update(0.1);
            var before = visual.WorldOrientation;
            for (var i = 0; i < 100; i++)
                visual.Update(0.01);

            var turned = visual.WorldOrientation * Quaternion.Inverse(before);
            Assert.AreEqual(-0.026797784f * turnsInASecond, 2f * MathF.Atan2(turned.Z, turned.W), 1e-3f);
        }

        [TestMethod]
        public void TheDrawSphere_ReachesPartsFarFromTheObject()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not found in workspace.");

            if (DatManager.PortalDat == null || DatManager.CellDat == null)
                DatManager.Initialize(dats, true);

            // its animation holds both parts 12 m out and turns the object, so that they circle it
            var visual = new AnimatedObject(0x02000494) { IsDatStatic = true };
            visual.Update(0.1);

            Assert.IsTrue(visual.GetDrawSphere(Vector3.Zero).Radius > 11f);
        }

        [TestMethod]
        public void AScriptsHooksThatChangeTheObject_AreTold()
        {
            var script = new PhysicsScript();
            foreach (var hook in new[] { AnimationHookType.SetOmega, AnimationHookType.Scale, AnimationHookType.Ethereal, AnimationHookType.NoDraw })
                script.ScriptData.Add(new PhysicsScriptData { Hook = ReadHook(hook, AnimationHookDir.Both, w => w.Write(new byte[12])) });

            var told = new List<AnimationHookType>();
            var runner = new PhysicsScriptRunner(_ => script) { ObjectHookTriggered = hook => told.Add(hook.HookType) };
            runner.QueueScript(1);
            runner.Update(0.1, Vector3.Zero, Quaternion.Identity);

            CollectionAssert.AreEqual(new[] { AnimationHookType.SetOmega, AnimationHookType.Scale, AnimationHookType.Ethereal }, told);
        }

        [TestMethod]
        public void TextureDecoder_P8UsesExpandedPaletteDirectlyAndClipMapZeroesFullArgb()
        {
            // Retail Palette::InitLoad (0x53EDC0) expands 256-entry palettes to 2048; ImgTex::CopyIntoData (0x53F9C0) indexes P8 bytes directly and zeroes full ARGB for clipMap indices < 8.
            var pal256 = new uint[256];
            pal256[0] = 0xFFFF00FFu;
            pal256[1] = 0xFF00FF00u; // expands to indices 8..15 -> raw P8 byte 10 hits index 10 = green

            var tex = MakeP8Texture(2, 1, new byte[] { 1, 10 });
            var rgba = TextureDecoder.ToRgba(tex, paletteId: null, paletteOverride: pal256, clipMap: true);

            // Pixel 0 (index 1 < 8 on clipMap): full ARGB zeroed (0, 0, 0, 0) to prevent halo bleed.
            Assert.AreEqual((byte)0, rgba[0]);
            Assert.AreEqual((byte)0, rgba[1]);
            Assert.AreEqual((byte)0, rgba[2]);
            Assert.AreEqual((byte)0, rgba[3]);

            // Pixel 1 (index 10): expanded pal256[10] == pal256[1] == green (0, 255, 0, 255).
            Assert.AreEqual((byte)0, rgba[4]);
            Assert.AreEqual((byte)255, rgba[5]);
            Assert.AreEqual((byte)0, rgba[6]);
            Assert.AreEqual((byte)255, rgba[7]);
        }

        [TestMethod]
        public void AnimSequencer_NonCyclicHoldsLastFrameAndFadeInClearsNoDraw()
        {
            var placement = new List<Frame> { new Frame(new Vector3(99f, 0f, 0f), Quaternion.Identity) };
            var frames = new List<AnimationFrame>
            {
                MakeFrame(new Vector3(1f, 0f, 0f)),
                MakeFrame(new Vector3(2f, 0f, 0f)),
                MakeFrame(new Vector3(3f, 0f, 0f))
            };

            var seq = new AnimSequencer();
            seq.SetPlacementFrames(placement);
            seq.Append(new AnimSequenceNode(0x03000010u, frames, null, 0, 2, 10f, cyclic: false));
            seq.Update(1.0);

            Assert.IsFalse(seq.IsPlaying);
            var held = seq.GetCurrentFrames();
            Assert.IsNotNull(held);
            // Must hold frame 2 (x = 3), not snap back to placement (x = 99).
            Assert.AreEqual(3f, held[0].Origin.X, 1e-4f);

            // TransparentHook instantaneous hide sets NoDraw, and subsequent fade-in clears NoDraw.
            seq.Hooks.Apply(ReadHook(AnimationHookType.Transparent, AnimationHookDir.Both, w =>
            {
                w.Write(1f);
                w.Write(1f);
                w.Write(0f);
            }));
            Assert.IsTrue(seq.Hooks.NoDraw);
            seq.Hooks.Apply(ReadHook(AnimationHookType.Transparent, AnimationHookDir.Both, w =>
            {
                w.Write(1f);
                w.Write(0f);
                w.Write(0.5f);
            }));
            seq.Hooks.Advance(0.1f);
            Assert.IsFalse(seq.Hooks.NoDraw);
        }

        [TestMethod]
        public void MotionController_StanceChangeQueuesStyleTransitionLink()
        {
            var table = BuildStyleTransitionTable();
            var seq = new AnimSequencer();
            var fakeAnim = new Animation { PartFrames = new List<AnimationFrame> { MakeFrame(Vector3.Zero), MakeFrame(Vector3.UnitY) } };
            var motion = new MotionController(table, seq, _ => fakeAnim);

            motion.ApplyInterpretedState(MotionStance.NonCombat, MotionCommand.Ready);
            motion.ApplyInterpretedState(MotionStance.SwordCombat, MotionCommand.Ready);

            // Queue must contain the non-cyclic draw-sword style transition link followed by the SwordCombat Ready cycle.
            Assert.AreEqual(2, seq.QueueCount);
            Assert.AreEqual(MotionStance.SwordCombat, motion.CurrentStance);
        }

        [TestMethod]
        public void ParticleEmitter_UsesHwGfxObjIdOnlyAndEmitsOncePerObjectUpdate()
        {
            var swOnly = MakeEmitterInfo(hwGfxId: 0u, swGfxId: 0x01000001u, birthrate: 0.1, initial: 0, max: 10, total: 10);
            var swEmitter = new ParticleEmitter(swOnly, nextRandom: () => 0.5);
            Assert.AreEqual(0u, swEmitter.GfxObjId);

            var hwInfo = MakeEmitterInfo(hwGfxId: 0x01000002u, swGfxId: 0x01000001u, birthrate: 0.1, initial: 0, max: 10, total: 10);
            var hwEmitter = new ParticleEmitter(hwInfo, nextRandom: () => 0.5);
            Assert.AreEqual(0x01000002u, hwEmitter.GfxObjId);

            // retail: a long frame is cut into object updates of 0.2 s, with one birth at most in each
            hwEmitter.Update(0.35, Vector3.Zero, Quaternion.Identity);
            Assert.AreEqual(2, hwEmitter.Particles.Count);
            Assert.IsTrue(hwEmitter.Particles[0].BirthTime < hwEmitter.Particles[1].BirthTime);

            // A birthrate faster than the 30 updates a second doesn't add particles, whatever the frame rate.
            var fast = new ParticleEmitter(MakeCustomEmitterInfo(ParticleType.Still, birthrate: 0.001, initial: 0, max: 500, total: 0, totalSeconds: 0.0, lifespan: 100.0, lifespanRand: 0.0, a: Vector3.Zero, c: Vector3.Zero), nextRandom: () => 0.5);
            for (var i = 0; i < 1000; i++)
                fast.Update(0.001, Vector3.Zero, Quaternion.Identity);
            Assert.IsTrue(fast.Particles.Count is >= 27 and <= 30, $"{fast.Particles.Count} in a second");
        }

        [TestMethod]
        public void ParticleEmitter_LifespanTypeBitsAndOffsetDirAreRetails()
        {
            var info = MakeCustomEmitterInfo(ParticleType.Still, birthrate: 0.1, initial: 1, max: 5, total: 0, totalSeconds: 0.0, lifespan: 0.0, lifespanRand: 0.0, a: Vector3.Zero, c: Vector3.Zero);
            info.EmitterType = EmitterType.BirthratePerSec | EmitterType.BirthratePerMeter;
            info.FinalTrans = 1f;
            info.OffsetDir = new Vector3(2f, 0f, 0f);
            info.MinOffset = info.MaxOffset = 1f;
            var emitter = new ParticleEmitter(info, nextRandom: () => 0.75);

            emitter.Update(0.01, Vector3.Zero, Quaternion.Identity);
            var particle = emitter.Particles[0];
            Assert.AreEqual(0.0, particle.Lifespan);
            Assert.AreEqual(1f, particle.CurrentTrans, "A particle without a lifespan is born at its end.");
            var offset = Vector3.Normalize(new Vector3(-1.5f, 0.5f, 0.5f));
            Assert.AreEqual(0f, Vector3.Distance(offset, particle.WorldOrigin), 1e-4f, $"{particle.WorldOrigin}");

            // a type with both bits emits by time
            emitter.Update(0.2, Vector3.Zero, Quaternion.Identity);
            Assert.AreEqual(1, emitter.Particles.Count);
            Assert.IsTrue(emitter.Particles[0].BirthTime > 0.0);
        }

        [TestMethod]
        public void ParticleEmitter_HookOffsetBelongsToTheParticle()
        {
            // The offset is turned by the parent once, at the birth, and an Implode particle's swing starts from it.
            var quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);
            var info = MakeCustomEmitterInfo(ParticleType.Implode, birthrate: 1.0, initial: 1, max: 1, total: 1, totalSeconds: 0.0, lifespan: 5.0, lifespanRand: 0.0, a: Vector3.Zero, c: new Vector3(2f, 2f, 2f));
            var emitter = new ParticleEmitter(info, localOffset: new Vector3(1f, 0f, 0f), nextRandom: () => 0.5);
            emitter.Update(0.01, Vector3.Zero, quarter);
            var particle = emitter.Particles[0];
            Assert.AreEqual(0f, Vector3.Distance(new Vector3(0f, 4f, 0f), particle.WorldOrigin), 1e-4f, $"{particle.WorldOrigin}");
            Assert.AreEqual(Quaternion.Identity, particle.WorldOrientation, "Only the rotating kinds take the parent's orientation.");

            emitter.Update(0.01, Vector3.Zero, Quaternion.Identity);
            Assert.AreEqual(0f, Vector3.Distance(new Vector3(0f, 4f, 0f), emitter.Particles[0].WorldOrigin), 1e-4f);
        }

        [TestMethod]
        public void TryGetClothingBase_OtherShapesTakeTheirRacesFirst()
        {
            var table = new ACE.DatLoader.FileTypes.ClothingTable();
            var human = new ACE.DatLoader.Entity.ClothingBaseEffect();
            table.ClothingBaseEffects[0x02000001u] = human;

            Assert.IsTrue(AppearanceSpec.TryGetClothingBase(table, 0x02001AA3u, out var found));
            Assert.AreSame(human, found);
            Assert.IsFalse(AppearanceSpec.TryGetClothingBase(table, 0x0200004Eu, out _));
        }

        [TestMethod]
        public void VisualHookState_AWholeObjectLuminosityReplacesAPartsOwn()
        {
            static AnimationHook Luminous(float start, float end, float time) =>
                ReadHook(AnimationHookType.Luminous, AnimationHookDir.Both, w => { w.Write(start); w.Write(end); w.Write(time); });
            static AnimationHook LuminousPart(uint part, float start, float end, float time) =>
                ReadHook(AnimationHookType.LuminousPart, AnimationHookDir.Both, w => { w.Write(part); w.Write(start); w.Write(end); w.Write(time); });

            var hooks = new VisualHookState();
            Assert.IsNull(hooks.GetPartLuminosity(2));
            hooks.Apply(LuminousPart(2u, 0f, 0.3f, 0f));
            Assert.AreEqual(0.3f, hooks.GetPartLuminosity(2));
            Assert.IsNull(hooks.GetPartLuminosity(0));

            hooks.Apply(Luminous(0f, 0.8f, 0f));
            Assert.AreEqual(0.8f, hooks.GetPartLuminosity(2));
        }

        [TestMethod]
        public void VisualHookState_LastWriteToAPartWins()
        {
            static AnimationHook Transparent(float start, float end, float time) =>
                ReadHook(AnimationHookType.Transparent, AnimationHookDir.Both, w => { w.Write(start); w.Write(end); w.Write(time); });
            static AnimationHook TransparentPart(uint part, float start, float end, float time) =>
                ReadHook(AnimationHookType.TransparentPart, AnimationHookDir.Both, w => { w.Write(part); w.Write(start); w.Write(end); w.Write(time); });

            var hooks = new VisualHookState();
            hooks.Apply(Transparent(0f, 0.8f, 0f));
            hooks.Apply(TransparentPart(2u, 0f, 0.3f, 0f));
            Assert.AreEqual(0.8f, hooks.GetPartTranslucency(0));
            Assert.AreEqual(0.3f, hooks.GetPartTranslucency(2));

            hooks.Apply(Transparent(0f, 0.5f, 0f));
            Assert.AreEqual(0.5f, hooks.GetPartTranslucency(2));

            // Any translucency but 1 shows what NoDraw hid.
            hooks.SetNoDraw(true);
            hooks.Apply(TransparentPart(2u, 0f, 0.5f, 0f));
            Assert.IsTrue(hooks.IsPartHidden(0));
            Assert.IsFalse(hooks.IsPartHidden(2));

            // The description's translucency is the least a whole-object hook can set.
            hooks.OriginalTranslucency = 0.4f;
            hooks.Apply(Transparent(1f, 0f, 1f));
            hooks.Advance(2f);
            Assert.AreEqual(0.4f, hooks.GetPartTranslucency(0));
            Assert.IsFalse(hooks.IsPartHidden(0));

            hooks.IsCloaked = true;
            hooks.Apply(Transparent(0f, 1f, 0f));
            Assert.IsFalse(hooks.IsPartHidden(0));
        }

        [TestMethod]
        public void PhysicsScriptRunner_WaitingCallHoldsUpNothing()
        {
            var fired = new List<uint>();
            var ambient = new PhysicsScript { ScriptData = new List<PhysicsScriptData>
            {
                new PhysicsScriptData { StartTime = 0.0, Hook = ReadHook(AnimationHookType.CallPES, AnimationHookDir.Both, w => { w.Write(3u); w.Write(900f); }) }
            } };
            var effect = MakeSoundScript((0.0, 0x0A000001u));
            var called = MakeSoundScript((0.0, 0x0A000003u));
            var runner = new PhysicsScriptRunner(loadScript: id => id == 1u ? ambient : id == 3u ? called : effect);
            runner.SoundTriggered = (id, _) => fired.Add(id);

            runner.QueueScript(1u);
            runner.Update(0.01, Vector3.Zero, Quaternion.Identity);
            runner.QueueScript(2u);
            runner.Update(0.01, Vector3.Zero, Quaternion.Identity);
            Assert.AreEqual(1, fired.Count(id => id == 0x0A000001u));

            // The wait of an attached object's call isn't ended.
            fired.Clear();
            runner.QueueScript(1u);
            runner.Update(0.01, Vector3.Zero, Quaternion.Identity, attached: true);
            runner.Update(1000.0, Vector3.Zero, Quaternion.Identity, attached: true);
            Assert.AreEqual(0, fired.Count);
            runner.Update(0.01, Vector3.Zero, Quaternion.Identity);
            Assert.IsTrue(fired.Contains(0x0A000003u));
        }

        [TestMethod]
        public void PhysicsScriptRunner_AttachesPartIndexEmitterToPartPose()
        {
            var emitterInfo = MakeEmitterInfo(hwGfxId: 0x01000005u, swGfxId: 0u, birthrate: 0.1, initial: 1, max: 4, total: 4);
            var script = MakeParticleScript(emitterInfoId: 0x32000001u, emitterId: 7u, partIndex: 2u);
            var runner = new PhysicsScriptRunner(
                loadScript: id => id == 0x33000001u ? script : null,
                loadEmitterInfo: id => id == 0x32000001u ? emitterInfo : null);

            Assert.IsTrue(runner.QueueScript(0x33000001u));
            var part2Pos = new Vector3(10f, 20f, 30f);
            runner.Update(0.05, Vector3.Zero, Quaternion.Identity, indoor: false, cellId: 0,
                getPartPose: idx => idx == 2 ? (part2Pos, Quaternion.Identity) : null);

            Assert.AreEqual(1, runner.Emitters.Count);
            Assert.AreEqual(2, runner.Emitters[0].PartIndex);
            Assert.AreEqual(1, runner.Emitters[0].Particles.Count);
            Assert.AreEqual(part2Pos, runner.Emitters[0].Particles[0].WorldOrigin);
        }

        [TestMethod]
        public void PhysicsScriptRunner_EmitterOnLandOutOfViewIsDegraded()
        {
            var emitterInfo = MakeEmitterInfo(hwGfxId: 0x01000005u, swGfxId: 0u, birthrate: 0.1, initial: 1, max: 4, total: 4);
            var script = MakeParticleScript(emitterInfoId: 0x32000001u, emitterId: 7u, partIndex: 0u);
            var runner = new PhysicsScriptRunner(loadScript: _ => script, loadEmitterInfo: _ => emitterInfo);
            runner.QueueScript(0x33000001u);

            runner.Update(0.05, Vector3.Zero, Quaternion.Identity, landInView: _ => false);
            Assert.IsTrue(runner.Emitters[0].DegradedOut);

            // an indoor cell is always in view
            runner.Update(0.05, Vector3.Zero, Quaternion.Identity, indoor: true, landInView: _ => false);
            Assert.IsFalse(runner.Emitters[0].DegradedOut);
        }

        [TestMethod]
        public void ObjectBuilder_CollectsRealStaticScriptsAndDefaultPlacementIsDefault()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not found in workspace.");

            if (DatManager.PortalDat == null || DatManager.CellDat == null)
                DatManager.Initialize(dats, true);

            // Standing town portal setup 0x020001B3 carries a DefaultScript in EoR portal.dat.
            if (DatManager.PortalDat.AllFiles.ContainsKey(0x020001B3u))
            {
                var portalObj = new AnimatedObject(0x020001B3u);
                portalObj.Update(0.05);
                Assert.IsNotNull(portalObj.ScriptRunner);
                Assert.IsTrue(portalObj.ScriptRunner.IsActive, "Expected portal DefaultScript to be active.");
            }

            // The chicken's setup has a motion table, which a server's description without one takes away.
            if (DatManager.PortalDat.AllFiles.ContainsKey(0x02000177u) && DatManager.PortalDat.ReadFromDat<SetupModel>(0x02000177u).DefaultMotionTable != 0)
            {
                Assert.IsNotNull(new AnimatedObject(0x02000177u).Motion);
                Assert.IsNull(new AnimatedObject(0x02000177u, motionTableId: 0).Motion);
            }

            // Flaming Scimitar (0x0200053B) has distinct Default (0) vs Resting (0x65) placement frames and a DefaultScript.
            if (DatManager.PortalDat.AllFiles.ContainsKey(0x0200053Bu))
            {
                var setup = DatManager.PortalDat.ReadFromDat<SetupModel>(0x0200053Bu);
                var sword = new AnimatedObject(0x0200053Bu);
                var frames = sword.Sequencer.GetCurrentFrames();
                Assert.IsNotNull(frames);
                if (setup.PlacementFrames.TryGetValue((int)Placement.Default, out var defaultPlacement) && defaultPlacement.AnimFrame.Frames.Count > 0)
                    Assert.AreEqual(defaultPlacement.AnimFrame.Frames[0].Orientation, frames[0].Orientation);
            }
        }

        [TestMethod]
        public void ObjectBuilder_StaticScriptCarriesThePartsItsTextureVelocityScrolls()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not found in workspace.");

            if (DatManager.PortalDat == null || DatManager.CellDat == null)
                DatManager.Initialize(dats, true);

            // Landblock 0x2C30 has three static setups whose DefaultScript scrolls their texture.
            var placements = new ObjectBuilder(new TerrainBuilder()).BuildBlockPayload(0x2C, 0x30).StaticScripts.Where(p => p.ScriptId == 0x3300135Du).ToList();
            Assert.IsTrue(placements.Count > 0);
            CollectionAssert.AreEqual(new[] { 0x01004D3Cu }, placements[0].PartGfxIds);

            var runner = new PhysicsScriptRunner();
            Assert.IsTrue(runner.QueueScript(placements[0].ScriptId));
            runner.Update(10, placements[0].Origin, placements[0].Orientation);
            Assert.IsTrue(runner.Hooks.NewTexVelocities.Count > 0);
        }

        [TestMethod]
        public void ObjectBuilder_AStaticItsDefaultScriptScalesIsAnObjectOfItsOwn()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not found in workspace.");

            if (DatManager.PortalDat == null || DatManager.CellDat == null)
                DatManager.Initialize(dats, true);

            // The one placed static whose DefaultScript has a scale hook.
            var cell = new ObjectBuilder(new TerrainBuilder()).BuildIndoorScene(0x5655010Du).Cells[0x5655010Du];
            var scaled = cell.AnimatedObjects.Single(a => a.SetupId == 0x0200161Au);
            scaled.Update(0.1);
            Assert.AreEqual(2f, scaled.EffectiveScale);
        }

        [TestMethod]
        public void HiddenAndUnHideScripts_HideAndShowAPlayer()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not found in workspace.");

            if (DatManager.PortalDat == null || DatManager.CellDat == null)
                DatManager.Initialize(dats, true);

            var player = new AnimatedObject(0x02000001u) { ScriptTableId = 0x34000004u };
            Assert.IsTrue(player.QueueScriptFromTable(PlayScript.Hidden, 1f));
            player.Update(0.05);
            Assert.IsTrue(player.EffectiveNoDraw);
            Assert.IsTrue(player.ScriptRunner.Emitters.Count > 0, "The hidden player shows its effect.");

            Assert.IsTrue(player.QueueScriptFromTable(PlayScript.UnHide, 1f));
            for (var i = 0; i < 40; i++)
                player.Update(0.05);
            Assert.IsFalse(player.EffectiveNoDraw);
            Assert.AreEqual(0f, player.Sequencer.Hooks.GetPartTranslucency(0));
        }

        [TestMethod]
        public void ParticleEmitter_PersistentSingleParticleLamppostNeverFlickersDark()
        {
            // Exact Holtburg lamppost glow emitter (0x32000829): persistent, MaxParticles=1, InitialParticles=0, Birthrate=1/30 s, Lifespan=1.0 +- 0.0.
            var info = MakeCustomEmitterInfo(ParticleType.Still, birthrate: 1.0 / 30.0, initial: 0, max: 1, total: 0, totalSeconds: 0.0, lifespan: 1.0, lifespanRand: 0.0, a: Vector3.Zero, c: Vector3.Zero);
            var emitter = new ParticleEmitter(info, nextRandom: () => 0.5);

            var spawned = false;
            var darkFramesAfterSpawn = 0;
            const double Dt = 1.0 / 60.0;
            for (var frame = 0; frame < 240; frame++)
            {
                emitter.Update(Dt, Vector3.Zero, Quaternion.Identity, shouldDraw: true);
                if (emitter.Particles.Count > 0)
                    spawned = true;
                else if (spawned)
                    darkFramesAfterSpawn++;
            }

            Assert.IsTrue(spawned, "Lamppost glow particle never spawned.");
            Assert.AreEqual(0, darkFramesAfterSpawn, "Single-particle persistent glow emitter must respawn on the same frame the prior particle expires (zero dark frames).");
        }

        [TestMethod]
        public void ParticleEmitter_ZeroBirthrateEmitsAndExplodeZeroCDoesNotShootUp()
        {
            var zeroBrInfo = MakeCustomEmitterInfo(ParticleType.Still, birthrate: 0.0, initial: 0, max: 1, total: 0, totalSeconds: 0.0, lifespan: 0.05, lifespanRand: 0.0, a: Vector3.Zero, c: Vector3.Zero);
            var zeroBr = new ParticleEmitter(zeroBrInfo, nextRandom: () => 0.5);
            zeroBr.Update(0.04, Vector3.Zero, Quaternion.Identity);
            Assert.AreEqual(1, zeroBr.Particles.Count, "Birthrate == 0.0 emits in every object update.");

            var explodeInfo = MakeCustomEmitterInfo(ParticleType.Explode, birthrate: 0.1, initial: 1, max: 1, total: 1, totalSeconds: 0.0, lifespan: 2.0, lifespanRand: 0.0, a: new Vector3(10f, 0f, 0f), c: Vector3.Zero);
            var explode = new ParticleEmitter(explodeInfo, nextRandom: () => 0.5);
            explode.Update(0.5, Vector3.Zero, Quaternion.Identity);
            Assert.AreEqual(1, explode.Particles.Count);
            Assert.AreEqual(0f, explode.Particles[0].WorldOrigin.Z, 1e-4f, "Explode with zero C must not shoot along +Z.");
        }

        [TestMethod]
        public void AnimSequencer_MultiAnimCyclicLoopsTailOnly_AndTextureVelocityOfAllPartsReplacesThePartOnes()
        {
            var seq = new AnimSequencer();
            var leadFrames = new List<AnimationFrame> { MakeFrame(new Vector3(1f, 0f, 0f)), MakeFrame(new Vector3(2f, 0f, 0f)) };
            var tailFrames = new List<AnimationFrame> { MakeFrame(new Vector3(10f, 0f, 0f)), MakeFrame(new Vector3(20f, 0f, 0f)) };
            seq.Append(new AnimSequenceNode(0x03000001u, leadFrames, Array.Empty<Frame>(), 0, 1, 10f, cyclic: false));
            seq.Append(new AnimSequenceNode(0x03000002u, tailFrames, Array.Empty<Frame>(), 0, 1, 10f, cyclic: true));

            // Advance past lead (0.2s) + 3 tail cycles (0.6s); must remain inside tailFrames, never looping leadFrames.
            for (var i = 0; i < 16; i++)
                seq.Update(0.05);
            var pos = seq.GetCurrentFrames()[0].Origin.X;
            Assert.IsTrue(pos >= 10f, $"Expected tail cycle frames (>= 10), got {pos}.");

            seq.Hooks.NewTexVelocities[0] = Vector2.One;
            seq.Hooks.Apply(ReadHook(AnimationHookType.TextureVelocity, AnimationHookDir.Both, w => { w.Write(-2.0f); w.Write(-3.5f); }));
            Assert.AreEqual(1, seq.Hooks.NewTexVelocities.Count);
            Assert.AreEqual(new Vector2(-2f, -3.5f), seq.Hooks.NewTexVelocities[VisualHookState.AllParts]);
        }

        [TestMethod]
        public void AppearanceSpec_SubpaletteSupercedesDiscardsPartialAfterFull()
        {
            var basePal = new uint[256];
            var fullPal = new uint[256];
            var partialPal = new uint[256];
            Array.Fill(basePal, 0xFF111111u);
            Array.Fill(fullPal, 0xFF222222u);
            Array.Fill(partialPal, 0xFF333333u);

            var result = AppearanceSpec.CompositePalette(
                basePal,
                new[]
                {
                    new SubPaletteSpec(1u, 0, 2048),
                    new SubPaletteSpec(2u, 0, 64)
                },
                id => id == 1u ? fullPal : partialPal);

            Assert.AreEqual(0xFF222222u, result[0], "Partial subpalette after a full 2048-entry subpalette must be discarded (retail Subpalette::supercedes).");
        }

        [TestMethod]
        public void PhysicsScriptRunner_FifoOrderAndTailChainsScripts()
        {
            var fired = new List<uint>();
            var s1 = MakeSoundScript((0.0, 0x0A000001u), (0.5, 0x0A000002u));
            var s2 = MakeSoundScript((0.0, 0x0A000003u));
            var runner = new PhysicsScriptRunner(loadScript: id => id == 1u ? s1 : s2);
            runner.SoundTriggered = (id, _) => fired.Add(id);

            runner.QueueScript(1u);
            runner.QueueScript(2u); // Starts when s1 has played its last hook, at 0.5.

            runner.Update(0.25, Vector3.Zero, Quaternion.Identity);
            CollectionAssert.AreEqual(new[] { 0x0A000001u }, fired, "The second script must wait for first script's tail.");

            runner.Update(0.30, Vector3.Zero, Quaternion.Identity);
            CollectionAssert.AreEqual(new[] { 0x0A000001u, 0x0A000002u, 0x0A000003u }, fired, "Co-due scripts must fire in strict FIFO order.");
        }

        private static PhysicsScript MakeSoundScript(params (double Time, uint SoundId)[] entries)
        {
            var script = new PhysicsScript { ScriptData = new List<PhysicsScriptData>() };
            foreach (var (t, soundId) in entries)
                script.ScriptData.Add(new PhysicsScriptData
                {
                    StartTime = t,
                    Hook = ReadHook(AnimationHookType.Sound, AnimationHookDir.Both, w => w.Write(soundId))
                });
            return script;
        }

        private static ParticleEmitterInfo MakeCustomEmitterInfo(ParticleType particleType, double birthrate, int initial, int max, int total, double totalSeconds, double lifespan, double lifespanRand, Vector3 a, Vector3 c)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write(0x32000829u); w.Write(0u);
                w.Write((int)EmitterType.BirthratePerSec); w.Write((int)particleType);
                w.Write(0u); w.Write(0x010016FDu);
                w.Write(birthrate);
                w.Write(max); w.Write(initial); w.Write(total);
                w.Write(totalSeconds);
                w.Write(lifespan); w.Write(lifespanRand);
                w.Write(0f); w.Write(0f); w.Write(0f); w.Write(0f); w.Write(0f);
                w.Write(a.X); w.Write(a.Y); w.Write(a.Z); w.Write(1f); w.Write(1f);
                w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f); w.Write(1f);
                w.Write(c.X); w.Write(c.Y); w.Write(c.Z); w.Write(1f); w.Write(1f);
                w.Write(1f); w.Write(1f); w.Write(0f);
                w.Write(0f); w.Write(0f); w.Write(0f);
                w.Write(0);
            }
            ms.Position = 0;
            using var r = new BinaryReader(ms);
            var info = new ParticleEmitterInfo();
            info.Unpack(r);
            return info;
        }

        private static Texture MakeP8Texture(int width, int height, byte[] indices)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write(0x06000001u); // Id
                w.Write(0u);          // Unknown
                w.Write(width);
                w.Write(height);
                w.Write((uint)SurfacePixelFormat.PFID_P8);
                w.Write(indices.Length);
                w.Write(indices);
                w.Write(0u);          // DefaultPaletteId
            }
            ms.Position = 0;
            using var r = new BinaryReader(ms);
            var tex = new Texture();
            tex.Unpack(r);
            return tex;
        }

        private static AnimationFrame MakeFrame(Vector3 origin) => new AnimationFrame
        {
            Frames = new List<Frame> { new Frame(origin, Quaternion.Identity) },
            Hooks = new List<AnimationHook>()
        };

        private static AnimationHook ReadHook(AnimationHookType type, AnimationHookDir dir, Action<BinaryWriter> writePayload)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write((uint)type);
                w.Write((int)dir);
                writePayload(w);
            }
            ms.Position = 0;
            using var r = new BinaryReader(ms);
            return AnimationHook.ReadHook(r);
        }

        private static ParticleEmitterInfo MakeEmitterInfo(uint hwGfxId, uint swGfxId, double birthrate, int initial, int max, int total)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write(0x32000001u);
                w.Write(0u); // Unknown
                w.Write((uint)EmitterType.BirthratePerSec);
                w.Write((uint)ParticleType.Still);
                w.Write(swGfxId);
                w.Write(hwGfxId);
                w.Write(birthrate);
                w.Write(max);
                w.Write(initial);
                w.Write(total);
                w.Write(10.0); // TotalSeconds
                w.Write(5.0);  // LifespanRand
                w.Write(5.0);  // Lifespan
                w.Write(0u);   // SortingSphere
                w.Write(0f); w.Write(0f); w.Write(0f); // OffsetDir
                w.Write(0f); w.Write(0f); // Min/MaxOffset
                w.Write(0f); w.Write(0f); w.Write(0f); // A
                w.Write(0f); w.Write(0f); // Min/MaxA
                w.Write(0f); w.Write(0f); w.Write(0f); // B
                w.Write(0f); w.Write(0f); // Min/MaxB
                w.Write(0f); w.Write(0f); w.Write(0f); // C
                w.Write(0f); w.Write(0f); // Min/MaxC
                w.Write(1f); w.Write(1f); // Start/FinalScale
                w.Write(0f); w.Write(0f); // Start/FinalTrans
                w.Write(0f);              // ScaleRand
                w.Write(0f);              // TransRand
                w.Write(0u);              // IsParentLocal
            }
            ms.Position = 0;
            using var r = new BinaryReader(ms);
            var info = new ParticleEmitterInfo();
            info.Unpack(r);
            return info;
        }

        private static PhysicsScript MakeParticleScript(uint emitterInfoId, uint emitterId, uint partIndex)
        {
            var hook = ReadHook(AnimationHookType.CreateParticle, AnimationHookDir.Both, w =>
            {
                w.Write(emitterInfoId);
                w.Write(partIndex);
                // Frame: Origin (3 floats) + Orientation (W, X, Y, Z)
                w.Write(0f); w.Write(0f); w.Write(0f);
                w.Write(1f); w.Write(0f); w.Write(0f); w.Write(0f);
                w.Write(emitterId);
            });
            return new PhysicsScript
            {
                ScriptData = new List<PhysicsScriptData>
                {
                    new PhysicsScriptData { StartTime = 0.0, Hook = hook }
                }
            };
        }

        private static MotionTable BuildStyleTransitionTable()
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write(0x09000002u); // Id
                w.Write((uint)MotionStance.NonCombat);
                w.Write(2u); // StyleDefaults
                w.Write((uint)MotionStance.NonCombat);
                w.Write((uint)MotionCommand.Ready);
                w.Write((uint)MotionStance.SwordCombat);
                w.Write((uint)MotionCommand.Ready);

                // Cycles: NonCombat Ready + SwordCombat Ready
                w.Write(2u);
                w.Write(MotionController.MotionKey(MotionStance.NonCombat, MotionCommand.Ready));
                WriteMotionData(w, 0x03000001u, 30f);
                w.Write(MotionController.MotionKey(MotionStance.SwordCombat, MotionCommand.Ready));
                WriteMotionData(w, 0x03000002u, 30f);

                // Modifiers: 0
                w.Write(0u);

                // Links: (NonCombat, Ready) -> SwordCombat
                w.Write(1u);
                w.Write(MotionController.MotionKey(MotionStance.NonCombat, MotionCommand.Ready));
                w.Write(1u);
                w.Write((uint)MotionStance.SwordCombat);
                WriteMotionData(w, 0x03000003u, 30f);
            }
            ms.Position = 0;
            using var r = new BinaryReader(ms);
            var table = new MotionTable();
            table.Unpack(r);
            return table;
        }

        private static void WriteMotionData(BinaryWriter w, uint animId, float framerate)
        {
            w.Write((byte)1); // NumAnims
            w.Write((byte)0); // Bitfield
            w.Write((byte)0); // Flags
            w.Write((byte)0); // AlignBoundary
            w.Write(animId);
            w.Write(0);
            w.Write(-1);
            w.Write(framerate);
        }

        [TestMethod]
        public void PhysicsScriptRunner_Batch6_ResolveGfxObjMaxDegradeDistance_FindsPortalDegrades()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("Retail DAT files not present.");

            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            if (DatManager.PortalDat == null)
                DatManager.Initialize(dats, true);

            // Find any GfxObj in PortalDat with a valid DIDDegrade chain and confirm ResolveGfxObjMaxDegradeDistance returns > 0.
            uint sampleGfx = 0;
            foreach (var fileId in DatManager.PortalDat.AllFiles.Keys)
                if ((fileId >> 24) == 0x01u)
                {
                    var gfx = DatManager.PortalDat.ReadFromDat<GfxObj>(fileId);
                    if (gfx != null && gfx.DIDDegrade != 0 && DatManager.PortalDat.AllFiles.ContainsKey(gfx.DIDDegrade))
                    {
                        var deg = DatManager.PortalDat.ReadFromDat<GfxObjDegradeInfo>(gfx.DIDDegrade);
                        if (deg?.Degrades != null && deg.Degrades.Count > 0 && deg.Degrades[0].MaxDist > 0f)
                        {
                            sampleGfx = fileId;
                            break;
                        }
                    }
                }

            Assert.AreNotEqual(0u, sampleGfx, "Expected at least one GfxObj with GfxObjDegradeInfo in PortalDat.");
            var dist = PhysicsScriptRunner.ResolveGfxObjMaxDegradeDistance(sampleGfx);
            Assert.IsTrue(dist > 0f, $"Expected positive degrade distance for GfxObj 0x{sampleGfx:X8}, got {dist}.");

            // Spawning an emitter referencing that GfxObj populates ParticleEmitter.DegradeDistance and culls when viewer is past it.
            var info = MakeEmitterInfo(sampleGfx, 0u, birthrate: 0.1, initial: 2, max: 5, total: 10);
            var script = MakeParticleScript(0x32000001u, 1u, 0u);
            var runner = new PhysicsScriptRunner(_ => script, _ => info);
            runner.QueueScript(0x33000001u);
            runner.Update(0.016, Vector3.Zero, Quaternion.Identity, viewerOrigin: new Vector3(dist + 50f, 0f, 0f), drawParticles: true);
            Assert.AreEqual(1, runner.Emitters.Count);
            Assert.AreEqual(dist, runner.Emitters[0].DegradeDistance, 1e-4f);
            Assert.IsTrue(runner.Emitters[0].DegradedOut, "Emitter beyond DegradeDistance must degrade out.");
        }

        [TestMethod]
        public void ItemIconComposite_SpellIcons_CompositePowerBackdropReversalAndCornerOverlay()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("EoR DAT files not found.");

            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            DatManager.Initialize(dats, loadCell: false);

            var spells = DatManager.PortalDat?.SpellTable?.Spells;
            Assert.IsNotNull(spells);

            uint selfSpellId = 0;
            uint fellowSpellId = 0;
            uint reversalSpellId = 0;
            foreach (var (id, sb) in spells)
            {
                if (sb.Icon == 0 || sb.Formula == null || sb.Formula.Count == 0)
                    continue;
                var bits = (uint)sb.Bitfield;
                if (selfSpellId == 0 && (bits & 0x08u) != 0 && (bits & 0x2000u) == 0)
                    selfSpellId = id;
                if (fellowSpellId == 0 && (bits & 0x2000u) != 0)
                    fellowSpellId = id;
                if (reversalSpellId == 0 && (bits & 0x10u) != 0)
                    reversalSpellId = id;
                if (selfSpellId != 0 && fellowSpellId != 0 && reversalSpellId != 0)
                    break;
            }

            Assert.AreNotEqual(0u, selfSpellId, "Expected a self-targeted spell in PortalDat.");
            Assert.AreNotEqual(0u, fellowSpellId, "Expected a fellowship spell in PortalDat.");
            Assert.AreNotEqual(0u, reversalSpellId, "Expected a reversal-flag spell in PortalDat.");

            var selfLayers = ItemIconComposite.ResolveSpellLayerIds(selfSpellId);
            Assert.AreNotEqual(0u, selfLayers.PowerBgId);
            Assert.AreNotEqual(0u, selfLayers.BaseIconId);
            Assert.AreNotEqual(0u, selfLayers.OverlayId);

            var fellowLayers = ItemIconComposite.ResolveSpellLayerIds(fellowSpellId);
            Assert.AreNotEqual(0u, fellowLayers.OverlayId);
            Assert.AreNotEqual(selfLayers.OverlayId, fellowLayers.OverlayId);

            var revLayers = ItemIconComposite.ResolveSpellLayerIds(reversalSpellId);
            Assert.AreNotEqual(0u, revLayers.ReversalId);

            var rendered = ItemIconComposite.RenderSpellFromDat(fellowSpellId);
            Assert.IsNotNull(rendered);
            Assert.AreEqual(32, rendered.Value.Width);
            Assert.AreEqual(32, rendered.Value.Height);
            Assert.AreEqual(32 * 32 * 4, rendered.Value.Data.Length);
        }

        [TestMethod]
        public void SoundTweakedHook_ForwardsItsVolume()
        {
            var hook = new SoundTweakedHook { SoundID = 0x0A000123u, Priority = 1f, Probability = 7.5f, Volume = 0.8f };
            var script = new PhysicsScript
            {
                ScriptData = new List<PhysicsScriptData> { new PhysicsScriptData { StartTime = 0.0, Hook = hook } }
            };
            float? capturedVolume = null;
            var runner = new PhysicsScriptRunner(loadScript: _ => script);
            runner.SoundTriggered = (_, volume) => capturedVolume = volume;
            runner.QueueScript(1u);
            runner.Update(0.05, Vector3.Zero, Quaternion.Identity);
            Assert.AreEqual(0.8f, capturedVolume);
        }

        private static string FindDatsFolder()
        {
            var dir = AppContext.BaseDirectory;
            for (var i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                var candidate = Path.Combine(dir, "Dats");
                if (File.Exists(Path.Combine(candidate, "client_portal.dat")) && File.Exists(Path.Combine(candidate, "client_cell_1.dat")))
                    return candidate;
                dir = Directory.GetParent(dir)?.FullName;
            }
            return null;
        }
    }
}
