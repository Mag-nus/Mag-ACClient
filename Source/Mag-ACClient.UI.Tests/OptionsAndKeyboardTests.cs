using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using Mag_ACClient.UI;

namespace Mag_ACClient.UI.Tests
{
    [TestClass]
    public class OptionsAndKeyboardTests
    {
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

            parsed.ApplyMouseTurningDefaults();
            Assert.IsFalse(parsed.BuildingDetailTextures);
            Assert.AreEqual(0.95f, parsed.CameraStiffness, 1e-3f);
            Assert.AreEqual(50f, parsed.CameraAdjustmentSpeed, 1e-3f);
            Assert.AreEqual(0.7f, parsed.MouseLookSensitivity, 1e-3f);
            Assert.IsFalse(parsed.AlignCameraToSlope);
            Assert.IsTrue(parsed.InvertMouseY);
            Assert.IsTrue(parsed.TurnWithTheMouse);

            parsed.FullScreen = true;
            parsed.ResetConfigDefaults();
            Assert.IsFalse(parsed.FullScreen);
        }

        [TestMethod]
        public void HudOptionsState_EveryRowsStringsAreInTheDat()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            static void Check(uint tableId, string token) =>
                Assert.IsNotNull(UiElement.ResolveStringTableText(tableId, CharGenController.ComputeRetailStringHash(token)), token);

            foreach (var row in HudOptionsState.CharacterOptionRows)
            {
                Check(0x23000003, row.Token);
                if (!row.IsHeader)
                    Check(0x23000003, row.Token + "_Help");
            }

            foreach (var row in HudOptionsState.ChatOptionRows)
            {
                if (row.IsSlider)
                    continue;

                Check(row.IsHeader ? 0x23000003u : 0x2300000Du, row.Token);
                if (!row.IsHeader)
                    Check(0x2300000D, row.Token + "_Desc");
            }

            foreach (var row in HudOptionsState.ConfigOptionRows)
            {
                Check(0x23000003, row.Token);
                if (row.Kind != HudConfigOptionKind.Header)
                    Check(0x23000003, row.Token + "_Help");
                if (row.SliderToken != null)
                {
                    Check(0x23000003, row.SliderToken);
                    Check(0x23000003, row.SliderToken + "_Help");
                }
            }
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
            opts.SnapshotCharacterOptions();
            Assert.IsFalse(opts.CharacterDirty);

