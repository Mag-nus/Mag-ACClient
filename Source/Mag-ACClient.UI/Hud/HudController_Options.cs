using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        private const uint OptionDialogTableId = 0x23000004u;

        private UiElement shownOptionsPage;
        private Action<uint> optionsSubTabSelector;
        private uint activeOptionsSubPageId;

        public uint ActiveOptionsSubPageId => activeOptionsSubPageId;

        public void SelectOptionsSubPage(uint subPageId) => optionsSubTabSelector?.Invoke(subPageId);

        public void ToggleOptionsPanel()
        {
            if (ShowPanelsDock && ActiveTab == HudPanelTab.Options && (activeOptionsSubPageId == 0 || activeOptionsSubPageId == OptionsGameplayPageId))
                ShowPanelsDock = false;
            else
            {
                SelectTab(HudPanelTab.Options);
                ShowPanelsDock = true;
                optionsSubTabSelector?.Invoke(OptionsGameplayPageId);
            }
        }

        public bool TryDismissEscapeModal()
        {
            if (Keyboard.IsOpen)
            {
                if (HasOpenDropdown)
                    CloseDropdown();
                else if (openDialogs.FindLast(d => d.Request.Queue == DialogQueueKeymap) is { } dialog)
                    RespondToDialog(dialog, false);
                else
                {
                    Keyboard.Revert();
                    SetKeyboardModalOpen(false);
                }
                return true;
            }
            if (Barber.IsOpen)
            {
                CloseBarberModal(notifyCancelled: true);
                return true;
            }
            if (HasOpenDropdown)
            {
                CloseDropdown();
                return true;
            }
            return false;
        }

        public void SetKeyboardModalOpen(bool open)
        {
            Keyboard.IsOpen = open;
            EndKeyCapture();
            if (open)
                LoadKeyboardBindings(Options.SavedPreferences);
            if (keyboardModalPanel != null)
                keyboardModalPanel.Visible = open;
        }

        private static string KeymapString(string id, string fallback, params string[] values) =>
            UiElement.FormatStringTableText(OptionDialogTableId, CharGenController.ComputeRetailStringHash(id), values, fallback);

        // retail: UIOption_ActionKeyMap::InitiateBinding
        private void BeginKeyCapture(HudKeyBindingEntry entry, int slot)
        {
            Keyboard.AwaitingEntry = entry;
            Keyboard.AwaitingSlot = slot;
            ShowWaitDialog(KeymapString("ID_ActionKeyMap_MapInstructions",
                $"The next key you press or mouse button that you click will be mapped to the '{entry.Label}' action.\n\nPress the ESC key to cancel.",
                entry.Label), DialogQueueKeymap);
        }

        private void EndKeyCapture()
        {
            Keyboard.AwaitingEntry = null;
            Keyboard.AwaitingSlot = -1;
            CloseWaitDialog();
        }

        /// <summary>
        /// Takes the key or mouse button a keyboard page cell waits for, under its bound name.
        /// False when none waits.
        /// retail: UIOption_ActionKeyMap::KeyHitHandler
        /// </summary>
        public bool HandleKeyboardBindInput(string keyName)
        {
            if (!IsAwaitingKeybind || string.IsNullOrWhiteSpace(keyName))
                return false;

            // the plain left button can't be bound, and the cell waits on
            if (keyName == "MouseLeft")
                return true;

            // a key that no keymap can name leaves the cell waiting
            var cancelled = keyName.EndsWith("Escape", StringComparison.OrdinalIgnoreCase);
            if (!cancelled && !Keyboard.CanBind(keyName))
                return true;

            var entry = Keyboard.AwaitingEntry;
            var slot = Keyboard.AwaitingSlot;
            EndKeyCapture();

            if (cancelled || Array.Exists(entry.Binds, bind => string.Equals(bind, keyName, StringComparison.OrdinalIgnoreCase)))
                return true;

            if (Keyboard.IsBoundToFixedAction(keyName, entry))
            {
                ShowPopupNotice(KeymapString("ID_ActionKeyMap_NonUserBindableBinding",
                    $"'{keyName}' is currently bound to a non user-bindable action. Please select a different binding.", keyName),
                    modal: true, queue: DialogQueueKeymap);
                return true;
            }

            var conflicts = Keyboard.FindConflicts(keyName, entry, slot);
            if (conflicts.Count == 0)
            {
                entry.Binds[slot] = keyName;
                return true;
            }

            var labels = new List<string>(conflicts.Count);
            foreach (var conflict in conflicts)
                if (!labels.Contains(conflict.Entry.Label))
                    labels.Add(conflict.Entry.Label);

            var text = labels.Count == 1
                ? KeymapString("ID_ActionKeyMap_OverwriteExistingBinding",
                    $"'{keyName}' is currently bound to '{labels[0]}'. Do you wish to erase that binding?", keyName, labels[0])
                : KeymapString("ID_ActionKeyMap_OverwriteExistingBindings",
                    $"'{keyName}' conflicts with the following bindings:\n{string.Join("\n", labels)}\nDo you wish to erase those bindings?",
                    keyName, string.Join("\n", labels.ConvertAll(label => KeymapString("ID_ActionKeyMap_Binding", $"'{label}' ('{keyName}')", label, keyName))));
            ShowLocalConfirmation(text, accepted =>
            {
                if (!accepted)
                    return;
                foreach (var conflict in conflicts)
                    conflict.Entry.Binds[conflict.Slot] = string.Empty;
                entry.Binds[slot] = keyName;
            }, modal: true, queue: DialogQueueKeymap);
            return true;
        }

        private static string OptionText(string token, string fallback)
        {
            if (token == null)
                return fallback;

            var tableId = token.StartsWith("ID_ChatOption_TextFilter_", StringComparison.Ordinal) ? 0x2300000Du : 0x23000003u;
            return UiElement.ResolveStringTableText(tableId, CharGenController.ComputeRetailStringHash(token), fallback);
        }

        // retail: PlayerOptionPage::SetToggleLabel, gmClient::InitUIPreferences
        private string ResolveOptionTooltip(int x, int y)
        {
            foreach (var (rect, option) in visibleCharOptionRows)
            {
                if (rect.Contains(x, y))
                {
                    var row = Array.Find(HudOptionsState.CharacterOptionRows, r => !r.IsHeader && r.Option == option);
                    return OptionText(row.Token + "_Help", null);
                }
            }

            foreach (var (rect, _, rowIndex) in visibleChatOptionRows)
            {
                if (rect.Contains(x, y))
                {
                    var row = HudOptionsState.ChatOptionRows[rowIndex];
                    if (row.IsSlider)
                        return UiElement.ResolveStringTableText(0x23000003, row.ChannelBit == 0 ? 0x0E688803u : 0x053DD8C3u);

                    return OptionText(row.Token + "_Desc", null);
                }
            }

            foreach (var (rect, _, sliderRect, rowIndex) in visibleConfigOptionRows)
            {
                if (rect.Contains(x, y))
                {
                    var row = HudOptionsState.ConfigOptionRows[rowIndex];
                    var token = row.SliderToken != null && sliderRect.Contains(x, y) ? row.SliderToken : row.Token;
                    return OptionText(token + "_Help", null);
                }
            }

            return null;
        }

        private string ResolveKeybindTooltip(int x, int y)
        {
            foreach (var (rect, entry, slot) in visibleKeybindCells)
                if (rect.Contains(x, y))
                    return string.IsNullOrEmpty(entry.Binds[slot])
                        ? KeymapString("ID_ActionKeyMap_TT_NewBinding", "Left-Click to add a binding for this action.")
                        : KeymapString("ID_ActionKeyMap_TT_ExistingBinding",
                            $"('{entry.Binds[slot]}') Left-Click to change this binding. Right-click to remove it.", entry.Binds[slot]);
            return null;
        }

        private void BindOptionsPanelElements(UiElement optionsPage)
        {
            var gameplayPage = optionsPage.FindById(OptionsGameplayPageId);
            if (gameplayPage != null)
            {
                var leaveBtn = gameplayPage.FindById(OptionsLeaveWorldBtnId);
                if (leaveBtn != null)
                    leaveBtn.Clicked = _ => RequestLogoffWithConfirmation();

                var quitBtn = gameplayPage.FindById(OptionsQuitBtnId);
                if (quitBtn != null)
                    quitBtn.Clicked = _ => RequestQuitWithConfirmation();

                var kbBtn = gameplayPage.FindById(OptionsKeyboardBtnId);
                if (kbBtn != null)
                    kbBtn.Clicked = _ => SetKeyboardModalOpen(true);

                var mouseTurnBtn = gameplayPage.FindById(OptionsMouseTurningBtnId);
                if (mouseTurnBtn != null)
                    mouseTurnBtn.Clicked = _ => ApplyMouseTurningPreset();

                var helpBtn = gameplayPage.FindById(OptionsHelpBtnId);
                if (helpBtn != null)
                    helpBtn.Clicked = _ => ShowHelp();

                var urgentBtn = gameplayPage.FindById(OptionsUrgentBtnId);
                if (urgentBtn != null)
                    urgentBtn.Clicked = _ => ShowUrgentAssistance();

                var abuseBtn = gameplayPage.FindById(OptionsAbuseBtnId);
                if (abuseBtn != null)
                    abuseBtn.Clicked = _ => ShowAbuseReport();
            }

            optionsCharPageEl = optionsPage.FindById(OptionsCharPageId);
            if (optionsCharPageEl != null)
            {
                optionsCharListEl = optionsCharPageEl.FindById(OptionsCharListId);
                optionsCharScrollEl = optionsCharPageEl.FindById(OptionsCharScrollId);
                optionsCharApplyBtn = optionsCharPageEl.FindById(OptionsApplyBtnId);
                optionsCharResetBtn = optionsCharPageEl.FindById(OptionsResetBtnId);
                var defBtn = optionsCharPageEl.FindById(OptionsDefaultBtnId);
                if (optionsCharListEl != null)
                {
                    optionsCharListEl.ClipChildren = true;
                    optionsCharListEl.CustomDraw = DrawCharOptionsList;
                }
                BindScroll(optionsCharListEl, optionsCharScrollEl, optionsCharScroll);
                if (optionsCharApplyBtn != null)
                    optionsCharApplyBtn.Clicked = _ =>
                    {
                        if (Options.CharacterDirty)
                            ApplyCharacterPage();
                    };
                if (optionsCharResetBtn != null)
                    optionsCharResetBtn.Clicked = _ => SetCharacterOptionRows(Options.GetSavedCharacterOption);
                if (defBtn != null)
                    defBtn.Clicked = _ => SetCharacterOptionRows(HudOptionsState.GetDefaultCharacterOption);
            }

            optionsChatPageEl = optionsPage.FindById(OptionsChatPageId);
            if (optionsChatPageEl != null)
            {
                optionsChatListEl = optionsChatPageEl.FindById(OptionsChatListId);
                optionsChatScrollEl = optionsChatPageEl.FindById(OptionsConfigScrollId);
                optionsChatApplyBtn = optionsChatPageEl.FindById(OptionsApplyBtnId);
                optionsChatResetBtn = optionsChatPageEl.FindById(OptionsResetBtnId);
                var defBtn = optionsChatPageEl.FindById(OptionsDefaultBtnId);
                if (optionsChatListEl != null)
                {
                    optionsChatListEl.ClipChildren = true;
                    optionsChatListEl.CustomDraw = DrawChatOptionsList;
                }
                BindScroll(optionsChatListEl, optionsChatScrollEl, optionsChatScroll);
                if (optionsChatApplyBtn != null)
                    optionsChatApplyBtn.Clicked = _ =>
                    {
                        if (!Options.ChatDirty)
                            return;
                        Options.ApplyChatToPreferences();
                        ChatOptionsApplied?.Invoke();
                    };
                if (optionsChatResetBtn != null)
                    optionsChatResetBtn.Clicked = _ => RevertChatPage();
                if (defBtn != null)
                    defBtn.Clicked = _ =>
                    {
                        Options.RestoreChatDefaults();
                        SyncChatOptionsToManager();
                    };
            }

            optionsConfigPageEl = optionsPage.FindById(OptionsConfigPageId);
            if (optionsConfigPageEl != null)
            {
                optionsConfigListEl = optionsConfigPageEl.FindById(OptionsConfigListId);
                optionsConfigScrollEl = optionsConfigPageEl.FindById(OptionsConfigScrollId);
                optionsConfigApplyBtn = optionsConfigPageEl.FindById(OptionsApplyBtnId);
                optionsConfigResetBtn = optionsConfigPageEl.FindById(OptionsResetBtnId);
                var defBtn = optionsConfigPageEl.FindById(OptionsDefaultBtnId);
                if (optionsConfigListEl != null)
                {
                    optionsConfigListEl.ClipChildren = true;
                    optionsConfigListEl.CustomDraw = DrawConfigOptionsList;
                }
                BindScroll(optionsConfigListEl, optionsConfigScrollEl, optionsConfigScroll);
                if (optionsConfigApplyBtn != null)
                    optionsConfigApplyBtn.Clicked = _ =>
                    {
                        if (Options.ConfigDirty)
                            ApplyConfigPage();
                    };
                if (optionsConfigResetBtn != null)
                    optionsConfigResetBtn.Clicked = _ => RevertConfigPage();
                if (defBtn != null)
                    defBtn.Clicked = _ => ChangeConfig(p => p.ResetConfigDefaults());
            }
        }

        public void ToggleCharacterOption(CharacterOption option) => ChangeCharacterOption(option, !Options.GetPendingCharacterOption(option));

        private void ShowHelp() => AddChatMessage("Type /help in chat for available commands.", type: ChatMessageType.Help);

        private void ShowUrgentAssistance() => AddChatMessage("Urgent assistance is not available on this server.", type: ChatMessageType.Broadcast);

        private void ShowAbuseReport() => AddChatMessage("Report abuse is not available on this server.", type: ChatMessageType.Broadcast);

        private void ChangeCharacterOption(CharacterOption option, bool value)
        {
            Options.SetPendingCharacterOption(option, value);
            CharacterOptionChanged?.Invoke(option, value);
        }

        private void SetCharacterOptionRows(Func<CharacterOption, bool> valueOf)
        {
            foreach (var row in HudOptionsState.CharacterOptionRows)
                if (!row.IsHeader && Options.GetPendingCharacterOption(row.Option) != valueOf(row.Option))
                    ChangeCharacterOption(row.Option, valueOf(row.Option));
        }

        private void ApplyCharacterPage()
        {
            Options.SnapshotCharacterOptions();
            CharacterOptionsApplied?.Invoke();
        }

        private void RevertChatPage()
        {
            Options.ResetChatOptions();
            SyncChatOptionsToManager();
        }

        private void ChangeConfig(Action<ClientPreferencesStore> change)
        {
            var p = Options.PendingPreferences;
            var resolution = p.GetString("Display", "Resolution");
            var landDetail = p.LandscapeTextureDetail;
            var envDetail = p.EnvironmentTextureDetail;
            change(p);
            Options.ConfigDirty = true;
            ApplyLiveConfig();

            // retail: PlayerOptionPage::OnOptionChanged, a new resolution is kept only if confirmed in time
            if (!string.Equals(resolution, p.GetString("Display", "Resolution"), StringComparison.OrdinalIgnoreCase))
                ShowLocalConfirmation(
                    UiElement.FormatStringTableText(OptionDialogTableId, CharGenController.ComputeRetailStringHash("ID_Option_ConfirmChange"), "10",
                        "You are attempting to change the gameplay resolution.  The game will revert to previous settings if the 'Yes' button is not selected within 10 seconds."),
                    accepted =>
                    {
                        if (accepted)
                            ApplyConfigPage();
                        else
                        {
                            // Copied as stored, so a resolution that was never chosen stays unset.
                            Options.PendingPreferences.SetString("Display", "Resolution", Options.SavedPreferences.GetString("Display", "Resolution"));
                            ApplyLiveConfig();
                        }
                    },
                    autoCancelSeconds: 10.0,
                    modal: true,
                    queue: DialogQueueNone);

            // retail: gmConfigUI, on any change into or out of the high resolution textures
            static bool IsVeryHigh(string detail) => string.Equals(detail, "VeryHigh", StringComparison.OrdinalIgnoreCase);
            if (IsVeryHigh(landDetail) != IsVeryHigh(p.LandscapeTextureDetail) || IsVeryHigh(envDetail) != IsVeryHigh(p.EnvironmentTextureDetail))
                ShowPopupNotice(UiElement.ResolveStringTableText(OptionDialogTableId, CharGenController.ComputeRetailStringHash("ID_Option_HighResChange"),
                    "You are activating or de-activating high-resolution textures. Please press Apply to confirm this change. You must re-start the game to load the new textures properly."));
        }

        private void ApplyLiveConfig()
        {
            ApplyDisplayPreferences(Options.PendingPreferences);
            ConfigOptionsChanged?.Invoke(Options.PendingPreferences);
        }

        private void ApplyConfigPage()
        {
            Options.ApplyConfigToPreferences();
            ConfigOptionsApplied?.Invoke();
        }

        private void RevertConfigPage()
        {
            Options.ResetConfigOptions();
            ApplyLiveConfig();
        }

        // retail: PlayerOptionPage::OnVisibilityChanged, leaving a page puts back what wasn't applied
        private void SyncShownOptionsPage()
        {
            var shown = !ShowPanelsDock || ActiveTab != HudPanelTab.Options ? null
                : optionsCharPageEl is { Visible: true } ? optionsCharPageEl
                : optionsChatPageEl is { Visible: true } ? optionsChatPageEl
                : optionsConfigPageEl is { Visible: true } ? optionsConfigPageEl
                : null;
            if (shown == shownOptionsPage)
                return;

            if (shownOptionsPage != null)
            {
                if (shownOptionsPage == optionsCharPageEl)
                    SetCharacterOptionRows(Options.GetSavedCharacterOption);
                else if (shownOptionsPage == optionsChatPageEl && Options.ChatDirty)
                    RevertChatPage();
                else if (shownOptionsPage == optionsConfigPageEl && Options.ConfigDirty)
                    RevertConfigPage();
            }

            shownOptionsPage = shown;
            if (shown != null && shown == optionsCharPageEl)
                ApplyCharacterPage();
        }

        private void BindKeyboardModalElements(UiElement kb)
        {
            keyboardFileLabelEl = kb.FindById(KeyboardFileLabelId);
            var pagesHost = kb.FindById(KeyboardPagesContainerId) ?? kb;
            for (var i = 0; i < KeyboardCategoryTabs.Length; i++)
            {
                var catIdx = i;
                var (tabId, pageId) = KeyboardCategoryTabs[i];
                var tabEl = pagesHost.FindById(tabId);
                var pageEl = pagesHost.FindById(pageId);
                keyboardTabBtns[i] = tabEl;
                keyboardTabPages[i] = pageEl;
                if (tabEl != null)
                {
                    tabEl.Clicked = _ => SelectKeyboardCategory(catIdx);
                    if (tabId == 0x1000020Eu)
                        tabEl.FontId = SmallFontId;
                }
                if (pageEl != null)
                {
                    var listEl = pageEl.FindById(KeyboardListId);
                    var scrollEl = pageEl.FindById(KeyboardScrollId);
                    keyboardListScrolls[i] = scrollEl;
                    if (listEl != null)
                    {
                        listEl.ClipChildren = true;
                        listEl.CustomDraw = (el, list, clip) => DrawKeyboardCategoryList(catIdx, el, list, clip);
                    }
                    BindScroll(listEl, scrollEl, keyboardScrolls[catIdx]);
                }
            }
            SelectKeyboardCategory(0);

            var loadBtn = kb.FindById(KeyboardLoadBtnId);
            if (loadBtn != null)
                loadBtn.Clicked = _ => PromptLoadKeymap();

            var saveBtn = kb.FindById(KeyboardSaveAsBtnId);
            if (saveBtn != null)
                saveBtn.Clicked = _ => PromptSaveKeymapAs();

            var defBtn = kb.FindById(KeyboardDefaultsBtnId);
            if (defBtn != null)
                defBtn.Clicked = _ => Keyboard.RestoreDefaults();

            keyboardRevertBtn = kb.FindById(KeyboardRevertBtnId);
            if (keyboardRevertBtn != null)
                keyboardRevertBtn.Clicked = _ => Keyboard.Revert();

            var okBtn = kb.FindById(KeyboardOkBtnId);
            if (okBtn != null)
                okBtn.Clicked = _ =>
                {
                    // retail: gmKeyboardUI saves only what changed, so a file it couldn't read isn't written over
                    if (Keyboard.Dirty)
                    {
                        SaveKeyboardBindings();
                        KeyboardBindingsSaved?.Invoke();
                    }
                    SetKeyboardModalOpen(false);
                };

            var cancelBtn = kb.FindById(KeyboardCancelBtnId);
            if (cancelBtn != null)
                cancelBtn.Clicked = _ =>
                {
                    Keyboard.Revert();
                    SetKeyboardModalOpen(false);
                };
        }

        private void ApplyMouseTurningPreset()
        {
            var prev = Options.PendingPreferences;
            var oldStiffness = prev.CameraStiffness;
            var oldAdjust = prev.CameraAdjustmentSpeed;
            var oldSensitivity = prev.MouseLookSensitivity;
            var oldSlope = prev.AlignCameraToSlope;
            var oldInvert = prev.InvertMouseY;
            var oldMouseTurn = prev.TurnWithTheMouse;

            prev.ApplyMouseTurningDefaults();
            ApplyLiveConfig();
            ApplyConfigPage();

            var magicColor = ChatManager.GetChannelColor(ChatMessageType.Magic);
            if (MathF.Abs(oldStiffness - prev.CameraStiffness) > 1e-4f)
                AddChatMessage(string.Create(CultureInfo.InvariantCulture, $"Camera Stiffness was changed from {oldStiffness:F6} to the mouse turning default of {prev.CameraStiffness:F6}."), magicColor, ChatMessageType.Magic);
            if (MathF.Abs(oldAdjust - prev.CameraAdjustmentSpeed) > 1e-4f)
                AddChatMessage(string.Create(CultureInfo.InvariantCulture, $"Camera Adjustment was changed from {oldAdjust:F6} to the mouse turning default of {prev.CameraAdjustmentSpeed:F6}."), magicColor, ChatMessageType.Magic);
            if (MathF.Abs(oldSensitivity - prev.MouseLookSensitivity) > 1e-4f)
                AddChatMessage(string.Create(CultureInfo.InvariantCulture, $"Mouse Sensitivity was changed from {oldSensitivity:F6} to the mouse turning default of {prev.MouseLookSensitivity:F6}."), magicColor, ChatMessageType.Magic);
            if (oldSlope && !prev.AlignCameraToSlope)
                AddChatMessage("Align To Slope was changed from TRUE to the mouse turning default of FALSE.", magicColor, ChatMessageType.Magic);
            if (!oldInvert && prev.InvertMouseY)
                AddChatMessage("Invert Mouselook Axes was changed from FALSE to the mouse turning default of TRUE.", magicColor, ChatMessageType.Magic);
            if (!oldMouseTurn && prev.TurnWithTheMouse)
                AddChatMessage("Turn to Face Camera was changed from FALSE to the mouse turning default of TRUE.", magicColor, ChatMessageType.Magic);

            // Retail UIOption_ActionKeyMap::SetMouseTurningDefaults rebinds Camera Zoom In/Out to Mouse Wheel Up/Down.
            Keyboard.SetSavedBind("CameraZoomIn", 0, "MouseWheelUp");
            Keyboard.SetSavedBind("CameraZoomOut", 0, "MouseWheelDown");
            SaveKeyboardBindings();
            KeyboardBindingsSaved?.Invoke();
            AddChatMessage("The key for Camera Zoom In has been changed to the mouse wheel up.", magicColor, ChatMessageType.Magic);
            AddChatMessage("The key for Camera Zoom Out has been changed to the mouse wheel down.", magicColor, ChatMessageType.Magic);
        }

        private string GetKeymapDirectory() =>
            !string.IsNullOrWhiteSpace(PreferencesDirectory) ? PreferencesDirectory : ClientPaths.UserDataDirectory;

        private void PromptLoadKeymap()
        {
            var dir = GetKeymapDirectory();
            var available = new List<string>();
            if (Directory.Exists(dir))
            {
                foreach (var file in Directory.GetFiles(dir, "*.keymap"))
                    available.Add(Path.GetFileName(file));
                available.Sort(StringComparer.OrdinalIgnoreCase);
            }
            var current = available.Find(name => name.Equals(Keyboard.KeymapFile, StringComparison.OrdinalIgnoreCase));

            ShowLocalChoice(KeymapString("ID_KeyMapLoadKeymap_Label",
                "Select a keymap from the list. WARNING: Any changes you have made to the current keymap will be lost!"),
                available, current, fileName =>
                {
                    if (!Keyboard.LoadFromKeymapFile(Path.Combine(dir, fileName)))
                    {
                        ShowPopupNotice($"Could not load {fileName}.", modal: true, queue: DialogQueueKeymap);
                        return;
                    }
                    Keyboard.KeymapFile = fileName;
                    Options.SavedPreferences.KeymapFile = fileName;
                    KeyboardBindingsSaved?.Invoke();
                }, DialogQueueKeymap);
        }

        private void PromptSaveKeymapAs()
        {
            var dir = GetKeymapDirectory();
            ShowLocalTextPrompt(KeymapString("ID_KeyMapSaveKeymap_Label", "Enter a name to save your customized keymap:"), Keyboard.KeymapFile, input =>
            {
                var fileName = HudKeyboardState.NormalizeKeymapFilename(input);
                if (fileName == null)
                    return;

                var fullPath = Path.Combine(dir, fileName);
                if (File.Exists(fullPath))
                {
                    if ((File.GetAttributes(fullPath) & FileAttributes.ReadOnly) != 0)
                    {
                        ShowPopupNotice(KeymapString("ID_KeyMapCantOverwriteReadOnlyKeymap_Label",
                            $"Could not overwrite {fileName}. Keymap was not saved.", fileName), modal: true, queue: DialogQueueKeymap);
                        return;
                    }
                    ShowLocalConfirmation(KeymapString("ID_KeyMapOverwriteKeymap_Label", $"Overwrite {fileName}?", fileName), accepted =>
                    {
                        if (accepted)
                            CommitSaveKeymapAs(fileName, fullPath);
                    }, modal: true, queue: DialogQueueKeymap);
                    return;
                }
                CommitSaveKeymapAs(fileName, fullPath);
            });
        }

        private void CommitSaveKeymapAs(string fileName, string fullPath)
        {
            Keyboard.KeymapFile = fileName;
            Options.SavedPreferences.KeymapFile = fileName;
            Keyboard.SaveToKeymapFile(fullPath);
            KeyboardBindingsSaved?.Invoke();
        }

        // Without a preferences directory the bindings last as long as the client runs.
        private void LoadKeyboardBindings(ClientPreferencesStore prefs)
        {
            if (prefs != null)
                Keyboard.KeymapFile = prefs.KeymapFile;
            if (!string.IsNullOrWhiteSpace(PreferencesDirectory) && !Keyboard.LoadFromKeymapFile(Keyboard.ResolveKeymapPath(PreferencesDirectory)))
                Keyboard.Apply(HudKeyActions.BuildDefaultKeymap());
        }

        private void SaveKeyboardBindings()
        {
            Options.SavedPreferences.KeymapFile = Keyboard.KeymapFile;
            Keyboard.SaveToKeymapFile(string.IsNullOrWhiteSpace(PreferencesDirectory) ? null : Keyboard.ResolveKeymapPath(PreferencesDirectory));
        }

        private void SelectKeyboardCategory(int catIndex)
        {
            Keyboard.ActiveCategory = Math.Clamp(catIndex, 0, KeyboardCategoryTabs.Length - 1);
            EndKeyCapture();
            for (var i = 0; i < KeyboardCategoryTabs.Length; i++)
            {
                if (keyboardTabPages[i] != null)
                    keyboardTabPages[i].Visible = i == Keyboard.ActiveCategory;
                if (keyboardTabBtns[i] != null)
                    SyncButtonSelected(keyboardTabBtns[i], i == Keyboard.ActiveCategory);
            }
        }

        private bool HandleOptionsListClick(int x, int y)
        {
            if (optionsCharPageEl != null && optionsCharPageEl.Visible)
                foreach (var (rect, opt) in visibleCharOptionRows)
                    if (rect.Contains(x, y))
                    {
                        BlurTextInputs();
                        ChangeCharacterOption(opt, !Options.GetPendingCharacterOption(opt));
                        return true;
                    }

            if (optionsChatPageEl != null && optionsChatPageEl.Visible)
                foreach (var (rect, sliderRect, rowIdx) in visibleChatOptionRows)
                    if (rect.Contains(x, y))
                    {
                        BlurTextInputs();
                        var row = HudOptionsState.ChatOptionRows[rowIdx];
                        if (row.IsSlider && sliderRect.Width > 0)
                        {
                            var frac = Math.Clamp((x - sliderRect.X) / (float)sliderRect.Width, 0f, 1f);
                            if (row.ChannelBit == 0)
                                Options.SetPendingChatInactiveOpacity(frac);
                            else
                                Options.SetPendingChatActiveOpacity(frac);
                        }
                        else if (!row.IsHeader && row.WindowIndex >= 0 && row.WindowIndex < 5 && row.ChannelMask != 0)
                        {
                            var cur = Options.PendingChatFilters[row.WindowIndex];
                            var isOn = (cur & row.ChannelMask) == row.ChannelMask;
                            Options.PendingChatFilters[row.WindowIndex] = isOn ? cur & ~row.ChannelMask : cur | row.ChannelMask;
                            Options.ChatDirty = true;
                            SyncChatOptionsToManager();
                        }
                        return true;
                    }

            if (optionsConfigPageEl != null && optionsConfigPageEl.Visible)
                foreach (var (rect, toggleRect, sliderRect, rowIdx) in visibleConfigOptionRows)
                    if (rect.Contains(x, y))
                    {
                        BlurTextInputs();
                        ApplyConfigRowClick(HudOptionsState.ConfigOptionRows[rowIdx], toggleRect, sliderRect, x, y);
                        return true;
                    }

            return false;
        }

        private void ApplyConfigRowClick(HudConfigOptionRow row, UiRect toggleRect, UiRect sliderRect, int x, int y)
        {
            var p = Options.PendingPreferences;
            switch (row.Kind)
            {
                case HudConfigOptionKind.Bool:
                    ChangeConfig(store => SetConfigBool(store, row.Key, !GetConfigBool(store, row.Key)));
                    break;
                case HudConfigOptionKind.FloatSlider:
                    if (sliderRect.Width > 0)
                    {
                        var frac = Math.Clamp((x - sliderRect.X) / (float)sliderRect.Width, 0f, 1f);
                        ChangeConfig(store => SetConfigFloat(store, row.Key, row.Min + frac * (row.Max - row.Min)));
                    }
                    break;
                case HudConfigOptionKind.BoolSlider:
                    if (sliderRect.Width > 0 && sliderRect.Contains(x, y))
                    {
                        var frac = Math.Clamp((x - sliderRect.X) / (float)sliderRect.Width, 0f, 1f);
                        ChangeConfig(store => SetConfigFloat(store, row.Key, row.Min + frac * (row.Max - row.Min)));
                    }
                    else if (toggleRect.Contains(x, y) || !sliderRect.Contains(x, y))
                        ChangeConfig(store => SetConfigBool(store, row.Key, !GetConfigBool(store, row.Key)));
                    break;
                case HudConfigOptionKind.Choice:
                    if (row.Choices != null && row.Choices.Length > 0)
                    {
                        var cur = GetConfigChoice(p, row.Key);
                        var entries = new System.Collections.Generic.List<DropdownEntry>(row.Choices.Length);
                        for (var c = 0; c < row.Choices.Length; c++)
                            entries.Add(new DropdownEntry(row.Choices[c], string.Empty, c, string.Equals(row.Choices[c], cur, StringComparison.OrdinalIgnoreCase)));
                        OpenDropdown(new ActiveDropdownState
                        {
                            Anchor = optionsConfigListEl ?? optionsConfigPageEl,
                            AnchorRect = toggleRect.Width > 0 ? toggleRect : (UiRect?)null,
                            Menu = UiElement.FromLayoutElement(LayoutMenus, OptionMenuId),
                            Entries = entries,
                            OnSelected = idx =>
                            {
                                if (idx >= 0 && idx < row.Choices.Length)
                                    ChangeConfig(store => SetConfigChoice(store, row.Key, row.Choices[idx]));
                            }
                        });
                    }
                    break;
            }
        }

        private static bool GetConfigBool(ClientPreferencesStore p, string key) => key switch
        {
            "StereoSound" => p.StereoSound,
            "EffectSound" => p.EffectSoundEnabled,
            "AmbientSound" => p.AmbientSoundEnabled,
            "InterfaceSound" => p.InterfaceSoundEnabled,
            "PlaySoundOnlyWhenActive" => p.PlaySoundOnlyWhenActive,
            "AlignCameraToSlope" => p.AlignCameraToSlope,
            "FullScreen" => p.FullScreen,
            "SyncToRefresh" => p.SyncToRefresh,
            "AutomaticDegrades" => p.AutomaticDegrades,
            "BuildingDetailTextures" => p.BuildingDetailTextures,
            "MultiPassAlpha" => p.MultiPassAlpha,
            "TurnWithTheMouse" => p.TurnWithTheMouse,
            "InvertMouseY" => p.InvertMouseY,
            "ShowTooltips" => p.ShowTooltips,
            _ => false
        };

        private static void SetConfigBool(ClientPreferencesStore p, string key, bool val)
        {
            switch (key)
            {
                case "StereoSound": p.StereoSound = val; break;
                case "EffectSound": p.EffectSoundEnabled = val; break;
                case "AmbientSound": p.AmbientSoundEnabled = val; break;
                case "InterfaceSound": p.InterfaceSoundEnabled = val; break;
                case "PlaySoundOnlyWhenActive": p.PlaySoundOnlyWhenActive = val; break;
                case "AlignCameraToSlope": p.AlignCameraToSlope = val; break;
                case "FullScreen": p.FullScreen = val; break;
                case "SyncToRefresh": p.SyncToRefresh = val; break;
                case "AutomaticDegrades": p.AutomaticDegrades = val; break;
                case "BuildingDetailTextures": p.BuildingDetailTextures = val; break;
                case "MultiPassAlpha": p.MultiPassAlpha = val; break;
                case "TurnWithTheMouse": p.TurnWithTheMouse = val; break;
                case "InvertMouseY": p.InvertMouseY = val; break;
                case "ShowTooltips": p.ShowTooltips = val; break;
            }
        }

        private static float GetConfigFloat(ClientPreferencesStore p, string key) => key switch
        {
            "EffectSound" => p.EffectSoundVolume,
            "AmbientSound" => p.AmbientSoundVolume,
            "InterfaceSound" => p.InterfaceSoundVolume,
            "CameraStiffness" => p.CameraStiffness,
            "CameraAdjustmentSpeed" => p.CameraAdjustmentSpeed,
            "FieldOfView" => p.FieldOfView,
            "ScreenBrightness" => p.ScreenBrightness,
            "GraphicsPerformance" => p.GraphicsPerformance,
            "DegradeDistance" => p.DegradeDistance,
            "MouseLookSensitivity" => p.MouseLookSensitivity,
            "TooltipDelay" => p.TooltipDelay,
            _ => 0f
        };

        private static void SetConfigFloat(ClientPreferencesStore p, string key, float val)
        {
            switch (key)
            {
                case "EffectSound": p.EffectSoundVolume = val; break;
                case "AmbientSound": p.AmbientSoundVolume = val; break;
                case "InterfaceSound": p.InterfaceSoundVolume = val; break;
                case "CameraStiffness": p.CameraStiffness = val; break;
                case "CameraAdjustmentSpeed": p.CameraAdjustmentSpeed = val; break;
                case "FieldOfView": p.FieldOfView = val; break;
                case "ScreenBrightness": p.ScreenBrightness = val; break;
                case "GraphicsPerformance": p.GraphicsPerformance = val; break;
                case "DegradeDistance": p.DegradeDistance = val; break;
                case "MouseLookSensitivity": p.MouseLookSensitivity = val; break;
                case "TooltipDelay": p.TooltipDelay = val; break;
            }
        }

        private static string GetConfigChoice(ClientPreferencesStore p, string key) => key switch
        {
            "SoundFeatures" => p.StereoSound ? "Stereo" : "Mono",
            "Resolution" => p.Resolution,
            "LandscapeTextureDetail" => p.LandscapeTextureDetailLabel,
            "EnvironmentTextureDetail" => p.EnvironmentTextureDetailLabel,
            "TextureFiltering" => p.TextureFiltering,
            "LandscapeDrawDistance" => p.LandscapeDrawDistanceLabel,
            "ChatFontFace" => p.ChatFontFaceLabel,
            "ChatFontSize" => p.ChatFontSizeLabel,
            _ => string.Empty
        };

        private static void SetConfigChoice(ClientPreferencesStore p, string key, string val)
        {
            switch (key)
            {
                case "SoundFeatures":
                    p.StereoSound = !string.Equals(val, "Mono", StringComparison.OrdinalIgnoreCase);
                    break;
                case "Resolution":
                    p.Resolution = val;
                    break;
                case "LandscapeTextureDetail":
                    p.LandscapeTextureDetail = val;
                    break;
                case "EnvironmentTextureDetail":
                    p.EnvironmentTextureDetail = val;
                    break;
                case "TextureFiltering":
                    p.TextureFiltering = val;
                    break;
                case "LandscapeDrawDistance":
                    p.LandscapeDrawDistanceLabel = val;
                    break;
                case "ChatFontFace":
                    p.ChatFontFace = val;
                    break;
                case "ChatFontSize":
                    p.ChatFontSizeLabel = val;
                    break;
            }
        }

        private void SyncOptionsPanels()
        {
            SyncShownOptionsPage();
            if (!ShowPanelsDock || ActiveTab != HudPanelTab.Options)
                return;

            SetButtonEnabledState(optionsCharApplyBtn, Options.CharacterDirty);
            SetButtonEnabledState(optionsCharResetBtn, Options.CharacterDirty);
            SetButtonEnabledState(optionsChatApplyBtn, Options.ChatDirty);
            SetButtonEnabledState(optionsChatResetBtn, Options.ChatDirty);
            SetButtonEnabledState(optionsConfigApplyBtn, Options.ConfigDirty);
            SetButtonEnabledState(optionsConfigResetBtn, Options.ConfigDirty);
        }

        private static void SetButtonEnabledState(UiElement btn, bool enabled)
        {
            if (btn == null)
                return;
            btn.Enabled = enabled;
            var state = enabled ? UiElement.StateNormal : UiElement.StateDisabled;
            if (btn.HasState(state))
                btn.SetState(state);
        }

        private void SyncKeyboardModal()
        {
            if (keyboardModalPanel == null)
                return;
            keyboardModalPanel.Visible = Keyboard.IsOpen;
            if (!Keyboard.IsOpen)
                return;
            if (keyboardFileLabelEl != null)
                keyboardFileLabelEl.Text = Keyboard.KeymapFile;
            SetButtonEnabledState(keyboardRevertBtn, Keyboard.Dirty);
        }

        private static void DrawCheckboxGlyph(UiDrawList list, UiRect box, bool checkedVal, UiRect clip)
        {
            var texId = checkedVal ? OptionsCheckboxOnTexId : OptionsCheckboxOffTexId;
            list.AddImage(texId, new UiRect(box.X, box.Y, 13, 13), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
        }

        private static void DrawSliderBar(UiDrawList list, UiRect track, float frac, bool enabled, UiRect clip)
        {
            var clamped = Math.Clamp(frac, 0f, 1f);
            var tint = enabled ? UiColor.White : new UiColor(150, 150, 150, 210);
            var trackRect = new UiRect(track.X, track.Y, track.Width, 12);
            list.AddImage(OptionsSliderTrackTexId, trackRect, new System.Numerics.Vector4(0f, 0f, 1f, 1f), tint, clip);
            const int ThumbW = 7;
            var knobX = trackRect.X + (int)MathF.Round(Math.Max(0, trackRect.Width - ThumbW) * clamped);
            list.AddImage(OptionsSliderThumbTexId, new UiRect(knobX, trackRect.Y, ThumbW, 12), new System.Numerics.Vector4(0f, 0f, 1f, 1f), tint, clip);
        }

        private static void DrawOptionsHeader(UiDrawList list, UiFont font, UiRect rowRect, string label, bool drawDividerAbove, UiRect clip)
        {
            var textY = rowRect.Y + 2;
            if (drawDividerAbove)
            {
                list.AddImage(OptionsDividerTexId, new UiRect(rowRect.X, rowRect.Y, rowRect.Width, 8), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                textY = rowRect.Y + 9;
            }
            font.EmitText(list, label, rowRect.X + 4, textY, rowRect.Width - 8, new UiColor(255, 239, 0, 255), UiColor.Black, clip, oneLine: true);
        }

        private static int GetOptionRowHeight(bool isHeader, int index) => isHeader && index > 0 ? 28 : 20;

        private void DrawCharOptionsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(0x40000008u) ?? currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var listClip = el.Bounds.Intersect(clip);
            var rows = HudOptionsState.CharacterOptionRows;
            var contentHeight = 0;
            for (var i = 0; i < rows.Length; i++)
                contentHeight += GetOptionRowHeight(rows[i].IsHeader, i);
            SyncScroll(optionsCharScroll, optionsCharScrollEl, contentHeight, contentHeight / rows.Length, el.Bounds.Height);

            var y = el.Bounds.Y - optionsCharScroll.Offset;
            var rowW = Math.Max(0, el.Bounds.Width - 6);
            for (var i = 0; i < rows.Length && y < el.Bounds.Bottom; i++)
            {
                var row = rows[i];
                var drawDivider = row.IsHeader && i > 0;
                var h = GetOptionRowHeight(row.IsHeader, i);
                if (y + h <= el.Bounds.Y)
                {
                    y += h;
                    continue;
                }
                var rowRect = new UiRect(el.Bounds.X + 2, y, rowW, h);
                if (row.IsHeader)
                    DrawOptionsHeader(list, font, rowRect, OptionText(row.Token, row.Label), drawDivider, listClip);
                else
                {
                    var checkedVal = Options.GetPendingCharacterOption(row.Option);
                    DrawCheckboxGlyph(list, new UiRect(rowRect.X + 4, y + 3, 13, 13), checkedVal, listClip);
                    font.EmitText(list, OptionText(row.Token, row.Label), rowRect.X + 21, y + 2, Math.Max(0, rowRect.Width - 25), UiColor.White, UiColor.Black, listClip, oneLine: true);
                    var clipped = rowRect.Intersect(listClip);
                    if (!clipped.IsEmpty)
                        visibleCharOptionRows.Add((clipped, row.Option));
                }
                y += h;
            }
        }

        private void DrawChatOptionsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(0x40000008u) ?? currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var listClip = el.Bounds.Intersect(clip);
            var rows = HudOptionsState.ChatOptionRows;
            var contentHeight = 0;
            for (var i = 0; i < rows.Length; i++)
                contentHeight += GetOptionRowHeight(rows[i].IsHeader, i);
            SyncScroll(optionsChatScroll, optionsChatScrollEl, contentHeight, contentHeight / rows.Length, el.Bounds.Height);

            var y = el.Bounds.Y - optionsChatScroll.Offset;
            var rowW = Math.Max(0, el.Bounds.Width - 6);
            for (var i = 0; i < rows.Length && y < el.Bounds.Bottom; i++)
            {
                var row = rows[i];
                var drawDivider = row.IsHeader && i > 0;
                var h = GetOptionRowHeight(row.IsHeader, i);
                if (y + h <= el.Bounds.Y)
                {
                    y += h;
                    continue;
                }
                var rowRect = new UiRect(el.Bounds.X + 2, y, rowW, h);
                if (row.IsHeader)
                    DrawOptionsHeader(list, font, rowRect, OptionText(row.Token, row.Label), drawDivider, listClip);
                else if (row.IsSlider)
                {
                    var val = row.ChannelBit == 0 ? Options.PendingChatInactiveOpacity : Options.PendingChatActiveOpacity;
                    var sliderW = Math.Clamp(rowW - 148, 80, 120);
                    var sliderRect = new UiRect(rowRect.Right - sliderW - 4, y + 4, sliderW, 12);
                    font.EmitText(list, row.Label, rowRect.X + 4, y + 2, Math.Max(20, sliderRect.X - rowRect.X - 10), UiColor.White, UiColor.Black, listClip, horizontalJustification: 3u, oneLine: true);
                    DrawSliderBar(list, sliderRect, val, enabled: true, listClip);
                    var clipped = rowRect.Intersect(listClip);
                    if (!clipped.IsEmpty)
                        visibleChatOptionRows.Add((clipped, sliderRect, i));
                }
                else
                {
                    var checkedVal = row.ChannelMask != 0 && (Options.PendingChatFilters[row.WindowIndex] & row.ChannelMask) == row.ChannelMask;
                    DrawCheckboxGlyph(list, new UiRect(rowRect.X + 4, y + 3, 13, 13), checkedVal, listClip);
                    font.EmitText(list, OptionText(row.Token, row.Label), rowRect.X + 21, y + 2, Math.Max(0, rowRect.Width - 25), UiColor.White, UiColor.Black, listClip, oneLine: true);
                    var clipped = rowRect.Intersect(listClip);
                    if (!clipped.IsEmpty)
                        visibleChatOptionRows.Add((clipped, default, i));
                }
                y += h;
            }
        }

        private static int GetConfigRowHeight(HudConfigOptionRow row, int index) => row.Kind switch
        {
            HudConfigOptionKind.Header => GetOptionRowHeight(isHeader: true, index),
            HudConfigOptionKind.FloatSlider when !string.IsNullOrEmpty(row.MinLabel) || !string.IsNullOrEmpty(row.MaxLabel) => 34,
            _ => 20
        };

        private void DrawConfigOptionsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(0x40000008u) ?? currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var listClip = el.Bounds.Intersect(clip);
            var rows = HudOptionsState.ConfigOptionRows;
            var contentHeight = 0;
            for (var i = 0; i < rows.Length; i++)
                contentHeight += GetConfigRowHeight(rows[i], i);
            SyncScroll(optionsConfigScroll, optionsConfigScrollEl, contentHeight, contentHeight / rows.Length, el.Bounds.Height);

            var p = Options.PendingPreferences;
            var y = el.Bounds.Y - optionsConfigScroll.Offset;
            var rowW = Math.Max(0, el.Bounds.Width - 6);
            var controlX = el.Bounds.X + Math.Max(136, rowW - 124);
            var controlW = Math.Max(80, Math.Min(120, el.Bounds.Right - 6 - controlX));
            var labelW = Math.Max(20, controlX - (el.Bounds.X + 8));
            var fullUv = new System.Numerics.Vector4(0f, 0f, 1f, 1f);
            for (var i = 0; i < rows.Length && y < el.Bounds.Bottom; i++)
            {
                var row = rows[i];
                var drawDivider = row.Kind == HudConfigOptionKind.Header && i > 0;
                var h = GetConfigRowHeight(row, i);
                if (y + h <= el.Bounds.Y)
                {
                    y += h;
                    continue;
                }

                var rowRect = new UiRect(el.Bounds.X + 2, y, rowW, h);
                if (row.Kind == HudConfigOptionKind.Header)
                    DrawOptionsHeader(list, font, rowRect, OptionText(row.Token, row.Label), drawDivider, listClip);
                else if (row.Kind == HudConfigOptionKind.Bool)
                {
                    var box = new UiRect(rowRect.X + 4, y + 3, 13, 13);
                    DrawCheckboxGlyph(list, box, GetConfigBool(p, row.Key), listClip);
                    font.EmitText(list, OptionText(row.Token, row.Label), rowRect.X + 21, y + 2, Math.Max(0, rowRect.Width - 25), UiColor.White, UiColor.Black, listClip, oneLine: true);
                    var clipped = rowRect.Intersect(listClip);
                    if (!clipped.IsEmpty)
                        visibleConfigOptionRows.Add((clipped, box, default, i));
                }
                else if (row.Kind == HudConfigOptionKind.FloatSlider)
                {
                    var val = GetConfigFloat(p, row.Key);
                    var frac = row.Max > row.Min ? (val - row.Min) / (row.Max - row.Min) : 0f;
                    var sliderRect = new UiRect(controlX, y + 4, controlW, 12);
                    font.EmitText(list, OptionText(row.Token, row.Label), el.Bounds.X + 4, y + 2, labelW, UiColor.White, UiColor.Black, listClip, horizontalJustification: 3u, oneLine: true);
                    DrawSliderBar(list, sliderRect, frac, enabled: true, listClip);
                    if (!string.IsNullOrEmpty(row.MinLabel) || !string.IsNullOrEmpty(row.MaxLabel))
                    {
                        var halfW = controlW / 2;
                        if (!string.IsNullOrEmpty(row.MinLabel))
                            font.EmitText(list, row.MinLabel, controlX, y + 17, halfW, UiColor.White, UiColor.Black, listClip, horizontalJustification: 2u, oneLine: true);
                        if (!string.IsNullOrEmpty(row.MaxLabel))
                            font.EmitText(list, row.MaxLabel, controlX + halfW, y + 17, controlW - halfW, UiColor.White, UiColor.Black, listClip, horizontalJustification: 3u, oneLine: true);
                    }
                    var clipped = rowRect.Intersect(listClip);
                    if (!clipped.IsEmpty)
                        visibleConfigOptionRows.Add((clipped, default, sliderRect, i));
                }
                else if (row.Kind == HudConfigOptionKind.BoolSlider)
                {
                    var enabled = GetConfigBool(p, row.Key);
                    var val = GetConfigFloat(p, row.Key);
                    var frac = row.Max > row.Min ? (val - row.Min) / (row.Max - row.Min) : 0f;
                    var box = new UiRect(rowRect.X + 4, y + 3, 13, 13);
                    var sliderRect = new UiRect(controlX, y + 4, controlW, 12);
                    DrawCheckboxGlyph(list, box, enabled, listClip);
                    font.EmitText(list, OptionText(row.Token, row.Label), rowRect.X + 21, y + 2, Math.Max(20, sliderRect.X - rowRect.X - 25), enabled ? UiColor.White : new UiColor(150, 150, 155, 255), UiColor.Black, listClip, oneLine: true);
                    DrawSliderBar(list, sliderRect, frac, enabled, listClip);
                    var clipped = rowRect.Intersect(listClip);
                    if (!clipped.IsEmpty)
                        visibleConfigOptionRows.Add((clipped, box, sliderRect, i));
                }
                else if (row.Kind == HudConfigOptionKind.Choice)
                {
                    var cur = GetConfigChoice(p, row.Key);
                    const int ArrowW = 17;
                    var boxW = Math.Max(40, controlW - ArrowW);
                    var dropRect = new UiRect(controlX, y + 1, controlW, 18);
                    var textBoxRect = new UiRect(controlX, y + 1, boxW, 18);
                    var arrowRect = new UiRect(controlX + boxW, y, ArrowW, 19);
                    var isOpen = activeDropdown != null && activeDropdown.AnchorRect.HasValue && activeDropdown.AnchorRect.Value.Equals(dropRect);
                    // Retail dropdown template 0x21000043:0x10000353: 0x060012B3 field box + 0x060012B1/0x060012B2 arrow button.
                    list.AddImage(0x060012B3u, textBoxRect, fullUv, UiColor.White, listClip);
                    list.AddImage(isOpen ? 0x060012B2u : 0x060012B1u, arrowRect, fullUv, UiColor.White, listClip);
                    font.EmitText(list, OptionText(row.Token, row.Label), el.Bounds.X + 4, y + 2, labelW, UiColor.White, UiColor.Black, listClip, horizontalJustification: 3u, oneLine: true);
                    font.EmitText(list, cur, textBoxRect.X + 4, y + 2, Math.Max(0, textBoxRect.Width - 6), UiColor.White, UiColor.Black, listClip, oneLine: true);
                    var clipped = rowRect.Intersect(listClip);
                    if (!clipped.IsEmpty)
                        visibleConfigOptionRows.Add((clipped, dropRect, default, i));
                }
                y += h;
            }
        }

        private void DrawKeyboardCategoryList(int catIndex, UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var listClip = el.Bounds.Intersect(clip);
            if (listClip.IsEmpty)
                return;

            var titleFont = currentFontResolver?.Invoke(0x4000000Cu) ?? font;
            var entries = Keyboard.GetCategoryEntries(catIndex);
            // Retail Keyboard Config uses 40px rows with three 100x32 3-slice red keycap buttons aligned at x=270/370/470.
            const int RowH = 40;
            // each input map's rows follow a row with its name
            var rows = new List<(string Header, HudKeyBindingEntry Entry)>();
            for (var i = 0; i < entries.Count; i++)
            {
                if (i == 0 || entries[i].MapId != entries[i - 1].MapId)
                    rows.Add((entries[i].Header, null));
                rows.Add((null, entries[i]));
            }
            var totalRows = rows.Count;
            var scroll = keyboardScrolls[catIndex];
            SyncScroll(scroll, keyboardListScrolls[catIndex], totalRows * RowH, RowH, el.Bounds.Height);

            var y = el.Bounds.Y - scroll.Offset % RowH;
            const int BindColW = 92;
            const int ClearGap = 4;
            const int ClearW = 44;
            var startX = el.Bounds.X + Math.Max(0, el.Bounds.Width - (BindColW * 3 + ClearGap + ClearW));
            var labelW = Math.Max(80, startX - el.Bounds.X - 8);
            var fullUv = new System.Numerics.Vector4(0f, 0f, 1f, 1f);
            void DrawKeycapButton(UiRect rect, UiColor tint, string label, int maxCapW, int padX)
            {
                var capW = Math.Min(maxCapW, rect.Width / 2);
                var midW = Math.Max(0, rect.Width - capW * 2);
                list.AddImage(0x06004C96u, new UiRect(rect.X, rect.Y, capW, 32), fullUv, tint, listClip);
                if (midW > 0)
                    list.AddImage(0x06004C99u, new UiRect(rect.X + capW, rect.Y, midW, 32), fullUv, tint, listClip);
                list.AddImage(0x06004C9Cu, new UiRect(rect.Right - capW, rect.Y, capW, 32), fullUv, tint, listClip);
                if (!string.IsNullOrEmpty(label))
                {
                    var textY = rect.Y + Math.Max(0, (32 - font.LineHeight) / 2);
                    font.EmitText(list, label, rect.X + padX, textY, rect.Width - padX * 2, UiColor.White, UiColor.Black, listClip, horizontalJustification: 1u, oneLine: true);
                }
            }

            for (var r = scroll.Offset / RowH; r < totalRows && y < el.Bounds.Bottom; r++)
            {
                var (header, entry) = rows[r];
                if (entry == null)
                {
                    var titleY = y + Math.Max(0, (RowH - titleFont.LineHeight) / 2);
                    titleFont.EmitText(list, header, el.Bounds.X + 4, titleY, Math.Max(60, el.Bounds.Width - 8), new UiColor(218, 167, 85, 255), UiColor.Black, listClip, oneLine: true);
                    y += RowH;
                    continue;
                }

                var labelY = y + Math.Max(0, (RowH - font.LineHeight) / 2);
                font.EmitText(list, entry.Label, el.Bounds.X + 4, labelY, labelW, UiColor.White, UiColor.Black, listClip, oneLine: true);
                for (var s = 0; s < 3; s++)
                {
                    var cellRect = new UiRect(startX + s * BindColW, y + 4, BindColW, 32);
                    var awaiting = ReferenceEquals(Keyboard.AwaitingEntry, entry) && Keyboard.AwaitingSlot == s;
                    var tint = awaiting ? new UiColor(255, 225, 130, 255) : UiColor.White;
                    DrawKeycapButton(cellRect, tint, entry.Binds[s], maxCapW: 32, padX: 4);
                    var clipped = cellRect.Intersect(listClip);
                    if (!clipped.IsEmpty)
                        visibleKeybindCells.Add((clipped, entry, s));
                }
                var clearRect = new UiRect(startX + BindColW * 3 + ClearGap, y + 4, ClearW, 32);
                DrawKeycapButton(clearRect, UiColor.White, "Clear", maxCapW: 20, padX: 2);
                var clippedClear = clearRect.Intersect(listClip);
                if (!clippedClear.IsEmpty)
                    visibleKeybindClearButtons.Add((clippedClear, entry));
                y += RowH;
            }
        }

        private const uint OptionsCheckboxOffTexId = 0x06004D15u;
        private const uint OptionsCheckboxOnTexId = 0x06004D17u;
        private const uint OptionsDividerTexId = 0x060012C5u;
        private const uint OptionsSliderTrackTexId = 0x06001285u;
        private const uint OptionsSliderThumbTexId = 0x06001286u;

        private const uint OptionsGameplayPageId = 0x10000212u;
        private const uint OptionsCharPageId = 0x10000211u;
        private const uint OptionsChatPageId = 0x1000050Cu;
        private const uint OptionsConfigPageId = 0x10000213u;
        private const uint OptionsLeaveWorldBtnId = 0x10000203u;
        private const uint OptionsQuitBtnId = 0x10000617u;
        private const uint OptionsKeyboardBtnId = 0x10000204u;
        private const uint OptionsMouseTurningBtnId = 0x100005CCu;
        private const uint OptionsHelpBtnId = 0x10000205u;
        private const uint OptionsUrgentBtnId = 0x10000206u;
        private const uint OptionsAbuseBtnId = 0x10000207u;
        private const uint OptionsCharListId = 0x100001FAu;
        private const uint OptionsCharScrollId = 0x100001FBu;
        private const uint OptionsConfigListId = 0x10000200u;
        private const uint OptionsConfigScrollId = 0x10000201u;
        private const uint OptionsChatListId = 0x1000050Du;
        private const uint OptionsApplyBtnId = 0x100001FCu;
        private const uint OptionsResetBtnId = 0x100001FDu;
        private const uint OptionsDefaultBtnId = 0x100001FEu;
        private const uint KeyboardRootId = 0x1000001Fu;
        private const uint KeyboardPagesContainerId = 0x1000049Bu;
        private const uint KeyboardListId = 0x10000025u;
        private const uint KeyboardScrollId = 0x10000026u;
        private const uint KeyboardLoadBtnId = 0x10000027u;
        private const uint KeyboardFileLabelId = 0x10000028u;
        private const uint KeyboardSaveAsBtnId = 0x10000029u;
        private const uint KeyboardDefaultsBtnId = 0x1000002Au;
        private const uint KeyboardRevertBtnId = 0x1000002Bu;
        private const uint KeyboardOkBtnId = 0x1000002Cu;
        private const uint KeyboardCancelBtnId = 0x1000002Du;

        private static readonly (uint TabId, uint PageId)[] KeyboardCategoryTabs =
        {
            (0x1000049Cu, 0x1000049Du),
            (0x1000049Eu, 0x1000049Fu),
            (0x100004A0u, 0x100004A1u),
            (0x100004A2u, 0x100004A3u),
            (0x1000020Eu, 0x10000211u),
            (0x100004A4u, 0x100004A5u)
        };

        private readonly List<(UiRect Rect, CharacterOption Option)> visibleCharOptionRows = new List<(UiRect, CharacterOption)>();
        private readonly List<(UiRect Rect, UiRect SliderRect, int RowIndex)> visibleChatOptionRows = new List<(UiRect, UiRect, int)>();
        private readonly List<(UiRect Rect, UiRect ToggleRect, UiRect SliderRect, int RowIndex)> visibleConfigOptionRows = new List<(UiRect, UiRect, UiRect, int)>();
        private readonly List<(UiRect Rect, HudKeyBindingEntry Entry, int Slot)> visibleKeybindCells = new List<(UiRect, HudKeyBindingEntry, int)>();
        private readonly List<(UiRect Rect, HudKeyBindingEntry Entry)> visibleKeybindClearButtons = new List<(UiRect, HudKeyBindingEntry)>();

        private UiElement optionsCharPageEl;
        private UiElement optionsCharListEl;
        private UiElement optionsCharScrollEl;
        private UiElement optionsCharApplyBtn;
        private UiElement optionsCharResetBtn;
        private UiElement optionsChatPageEl;
        private UiElement optionsChatListEl;
        private UiElement optionsChatScrollEl;
        private UiElement optionsChatApplyBtn;
        private UiElement optionsChatResetBtn;
        private UiElement optionsConfigPageEl;
        private UiElement optionsConfigListEl;
        private UiElement optionsConfigScrollEl;
        private UiElement optionsConfigApplyBtn;
        private UiElement optionsConfigResetBtn;
        private readonly ScrollState optionsCharScroll = new ScrollState();
        private readonly ScrollState optionsChatScroll = new ScrollState();
        private readonly ScrollState optionsConfigScroll = new ScrollState();
        private UiElement keyboardModalPanel;
        private UiElement keyboardFileLabelEl;
        private UiElement keyboardRevertBtn;
        private readonly UiElement[] keyboardTabBtns = new UiElement[6];
        private readonly UiElement[] keyboardTabPages = new UiElement[6];
        private readonly UiElement[] keyboardListScrolls = new UiElement[6];
        private readonly ScrollState[] keyboardScrolls = { new ScrollState(), new ScrollState(), new ScrollState(), new ScrollState(), new ScrollState(), new ScrollState() };

        public bool ShowTooltips { get; set; } = true;

        public string PreferencesDirectory { get; set; }

        public HudOptionsState Options { get; } = new HudOptionsState();
        public HudKeyboardState Keyboard { get; } = new HudKeyboardState();

        public bool IsAwaitingKeybind => Keyboard.IsOpen && Keyboard.AwaitingEntry != null && Keyboard.AwaitingSlot >= 0;

        /// <summary>The character options page was opened or applied, when retail sends the changes it has been holding.</summary>
        public Action CharacterOptionsApplied { get; set; }

        public Action ChatOptionsApplied { get; set; }

        /// <summary>A preference was changed and takes effect, whether or not it is kept.</summary>
        public Action<ClientPreferencesStore> ConfigOptionsChanged { get; set; }

        public Action ConfigOptionsApplied { get; set; }
        public Action KeyboardBindingsSaved { get; set; }

        public Action<CharacterOption, bool> CharacterOptionChanged { get; set; }

        /// <summary>Takes the preferences that change how the HUD draws.</summary>
        public void ApplyDisplayPreferences(ClientPreferencesStore prefs)
        {
            ShowTooltips = prefs.ShowTooltips;
            DefaultTooltipDelay = prefs.TooltipDelay;
            ChatFontFace = prefs.ChatFontFace;
            ChatFontSize = prefs.ChatFontSize;
        }

        private void MountKeyboardModal()
        {
            var kb = UiElement.FromLayoutElement(LayoutKeyboard, KeyboardRootId);
            if (kb != null)
            {
                keyboardModalPanel = kb;
                kb.Visible = false;
                kb.LeftEdge = 3;
                kb.TopEdge = 3;
                kb.RightEdge = 3;
                kb.BottomEdge = 3;
                kb.ZLevel = 1;
                kb.ClipChildren = true;
                kb.Draggable = true;
                BindKeyboardModalElements(kb);
                root.AddChild(kb);
            }
        }

        private bool HandleKeyboardModalMouseDown(int x, int y)
        {
            foreach (var (rect, entry, slot) in visibleKeybindCells)
                if (rect.Contains(x, y))
                {
                    BeginKeyCapture(entry, slot);
                    return true;
                }
            foreach (var (rect, entry) in visibleKeybindClearButtons)
                if (rect.Contains(x, y))
                {
                    Keyboard.ClearEntry(entry);
                    return true;
                }

            var kbHit = keyboardModalPanel?.HitTest(x, y);
            for (var cur = kbHit; cur != null; cur = cur.Parent)
                if (cur.Clicked != null)
                {
                    if (cur.Enabled && cur.StateId != UiElement.StateDisabled)
                        cur.Clicked(cur);
                    return true;
                }
            return true;
        }

        private bool HandleKeyboardModalRightClick(int x, int y)
        {
            // Retail UIOption_ActionKeyMap::ListenToElementMessage (msg 25): right-click erases a single binding slot.
            foreach (var (rect, entry, slot) in visibleKeybindCells)
                if (rect.Contains(x, y))
                {
                    entry.Binds[slot] = string.Empty;
                    return true;
                }
            return true;
        }
    }
}
