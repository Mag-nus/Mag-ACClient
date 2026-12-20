using System;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.Entity.Enum;
using Mag_ACClient.UI;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class OptionsAndKeyboardTests
    {
        private static bool TryLoadRetailDats()
        {
            if (DatManager.LanguageDat != null && DatManager.PortalDat != null)
                return true;

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var dir = AppContext.BaseDirectory;
            for (var i = 0; i < 8 && dir != null; i++, dir = Directory.GetParent(dir)?.FullName)
            {
                var candidate = Path.Combine(dir, "Dats");
                if (File.Exists(Path.Combine(candidate, "client_local_English.dat")))
                {
                    DatManager.Initialize(candidate, true);
                    return DatManager.LanguageDat != null && DatManager.PortalDat != null;
                }
            }
            return false;
        }

        [TestMethod]
        public void ClientPreferencesStore_RoundTripsSoundCameraRenderChatAndKeymap()
        {
            var store = new ClientPreferencesStore
            {
                StereoSound = false,
                EffectSoundEnabled = true,
                EffectSoundVolume = 0.65f,
                AmbientSoundEnabled = false,
                AmbientSoundVolume = 0.4f,
                InterfaceSoundEnabled = true,
                InterfaceSoundVolume = 0.8f,
                PlaySoundOnlyWhenActive = false,
                CameraStiffness = 0.85f,
                CameraAdjustmentSpeed = 55f,
                AlignCameraToSlope = false,
                LandscapeDrawDistance = 10,
                TextureFiltering = "Anisotropic",
                MouseLookSensitivity = 0.9f,
                ChatInactiveOpacity = 0.3f,
                ChatActiveOpacity = 0.9f
            };
            store.SetChatWindowFilter(0, 0x155ul);
            store.SetKeyBinding("MoveForward", 0, "I");

            var parsed = ClientPreferencesStore.Parse(store.Serialize().Split('\n'));
            Assert.IsFalse(parsed.StereoSound);
            Assert.IsTrue(parsed.EffectSoundEnabled);
            Assert.AreEqual(0.65f, parsed.EffectSoundVolume, 1e-3f);
            Assert.IsFalse(parsed.AmbientSoundEnabled);
            Assert.AreEqual(0.4f, parsed.AmbientSoundVolume, 1e-3f);
            Assert.AreEqual(0.8f, parsed.InterfaceSoundVolume, 1e-3f);
            Assert.IsFalse(parsed.PlaySoundOnlyWhenActive);
            Assert.AreEqual(0.85f, parsed.CameraStiffness, 1e-3f);
            Assert.AreEqual(55f, parsed.CameraAdjustmentSpeed, 1e-3f);
            Assert.IsFalse(parsed.AlignCameraToSlope);
            Assert.AreEqual(10, parsed.LandscapeDrawDistance);
            Assert.AreEqual("Anisotropic", parsed.TextureFiltering);
            Assert.AreEqual(0.9f, parsed.MouseLookSensitivity, 1e-3f);
            Assert.AreEqual(0x155ul, parsed.GetChatWindowFilter(0, 0ul));
            Assert.AreEqual("I", parsed.GetKeyBinding("MoveForward", 0, "W"));

            parsed.ApplyMouseTurningDefaults();
            Assert.IsFalse(parsed.LandscapeDetailTextures, "Stock EoR defaults LandscapeDetailTextures off.");
            Assert.IsTrue(parsed.BuildingDetailTextures);
            Assert.AreEqual(0.95f, parsed.CameraStiffness, 1e-3f);
            Assert.AreEqual(50f, parsed.CameraAdjustmentSpeed, 1e-3f);
            Assert.AreEqual(0.7f, parsed.MouseLookSensitivity, 1e-3f);
            Assert.IsFalse(parsed.AlignCameraToSlope);
            Assert.IsTrue(parsed.InvertMouseY);
            Assert.IsTrue(parsed.TurnWithTheMouse);

            parsed.LandscapeDetailTextures = true;
            parsed.ResetConfigDefaults();
            Assert.IsFalse(parsed.LandscapeDetailTextures, "ResetConfigDefaults must keep LandscapeDetailTextures off for stock EoR.");
        }

        [TestMethod]
        public void HudOptionsState_HasAll49CharacterOptionsAndLinkedChatOpacity()
        {
            var seen = new System.Collections.Generic.HashSet<CharacterOption>();
            foreach (var row in HudOptionsState.CharacterOptionRows)
                if (!row.IsHeader)
                    Assert.IsTrue(seen.Add(row.Option), $"Duplicate option {row.Option}");
            Assert.AreEqual(50, seen.Count);

            var opts = new HudOptionsState();
            opts.SetPendingCharacterOption(CharacterOption.AutoRepeatAttacks, !opts.GetPendingCharacterOption(CharacterOption.AutoRepeatAttacks));
            Assert.IsTrue(opts.CharacterDirty);
            opts.ResetCharacterOptions();
            Assert.IsFalse(opts.CharacterDirty);

            opts.SetPendingChatInactiveOpacity(0.9f);
            Assert.IsTrue(opts.PendingChatActiveOpacity >= opts.PendingChatInactiveOpacity);
            opts.SetPendingChatActiveOpacity(0.2f);
            Assert.IsTrue(opts.PendingChatInactiveOpacity <= opts.PendingChatActiveOpacity);
        }

        [TestMethod]
        public void HudController_OptionsTabsAndKeyboardModal_BindAndSaveCleanly()
        {
            if (!TryLoadRetailDats())
                Assert.Inconclusive("Retail DATs not found.");

            var hud = new HudController(loadRetailLayouts: true) { ShowPanelsDock = true };
            var prefs = new ClientPreferencesStore();
            hud.Options.LoadPreferences(prefs);
            hud.Keyboard.LoadFromPreferences(prefs);
            hud.SelectTab(HudPanelTab.Options);

            var drawList = new UiDrawList();
            void Sync()
            {
                hud.Layout(1280, 720);
                hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            }
            Sync();

            var configApplied = 0;
            hud.ConfigOptionsApplied = () => configApplied++;
            var mouseTurnBtn = hud.FindElement(0x100005CCu);
            Assert.IsNotNull(mouseTurnBtn);
            mouseTurnBtn.Clicked?.Invoke(mouseTurnBtn);
            Assert.AreEqual(1, configApplied);
            Assert.IsTrue(prefs.TurnWithTheMouse);

            // Open Configure Keyboard modal, rebind slot, save with OK.
            var kbBtn = hud.FindElement(0x10000204u);
            Assert.IsNotNull(kbBtn);
            kbBtn.Clicked?.Invoke(kbBtn);
            Assert.IsTrue(hud.Keyboard.IsOpen);
            Sync();

            var kbSaved = 0;
            hud.KeyboardBindingsSaved = () => kbSaved++;
            hud.Keyboard.AwaitingEntry = hud.Keyboard.Entries[0];
            hud.Keyboard.AwaitingSlot = 2;
            Assert.IsTrue(hud.HandleKeyboardBindInput("F9"));
            Assert.AreEqual("F9", hud.Keyboard.Entries[0].Binds[2]);

            var okBtn = hud.FindElement(0x1000002Cu);
            Assert.IsNotNull(okBtn);
            okBtn.Clicked?.Invoke(okBtn);
            Assert.IsFalse(hud.Keyboard.IsOpen);
            Assert.AreEqual(1, kbSaved);
            Assert.AreEqual("F9", prefs.GetKeyBinding("MoveForward", 2, ""));

            // Switch to Character Settings tab, toggle an option, Apply sends bitfields.
            var charTab = hud.FindElement(0x1000020Eu);
            Assert.IsNotNull(charTab);
            charTab.Clicked?.Invoke(charTab);
            Sync();

            CharacterOptions1? applied1 = null;
            hud.CharacterOptionsApplied = (o1, _) => applied1 = o1;
            hud.Options.SetPendingCharacterOption(CharacterOption.AutoRepeatAttacks, !hud.Options.GetPendingCharacterOption(CharacterOption.AutoRepeatAttacks));
            Sync();
            var applyBtn = hud.FindElement(0x10000211u)?.FindById(0x100001FCu);
            Assert.IsNotNull(applyBtn);
            applyBtn.Clicked?.Invoke(applyBtn);
            Assert.IsTrue(applied1.HasValue);
        }

        [TestMethod]
        public void HudKeyboardState_RebindsResolveActionsWithModifiersAndHolds()
        {
            var kb = new HudKeyboardState();
            var prefs = new ClientPreferencesStore();
            prefs.SetKeyBinding("MoveForward", 0, "I");
            prefs.SetKeyBinding("EmoteWave", 0, "Shift+F7");
            kb.LoadFromPreferences(prefs);

            Assert.IsTrue(kb.IsActionHeld("MoveForward", name => name == "I"));
            Assert.IsFalse(kb.IsActionHeld("MoveForward", name => name == "W"));
            Assert.IsTrue(kb.IsActionHeld("MoveForward", name => name == "Up"));

            Assert.IsTrue(kb.TryResolveAction("F7", shift: false, ctrl: false, alt: false, out var bareAction));
            Assert.AreEqual("ToggleQuest", bareAction);
            Assert.IsTrue(kb.TryResolveAction("F7", shift: true, ctrl: false, alt: false, out var actionId));
            Assert.AreEqual("EmoteWave", actionId);
        }

        [TestMethod]
        public void HudOptionsState_ExpandChatOptionMaskToLogTextType_Maps64BitMasksAndSyncsTabs()
        {
            // Compact 9-bit category mask expands to LogTextType channels.
            var combatExpanded = HudOptionsState.ExpandChatOptionMaskToLogTextType(1ul << 1);
            Assert.AreNotEqual(0ul, combatExpanded & (1ul << (int)ChatMessageType.Combat));
            Assert.AreNotEqual(0ul, combatExpanded & (1ul << 21));
            Assert.AreNotEqual(0ul, combatExpanded & (1ul << 22));

            var tradeAndLfg = HudOptionsState.ExpandChatOptionMaskToLogTextType((1ul << 6) | (1ul << 7));
            Assert.AreNotEqual(0ul, tradeAndLfg & (1ul << 28), "Trade category bit 6 must map to LogTextType 28.");
            Assert.AreNotEqual(0ul, tradeAndLfg & (1ul << 29), "LFG category bit 7 must map to LogTextType 29.");

            // Direct 64-bit LogTextType mask passes high channel bits through while stripping transient notice bit 26.
            var direct64 = (1ul << 27) | (1ul << 32) | (1ul << 33) | (1ul << ChatManager.TransientNoticeChannel);
            var expanded64 = HudOptionsState.ExpandChatOptionMaskToLogTextType(direct64);
            Assert.AreNotEqual(0ul, expanded64 & (1ul << 27));
            Assert.AreNotEqual(0ul, expanded64 & (1ul << 32));
            Assert.AreNotEqual(0ul, expanded64 & (1ul << 33));
            Assert.AreEqual(0ul, expanded64 & (1ul << ChatManager.TransientNoticeChannel));

            var hud = new HudController(loadRetailLayouts: false);
            var prefs = new ClientPreferencesStore();
            prefs.SetChatWindowFilter(1, (1ul << 1) | (1ul << 6));
            hud.ApplyPreferences(prefs);
            Assert.AreNotEqual(0ul, hud.Chat.Tabs[1].ChannelMask & (1ul << 21));
            Assert.AreNotEqual(0ul, hud.Chat.Tabs[1].ChannelMask & (1ul << 28));
            Assert.AreEqual(0ul, hud.Chat.Tabs[1].ChannelMask & (1ul << 29));
        }

        [TestMethod]
        public void HudController_TalkFocus_SwitchesAndAutoRevertsWithoutPlayerTarget()
        {
            var hud = new HudController(loadRetailLayouts: false);
            Assert.AreEqual(HudChatTalkFocus.Say, hud.ActiveTalkFocus);

            hud.SetTalkFocus(HudChatTalkFocus.Fellowship);
            Assert.AreEqual(HudChatTalkFocus.Fellowship, hud.ActiveTalkFocus);

            hud.SetTalkFocus(HudChatTalkFocus.TellSelected);
            Assert.AreEqual(HudChatTalkFocus.Say, hud.ActiveTalkFocus, "TellSelected without a player target must revert to Say.");

            hud.TargetName = "Asheron";
            hud.Social.IsWorldTargetPlayer = true;
            hud.SetTalkFocus(HudChatTalkFocus.TellSelected);
            Assert.AreEqual(HudChatTalkFocus.TellSelected, hud.ActiveTalkFocus);
        }
    }
}