            opts.SetPendingChatInactiveOpacity(0.9f);
            Assert.IsTrue(opts.PendingChatActiveOpacity >= opts.PendingChatInactiveOpacity);
            opts.SetPendingChatActiveOpacity(0.2f);
            Assert.IsTrue(opts.PendingChatInactiveOpacity <= opts.PendingChatActiveOpacity);
        }

        [TestMethod]
        public void HudController_OptionsTabsAndKeyboardModal_BindAndSaveCleanly()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var hud = new HudController(loadRetailLayouts: true) { ShowPanelsDock = true };
            var prefs = new ClientPreferencesStore();
            hud.Options.LoadPreferences(prefs);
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

            var bar = hud.FindElement(0x10000026u);
            var thumb = bar.ScrollbarThumb.Bounds;
            hud.HandleMouseDown(thumb.X + 2, thumb.Y + 2);
            hud.HandleMouseMove(thumb.X + 2, thumb.Y + 42);
            hud.HandleMouseUp();
            var dragged = bar.ScrollbarTarget.Offset;
            Assert.IsTrue(dragged > 0, "The thumb can be dragged.");

            Sync();
            hud.HandleMouseDown(thumb.X + 2, bar.Bounds.Y + bar.Bounds.Height * 3 / 4);
            hud.HandleMouseUp();
            Assert.IsTrue(bar.ScrollbarTarget.Offset > dragged, "A press on the track pages.");

            var kbSaved = 0;
            hud.KeyboardBindingsSaved = () => kbSaved++;
            hud.Keyboard.AwaitingEntry = hud.Keyboard.Entries[0];
            hud.Keyboard.AwaitingSlot = 2;
            Assert.IsTrue(hud.HandleKeyboardBindInput("F7"));
            Assert.AreEqual("F7", hud.Keyboard.Entries[0].Binds[2]);

            var okBtn = hud.FindElement(0x1000002Cu);
            Assert.IsNotNull(okBtn);
            okBtn.Clicked?.Invoke(okBtn);
            Assert.IsFalse(hud.Keyboard.IsOpen);
            Assert.AreEqual(1, kbSaved);
            Assert.AreEqual("F7", hud.Keyboard.Entries[0].SavedBinds[2]);

            // Switch to Character Settings tab, toggle an option, Apply sends bitfields.
            hud.SelectOptionsSubPage(0x10000211u);
            Sync();

            // Hovering a row shows the dat's help for it. Rows are only drawn with a font.
            var font = UiFont.LoadFromDat(0x40000000u, _ => (256, 256));
            hud.Layout(1280, 720);
            hud.BuildDrawList(drawList, _ => (32, 32), _ => font);
            var page = hud.FindElement(0x10000211u);
            var help = string.Empty;
            for (var y = page.Bounds.Y; y < page.Bounds.Bottom && !help.StartsWith("When enabled the camera", StringComparison.Ordinal); y += 4)
            {
                hud.HandleMouseMove(page.Bounds.X + 40, y);
                hud.Update(1.0);
                help = hud.ActiveTooltipText ?? string.Empty;
            }
            StringAssert.StartsWith(help, "When enabled the camera");

            var charApplied = 0;
            hud.CharacterOptionsApplied = () => charApplied++;
            hud.Options.SetPendingCharacterOption(CharacterOption.AutoRepeatAttacks, !hud.Options.GetPendingCharacterOption(CharacterOption.AutoRepeatAttacks));
            Sync();
            var applyBtn = hud.FindElement(0x10000211u)?.FindById(0x100001FCu);
            Assert.IsNotNull(applyBtn);
            applyBtn.Clicked?.Invoke(applyBtn);
            Assert.IsTrue(charApplied > 0);
        }

        // retail: UIElement_ListBox::InqScrollDelta steps a list by its average row.
        [TestMethod]
        public void HudController_ChatOptions_WheelScrollsByTheAverageRow()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var hud = new HudController(loadRetailLayouts: true) { ShowPanelsDock = true };
            hud.Options.LoadPreferences(new ClientPreferencesStore());
            hud.SelectTab(HudPanelTab.Options);
            hud.SelectOptionsSubPage(0x1000050Cu);
            void Sync()
            {
                hud.Layout(1280, 720);
                hud.BuildDrawList(new UiDrawList(), _ => (32, 32), _ => null);
            }
            Sync();

            var list = hud.FindElement(0x1000050Du);
            Assert.IsTrue(hud.HandleScroll(list.Bounds.X + 10, list.Bounds.Y + 10, -1));
            Sync();
            Assert.AreEqual(-(list.Children.Sum(row => row.AuthoredHeight) / list.Children.Count), list.Children[0].AuthoredY);
        }

        // retail: UIOption_CheckboxBitfield64, a row covering several chat types has a lamp for some of them being on
        [TestMethod]
        public void HudController_ChatFilterRow_ShowsSomeAllAndNoneOfItsTypes()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var hud = new HudController(loadRetailLayouts: true) { ShowPanelsDock = true };
            hud.Options.LoadPreferences(new ClientPreferencesStore());
            hud.SelectTab(HudPanelTab.Options);
            hud.SelectOptionsSubPage(0x1000050Cu);
            void Sync()
            {
                hud.Layout(1280, 720);
                hud.BuildDrawList(new UiDrawList(), _ => (32, 32), _ => null);
            }
            Sync();

            // chat window 1, whose Area Speech row covers two types
            var filters = hud.FindElement(0x1000050Du).Children.Where(row => row.GameDataId(0x10000082u) != 0).ElementAt(1);
            var box = filters.Children.Select(row => row.FindById(0x10000219u)).First(b => b.Text.StartsWith("Area"));
            var lamp = box.Children[0];

            hud.Options.PendingChatFilters[1] = 0x1000ul;
            Sync();
            Assert.AreEqual(UiElement.StateSelected, box.StateId);
            Assert.AreEqual(0x06004D19u, lamp.ImageTextureId);
            Assert.AreEqual(2u, lamp.ImageDrawMode);

            hud.Options.PendingChatFilters[1] = 0x1004ul;
            Sync();
            Assert.AreEqual(0x06004D17u, lamp.ImageTextureId);

            box.Clicked(box);
            Sync();
            Assert.AreEqual(0ul, hud.Options.PendingChatFilters[1]);
            Assert.AreEqual(0x06004D15u, lamp.ImageTextureId);
        }

        [TestMethod]
        public void HudKeyboardState_RebindsResolveActionsWithModifiersAndHolds()
        {
            var kb = new HudKeyboardState();
            kb.SetSavedBind("MoveForward", 0, "I");
            kb.SetSavedBind("ToggleQuest", 0, "F7");
            kb.SetSavedBind("Emote:Wave", 0, "Shift+F7");

            Assert.IsTrue(kb.IsActionHeld("MoveForward", name => name == "I"));
            Assert.IsFalse(kb.IsActionHeld("MoveForward", name => name == "W"));
            Assert.IsTrue(kb.IsActionHeld("MoveForward", name => name == "Up"));

            Assert.IsTrue(kb.TryResolveAction("F7", shift: false, ctrl: false, alt: false, out var bareAction));
            Assert.AreEqual("ToggleQuest", bareAction);
            Assert.IsTrue(kb.TryResolveAction("F7", shift: true, ctrl: false, alt: false, out var actionId));
            Assert.AreEqual("Emote:Wave", actionId);
        }

        [TestMethod]
        public void HudKeyboardState_ListsTheDatsActionsByModeAndConflictingMaps()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var kb = new HudKeyboardState();
            Assert.AreEqual(306, kb.Entries.Count);
            Assert.AreEqual(306, kb.Entries.Select(e => e.ActionKey).Distinct().Count(), "bindings are stored by name");
            Assert.AreEqual("Movement", kb.Entries.Find(e => e.ActionKey == "MoveForward").Header);
            Assert.AreEqual("Strafe Left", kb.Entries.Find(e => e.ActionKey == "SidestepLeft").Label);

            string Resolve(string key, bool ctrl = false, bool alt = false) =>
                kb.TryResolveAction(key, false, ctrl, alt, out var action) ? action : null;

            Assert.AreEqual("Shortcut1", Resolve("1"));
            Assert.IsNull(Resolve("Delete"));
            kb.CombatMode = CombatMode.Melee;
            Assert.AreEqual("AttackLow", Resolve("Delete"));
            kb.CombatMode = CombatMode.Missile;
            Assert.AreEqual("MissileAttackLow", Resolve("Delete"));
            kb.CombatMode = CombatMode.Magic;
            Assert.AreEqual("PrevSpell", Resolve("Delete"));
            Assert.AreEqual("FirstSpell", Resolve("Delete", ctrl: true));
            Assert.AreEqual("SpellSlot1", Resolve("1"));
            Assert.AreEqual("Shortcut1", Resolve("1", ctrl: true));
            Assert.AreEqual("Shortcut10", Resolve("1", alt: true));

            Assert.IsTrue(kb.IsActionHeld("MoveForward", name => name == "Up"));
            kb.AlternateCamera = true;
            Assert.IsFalse(kb.IsActionHeld("MoveForward", name => name == "Up"));
            Assert.IsTrue(kb.IsActionHeld("AlternateCameraUp", name => name == "Up"));

            // melee, missile and magic share keys; a key in one of them does conflict with movement
            var low = kb.Entries.Find(e => e.ActionKey == "AttackLow");
            Assert.AreEqual(0, kb.FindConflicts("Delete", low, 0).Count);
            Assert.AreEqual("MoveForward", kb.FindConflicts("W", low, 0).Single().Entry.ActionKey);

            Assert.IsTrue(kb.TryResolveAction("F1", shift: false, ctrl: false, alt: false, out var help));
            Assert.AreEqual("OpenHelp", help);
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

            // Direct 64-bit LogTextType mask passes high channel bits through, the Error option's bit 26 with them.
            var direct64 = (1ul << 27) | (1ul << 32) | (1ul << 33) | (1ul << ChatManager.TransientNoticeChannel);
            var expanded64 = HudOptionsState.ExpandChatOptionMaskToLogTextType(direct64);
            Assert.AreNotEqual(0ul, expanded64 & (1ul << 27));
            Assert.AreNotEqual(0ul, expanded64 & (1ul << 32));
            Assert.AreNotEqual(0ul, expanded64 & (1ul << 33));
            Assert.AreNotEqual(0ul, expanded64 & (1ul << ChatManager.TransientNoticeChannel));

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
            Assert.AreEqual(HudChatTalkFocus.Say, hud.ActiveTalkFocus, "TellSelected without a target must revert to Say.");

            hud.SetSpeakTarget(5u, "Asheron");
            hud.SetTalkFocus(HudChatTalkFocus.TellSelected);
            Assert.AreEqual(HudChatTalkFocus.TellSelected, hud.ActiveTalkFocus);

            // The target stays when the selection goes, and losing it drops the focus to All.
            hud.TargetName = string.Empty;
            Assert.AreEqual(HudChatTalkFocus.TellSelected, hud.ActiveTalkFocus);
            hud.SetSpeakTarget(0u, null);
            Assert.AreEqual(HudChatTalkFocus.Say, hud.ActiveTalkFocus);

            // A focus that stops being available drops to All too.
            hud.SetTalkFocus(HudChatTalkFocus.Fellowship);
            hud.RevertUnavailableTalkFocus();
            Assert.AreEqual(HudChatTalkFocus.Say, hud.ActiveTalkFocus);
        }

        [TestMethod]
        public void ClientPreferencesStore_WritesRetailTokensAndTwoDecimalFloats()
        {
            var store = ClientPreferencesStore.Parse(new[] { "[Chat]", "FontSize=3" });
            Assert.AreEqual(3, store.ChatFontSize, "Legacy [Chat] FontSize must still load as fallback.");

            store.LandscapeDrawDistance = 15;
            store.LandscapeTextureDetail = "Very Low";
            store.EnvironmentTextureDetail = "Very High";
            store.ChatFontFace = "Palatino Linotype";
            store.ChatFontSize = 4;
            store.CameraAdjustmentSpeed = 40f;
            store.AmbientSoundEnabled = true;
            store.EffectSoundEnabled = false;

            Assert.AreEqual("VeryHigh", store.GetString("Render", "LandscapeDrawDistance"));
            Assert.AreEqual("VeryLow", store.GetString("Render", "LandscapeTextureDetail"));
            Assert.AreEqual("VeryHigh", store.GetString("Render", "EnvironmentTextureDetail"));
            Assert.AreEqual(3, store.LandscapeTextureDetailShift);
            Assert.AreEqual(0, store.EnvironmentTextureDetailShift);
            Assert.AreEqual("Very Low", store.LandscapeTextureDetailLabel);
            Assert.AreEqual("Very High", store.EnvironmentTextureDetailLabel);
            Assert.AreEqual("PalatinoLinotype", store.GetString("UI", "ChatFontFace"));
            Assert.AreEqual("Palatino Linotype", store.ChatFontFaceLabel);
            Assert.AreEqual("XL", store.GetString("UI", "ChatFontSize"));
            Assert.IsNull(store.GetString("Chat", "FontSize", null), "Setting ChatFontSize must remove legacy [Chat] FontSize duplicate.");
            Assert.AreEqual("40.00", store.GetString("Camera", "AdjustmentSpeed"));
            Assert.AreEqual("True", store.GetString("Sound", "AmbientSoundDisabled"));
            Assert.AreEqual("False", store.GetString("Sound", "SoundDisabled"));

            store.LandscapeDrawDistance = 12;
            Assert.AreEqual("12", store.GetString("Render", "LandscapeDrawDistance"), "Non-preset draw distance must serialize as integer.");
            Assert.AreEqual(12, store.LandscapeDrawDistance);
        }

        [TestMethod]
        public void HudKeyboardState_SavesTheKeymapFileAndKeepsWhatThePageCannotShow()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var tempDir = Path.Combine(Path.GetTempPath(), "magac-keymap-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tempDir);
                var path = Path.Combine(tempDir, "custom.keymap");
                File.WriteAllText(path, KeymapSample);

                var kb = new HudKeyboardState();
                Assert.IsTrue(kb.LoadFromKeymapFile(path));
                var forward = kb.Entries.Find(e => e.ActionKey == "MoveForward");
                CollectionAssert.AreEqual(new[] { "W", "Shift+MouseButton4", "" }, forward.Binds);
                Assert.AreEqual("MouseMiddle", kb.Entries.Find(e => e.ActionKey == "CameraMouseLook").Binds[0]);
                // an action the file doesn't bind has no key
                Assert.AreEqual(string.Empty, kb.Entries.Find(e => e.ActionKey == "Jump").Binds[0]);

                forward.Binds[0] = "E";
                kb.SaveToKeymapFile(path);
                var saved = File.ReadAllText(path);
                StringAssert.Contains(saved, "MovementForward [ \"\" [ 0 DIK_E ] ]");
                StringAssert.Contains(saved, "MovementForward [ \"\" [ 1 DIMOFS_BUTTON3 ] 0x00000001 ]");
                StringAssert.Contains(saved, "MovementForward [ \"\" [ 3 DIJOFS_POV0 POVUp ] ]");
                StringAssert.Contains(saved, "SelectDblLeft [ \"\" [ 1 DIMOFS_BUTTON0 ] 0x00000000 MouseDblClick ]");
                StringAssert.Contains(saved, "Joystick [ 272C4700-A207-11F1-8001-444553540000 ]");
                Assert.IsFalse(saved.Contains("DIK_W"), "The replaced key is gone.");

                // a fresh HUD takes the file the preferences name
                var hud = new HudController(loadRetailLayouts: false) { PreferencesDirectory = tempDir };
                hud.ApplyPreferences(new ClientPreferencesStore { KeymapFile = "custom.keymap" });
                Assert.AreEqual("E", hud.Keyboard.Entries.Find(e => e.ActionKey == "MoveForward").Binds[0]);

                File.WriteAllText(path, "MoveForward=I||");
                Assert.IsFalse(kb.LoadFromKeymapFile(path), "A file that is no keymap is refused.");
                Assert.AreEqual("E", forward.Binds[0]);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestMethod]
        public void HudController_WritesAMissingKeymap_AndSavingItUnchangedKeepsItsText()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var tempDir = Path.Combine(Path.GetTempPath(), "magac-keymap-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tempDir);
                var hud = new HudController(loadRetailLayouts: false) { PreferencesDirectory = tempDir };
                hud.ApplyPreferences(new ClientPreferencesStore { KeymapFile = "mine.keymap" });
                var path = Path.Combine(tempDir, "mine.keymap");

                hud.WriteMissingKeymap();
                var first = File.ReadAllText(path);
                Assert.IsFalse(first.Contains("CharacterOptionCommands"), "No block for a map with nothing bound.");

                var kb = new HudKeyboardState();
                Assert.IsTrue(kb.LoadFromKeymapFile(path));
                kb.SaveToKeymapFile(path);
                Assert.AreEqual(first, File.ReadAllText(path));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestMethod]
        public void HudController_BindsMouseButtonsAsRetailDoes()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var hud = new HudController(loadRetailLayouts: false);
            hud.SetKeyboardModalOpen(true);
            var forward = hud.Keyboard.Entries.Find(e => e.ActionKey == "MoveForward");
            void Press(string bind)
            {
                hud.Keyboard.AwaitingEntry = forward;
                hud.Keyboard.AwaitingSlot = 2;
                Assert.IsTrue(hud.HandleKeyboardBindInput(bind));
            }

            Press("F20");
            Assert.IsTrue(hud.IsAwaitingKeybind, "A key no keymap can name is ignored.");
            Assert.IsTrue(hud.HandleKeyboardBindInput("KeypadEqual"));
            Assert.AreEqual("KeypadEqual", forward.Binds[2]);
            Press("MouseLeft");
            Assert.IsTrue(hud.IsAwaitingKeybind, "The plain left button is ignored.");
            Assert.IsTrue(hud.HandleKeyboardBindInput("MouseRight"));
            Assert.AreEqual("MouseRight", forward.Binds[2]);
            Press("Ctrl+Escape");
            Assert.AreEqual("MouseRight", forward.Binds[2]);

            // Enter is Begin Chat Mode's key, so binding it asks first
            Press("Enter");
            Assert.IsTrue(hud.HasActiveConfirmation);
            hud.RespondToConfirmation(true);
            Assert.AreEqual("Enter", forward.Binds[2]);
        }

        [TestMethod]
        public void HudKeyboardState_SavingKeepsTheOrderOfMoreBindingsThanThePageShows()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DAT files not present.");

            var tempDir = Path.Combine(Path.GetTempPath(), "magac-keymap-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tempDir);
                var path = Path.Combine(tempDir, "custom.keymap");
                var sample = KeymapSample
                    .Replace("1 [ 0 DIK_LSHIFT ]", "1 [ 0 DIK_LCONTROL ]")
                    .Replace("MovementForward [ \"\" [ 1 DIMOFS_BUTTON3 ] 0x00000001 ]", """
                        MovementForward [ "" [ 0 DIK_E ] 0x00000001 ]
                        MovementForward [ "" [ 0 DIK_R ] ]
                        MovementForward [ "" [ 0 DIK_T ] ]
                        """);
                File.WriteAllText(path, sample);

                var kb = new HudKeyboardState();
                Assert.IsTrue(kb.LoadFromKeymapFile(path));
                var forward = kb.Entries.Find(e => e.ActionKey == "MoveForward");
                CollectionAssert.AreEqual(new[] { "W", "Ctrl+E", "R" }, forward.Binds, "The file's metakeys say what each bit is.");

                forward.Binds[1] = string.Empty;
                kb.SaveToKeymapFile(path);
                CollectionAssert.AreEqual(new[] { "W", "R", "T" }, forward.Binds);
                forward.Binds[0] = "Y";
                kb.SaveToKeymapFile(path);
                Assert.IsTrue(kb.LoadFromKeymapFile(path));
                CollectionAssert.AreEqual(new[] { "Y", "R", "T" }, forward.Binds);

                kb.RestoreDefaults();
                kb.SaveToKeymapFile(path);
                kb.RestoreDefaults();
                Assert.IsTrue(kb.Dirty, "Restored defaults are saved even when the cells already show them.");

                File.WriteAllText(path, "edited by hand");
                kb.SaveToKeymapFile(path);
                Assert.AreEqual("edited by hand", File.ReadAllText(path + ".bak"));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestMethod]
        public void KeyNames_RightHandModifiersAreKeysOfTheirOwn_AndCharactersFollowTheLayout()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var keymap = HudKeyActions.BuildDefaultKeymap();
            Assert.IsTrue(HudKeyActions.TryGetControl(keymap, "RightCtrl", out var control));
            Assert.AreEqual("RightCtrl", HudKeyActions.BindName(keymap, HudKeyActions.NewBinding(control, 1)));

            var kb = new HudKeyboardState();
            Assert.IsTrue(kb.IsActionHeld("TurnLeft", k => k == "A" || k == "RightCtrl"));

            try
            {
                HudKeyActions.LayoutKeyName = name => name == "Q" ? "a" : null;
                Assert.AreEqual("Ctrl+A", HudKeyActions.DisplayName("Ctrl+Q"));
                Assert.AreEqual("Right Shift", HudKeyActions.DisplayName("RightShift"));
                Assert.AreEqual("Space", HudKeyActions.DisplayName("Space"));
            }
            finally
            {
                HudKeyActions.LayoutKeyName = null;
            }
        }

        // Lines as retail writes them.
        private const string KeymapSample = """
            #Asheron's Call: Throne of Destiny Keymap File
            "User Defined Keymap" [ 00000000-0000-0000-0000-000000000000 ]

            Devices
            [
              Keyboard [ GUID_SysKeyboard ]
              Mouse [ GUID_SysMouse ]
              Virtual [ GUID_Virtual ]
              Joystick [ 272C4700-A207-11F1-8001-444553540000 ]
            ]

            MetaKeys
            [
              1 [ 0 DIK_LSHIFT ]
            ]

            Bindings
            [
              MovementCommands
              [
                MovementForward [ "" [ 0 DIK_W ] ]
                MovementForward [ "" [ 1 DIMOFS_BUTTON3 ] 0x00000001 ]
                MovementForward [ "" [ 3 DIJOFS_POV0 POVUp ] ]
              ]

              CameraControls
              [
                CameraInstantMouseLook [ "" [ 1 DIMOFS_BUTTON2 ] ]
              ]

              MouseCommands
              [
                SelectDblLeft [ "" [ 1 DIMOFS_BUTTON0 ] 0x00000000 MouseDblClick ]
              ]
            ]
            """;

        [TestMethod]
        public void HudController_ResolveChatFontDid_ResolvesAll25RetailCombinationsOnEoRDats()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("EoR Dats folder not found.");

            string[] faces = { "Arial", "CourierNew", "PalatinoLinotype", "Tahoma", "TimesNewRoman" };
            var distinct = new System.Collections.Generic.HashSet<uint>();
            foreach (var face in faces)
                for (var size = 0; size <= 4; size++)
                {
                    var did = HudController.ResolveChatFontDid(face, size);
                    Assert.AreNotEqual(0u, did, $"Missing retail font DID for Chat_{face}_{ClientPreferencesStore.ChatFontSizeToToken(size)}.");
                    Assert.AreEqual(0x40000000u, did & 0xFF000000u, $"Expected Font DID 0x40xxxxxx for {face}/{size}, got 0x{did:X8}.");
                    distinct.Add(did);
                }
            Assert.IsTrue(distinct.Count >= 15, $"Expected distinct font DIDs across 5 faces x 5 sizes, got {distinct.Count}.");
        }

        [TestMethod]
        public void HudController_ConfigPage_AppliesAtOnceAndRevertsUnconfirmed()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var hud = new HudController(loadRetailLayouts: true) { ShowPanelsDock = true };
            var prefs = new ClientPreferencesStore { Resolution = "1920x1080" };
            hud.Options.LoadPreferences(prefs);
            hud.SelectTab(HudPanelTab.Options);

            var drawList = new UiDrawList();
            void Sync()
            {
                hud.Layout(1280, 720);
                hud.BuildDrawList(drawList, _ => (32, 32), _ => null);
            }
            Sync();

            var live = "";
            hud.ConfigOptionsChanged = p => live = p.Resolution;
            hud.SelectOptionsSubPage(0x10000213u);
            Sync();

            // Default takes effect at once, and a new resolution asks to be confirmed.
            var defaultBtn = hud.FindElement(0x10000213u)?.FindById(0x100001FEu);
            Assert.IsNotNull(defaultBtn);
            defaultBtn.Clicked?.Invoke(defaultBtn);
            Assert.AreEqual("1280x720", live);
            Assert.AreEqual("1920x1080", prefs.Resolution, "Nothing is kept until it is applied.");
            Assert.IsTrue(hud.HasActiveConfirmation);

            // With no answer in 10 seconds the resolution goes back.
            hud.Update(11.0);
            Assert.IsFalse(hud.HasActiveConfirmation);
            Assert.AreEqual("1920x1080", live);

            // A resolution that was never chosen stays unset, so the window keeps its size.
            var unset = new ClientPreferencesStore();
            hud.Options.LoadPreferences(unset);
            defaultBtn.Clicked?.Invoke(defaultBtn);
            hud.Update(11.0);
            Assert.IsFalse(hud.Options.PendingPreferences.HasExplicitResolution);
            hud.Options.LoadPreferences(prefs);

            // Leaving the page puts back what wasn't applied.
            hud.Options.PendingPreferences.FieldOfView = 120f;
            hud.Options.ConfigDirty = true;
            hud.SelectOptionsSubPage(0x10000211u);
            Sync();
            Assert.IsFalse(hud.Options.ConfigDirty);
            Assert.AreEqual(prefs.FieldOfView, hud.Options.PendingPreferences.FieldOfView);
        }

        [TestMethod]
        public void HudController_KeyboardModal_ConflictPromptAndClear()
        {
            var hud = new HudController(loadRetailLayouts: false);
            hud.SetKeyboardModalOpen(true);
            var moveForward = hud.Keyboard.Entries.Find(e => e.ActionKey == "MoveForward");
            var toggleSkills = hud.Keyboard.Entries.Find(e => e.ActionKey == "ToggleSkills");
            Assert.IsNotNull(moveForward);
            Assert.IsNotNull(toggleSkills);
            Assert.AreEqual("F9", toggleSkills.Binds[0]);

            // Binding a key already used by ToggleSkills triggers conflict confirmation.
            hud.Keyboard.AwaitingEntry = moveForward;
            hud.Keyboard.AwaitingSlot = 2;
            Assert.IsTrue(hud.HandleKeyboardBindInput("F9"));
            Assert.IsTrue(hud.HasActiveConfirmation);
            Assert.AreEqual(string.Empty, moveForward.Binds[2], "Must wait for confirmation before overwriting.");

            // Confirming clears ToggleSkills and assigns MoveForward.
            hud.RespondToConfirmation(true);
            Assert.IsFalse(hud.HasActiveConfirmation);
            Assert.AreEqual("F9", moveForward.Binds[2]);
            Assert.AreEqual(string.Empty, toggleSkills.Binds[0]);
        }

        [TestMethod]
        [DataRow("zzone", "zzone.keymap")]
        [DataRow("zztwo.keymap", "zztwo.keymap")]
        [DataRow("zzthree.txt", "zzthree.txt.keymap")]
        [DataRow("zzfive.", "zzfive..keymap")]
        public void NormalizeKeymapFilename_AddsTheExtensionAsRetailDoes(string typed, string saved) =>
            Assert.AreEqual(saved, HudKeyboardState.NormalizeKeymapFilename(typed));

        [TestMethod]
        public void HudController_KeyboardModal_SaveAsAndLoadKeymapTextPrompts_RoundTrip()
        {
            if (!RetailDats.TryLoad())
                Assert.Inconclusive("Retail DATs not found.");

            var tempDir = Path.Combine(Path.GetTempPath(), "mag-acclient-keymap-prompt-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var hud = new HudController(loadRetailLayouts: true) { PreferencesDirectory = tempDir };
                var prefs = new ClientPreferencesStore();
                hud.Options.LoadPreferences(prefs);
                hud.SetKeyboardModalOpen(true);

                var moveForward = hud.Keyboard.Entries.Find(e => e.ActionKey == "MoveForward");
                Assert.IsNotNull(moveForward);
                moveForward.Binds[0] = "F2";

                // Trigger Save As button, type a >16-char filename into the empty box, and press Enter.
                var saveAsBtn = hud.FindElement(0x10000029u);
                Assert.IsNotNull(saveAsBtn);
                saveAsBtn.Clicked?.Invoke(saveAsBtn);
                Assert.IsTrue(hud.HasActiveConfirmation);
                foreach (var ch in "my_custom_long_profile")
                    hud.HandleChar(ch);
                hud.HandleChar('\r');

                Assert.IsFalse(hud.HasActiveConfirmation);
                Assert.AreEqual("my_custom_long_profile.keymap", hud.Keyboard.KeymapFile);
                Assert.IsTrue(File.Exists(Path.Combine(tempDir, "my_custom_long_profile.keymap")));

                // Modify binding, then Load the saved keymap back from the pick list, which starts at the current file.
                moveForward.Binds[0] = "W";
                var loadBtn = hud.FindElement(0x10000027u);
                Assert.IsNotNull(loadBtn);
                loadBtn.Clicked?.Invoke(loadBtn);
                Assert.IsTrue(hud.TryDismissEscapeModal());
                Assert.IsFalse(hud.HasActiveConfirmation);
                Assert.IsTrue(hud.Keyboard.IsOpen, "Escape closes the pick list, not the page under it.");
                Assert.AreEqual("W", moveForward.Binds[0]);
                loadBtn.Clicked?.Invoke(loadBtn);
                Assert.IsTrue(hud.HasActiveConfirmation);
                hud.RespondToConfirmation(true);

                Assert.IsFalse(hud.HasActiveConfirmation);
                Assert.AreEqual("F2", moveForward.Binds[0]);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [TestMethod]
        public void CharGenModel_FormatName_TrimsBothLeadingAndTrailingBrackets()
        {
            Assert.AreEqual("Asheron", CharGenModel.FormatName(" [Asheron] "));
            Assert.AreEqual("Viamontian", CharGenModel.FormatName("[[Viamontian]]"));
        }
    }
}
