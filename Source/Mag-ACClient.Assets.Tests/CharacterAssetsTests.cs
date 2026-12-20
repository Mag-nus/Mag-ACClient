using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

using Mag_ACClient.Assets;

namespace Mag_ACClient.Assets.Tests
{
    [TestClass]
    public class CharacterAssetsTests
    {
        [TestMethod]
        public void ExpandPalette_Replicates256EntryPaletteEightTimes()
        {
            var src = new uint[256];
            for (var i = 0; i < 256; i++)
                src[i] = 0xFF000000u | (uint)i;

            var expanded = AppearanceSpec.ExpandPalette(src);
            Assert.IsNotNull(expanded);
            Assert.AreEqual(2048, expanded.Length);
            Assert.AreEqual(src[0], expanded[0]);
            Assert.AreEqual(src[0], expanded[7]);
            Assert.AreEqual(src[1], expanded[8]);
            Assert.AreEqual(src[255], expanded[2047]);
        }

        [TestMethod]
        public void CompositePalette_AppliesSubPaletteAndRefusesOutOfRange()
        {
            var basePal = new uint[2048];
            for (var i = 0; i < 2048; i++)
                basePal[i] = 0xFF112233u;

            var redPal = new uint[2048];
            for (var i = 0; i < 2048; i++)
                redPal[i] = 0xFF000000u | (uint)i;

            var bluePal = new uint[2048];
            for (var i = 0; i < 2048; i++)
                bluePal[i] = 0xFF0000FFu;

            var subs = new[]
            {
                new SubPaletteSpec(0x04000001u, 16, 24),
                // Out of range (2040 + 16 > 2048): must be refused without mutating the palette.
                new SubPaletteSpec(0x04000002u, 2040, 16)
            };

            var result = AppearanceSpec.CompositePalette(basePal, subs, id => id == 0x04000001u ? redPal : bluePal);
            Assert.IsNotNull(result);
            Assert.AreEqual(0xFF112233u, result[15]);
            // Retail copies index-aligned src[offset..offset+count] into dst[offset..offset+count].
            Assert.AreEqual(0xFF000010u, result[16]);
            Assert.AreEqual(0xFF000027u, result[39]);
            Assert.AreEqual(0xFF112233u, result[40]);
            Assert.AreEqual(0xFF112233u, result[2040]);
            Assert.AreEqual(0xFF112233u, result[2047]);
        }

        [TestMethod]
        public void AnimSequencer_StepsForwardWrapsCyclicAndCarriesLeftover()
        {
            var frames = MakeFrames(4);
            var seq = new AnimSequencer();
            seq.Append(new AnimSequenceNode(0x03000001u, frames, null, 0, -1, 10f, cyclic: true));

            Assert.AreEqual(0, seq.CurrentFrameIndex);
            seq.Update(0.15); // frame 1.5
            Assert.AreEqual(1, seq.CurrentFrameIndex);
            seq.Update(0.30); // 1.5 + 3.0 = 4.5 -> wraps past 4.0 to 0.5
            Assert.AreEqual(0, seq.CurrentFrameIndex);
            Assert.AreEqual(0.5, seq.FrameNumber, 1e-4);
        }

        [TestMethod]
        public void AnimSequencer_NegativeFramerateStepsBackwardFromHighFrame()
        {
            var frames = MakeFrames(5);
            var seq = new AnimSequencer();
            seq.Append(new AnimSequenceNode(0x03000002u, frames, null, 1, 3, -10f, cyclic: false));

            // Starts at 3 + 1 - 0.0002 -> floors to 3.
            Assert.AreEqual(3, seq.CurrentFrameIndex);
            seq.Update(0.15); // ~3.9998 - 1.5 = 2.4998 -> frame 2
            Assert.AreEqual(2, seq.CurrentFrameIndex);
            seq.Update(0.5); // finishes and clamps to LowFrame = 1
            Assert.IsFalse(seq.IsPlaying);
            Assert.AreEqual(1.0, seq.FrameNumber, 1e-4);
        }

        [TestMethod]
        public void AnimSequencer_FiresDirectionalHooksOnFrameExit()
        {
            var frames = MakeFrames(3);
            frames[0].Hooks.Add(ReadHook(AnimationHookType.NoDraw, AnimationHookDir.Forward, w => w.Write(1u)));
            frames[1].Hooks.Add(ReadHook(AnimationHookType.Scale, AnimationHookDir.Backward, w => { w.Write(2f); w.Write(0f); }));
            frames[2].Hooks.Add(ReadHook(AnimationHookType.Scale, AnimationHookDir.Forward, w => { w.Write(3f); w.Write(0f); }));

            var seq = new AnimSequencer();
            seq.Append(new AnimSequenceNode(0x03000003u, frames, null, 0, 2, 10f, cyclic: false));

            seq.Update(0.5); // exits frame 0 and frame 1 forward, then exits node at HighFrame=2
            Assert.IsTrue(seq.Hooks.NoDraw);
            // Backward-only Scale hook on frame 1 and terminal HighFrame=2 hook must NOT fire on exit.
            Assert.AreEqual(1f, seq.Hooks.CurrentScale, 1e-5f);
        }

