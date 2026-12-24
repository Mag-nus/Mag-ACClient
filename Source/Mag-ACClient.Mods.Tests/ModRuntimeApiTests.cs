using System;
using System.Collections.Generic;
using System.Numerics;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;

using Mag_ACClient.Mods;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient.Mods.Tests
{
    [TestClass]
    public sealed class ModRuntimeApiTests
    {
        [TestCleanup]
        public void Cleanup()
        {
            ModManager.Shutdown();
        }

        [TestMethod]
        public void ChatManager_PreservesIidStringLinkIdAndPayloadWithColonsAndInterception()
        {
            var chat = new ChatManager();
            var intercepted = new List<string>();
            chat.MessageInterceptor = (raw, type) =>
            {
                intercepted.Add(raw);
                if (raw.Contains("SUPPRESS", StringComparison.Ordinal))
                    return (true, null, null);
                if (raw.Contains("42.1N, 33.6E", StringComparison.Ordinal))
                    return (false, raw.Replace("42.1N, 33.6E", @"<Tell:IIDString:9001:42.1N:33.6E>42.1N, 33.6E<\Tell>"), new UiColor(255, 220, 120, 255));
                return (false, null, null);
            };

            chat.AddMessage("SUPPRESS this line", ChatMessageType.Broadcast);
            Assert.AreEqual(0, chat.Tabs[0].Lines.Count);

            chat.AddMessage("Meet at 42.1N, 33.6E now!", ChatMessageType.Broadcast);
            Assert.AreEqual(1, chat.Tabs[0].Lines.Count);
            var entry = chat.Tabs[0].Lines[0];
            Assert.AreEqual("Meet at 42.1N, 33.6E now!", entry.Text);
            Assert.IsNotNull(entry.TellSpans);
            Assert.AreEqual(1, entry.TellSpans.Count);
            Assert.AreEqual(9001u, entry.TellSpans[0].LinkId);
            Assert.AreEqual("42.1N:33.6E", entry.TellSpans[0].Target);
            Assert.AreEqual(new UiColor(255, 220, 120, 255), entry.Color);
        }

        [TestMethod]
        public void ModCanvas2DAdapter_EmitsTransformedQuadsLinesCirclesAndClips()
        {
            var list = new UiDrawList();
            var bounds = new UiRect(10, 20, 200, 150);
            var canvas = new ModCanvas2DAdapter(list, bounds, bounds, _ => null);

            canvas.DrawSolid(new ModRect(5, 5, 20, 10), ModColor.Gold);
            canvas.DrawLine(new Vector2(0, 0), new Vector2(50, 0), 2f, ModColor.White);
            canvas.DrawCircle(new Vector2(60, 60), 12f, ModColor.Cyan, filled: false, thickness: 2f, segments: 12);

            canvas.PushTransform(2f, MathF.PI * 0.5f, new Vector2(100f, 50f));
            canvas.DrawImage(0x06001234u, new ModRect(-10, -10, 20, 20), ModColor.White);
            canvas.PopTransform();

            Assert.AreEqual(1 + 1 + 12 + 1, list.Quads.Count);
            Assert.IsFalse(list.Quads[0].HasCustomCorners);
            Assert.AreEqual(15, list.Quads[0].Dest.X);
            Assert.AreEqual(25, list.Quads[0].Dest.Y);
            Assert.IsTrue(list.Quads[list.Quads.Count - 1].HasCustomCorners);
            Assert.AreEqual(0x06001234u, list.Quads[list.Quads.Count - 1].TextureId);
        }

        [TestMethod]
        public void WorldOverlayLayer_TryProjectWorldToScreen_ProjectsFrontPointAndRejectsBehindCamera()
        {
            var view = Matrix4x4.CreateLookAt(new Vector3(0f, 0f, 0f), new Vector3(0f, 10f, 0f), Vector3.UnitZ);
            var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI * 0.5f, 16f / 9f, 0.1f, 500f);
            var vp = view * proj;

            Assert.IsTrue(WorldOverlayLayer.TryProjectWorldToScreen(new Vector3(0f, 10f, 0f), in vp, 1280, 720, out var center, out _));
            Assert.AreEqual(640f, center.X, 1f);
            Assert.AreEqual(360f, center.Y, 1f);

            Assert.IsFalse(WorldOverlayLayer.TryProjectWorldToScreen(new Vector3(0f, -10f, 0f), in vp, 1280, 720, out _, out _));
        }

        [TestMethod]
        public void RuntimeBridge_HotkeysChatLinksAndNetworkEventsDispatchAndCleanUp()
        {
            var owner = new ModContainer { Manifest = new ModManifest { Id = "test.p2", Name = "P2", Assembly = "a.dll" }, FolderPath = "." };
            var hotkeyFired = 0;
            var linkPayload = string.Empty;
            var linkId = 0u;
            var linkMods = ModKeyModifiers.None;
            var netHits = 0;

            ModRuntimeBridge.RegisterHotkey(owner, "ToggleMap", "M", ModKeyModifiers.Control | ModKeyModifiers.Shift, () => hotkeyFired++, allowInPregame: false);
            ModRuntimeBridge.AddChatLinkClicked(owner, ev =>
            {
                if (ev.LinkId == 4242u)
                {
                    linkId = ev.LinkId;
                    linkPayload = ev.Payload;
                    linkMods = ev.Modifiers;
                    ev.Eat = true;
                }
            });
            ModRuntimeBridge.AddGameEvent(owner, 0x0020u, _ => netHits++);

            Assert.IsFalse(ModRuntimeBridge.TryDispatchHotkey("M", ModKeyModifiers.Control | ModKeyModifiers.Shift, ClientPhase.Pregame));
            Assert.IsTrue(ModRuntimeBridge.TryDispatchHotkey("M", ModKeyModifiers.Control | ModKeyModifiers.Shift, ClientPhase.InWorld));
            Assert.AreEqual(1, hotkeyFired);

            Assert.IsTrue(ModRuntimeBridge.DispatchChatLinkClick(4242u, "10.0N, 20.0W", ModKeyModifiers.Shift));
            Assert.AreEqual(4242u, linkId);
            Assert.AreEqual("10.0N, 20.0W", linkPayload);
            Assert.AreEqual(ModKeyModifiers.Shift, linkMods);

            ModRuntimeBridge.NotifyInboundMessage(0xF7B0u, 0x0020u, new byte[] { 1, 2, 3 });
            Assert.AreEqual(1, netHits);

            ModRuntimeBridge.UnregisterAll(owner);
            Assert.IsFalse(ModRuntimeBridge.TryDispatchHotkey("M", ModKeyModifiers.Control | ModKeyModifiers.Shift, ClientPhase.InWorld));
            Assert.IsFalse(ModRuntimeBridge.DispatchChatLinkClick(4242u, "10.0N, 20.0W", ModKeyModifiers.None));
            ModRuntimeBridge.NotifyInboundMessage(0xF7B0u, 0x0020u, new byte[] { 1, 2, 3 });
            Assert.AreEqual(1, netHits);
        }

        [TestMethod]
        public void RuntimeBridge_BotEventsOutboundActionsCommandInterceptAndAudioParserWorkCleanly()
        {
            var owner = new ModContainer { Manifest = new ModManifest { Id = "test.vtank", Name = "VTankTest", Assembly = "a.dll" }, FolderPath = "." };
            uint seenOutboundOp = 0;
            var seenCombatHits = 0;
            var seenAttackDone = 0;
            string interceptedCmd = null;

            ModRuntimeBridge.AddOutboundAction(owner, ev => seenOutboundOp = ev.ActionOpcode);
            ModRuntimeBridge.AddCombatHit(owner, hit => { if (hit.IsAttacker && hit.Damage == 125) seenCombatHits++; });
            ModRuntimeBridge.AddAttackDone(owner, () => seenAttackDone++);
            ModRuntimeBridge.AddCommandSending(owner, ev =>
            {
                if (ev.Text.StartsWith("/vt ", StringComparison.OrdinalIgnoreCase))
                {
                    interceptedCmd = ev.Text;
                    ev.Eat = true;
                }
            });

            ModRuntimeBridge.NotifyOutboundAction(0x0008u, new byte[] { 0xB1, 0xF7, 0x00, 0x00, 1, 0, 0, 0, 8, 0, 0, 0 });
            Assert.AreEqual(0x0008u, seenOutboundOp);

            uint castSpell = 0;
            uint castTarget = 0;
            ModRuntimeBridge.AddSpellCast(owner, (sp, tgt) => { castSpell = sp; castTarget = tgt; });
            var castBuf = new byte[20];
            BitConverter.GetBytes(0x50000099u).CopyTo(castBuf, 12);
            BitConverter.GetBytes(2050u).CopyTo(castBuf, 16);
            ModRuntimeBridge.NotifyOutboundAction((uint)ACE.Networking.Common.Messages.GameActionType.CastTargetedSpell, castBuf);
            Assert.AreEqual(2050u, castSpell);
            Assert.AreEqual(0x50000099u, castTarget);

            ModRuntimeBridge.NotifyCombatHit(new ModCombatHitEvent(true, "Olthoi Soldier", 1, 125, 0.25f, true, false));
            ModRuntimeBridge.NotifyAttackDone();
            Assert.AreEqual(1, seenCombatHits);
            Assert.AreEqual(1, seenAttackDone);

            ModRuntimeBridge.NotifyPortalModeChanged(true);
            Assert.IsTrue(ModRuntimeBridge.IsInPortalSpace);
            ModRuntimeBridge.NotifyPortalModeChanged(false);
            Assert.IsFalse(ModRuntimeBridge.IsInPortalSpace);

            Assert.IsTrue(ModRuntimeBridge.InterceptCommandSending("/vt start"));
            Assert.AreEqual("/vt start", interceptedCmd);
            Assert.IsFalse(ModRuntimeBridge.InterceptCommandSending("/say hello"));

            // Minimal valid 16-bit mono 22050 Hz PCM WAV (4 samples).
            var wav = new byte[44 + 8];
            System.Text.Encoding.ASCII.GetBytes("RIFF").CopyTo(wav, 0);
            BitConverter.GetBytes(wav.Length - 8).CopyTo(wav, 4);
            System.Text.Encoding.ASCII.GetBytes("WAVE").CopyTo(wav, 8);
            System.Text.Encoding.ASCII.GetBytes("fmt ").CopyTo(wav, 12);
            BitConverter.GetBytes(16).CopyTo(wav, 16);
            BitConverter.GetBytes((ushort)1).CopyTo(wav, 20);
            BitConverter.GetBytes((ushort)1).CopyTo(wav, 22);
            BitConverter.GetBytes(22050).CopyTo(wav, 24);
            BitConverter.GetBytes(44100).CopyTo(wav, 28);
            BitConverter.GetBytes((ushort)2).CopyTo(wav, 32);
            BitConverter.GetBytes((ushort)16).CopyTo(wav, 34);
            System.Text.Encoding.ASCII.GetBytes("data").CopyTo(wav, 36);
            BitConverter.GetBytes(8).CopyTo(wav, 40);

            Assert.IsTrue(ModGameFacades.TryParseWavPcm(wav, out var fmt, out var ch, out var rate, out var bits, out var pcm));
            Assert.AreEqual((ushort)1, fmt);
            Assert.AreEqual((ushort)1, ch);
            Assert.AreEqual(22050, rate);
            Assert.AreEqual((ushort)16, bits);
            Assert.AreEqual(8, pcm.Length);

            ModRuntimeBridge.UnregisterAll(owner);
            seenOutboundOp = 0;
            ModRuntimeBridge.NotifyOutboundAction(0x0008u, new byte[] { 1, 2, 3 });
            Assert.AreEqual(0u, seenOutboundOp);
            Assert.IsFalse(ModRuntimeBridge.InterceptCommandSending("/vt start"));
        }

        [TestMethod]
        public void RuntimeBridge_TradeStatusTextAndFairIdQueueWorkCleanly()
        {
            var owner = new ModContainer { Manifest = new ModManifest { Id = "test.plugins", Name = "PluginsTest", Assembly = "a.dll" }, FolderPath = "." };
            uint openedPartner = 0;
            uint closedPartner = 0;
            uint acceptedSource = 0;
            ModTradeItemAddedEvent addedItem = default;
            string interceptedStatus = null;

            ModRuntimeBridge.AddTradeOpened(owner, p => openedPartner = p);
            ModRuntimeBridge.AddTradeClosed(owner, p => closedPartner = p);
            ModRuntimeBridge.AddTradeItemAdded(owner, ev => addedItem = ev);
            ModRuntimeBridge.AddTradeAccepted(owner, src => acceptedSource = src);
            ModRuntimeBridge.AddStatusTextReceiving(owner, ev =>
            {
                interceptedStatus = ev.Text;
                if (ev.Text.Contains("busy", StringComparison.OrdinalIgnoreCase))
                    ev.Eat = true;
            });

            ModRuntimeBridge.NotifyTradeOpened(0x50000011u);
            ModRuntimeBridge.NotifyTradeItemAdded(0x70000022u, isSelf: true);
            ModRuntimeBridge.NotifyTradeAccepted(0x50000011u);
            ModRuntimeBridge.NotifyTradeClosed(0x50000011u);

            Assert.AreEqual(0x50000011u, openedPartner);
            Assert.AreEqual(0x70000022u, addedItem.ItemId);
            Assert.IsTrue(addedItem.IsSelf);
            Assert.AreEqual(0x50000011u, acceptedSource);
            Assert.AreEqual(0x50000011u, closedPartner);

            var (eatBusy, _, _) = ModRuntimeBridge.InterceptChatMessage("You are too busy!", (ACE.Entity.Enum.ChatMessageType)26);
            Assert.IsTrue(eatBusy);
            Assert.AreEqual("You are too busy!", interceptedStatus);
            var (eatOther, _, _) = ModRuntimeBridge.InterceptChatMessage("Spell fizzled.", (ACE.Entity.Enum.ChatMessageType)26);
            Assert.IsFalse(eatOther);

            ModRuntimeBridge.QueueIdentify(0x70000001u);
            ModRuntimeBridge.QueueIdentify(0x70000001u); // duplicate ignored
            ModRuntimeBridge.QueueIdentify(0x70000002u);
            Assert.AreEqual(2, ModRuntimeBridge.PendingIdentifyCount);

            ModRuntimeBridge.UnregisterAll(owner);
            ModRuntimeBridge.ResetAll();
            Assert.AreEqual(0, ModRuntimeBridge.PendingIdentifyCount);
        }
    }
}
