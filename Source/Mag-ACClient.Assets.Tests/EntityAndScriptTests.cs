using System;
using System.Collections.Generic;
using System.IO;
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
        public void ParticleEmitter_UsesHwGfxObjIdOnlyAndEmitsMultiplePerTickOnLargeDt()
        {
            var swOnly = MakeEmitterInfo(hwGfxId: 0u, swGfxId: 0x01000001u, birthrate: 0.1, initial: 0, max: 10, total: 10);
            var swEmitter = new ParticleEmitter(swOnly, nextRandom: () => 0.5);
            Assert.AreEqual(0u, swEmitter.GfxObjId);

            var hwInfo = MakeEmitterInfo(hwGfxId: 0x01000002u, swGfxId: 0x01000001u, birthrate: 0.1, initial: 0, max: 10, total: 10);
            var hwEmitter = new ParticleEmitter(hwInfo, nextRandom: () => 0.5);
            Assert.AreEqual(0x01000002u, hwEmitter.GfxObjId);

            // Large single frame (0.35 s) at 0.1 s birthrate must emit 3 particles instead of dropping to 1.
            hwEmitter.Update(0.35, Vector3.Zero, Quaternion.Identity);
            Assert.AreEqual(3, hwEmitter.Particles.Count);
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