        [TestMethod]
        public void MotionController_ResolvesKeysCyclesLinksAndModifiers()
        {
            Assert.AreEqual(0x003D0003u, MotionController.MotionKey(MotionStance.NonCombat, MotionCommand.Ready));
            Assert.AreEqual(0x003E0005u, MotionController.MotionKey(MotionStance.SwordCombat, MotionCommand.WalkForward));

            var table = MakeMotionTable();
            var anim = MakeAnimation(4);
            var seq = new AnimSequencer();
            var controller = new MotionController(table, seq, _ => anim);

            Assert.AreEqual(MotionStance.NonCombat, controller.CurrentStance);
            Assert.AreEqual(MotionCommand.Ready, controller.CurrentForward);
            Assert.AreEqual(1, seq.QueueCount);

            controller.ApplyInterpretedState(MotionStance.NonCombat, MotionCommand.RunForward, 1.5f, MotionCommand.SideStepRight, 1f, MotionCommand.TurnRight, 2f);
            // Link (Ready -> RunForward) + Cycle (RunForward) = 2 nodes.
            Assert.AreEqual(2, seq.QueueCount);
            Assert.AreEqual(1f, controller.Velocity.X, 1e-4f);
            Assert.AreEqual(6f, controller.Velocity.Y, 1e-4f);
            Assert.AreEqual(2f, controller.Omega.Z, 1e-4f);

            // Same-sign speed change retimes without restarting queue.
            controller.ApplyInterpretedState(MotionStance.NonCombat, MotionCommand.RunForward, 3f);
            Assert.AreEqual(2, seq.QueueCount);
            Assert.AreEqual(12f, controller.Velocity.Y, 1e-4f);
        }

        [TestMethod]
        public void EntityInterpolator_LerpsSmoothlyAndSnapsOnTeleport()
        {
            var interp = new EntityInterpolator();
            interp.SetTarget(new Vector3(0, 0, 0), Quaternion.Identity, 1, 1);
            Assert.AreEqual(Vector3.Zero, interp.CurrentOrigin);

            interp.SetTarget(new Vector3(10, 0, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f), 2, 1, blendDuration: 0.2f);
            interp.Update(0.1f);
            Assert.AreEqual(5f, interp.CurrentOrigin.X, 1e-3f);

            // Teleport sequence change snaps immediately.
            interp.SetTarget(new Vector3(100, 200, 0), Quaternion.Identity, 3, 2);
            Assert.AreEqual(new Vector3(100, 200, 0), interp.CurrentOrigin);
        }

        [TestMethod]
        public void ParticleEmitter_EvolvesParabolicScaleTransparencyAndLifespan()
        {
            var info = MakeEmitterInfo(EmitterType.BirthratePerSec, ParticleType.ParabolicLVGA, initial: 1, max: 4, total: 1, lifespan: 1.0, a: new Vector3(0, 2, 4), b: new Vector3(0, 0, -2), startScale: 1f, finalScale: 3f, startTrans: 0f, finalTrans: 1f);
            var emitter = new ParticleEmitter(info, nextRandom: () => 0.5);

            emitter.Update(0.5, Vector3.Zero, Quaternion.Identity);
            Assert.AreEqual(1, emitter.Particles.Count);
            var p = emitter.Particles[0];
            // p(0.5) = a*0.5 + 0.5*b*0.25 = (0, 1, 2) + (0, 0, -0.25) = (0, 1, 1.75).
            Assert.AreEqual(1.0f, p.WorldOrigin.Y, 1e-4f);
            Assert.AreEqual(1.75f, p.WorldOrigin.Z, 1e-4f);
            Assert.AreEqual(2.0f, p.CurrentScale, 1e-4f);
            Assert.AreEqual(0.5f, p.CurrentTrans, 1e-4f);

            emitter.Update(0.6, Vector3.Zero, Quaternion.Identity);
            Assert.AreEqual(0, emitter.Particles.Count);
            Assert.IsTrue(emitter.IsFinished);
        }

