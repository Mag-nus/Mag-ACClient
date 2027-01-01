using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using ACE.Entity.Enum;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        private static uint OptionDialogTableId => DatIds.OptionsUiStrings;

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
                else if (dialogs.FindInQueue(DialogQueueKeymap) is { } dialog)
                    dialogs.Respond(dialog, false);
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

        private void ToggleKeyboardModal()
        {
            if (Keyboard.IsOpen)
            {
                CloseDropdown();
                while (dialogs.FindInQueue(DialogQueueKeymap) is { } dialog)
                    dialogs.Respond(dialog, false);
                Keyboard.Revert();
            }
            SetKeyboardModalOpen(!Keyboard.IsOpen);
        }

        private static string KeymapString(string id, string fallback, params (string Name, object Value)[] variables) =>
            UiElement.FormatStringTableText(OptionDialogTableId, CharGenController.ComputeRetailStringHash(id), fallback, variables);

        // retail: UIOption_ActionKeyMap::InitiateBinding
        private void BeginKeyCapture(HudKeyBindingEntry entry, int slot)
        {
            Keyboard.AwaitingEntry = entry;
            Keyboard.AwaitingSlot = slot;
            ShowWaitDialog(KeymapString("ID_ActionKeyMap_MapInstructions",
                $"The next key you press or mouse button that you click will be mapped to the '{entry.Label}' action.\n\nPress the ESC key to cancel.",
                ("ACTION", entry.Label)), DialogQueueKeymap);
        }

        private void EndKeyCapture()
        {
            Keyboard.AwaitingEntry = null;
            Keyboard.AwaitingSlot = -1;
            dialogs.CloseWait();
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

            var shownName = HudKeyActions.DisplayName(keyName);
            if (Keyboard.IsBoundToFixedAction(keyName, entry))
            {
                ShowPopupNotice(KeymapString("ID_ActionKeyMap_NonUserBindableBinding",
                    $"'{shownName}' is currently bound to a non user-bindable action. Please select a different binding.", ("KEY", shownName)),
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
                    $"'{shownName}' is currently bound to '{labels[0]}'. Do you wish to erase that binding?", ("KEY", shownName), ("ACTION", labels[0]))
                : KeymapString("ID_ActionKeyMap_OverwriteExistingBindings",
                    $"'{shownName}' conflicts with the following bindings:\n{string.Join("\n", labels)}\nDo you wish to erase those bindings?",
                    ("KEY", shownName),
                    ("BINDINGS", string.Join("\n", labels.ConvertAll(label => KeymapString("ID_ActionKeyMap_Binding", $"'{label}' ('{shownName}')", ("ACTION", label), ("KEY", shownName))))));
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

            var tableId = token.StartsWith("ID_ChatOption_TextFilter_", StringComparison.Ordinal) ? DatIds.OptionsStrings : DatIds.PreferenceStrings;
            return UiElement.ResolveStringTableText(tableId, CharGenController.ComputeRetailStringHash(token), fallback);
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
                optionsCharScrollEl = optionsCharPageEl.ScrollbarOf(optionsCharListEl);
                optionsCharApplyBtn = optionsCharPageEl.FindById(OptionsApplyBtnId);
                optionsCharResetBtn = optionsCharPageEl.FindById(OptionsResetBtnId);
                var defBtn = optionsCharPageEl.FindById(OptionsDefaultBtnId);
                if (optionsCharListEl != null)
                {
                    optionsCharListEl.ClipChildren = true;
                    BuildCharacterOptionList(optionsCharListEl);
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
                optionsChatScrollEl = optionsChatPageEl.ScrollbarOf(optionsChatListEl);
                optionsChatApplyBtn = optionsChatPageEl.FindById(OptionsApplyBtnId);
                optionsChatResetBtn = optionsChatPageEl.FindById(OptionsResetBtnId);
                var defBtn = optionsChatPageEl.FindById(OptionsDefaultBtnId);
                if (optionsChatListEl != null)
                {
                    optionsChatListEl.ClipChildren = true;
                    BuildChatOptionList(optionsChatListEl);
                }
                BindScroll(optionsChatListEl, optionsChatScrollEl, optionsChatScroll);
                if (optionsChatApplyBtn != null)
                    optionsChatApplyBtn.Clicked = _ =>
                    {
                        if (!Options.ChatDirty)
                            return;
                        Options.ApplyChatOptions();
                        ChatOptionsApplied?.Invoke();
                    };
                if (optionsChatResetBtn != null)
                    optionsChatResetBtn.Clicked = _ => RevertChatPage();
                if (defBtn != null)
                    defBtn.Clicked = _ => ChangeChatOptions(Options.RestoreChatDefaults, setOpacities: true);
            }

            optionsConfigPageEl = optionsPage.FindById(OptionsConfigPageId);
            if (optionsConfigPageEl != null)
            {
                optionsConfigListEl = optionsConfigPageEl.FindById(OptionsConfigListId);
                optionsConfigScrollEl = optionsConfigPageEl.ScrollbarOf(optionsConfigListEl);
                optionsConfigApplyBtn = optionsConfigPageEl.FindById(OptionsApplyBtnId);
                optionsConfigResetBtn = optionsConfigPageEl.FindById(OptionsResetBtnId);
                var defBtn = optionsConfigPageEl.FindById(OptionsDefaultBtnId);
                if (optionsConfigListEl != null)
                {
                    optionsConfigListEl.ClipChildren = true;
                    BuildConfigOptionList(optionsConfigListEl);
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
                    // retail: UIOption::HandleDialogAndNotices asks to confirm only what the player chose, not a default
                    defBtn.Clicked = _ => ChangeConfig(p => p.ResetConfigDefaults(), confirmResolution: false);
            }
        }

        public void ToggleCharacterOption(CharacterOption option) => ChangeCharacterOption(option, !Options.GetPendingCharacterOption(option));

        public HelpWindow Help { get; } = new HelpWindow();

        // retail: ClientUISystem::OnAction's KeyStone::OpenHelp, which closes what is open and starts afresh
        private void ShowHelp()
        {
            if (!Help.Open())
                ShowPopupNotice(Help.MissingMessage);
        }

        private void ShowUrgentAssistance() => WebPageRequested?.Invoke(SupportPageAddress, "an urgent assistance request");

        private void ShowAbuseReport() => WebPageRequested?.Invoke(SupportPageAddress, "an abuse report");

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

        private void RevertChatPage() => ChangeChatOptions(Options.ResetChatOptions);

        // retail: UIOption takes a change at once, so what differs afterwards is told.
        // The Default button sets the opacities even if they show the same (OptionPage::RestoreDefaultValues).
        private void ChangeChatOptions(Action change, bool setOpacities = false)
        {
            var filters = (ulong[])Options.PendingChatFilters.Clone();
            var oldInactive = Options.PendingChatInactiveOpacity;
            var oldActive = Options.PendingChatActiveOpacity;
            change();
            SyncChatOptionsToManager();

            for (var i = 0; i < filters.Length; i++)
                if (Options.PendingChatFilters[i] != filters[i])
                    ChatFilterChanged?.Invoke(i);

            float? inactive = setOpacities || Options.PendingChatInactiveOpacity != oldInactive ? Options.PendingChatInactiveOpacity : null;
            float? active = setOpacities || Options.PendingChatActiveOpacity != oldActive ? Options.PendingChatActiveOpacity : null;
            if (inactive != null || active != null)
            {
                SetChatWindowOpacities(inactive, active);
                ChatOpacityChanged?.Invoke(inactive, active);
            }
        }

        private void ChangeConfig(Action<ClientPreferencesStore> change, bool confirmResolution = true)
        {
            var p = Options.PendingPreferences;
            var resolution = p.GetString("Display", "Resolution");
            var landDetail = p.LandscapeTextureDetail;
            var envDetail = p.EnvironmentTextureDetail;
            change(p);
            ApplyLiveConfig();

            // retail: PlayerOptionPage::OnOptionChanged, a new resolution is kept only if confirmed in time
            if (confirmResolution && !string.Equals(resolution, p.GetString("Display", "Resolution"), StringComparison.OrdinalIgnoreCase))
            {
                string ConfirmText(int seconds) => UiElement.FormatStringTableText(OptionDialogTableId, CharGenController.ComputeRetailStringHash("ID_Option_ConfirmChange"),
                    $"You are attempting to change the gameplay resolution.  The game will revert to previous settings if the 'Yes' button is not selected within {seconds} seconds.", ("time", seconds));
                ShowLocalConfirmation(
                    ConfirmText(10),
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
                    queue: DialogQueueNone,
                    timedText: ConfirmText);
            }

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
            if (shown == null)
                return;

            // retail: PlayerOptionPage::SaveCurrentValues sends the changed options and reads the live values again
            if (shown == optionsCharPageEl)
                ApplyCharacterPage();
            else
            {
                if (shown == optionsConfigPageEl)
                    Options.ResetConfigOptions();
                CharacterOptionsApplied?.Invoke();
            }
        }

        private void BindKeyboardModalElements(UiElement kb)
        {
            var screen = kb.FindByType(UiElement.KeyboardElementType) ?? kb;
            keyboardFileLabelEl = screen.FindByGameAttribute(KeyboardFileLabelAttribute);
            var pagesHost = kb.FindById(KeyboardPagesContainerId) ?? kb;
            for (var i = 0; i < KeyboardCategoryPageIds.Length; i++)
            {
                var catIdx = i;
                var pageId = KeyboardCategoryPageIds[i];
                var tabEl = pagesHost.FindById(kb.TabOf(pageId));
                var pageEl = pagesHost.FindById(pageId);
                keyboardTabBtns[i] = tabEl;
                keyboardTabPages[i] = pageEl;
                if (tabEl != null)
                    tabEl.Clicked = _ => SelectKeyboardCategory(catIdx);
                if (pageEl != null)
                {
                    var listEl = screen.FindByGameAttribute(KeyboardListAttribute, pageEl);
                    var scrollEl = pageEl.ScrollbarOf(listEl);
                    keyboardListEls[i] = listEl;
                    keyboardListScrolls[i] = scrollEl;
                    if (listEl != null)
                        listEl.ClipChildren = true;
                    BindScroll(listEl, scrollEl, keyboardScrolls[catIdx]);
                }
            }
            SelectKeyboardCategory(0);

            var loadBtn = screen.FindByGameAttribute(KeyboardLoadAttribute);
            if (loadBtn != null)
                loadBtn.Clicked = _ => PromptLoadKeymap();

            var saveBtn = screen.FindByGameAttribute(KeyboardSaveAsAttribute);
            if (saveBtn != null)
                saveBtn.Clicked = _ => PromptSaveKeymapAs();

            var defBtn = screen.FindByGameAttribute(KeyboardDefaultsAttribute);
            if (defBtn != null)
                defBtn.Clicked = _ => Keyboard.RestoreDefaults();

            keyboardRevertBtn = screen.FindByGameAttribute(KeyboardRevertAttribute);
            if (keyboardRevertBtn != null)
                keyboardRevertBtn.Clicked = _ => Keyboard.Revert();

            var okBtn = screen.FindByGameAttribute(KeyboardOkAttribute);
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

            var cancelBtn = screen.FindByGameAttribute(KeyboardCancelAttribute);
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
            Keyboard.ForceBind("CameraZoomIn", "MouseWheelUp");
            Keyboard.ForceBind("CameraZoomOut", "MouseWheelDown");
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
                        return;
                    Keyboard.KeymapFile = fileName;
                    Options.SavedPreferences.KeymapFile = fileName;
                    KeyboardBindingsSaved?.Invoke();
                }, DialogQueueKeymap);
        }

        private void PromptSaveKeymapAs()
        {
            var dir = GetKeymapDirectory();
            ShowLocalTextPrompt(KeymapString("ID_KeyMapSaveKeymap_Label", "Enter a name to save your customized keymap:"), string.Empty, input =>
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
                            $"Could not overwrite {fileName}. Keymap was not saved.", ("KEYMAP", fileName)), modal: true, queue: DialogQueueKeymap);
                        return;
                    }
                    ShowLocalConfirmation(KeymapString("ID_KeyMapOverwriteKeymap_Label", $"Overwrite {fileName}?", ("KEYMAP", fileName)), accepted =>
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

        // retail writes its current keymap as it closes, so the file the preferences name is there to be picked from the Load list
        public void WriteMissingKeymap()
        {
            if (string.IsNullOrWhiteSpace(PreferencesDirectory))
                return;
            var path = Keyboard.ResolveKeymapPath(PreferencesDirectory);
            if (File.Exists(path))
                return;
            try
            {
                Keyboard.SaveToKeymapFile(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // a folder that can't be written to mustn't stop the client closing
            }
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
            Keyboard.ActiveCategory = Math.Clamp(catIndex, 0, KeyboardCategoryPageIds.Length - 1);
            EndKeyCapture();
            for (var i = 0; i < KeyboardCategoryPageIds.Length; i++)
            {
                if (keyboardTabPages[i] != null)
                    keyboardTabPages[i].Visible = i == Keyboard.ActiveCategory;
                if (keyboardTabBtns[i] != null)
                    SyncButtonSelected(keyboardTabBtns[i], i == Keyboard.ActiveCategory);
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

            SyncOptionList(optionsCharPageEl, optionsCharListEl, optionsCharScrollEl, optionsCharScroll, charOptionSyncs);
            SyncOptionList(optionsChatPageEl, optionsChatListEl, optionsChatScrollEl, optionsChatScroll, chatOptionSyncs);
            SyncOptionList(optionsConfigPageEl, optionsConfigListEl, optionsConfigScrollEl, optionsConfigScroll, configOptionSyncs);
        }

        private void SetButtonEnabledState(UiElement btn, bool enabled)
        {
            if (btn == null)
                return;
            btn.Enabled = enabled;
            SyncButtonState(btn, enabled ? UiElement.StateNormal : UiElement.StateDisabled);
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
            SyncKeyboardList(Keyboard.ActiveCategory);
        }

        // Each input map's rows follow a row with its name.
        private void SyncKeyboardList(int catIndex)
        {
            var entries = Keyboard.GetCategoryEntries(catIndex);
            var rows = new List<(string Header, HudKeyBindingEntry Entry)>();
            for (var i = 0; i < entries.Count; i++)
            {
                if (i == 0 || entries[i].MapId != entries[i - 1].MapId)
                    rows.Add((entries[i].Header, null));
                rows.Add((null, entries[i]));
            }
            visibleKeybindCells.Clear();
            SyncListRows(keyboardListEls[catIndex], keyboardListScrolls[catIndex], keyboardScrolls[catIndex], rows,
                row => row.Entry == null ? KeymapHeaderTemplate : KeymapRowTemplate, _ => false, FillKeyboardRow);
        }

        private void FillKeyboardRow(UiElement row, (string Header, HudKeyBindingEntry Entry) item)
        {
            var (header, entry) = item;
            row.Text = entry?.Label ?? header;
            if (entry == null)
                return;

            for (var s = 0; s < row.ActionKeyCellIds?.Length && s < entry.Binds.Length; s++)
            {
                if (row.FindById(row.ActionKeyCellIds[s]) is not { } cell)
                    continue;

                var slot = s;
                var bind = HudKeyActions.DisplayName(entry.Binds[slot]);
                cell.Text = bind;
                SetOptionTooltip(cell, string.IsNullOrEmpty(bind)
                    ? KeymapString("ID_ActionKeyMap_TT_NewBinding", "Left-Click to add a binding for this action.")
                    : KeymapString("ID_ActionKeyMap_TT_ExistingBinding", $"('{bind}') Left-Click to change this binding. Right-click to remove it.", ("VALUE", bind)));
                cell.Clicked = _ => BeginKeyCapture(entry, slot);
                visibleKeybindCells.Add((cell, entry, slot));
            }
        }

        // retail: PlayerOptionPage adds a copy of one of the list's row templates per option
        private static UiElement AddOptionRow(UiElement listEl, int template)
        {
            var row = CreateListRow(listEl, template);
            if (row != null)
                listEl.AddChild(row);
            return row;
        }

        private static void AddOptionHeader(UiElement listEl, string label)
        {
            if (AddOptionRow(listEl, HeaderTemplate) is { } header)
                header.Text = label;
        }

        // retail: only the element right under the mouse is asked for a tooltip, so a control's parts let the mouse through
        private static void SetOptionTooltip(UiElement control, string text)
        {
            control.TooltipText = text;
            foreach (var part in control.Children)
                part.MouseVisible = false;
        }

        private void BindOptionCheckbox(UiElement control, string label, string help, Func<bool> get, Action<bool> set, List<Action> syncs)
        {
            control.Text = label;
            SetOptionTooltip(control, help);
            control.Clicked = _ =>
            {
                BlurTextInputs();
                set(!get());
            };
            syncs.Add(() => SyncButtonSelected(control, get()));
        }

        // The value is the thumb's place along the track, from 0 to 1.
        private void BindOptionSlider(UiElement slider, string help, Func<float> get, Action<float> set, List<Action> syncs)
        {
            SetOptionTooltip(slider, help);
            optionSliders[slider] = value =>
            {
                // a drag reports every move of the mouse, also those that leave the thumb where it is
                if (MathF.Abs(value - get()) > 0.001f)
                    set(value);
            };
            syncs.Add(() =>
            {
                if (slider.ScrollbarThumb is { } thumb)
                    thumb.AuthoredX = (int)MathF.Round((slider.AuthoredWidth - thumb.AuthoredWidth) * Math.Clamp(get(), 0f, 1f));
            });
        }

        private void BuildCharacterOptionList(UiElement listEl)
        {
            var rows = HudOptionsState.CharacterOptionRows;
            for (var i = 0; i < rows.Length; i++)
            {
                var option = rows[i];
                if (option.IsHeader)
                {
                    if (i > 0)
                        AddOptionRow(listEl, DividerTemplate);
                    AddOptionHeader(listEl, OptionText(option.Token, option.Label));
                }
                else if (AddOptionRow(listEl, CheckboxTemplate)?.FindById(OptionCheckboxId) is { } box)
                    BindOptionCheckbox(box, OptionText(option.Token, option.Label), OptionText(option.Token + "_Help", null),
                        () => Options.GetPendingCharacterOption(option.Option), value => ChangeCharacterOption(option.Option, value), charOptionSyncs);
            }
            AddOptionRow(listEl, DividerTemplate);
        }

        private void BuildChatOptionList(UiElement listEl)
        {
            UiElement filters = null;
            var rows = HudOptionsState.ChatOptionRows;
            for (var i = 0; i < rows.Length; i++)
            {
                var option = rows[i];
                if (option.IsHeader)
                {
                    if (i > 0)
                        AddOptionRow(listEl, DividerTemplate);
                    AddOptionHeader(listEl, OptionText(option.Token, option.Label));
                    // a window's filters are a list of their own, as tall as its rows
                    filters = option.WindowIndex >= 0 ? AddOptionRow(listEl, ChatFiltersTemplate) : null;
                }
                else if (option.IsSlider)
                    AddChatOpacityRow(listEl, option);
                else if (filters != null && AddOptionRow(filters, 0) is { } filterRow && filterRow.FindById(OptionCheckboxId) is { } box)
                {
                    filterRow.AuthoredY = (filters.Children.Count - 1) * filterRow.AuthoredHeight;
                    filters.ResizeAuthored(filters.AuthoredWidth, filters.Children.Count * filterRow.AuthoredHeight);
                    var list = filters;
                    // retail: UIOption_CheckboxBitfield64::Refresh, checked with any of the row's types on
                    BindOptionCheckbox(box, OptionText(option.Token, option.Label), OptionText(option.Token + "_Desc", null),
                        () => (Options.PendingChatFilters[option.WindowIndex] & option.ChannelMask) != 0,
                        value => ChangeChatOptions(() =>
                        {
                            var current = Options.PendingChatFilters[option.WindowIndex];
                            Options.PendingChatFilters[option.WindowIndex] = value ? current | option.ChannelMask : current & ~option.ChannelMask;
                        }), chatOptionSyncs);
                    // and its lamp shows whether that is all of them or only some; blended, where retail's opaque copy leaves a square around it
                    var lamp = box.Children.Count > 0 ? box.Children[0] : null;
                    chatOptionSyncs.Add(() =>
                    {
                        var on = Options.PendingChatFilters[option.WindowIndex] & option.ChannelMask;
                        var image = list.GameDataId(on == option.ChannelMask ? ChatFilterAllImageProperty : ChatFilterSomeImageProperty);
                        if (on != 0 && image != 0)
                            lamp?.SetStateImage(UiElement.StateSelected, image, 2u);
                    });
                }
            }
            AddOptionRow(listEl, DividerTemplate);
        }

        // retail: gmChatOptionsUI::InitOptions, only the active opacity has end labels
        private void AddChatOpacityRow(UiElement listEl, HudChatOptionRow option)
        {
            var inactive = option.ChannelBit == 0;
            if (AddOptionRow(listEl, inactive ? SliderTemplate : LabelledSliderTemplate) is not { } row)
                return;

            SetChildText(row, OptionSliderLabelId, UiElement.ResolveStringTableText(DatIds.OptionsStrings, inactive ? 0x0BB249E9u : 0x0CE74559u, option.Label));
            if (!inactive)
            {
                SetChildText(row, OptionMinLabelId, OptionText("ID_UI_Value_Transparent", "Transparent"));
                SetChildText(row, OptionMaxLabelId, OptionText("ID_UI_Value_Opaque", "Opaque"));
            }
            if (row.FindById(OptionSliderId) is { } slider)
                BindOptionSlider(slider, UiElement.ResolveStringTableText(DatIds.OptionsStrings, inactive ? 0x0E688803u : 0x053DD8C3u),
                    () => inactive ? Options.PendingChatInactiveOpacity : Options.PendingChatActiveOpacity,
                    value => ChangeChatOptions(() =>
                    {
                        if (inactive)
                            Options.SetPendingChatInactiveOpacity(value);
                        else
                            Options.SetPendingChatActiveOpacity(value);
                    }), chatOptionSyncs);
        }

        private void BuildConfigOptionList(UiElement listEl)
        {
            var rows = HudOptionsState.ConfigOptionRows;
            for (var i = 0; i < rows.Length; i++)
            {
                var option = rows[i];
                if (option.Kind == HudConfigOptionKind.Header)
                {
                    if (i > 0)
                        AddOptionRow(listEl, DividerTemplate);
                    AddOptionHeader(listEl, OptionText(option.Token, option.Label));
                    continue;
                }

                var labelled = option.MinLabel != null;
                var template = option.Kind switch
                {
                    HudConfigOptionKind.Bool => CheckboxTemplate,
                    HudConfigOptionKind.Choice => MenuTemplate,
                    HudConfigOptionKind.BoolSlider => CheckboxSliderTemplate,
                    _ => labelled ? LabelledSliderTemplate : SliderTemplate
                };
                if (AddOptionRow(listEl, template) is not { } row)
                    continue;

                var label = OptionText(option.Token, option.Label);
                var help = OptionText(option.Token + "_Help", null);
                if (option.Kind == HudConfigOptionKind.Choice)
                {
                    AddOptionMenu(row, option, label, help);
                    continue;
                }

                if (row.FindById(OptionCheckboxId) is { } box)
                    BindOptionCheckbox(box, label, help, () => GetConfigBool(Options.PendingPreferences, option.Key),
                        value => ChangeConfig(store => SetConfigBool(store, option.Key, value)), configOptionSyncs);
                else
                    SetChildText(row, OptionSliderLabelId, label);
                if (labelled)
                {
                    SetChildText(row, OptionMinLabelId, OptionText("ID_Graphics_Value_" + option.MinLabel, option.MinLabel));
                    SetChildText(row, OptionMaxLabelId, OptionText("ID_Graphics_Value_" + option.MaxLabel, option.MaxLabel));
                }
                if (row.FindById(OptionSliderId) is not { } slider)
                    continue;

                BindOptionSlider(slider, option.SliderToken != null ? OptionText(option.SliderToken + "_Help", null) : help,
                    () => (GetConfigFloat(Options.PendingPreferences, option.Key) - option.Min) / (option.Max - option.Min),
                    value => ChangeConfig(store => SetConfigFloat(store, option.Key, option.Min + value * (option.Max - option.Min))),
                    configOptionSyncs);
            }
            AddOptionRow(listEl, DividerTemplate);
        }

        private void AddOptionMenu(UiElement row, HudConfigOptionRow option, string label, string help)
        {
            SetChildText(row, OptionMenuLabelId, label);
            if (row.FindById(OptionMenuId) is not { } menu)
                return;

            var arrow = menu.FindById(OptionMenuArrowId);
            SetOptionTooltip(menu, help);
            menu.Clicked = _ =>
            {
                BlurTextInputs();
                var current = GetConfigChoice(Options.PendingPreferences, option.Key);
                var choices = option.Key == "Resolution" && DisplayResolutions is { Length: > 0 } ? DisplayResolutions : option.Choices;
                var entries = new List<DropdownEntry>(choices.Length);
                for (var i = 0; i < choices.Length; i++)
                    entries.Add(new DropdownEntry(ChoiceText(option, choices[i]), string.Empty, i,
                        string.Equals(choices[i], current, StringComparison.OrdinalIgnoreCase)));
                OpenDropdown(new ActiveDropdownState
                {
                    Anchor = menu,
                    Entries = entries,
                    OnSelected = i => ChangeConfig(store => SetConfigChoice(store, option.Key, choices[i]))
                });
            };
            configOptionSyncs.Add(() =>
            {
                SetChildText(menu, menu.MenuDisplayElementId, ChoiceText(option, GetConfigChoice(Options.PendingPreferences, option.Key)));
                // the pointer leaving the menu puts it back to normal, with the arrow still to show it open
                if (activeDropdown?.Anchor == menu)
                    arrow?.SetState(UiElement.StateSelected);
            });
        }

        // retail: gmClient::InitUIPreferences names each choice in the string table
        private static string ChoiceText(HudConfigOptionRow option, string value)
        {
            if (option.ChoiceTokenPrefix == null)
                return value;
            return OptionText(option.ChoiceTokenPrefix + value.Replace("Extra ", "X").Replace(" ", string.Empty), value);
        }

        private bool HandleOptionSliderMouseDown(int x, int y)
        {
            for (var cur = root.HitTest(x, y); cur != null; cur = cur.Parent)
                if (optionSliders.TryGetValue(cur, out var set))
                {
                    BlurTextInputs();
                    draggedOptionSlider = cur;
                    if (!sliderDrag.Press(cur, x, y))
                        set(sliderDrag.Fraction(cur, lastMouseX, lastMouseY));
                    return true;
                }
            return false;
        }

        // retail: UIElement_ListBox, rows of the templates' own heights one under the other
        private static void SyncOptionList(UiElement pageEl, UiElement listEl, UiElement scrollEl, ScrollState scroll, List<Action> syncs)
        {
            if (pageEl?.Visible != true || listEl == null || listEl.Children.Count == 0)
                return;

            var height = 0;
            foreach (var row in listEl.Children)
                height += row.AuthoredHeight;
            // retail: UIElement_ListBox::InqScrollDelta steps by the average row, never more than the view
            SyncScroll(scroll, scrollEl, height, Math.Min(height / listEl.Children.Count, listEl.AuthoredHeight), listEl.AuthoredHeight);

            var y = -scroll.Offset;
            foreach (var row in listEl.Children)
            {
                row.AuthoredY = y;
                y += row.AuthoredHeight;
                row.Visible = y > 0 && row.AuthoredY < listEl.AuthoredHeight;
            }
            foreach (var sync in syncs)
                sync();
        }

        // indices into the option lists' row templates
        private const int HeaderTemplate = 0;
        private const int DividerTemplate = 1;
        private const int CheckboxTemplate = 2;
        private const int SliderTemplate = 3;
        private const int MenuTemplate = 4;
        private const int CheckboxSliderTemplate = 5;
        private const int LabelledSliderTemplate = 6;
        private const int ChatFiltersTemplate = 8;

        // and into the keyboard lists'
        private const int KeymapHeaderTemplate = 0;
        private const int KeymapRowTemplate = 1;

        private const uint OptionCheckboxId = 0x10000219u;
        private const uint OptionSliderLabelId = 0x1000021Bu;
        private const uint OptionSliderId = 0x1000021Cu;
        private const uint OptionMinLabelId = 0x1000021Eu;
        private const uint OptionMaxLabelId = 0x1000021Fu;
        private const uint OptionMenuLabelId = 0x10000223u;
        private const uint OptionMenuId = 0x10000224u;
        private const uint OptionMenuArrowId = 0x10000356u;

        private const uint OptionsGameplayPageId = 0x10000212u;
        private const uint OptionsCharPageId = 0x10000211u;
        private const uint OptionsChatPageId = 0x1000050Cu;
        private const uint OptionsConfigPageId = 0x10000213u;
        private const uint OptionsLeaveWorldBtnId = 0x10000203u;
        private const uint OptionsQuitBtnId = 0x10000617u;
        private const uint OptionsKeyboardBtnId = 0x10000204u;
        private const uint OptionsMouseTurningBtnId = 0x100005CCu;
        private const string SupportPageAddress = "http://support.turbine.com/ics/support/ticketnewwizard.asp?style=classic";
        private const uint OptionsHelpBtnId = 0x10000205u;
        private const uint OptionsUrgentBtnId = 0x10000206u;
        private const uint OptionsAbuseBtnId = 0x10000207u;
        private const uint OptionsCharListId = 0x100001FAu;
        private const uint OptionsConfigListId = 0x10000200u;
        private const uint OptionsChatListId = 0x1000050Du;
        private const uint ChatFilterAllImageProperty = 0x10000082u;
        private const uint ChatFilterSomeImageProperty = 0x10000083u;
        private const uint OptionsApplyBtnId = 0x100001FCu;
        private const uint OptionsResetBtnId = 0x100001FDu;
        private const uint OptionsDefaultBtnId = 0x100001FEu;
        private const uint KeyboardRootId = 0x1000001Fu;
        // retail: gmKeyboardUI::PostInit, the layout names each part
        private const uint KeyboardListAttribute = 0x10000018u;
        private const uint KeyboardOkAttribute = 0x10000019u;
        private const uint KeyboardCancelAttribute = 0x1000001Au;
        private const uint KeyboardDefaultsAttribute = 0x1000001Bu;
        private const uint KeyboardRevertAttribute = 0x1000001Cu;
        private const uint KeyboardFileLabelAttribute = 0x1000001Du;
        private const uint KeyboardLoadAttribute = 0x1000001Eu;
        private const uint KeyboardSaveAsAttribute = 0x1000001Fu;
        private const uint KeyboardPagesContainerId = 0x1000049Bu;

        private static readonly uint[] KeyboardCategoryPageIds = { 0x1000049Du, 0x1000049Fu, 0x100004A1u, 0x100004A3u, 0x10000211u, 0x100004A5u };

        // what brings each page's rows up to date with the pending options
        private readonly List<Action> charOptionSyncs = new List<Action>();
        private readonly List<Action> chatOptionSyncs = new List<Action>();
        private readonly List<Action> configOptionSyncs = new List<Action>();
        private readonly Dictionary<UiElement, Action<float>> optionSliders = new Dictionary<UiElement, Action<float>>();
        private UiElement draggedOptionSlider;
        private readonly List<(UiElement Cell, HudKeyBindingEntry Entry, int Slot)> visibleKeybindCells = new List<(UiElement, HudKeyBindingEntry, int)>();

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
        private readonly UiElement[] keyboardListEls = new UiElement[6];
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

        /// <summary>The filter of a chat window was changed, 0 for the main one.</summary>
        public Action<int> ChatFilterChanged { get; set; }

        public Action<float?, float?> ChatOpacityChanged { get; set; }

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
                // a page over every HUD window
                kb.ZLevel = -1;
                kb.ClipChildren = true;
                kb.Draggable = true;
                BindKeyboardModalElements(kb);
                root.AddChild(kb);
            }
        }

        private bool HandleKeyboardModalMouseDown(int x, int y)
        {
            var kbHit = keyboardModalPanel?.HitTest(x, y);
            if (TryBeginHudScrollbarInteraction(kbHit, x, y))
                return true;

            for (var cur = kbHit; cur != null; cur = cur.Parent)
                if (cur.Clicked != null)
                {
                    if (cur.Enabled && cur.StateId != UiElement.StateDisabled)
                    {
                        HoldPressed(cur);
                        if (cur.ButtonHotClick)
                            PressHotClick(cur);
                        else
                            cur.Clicked(cur);
                    }
                    return true;
                }
            return true;
        }

        private bool HandleKeyboardModalRightClick(int x, int y)
        {
            // Retail UIOption_ActionKeyMap::ListenToElementMessage (msg 25): right-click erases a single binding slot.
            var hit = keyboardModalPanel?.HitTest(x, y);
            foreach (var (cell, entry, slot) in visibleKeybindCells)
                if (ReferenceEquals(cell, hit))
                {
                    entry.Binds[slot] = string.Empty;
                    return true;
                }
            return true;
        }
    }
}