        [TestMethod]
        public void ClientFeatureFlags_RetailDefaultsOffAndCustomDmPresetEnabled()
        {
            var retail = ClientFeatureFlags.CreateRetail();
            Assert.AreEqual("1802", retail.ClientVersionString);
            Assert.IsFalse(retail.LandscapeDetailTextures);
            Assert.IsFalse(retail.Use2005TextureDetailMenu);
            Assert.IsFalse(retail.EnableSpellFormulaV4);
            Assert.IsFalse(retail.ShowHungerTicks);
            Assert.IsFalse(retail.EnableTreasureMapTab);
            Assert.AreEqual(0, retail.EncumbranceStrengthBonus);
            Assert.AreEqual(1.0f, retail.RunRateDivisor, 1e-5f);

            var custom = ClientFeatureFlags.CreateCustomDm();
            Assert.AreEqual("c119", custom.ClientVersionString);
            Assert.IsTrue(custom.LandscapeDetailTextures);
            Assert.IsTrue(custom.Use2005TextureDetailMenu);
            Assert.IsTrue(custom.EnableSpellFormulaV4);
            Assert.IsTrue(custom.ShowHungerTicks);
            Assert.IsTrue(custom.EnableTreasureMapTab);
            Assert.AreEqual(40, custom.EncumbranceStrengthBonus);
            Assert.AreEqual(1.5f, custom.RunRateDivisor, 1e-5f);
            Assert.AreEqual(1.5f, custom.JumpHeightDivisor, 1e-5f);
            Assert.AreEqual("Other", custom.StarterTownSanamarLabel);
        }

        [TestMethod]
        public void SpellFormulaResolver_Version4RandomizesTaperSlotsPerAccount()
        {
            var baseFormula = new uint[] { 1u, 63u, 63u, 15u, 25u, 63u, 45u };
            var v4 = SpellFormulaResolver.RandomizeVersion4(baseFormula, "TestAccount");
            Assert.AreEqual(7, v4.Count);
            // Non-taper slots (scarab 0, herb 3, powder 4, talisman 6) stay untouched.
            Assert.AreEqual(1u, v4[0]);
            Assert.AreEqual(15u, v4[3]);
            Assert.AreEqual(25u, v4[4]);
            Assert.AreEqual(45u, v4[6]);
            // Taper slots 1, 2, 5 match exact ClassicACE RandomizeVersion4 math.
            var key = SpellTable.ComputeHash("TestAccount");
            Assert.AreEqual((key % 0x13D573u + 15u + 50u + 45u + 1u) % 12u + 63u, v4[1]);
            Assert.AreEqual((key % 0x4AEFDu + 30u + 25u + 45u) % 12u + 63u, v4[2]);
            Assert.AreEqual((key % 0x96A7Fu + 15u * 25u + 2u + 45u) % 12u + 63u, v4[5]);
        }

        [TestMethod]
        public void SpellFormulaResolver_ScarabOnlyAndTargetCompatibility_MatchRetail()
        {
            // Level 1 scarab -> 1 prismatic taper (0xBC); level 4 -> 3; level 7 (0x70 = power 8) -> 4.
            CollectionAssert.AreEqual(new uint[] { 1u, 0xBCu }, SpellFormulaResolver.ResolveScarabOnly(new uint[] { 1u, 63u, 15u, 25u, 45u }));
            CollectionAssert.AreEqual(new uint[] { 4u, 0xBCu, 0xBCu, 0xBCu }, SpellFormulaResolver.ResolveScarabOnly(new uint[] { 4u, 63u, 63u, 15u, 25u, 45u }));
            CollectionAssert.AreEqual(new uint[] { 0x70u, 0xBCu, 0xBCu, 0xBCu, 0xBCu }, SpellFormulaResolver.ResolveScarabOnly(new uint[] { 0x70u, 63u, 15u, 25u, 45u }));

            // Redirectable item debuffs (0x8107) are allowed on attackable monsters and players, rejected on non-attackable NPCs and stacks.
            Assert.IsNull(SpellFormulaResolver.CheckTargetCompatibility(SpellFormulaResolver.ItemEnchantableTarget, ItemType.Creature, ObjectDescriptionFlag.Attackable, isSelf: false, stackSize: 1, "Drudge"));
            Assert.IsNull(SpellFormulaResolver.CheckTargetCompatibility(SpellFormulaResolver.ItemEnchantableTarget, ItemType.Creature, ObjectDescriptionFlag.Player, isSelf: true, stackSize: 1, "Self"));
            Assert.IsNotNull(SpellFormulaResolver.CheckTargetCompatibility(SpellFormulaResolver.ItemEnchantableTarget, ItemType.Creature, ObjectDescriptionFlag.None, isSelf: false, stackSize: 1, "Vendor"));
            Assert.IsNotNull(SpellFormulaResolver.CheckTargetCompatibility(SpellFormulaResolver.ItemEnchantableTarget, ItemType.MeleeWeapon, ObjectDescriptionFlag.None, isSelf: false, stackSize: 2, "Arrows"));
            Assert.IsNotNull(SpellFormulaResolver.CheckTargetCompatibility(ItemType.Creature, ItemType.Creature, ObjectDescriptionFlag.Player, isSelf: true, stackSize: 1, "Self"));
        }

        [TestMethod]
        public void ItemIconComposite_CompositesBackgroundUnderlayIconOverlayAndReplacesWhite()
        {
            Assert.AreEqual(-1, ItemIconComposite.LowestSetBit(0));
            Assert.AreEqual(0, ItemIconComposite.LowestSetBit(1));
            Assert.AreEqual(9, ItemIconComposite.LowestSetBit((uint)ItemType.Container));

            var ids = ItemIconComposite.ResolveLayerIds(new ItemIconSpec(0x06001234u, ItemType: ItemType.MeleeWeapon, Effects: UiEffects.Magical | UiEffects.Fire));
            Assert.AreEqual(0x060011CBu, ids.BackgroundId);
            // Lowest set effect bit wins: Magical (bit 0) -> 0x060011CA.
            Assert.AreEqual(0x060011CAu, ids.EffectsId);

            var playerIds = ItemIconComposite.ResolveLayerIds(new ItemIconSpec(0x06009999u, ItemType: ItemType.MeleeWeapon, IsPlayer: true));
            Assert.AreEqual(ItemIconComposite.DefaultPlayerIconId, playerIds.IconId);
            Assert.AreEqual(0x060011CEu, playerIds.BackgroundId);

            var bg = MakeSolidIcon(10, 20, 30, 255);
            var icon = MakeSolidIcon(255, 255, 255, 255); // opaque white -> replaced by effects
            icon.Data[4] = 0; icon.Data[5] = 0; icon.Data[6] = 0; icon.Data[7] = 0; // transparent pixel -> shows bg
            var fx = MakeSolidIcon(0, 128, 255, 255);

            var rendered = ItemIconComposite.Render(icon, null, null, bg, fx);
            // Pixel 0 was opaque white on icon -> replaced by fx (0, 128, 255).
            Assert.AreEqual((byte)0, rendered.Icon.Data[0]);
            Assert.AreEqual((byte)128, rendered.Icon.Data[1]);
            Assert.AreEqual((byte)255, rendered.Icon.Data[2]);
            // Pixel 1 was transparent on icon -> background (10, 20, 30) preserved.
            Assert.AreEqual((byte)10, rendered.Icon.Data[4]);
            Assert.AreEqual((byte)20, rendered.Icon.Data[5]);
            Assert.AreEqual((byte)30, rendered.Icon.Data[6]);

            var keyed = ItemIconComposite.KeyBlackTransparent(MakeSolidIcon(0, 0, 0, 255));
            Assert.AreEqual((byte)0, keyed.Data[3]);
        }

        [TestMethod]
        public void ParticleEmitter_DegradedOutKillsFiniteAndFreezesInfinite()
        {
            // Finite emitter: degrades out -> clears particles and stops when exhausted.
            var finiteInfo = MakeEmitterInfo(EmitterType.BirthratePerSec, ParticleType.Still, initial: 2, max: 4, total: 2, lifespan: 5.0, Vector3.Zero, Vector3.Zero, 1f, 1f, 0f, 0f);
            var finite = new ParticleEmitter(finiteInfo, nextRandom: () => 0.5);
            finite.Update(0.1, Vector3.Zero, Quaternion.Identity, shouldDraw: true);
            Assert.AreEqual(2, finite.Particles.Count);
            finite.Update(0.2, Vector3.Zero, Quaternion.Identity, shouldDraw: false);
            Assert.IsTrue(finite.DegradedOut);
            Assert.AreEqual(0, finite.Particles.Count);
            Assert.IsTrue(finite.IsFinished);

            // Infinite emitter (total == 0, totalSeconds == 0): degrades out -> freezes particle birth time so they survive returning to range.
            var infInfo = MakeEmitterInfo(EmitterType.BirthratePerSec, ParticleType.Still, initial: 1, max: 4, total: 0, lifespan: 1.0, Vector3.Zero, Vector3.Zero, 1f, 1f, 0f, 0f);
            var inf = new ParticleEmitter(infInfo, nextRandom: () => 0.5);
            inf.Update(0.1, Vector3.Zero, Quaternion.Identity, shouldDraw: true);
            Assert.AreEqual(1, inf.Particles.Count);
            inf.Update(5.0, Vector3.Zero, Quaternion.Identity, shouldDraw: false);
            Assert.IsTrue(inf.DegradedOut);
            Assert.AreEqual(1, inf.Particles.Count);
            inf.Update(0.05, Vector3.Zero, Quaternion.Identity, shouldDraw: true);
            Assert.IsFalse(inf.DegradedOut);
            // Frozen particle survives (age 0.05 < 1.0) plus one newly emitted particle once back in range.
            Assert.IsTrue(inf.Particles.Count >= 1);
            Assert.AreEqual(5.1, inf.Particles[0].BirthTime, 1e-4);
        }

        [TestMethod]
        public void AnimSequencer_RemoveLinkAnimationsJumpsToCyclicAndFiresHookCallback()
        {
            var linkFrames = MakeFrames(3);
            linkFrames[0].Hooks.Add(ReadHook(AnimationHookType.Sound, AnimationHookDir.Forward, w => w.Write(0x0A000099u)));
            var cyclicFrames = MakeFrames(2);
            var seq = new AnimSequencer();
            uint firedSound = 0;
            seq.HookTriggered = h => { if (h is ACE.DatLoader.Entity.AnimationHooks.SoundHook s) firedSound = s.Id; };

            seq.Append(new AnimSequenceNode(0x03000001u, linkFrames, null, 0, 2, 10f, cyclic: false));
            seq.Append(new AnimSequenceNode(0x03000002u, cyclicFrames, null, 0, 1, 10f, cyclic: true));

            seq.Update(0.15); // exits frame 0 -> fires SoundHook
            Assert.AreEqual(0x0A000099u, firedSound);
            Assert.AreEqual(2, seq.QueueCount);

            // CustomDM RemoveLinkAnimations drops non-cyclic node 0 and lands on the cyclic node.
            seq.RemoveLinkAnimations();
            Assert.AreEqual(1, seq.QueueCount);
            Assert.AreEqual(0, seq.CurrentFrameIndex);
        }

        private static IconRgba MakeSolidIcon(byte r, byte g, byte b, byte a)
        {
            var data = new byte[ItemIconComposite.IconSize * ItemIconComposite.IconSize * 4];
            for (var i = 0; i < data.Length; i += 4)
            {
                data[i] = r;
                data[i + 1] = g;
                data[i + 2] = b;
                data[i + 3] = a;
            }
            return new IconRgba(ItemIconComposite.IconSize, ItemIconComposite.IconSize, data);
        }

        private static ParticleEmitterInfo MakeEmitterInfo(EmitterType emitterType, ParticleType particleType, int initial, int max, int total, double lifespan, Vector3 a, Vector3 b, float startScale, float finalScale, float startTrans, float finalTrans)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write(0x32000001u); w.Write(0u);
                w.Write((int)emitterType); w.Write((int)particleType);
                w.Write(0x01000001u); w.Write(0x01000001u);
                w.Write(0.1); // Birthrate
                w.Write(max); w.Write(initial); w.Write(total);
                w.Write(0.0); // TotalSeconds
                w.Write(lifespan); w.Write(0.0);
                w.Write(0f); w.Write(0f); w.Write(0f); w.Write(0f); w.Write(0f); // OffsetDir, Min/MaxOffset
                w.Write(a.X); w.Write(a.Y); w.Write(a.Z); w.Write(1f); w.Write(1f);
                w.Write(b.X); w.Write(b.Y); w.Write(b.Z); w.Write(1f); w.Write(1f);
                w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f); w.Write(1f);
                w.Write(startScale); w.Write(finalScale); w.Write(0f);
                w.Write(startTrans); w.Write(finalTrans); w.Write(0f);
                w.Write(0); // IsParentLocal
            }
            ms.Position = 0;
            using var r = new BinaryReader(ms);
            var info = new ParticleEmitterInfo();
            info.Unpack(r);
            return info;
        }

        private static List<AnimationFrame> MakeFrames(int count)
        {
            var list = new List<AnimationFrame>(count);
            for (var i = 0; i < count; i++)
            {
                var af = new AnimationFrame();
                af.Frames.Add(new Frame(new Vector3(i, 0, 0), Quaternion.Identity));
                list.Add(af);
            }
            return list;
        }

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

        private static Animation MakeAnimation(int frameCount)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write(0x03000010u); // Id
                w.Write(0u);          // Flags
                w.Write(1u);          // NumParts
                w.Write((uint)frameCount);
                for (var i = 0; i < frameCount; i++)
                {
                    w.Write((float)i); w.Write(0f); w.Write(0f); // Origin
                    w.Write(1f); w.Write(0f); w.Write(0f); w.Write(0f); // Quat w,x,y,z
                    w.Write(0u); // NumHooks
                }
            }
            ms.Position = 0;
            using var r = new BinaryReader(ms);
            var anim = new Animation();
            anim.Unpack(r);
            return anim;
        }

        [TestMethod]
        public void AnimSequencer_MultiNodeCyclePreservesFirstCyclicAndPrunesCompletedLinks()
        {
            var linkFrames = new List<AnimationFrame>
            {
                new AnimationFrame { Frames = new List<Frame> { new Frame(new Vector3(1, 0, 0), Quaternion.Identity) } },
                new AnimationFrame { Frames = new List<Frame> { new Frame(new Vector3(2, 0, 0), Quaternion.Identity) } }
            };
            var cycleAFrames = new List<AnimationFrame>
            {
                new AnimationFrame { Frames = new List<Frame> { new Frame(new Vector3(10, 0, 0), Quaternion.Identity) } },
                new AnimationFrame { Frames = new List<Frame> { new Frame(new Vector3(11, 0, 0), Quaternion.Identity) } }
            };
            var cycleBFrames = new List<AnimationFrame>
            {
                new AnimationFrame { Frames = new List<Frame> { new Frame(new Vector3(20, 0, 0), Quaternion.Identity) } },
                new AnimationFrame { Frames = new List<Frame> { new Frame(new Vector3(21, 0, 0), Quaternion.Identity) } }
            };
            var seq = new AnimSequencer();
            seq.Append(new AnimSequenceNode(1, linkFrames, null, 0, 1, 10f, cyclic: false));
            seq.Append(new AnimSequenceNode(2, cycleAFrames, null, 0, 1, 10f, cyclic: true));
            seq.Append(new AnimSequenceNode(3, cycleBFrames, null, 0, 1, 10f, cyclic: true));
            Assert.AreEqual(3, seq.QueueCount);

            // Finish link (0.2s) -> link is pruned, now playing cycleA frame 0.
            seq.Update(0.25);
            Assert.AreEqual(2, seq.QueueCount);
            Assert.IsTrue(seq.IsPlaying);
            Assert.AreEqual(10f, seq.GetCurrentFrames()[0].Origin.X, 1e-4f);

            // Advance into cycleB (+0.20s -> cycleB frame 0).
            seq.Update(0.20);
            Assert.AreEqual(20f, seq.GetCurrentFrames()[0].Origin.X, 1e-4f);

            // Advance past cycleB (+0.20s) -> must wrap back to cycleA (not stuck looping on cycleB).
            seq.Update(0.20);
            Assert.AreEqual(2, seq.QueueCount);
            Assert.IsTrue(seq.IsPlaying);
            Assert.AreEqual(10f, seq.GetCurrentFrames()[0].Origin.X, 1e-4f);
        }

        [TestMethod]
        public void AnimSequencer_ApplyExternalFrameClearsQueueAndFiresHooksWithoutResettingRamps()
        {
            var anim = MakeAnimation(4);
            var seq = new AnimSequencer();
            seq.Append(new AnimSequenceNode(1, anim.PartFrames, anim.PosFrames, 0, 3, 10f, cyclic: true));
            seq.Hooks.Scale.Begin(1f, 2f, 1f);
            seq.Hooks.Advance(0.5f);
            Assert.AreEqual(1.5f, seq.Hooks.CurrentScale, 1e-4f);

            var fired = new List<AnimationHook>();
            seq.HookTriggered = h => fired.Add(h);
            var extFrame = new AnimationFrame
            {
                Frames = new List<Frame> { new Frame(new Vector3(3, 4, 5), Quaternion.Identity) },
                Hooks = new List<AnimationHook>
                {
                    ReadHook(AnimationHookType.Sound, AnimationHookDir.Forward, w => w.Write(0x0A000011u)),
                    ReadHook(AnimationHookType.Sound, AnimationHookDir.Backward, w => w.Write(0x0A000022u)),
                    ReadHook(AnimationHookType.Sound, AnimationHookDir.Both, w => w.Write(0x0A000033u))
                }
            };

            seq.ApplyExternalFrame(extFrame);
            Assert.AreEqual(0, seq.QueueCount);
            Assert.AreEqual(new Vector3(3, 4, 5), seq.GetCurrentFrames()[0].Origin);
            Assert.AreEqual(1.5f, seq.Hooks.CurrentScale, 1e-4f);
            Assert.AreEqual(2, fired.Count);
            Assert.AreEqual(0x0A000011u, ((ACE.DatLoader.Entity.AnimationHooks.SoundHook)fired[0]).Id);
            Assert.AreEqual(0x0A000033u, ((ACE.DatLoader.Entity.AnimationHooks.SoundHook)fired[1]).Id);
        }

        [TestMethod]
        public void MotionController_ActionInForwardCommandReplaysAndReturnsToReady()
        {
            var table = MakeExtendedMotionTable();
            var readyAnim = MakeAnimation(2);
            var attackAnim = MakeAnimation(2);
            Animation Resolve(uint id) => id == 0x03000020u ? attackAnim : readyAnim;

            var seq = new AnimSequencer();
            var controller = new MotionController(table, seq, Resolve);

            // Server sends melee swing Action command in ForwardCommand.
            controller.ApplyInterpretedState(MotionStance.NonCombat, MotionCommand.AttackHigh1, 1f);
            Assert.AreEqual(MotionCommand.Ready, controller.CurrentForward);
            Assert.AreEqual(2, seq.QueueCount);

            // Advance past the 2-frame attack link (2 / 10s = 0.2s) -> link pruned, Ready cycle stays playing (never stuck).
            seq.Update(0.25);
            Assert.AreEqual(1, seq.QueueCount);
            Assert.IsTrue(seq.IsPlaying);

            // Consecutive identical attack replays cleanly.
            controller.ApplyInterpretedState(MotionStance.NonCombat, MotionCommand.AttackHigh1, 1f);
            Assert.AreEqual(2, seq.QueueCount);

            // Falling back after ApplyExternalFrame empties the sequencer must re-queue the cycle.
            seq.ApplyExternalFrame(readyAnim.PartFrames[0]);
            Assert.AreEqual(0, seq.QueueCount);
            controller.ApplyInterpretedState(MotionStance.NonCombat, MotionCommand.Ready, 1f);
            Assert.AreEqual(1, seq.QueueCount);
            Assert.IsTrue(seq.IsPlaying);
        }

        [TestMethod]
        public void MotionController_StandingSidestepTurnAndFallingCycles()
        {
            var table = MakeExtendedMotionTable();
            var readyAnim = MakeAnimation(2);
            var sidestepAnim = MakeAnimation(3);
            var turnAnim = MakeAnimation(4);
            var fallAnim = MakeAnimation(5);
            Animation Resolve(uint id) => id switch
            {
                0x03000030u => sidestepAnim,
                0x03000040u => turnAnim,
                0x03000050u => fallAnim,
                _ => readyAnim
            };

            var seq = new AnimSequencer();
            var controller = new MotionController(table, seq, Resolve);

            // Standing + SideStepLeft canonicalizes to SideStepRight with negative speed and plays sidestep cycle.
            controller.ApplyInterpretedState(MotionStance.NonCombat, MotionCommand.Ready, 1f, sidestep: MotionCommand.SideStepLeft, sidestepSpeed: 1f);
            Assert.AreEqual(MotionCommand.SideStepRight, controller.CurrentSidestep);
            Assert.AreEqual(-1f, controller.CurrentSidestepSpeed, 1e-4f);
            Assert.AreEqual(1, seq.QueueCount);
            Assert.IsTrue(seq.IsPlaying);

            // Releasing sidestep returns to Ready cycle.
            controller.ApplyInterpretedState(MotionStance.NonCombat, MotionCommand.Ready, 1f);
            Assert.AreEqual(MotionCommand.Invalid, controller.CurrentSidestep);
            Assert.AreEqual(1, seq.QueueCount);

            // Standing + TurnLeft canonicalizes to TurnRight and plays turn cycle.
            controller.ApplyInterpretedState(MotionStance.NonCombat, MotionCommand.Ready, 1f, turn: MotionCommand.TurnLeft, turnSpeed: 1f);
            Assert.AreEqual(MotionCommand.TurnRight, controller.CurrentTurn);
            Assert.AreEqual(-1f, controller.CurrentTurnSpeed, 1e-4f);
            Assert.AreEqual(1, seq.QueueCount);

            // Airborne Falling plays falling cycle and landing returns to Ready.
            controller.ApplyInterpretedState(MotionStance.NonCombat, MotionCommand.Falling, 1f);
            Assert.AreEqual(MotionCommand.Falling, controller.CurrentForward);
            Assert.AreEqual(1, seq.QueueCount);
            controller.ApplyInterpretedState(MotionStance.NonCombat, MotionCommand.Ready, 1f);
            Assert.AreEqual(MotionCommand.Ready, controller.CurrentForward);
        }

        private static MotionTable MakeExtendedMotionTable()
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write(0x09000001u);
                w.Write((uint)MotionStance.NonCombat);
                w.Write(1u);
                w.Write((uint)MotionStance.NonCombat);
                w.Write((uint)MotionCommand.Ready);

                // Cycles: Ready, SideStepRight, TurnRight, Falling
                w.Write(4u);
                w.Write(MotionController.MotionKey(MotionStance.NonCombat, MotionCommand.Ready));
                WriteMotionData(w, 0x03000010u, 10f, Vector3.Zero, Vector3.Zero);
                w.Write(MotionController.MotionKey(MotionStance.NonCombat, MotionCommand.SideStepRight));
                WriteMotionData(w, 0x03000030u, -10f, Vector3.Zero, Vector3.Zero);
                w.Write(MotionController.MotionKey(MotionStance.NonCombat, MotionCommand.TurnRight));
                WriteMotionData(w, 0x03000040u, 10f, Vector3.Zero, Vector3.Zero);
                w.Write(MotionController.MotionKey(MotionStance.NonCombat, MotionCommand.Falling));
                WriteMotionData(w, 0x03000050u, 10f, Vector3.Zero, Vector3.Zero);

                // Modifiers: SideStepRight, TurnRight
                w.Write(2u);
                w.Write((uint)MotionCommand.SideStepRight & 0x00FFFFFFu);
                WriteMotionData(w, 0, 0, new Vector3(1, 0, 0), Vector3.Zero);
                w.Write(MotionController.MotionKey(MotionStance.NonCombat, MotionCommand.TurnRight));
                WriteMotionData(w, 0, 0, Vector3.Zero, new Vector3(0, 0, 1));

                // Links: (NonCombat, Ready) -> AttackHigh1
                w.Write(1u);
                w.Write(MotionController.MotionKey(MotionStance.NonCombat, MotionCommand.Ready));
                w.Write(1u);
                w.Write((uint)MotionCommand.AttackHigh1);
                WriteMotionData(w, 0x03000020u, 10f, Vector3.Zero, Vector3.Zero);
            }
            ms.Position = 0;
            using var r = new BinaryReader(ms);
            var table = new MotionTable();
            table.Unpack(r);
            return table;
        }

        private static MotionTable MakeMotionTable()
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write(0x09000001u); // Id
                w.Write((uint)MotionStance.NonCombat);
                w.Write(1u); // StyleDefaults count
                w.Write((uint)MotionStance.NonCombat);
                w.Write((uint)MotionCommand.Ready);

                // Cycles: Ready and RunForward
                w.Write(2u);
                w.Write(MotionController.MotionKey(MotionStance.NonCombat, MotionCommand.Ready));
                WriteMotionData(w, 0x03000010u, 30f, Vector3.Zero, Vector3.Zero);
                w.Write(MotionController.MotionKey(MotionStance.NonCombat, MotionCommand.RunForward));
                WriteMotionData(w, 0x03000010u, 30f, new Vector3(0, 4, 0), Vector3.Zero);

                // Modifiers: SideStepRight (bare key) and TurnRight (styled key)
                w.Write(2u);
                w.Write((uint)MotionCommand.SideStepRight & 0x00FFFFFFu);
                WriteMotionData(w, 0, 0, new Vector3(1, 0, 0), Vector3.Zero);
                w.Write(MotionController.MotionKey(MotionStance.NonCombat, MotionCommand.TurnRight));
                WriteMotionData(w, 0, 0, Vector3.Zero, new Vector3(0, 0, 1));

                // Links: (NonCombat, Ready) -> RunForward
                w.Write(1u);
                w.Write(MotionController.MotionKey(MotionStance.NonCombat, MotionCommand.Ready));
                w.Write(1u);
                w.Write((uint)MotionCommand.RunForward);
                WriteMotionData(w, 0x03000010u, 30f, Vector3.Zero, Vector3.Zero);
            }
            ms.Position = 0;
            using var r = new BinaryReader(ms);
            var table = new MotionTable();
            table.Unpack(r);
            return table;
        }

        private static void WriteMotionData(BinaryWriter w, uint animId, float framerate, Vector3 vel, Vector3 omega)
        {
            var hasVel = vel != Vector3.Zero;
            var hasOmega = omega != Vector3.Zero;
            byte flags = (byte)((hasVel ? (byte)MotionDataFlags.HasVelocity : 0) | (hasOmega ? (byte)MotionDataFlags.HasOmega : 0));
            w.Write((byte)(animId != 0 ? 1 : 0));
            w.Write((byte)0); // Bitfield
            w.Write(flags);
            w.Write((byte)0); // AlignBoundary
            if (animId != 0)
            {
                w.Write(animId);
                w.Write(0);
                w.Write(-1);
                w.Write(framerate);
            }
            if (hasVel)
            {
                w.Write(vel.X); w.Write(vel.Y); w.Write(vel.Z);
            }
            if (hasOmega)
            {
                w.Write(omega.X); w.Write(omega.Y); w.Write(omega.Z);
            }
        }
    }
}
