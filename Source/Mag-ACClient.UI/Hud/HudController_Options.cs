using System;
using System.Globalization;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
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
                ShowPanelsDock = true;
                SelectTab(HudPanelTab.Options);
                optionsSubTabSelector?.Invoke(OptionsGameplayPageId);
            }
        }

        public bool TryDismissEscapeModal()
        {
            if (Keyboard.IsOpen)
            {
                Keyboard.Revert();
                SetKeyboardModalOpen(false);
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
            Keyboard.AwaitingEntry = null;
            Keyboard.AwaitingSlot = -1;
            if (open)
                Keyboard.LoadFromPreferences(Options.SavedPreferences);
            if (keyboardModalPanel != null)
                keyboardModalPanel.Visible = open;
        }

        public bool HandleKeyboardBindInput(string keyName)
        {
            if (!IsAwaitingKeybind || string.IsNullOrWhiteSpace(keyName))
                return false;

            if (string.Equals(keyName, "Escape", StringComparison.OrdinalIgnoreCase))
            {
                Keyboard.AwaitingEntry = null;
                Keyboard.AwaitingSlot = -1;
                return true;
            }

            if (string.Equals(keyName, "Delete", StringComparison.OrdinalIgnoreCase)
                || string.Equals(keyName, "Backspace", StringComparison.OrdinalIgnoreCase))
                Keyboard.AwaitingEntry.Binds[Keyboard.AwaitingSlot] = string.Empty;
            else
                Keyboard.AwaitingEntry.Binds[Keyboard.AwaitingSlot] = keyName;

            Keyboard.AwaitingEntry = null;
            Keyboard.AwaitingSlot = -1;
            return true;
        }

        private void BindOptionsPanelElements(UiElement optionsPage)
        {
            var gameplayPage = optionsPage.FindById(OptionsGameplayPageId);
            if (gameplayPage != null)
            {
                var leaveBtn = gameplayPage.FindById(OptionsLeaveWorldBtnId);
                if (leaveBtn != null)
                    leaveBtn.Clicked = _ => ShowLocalConfirmation("Exit to character selection?", accepted =>
                    {
                        if (accepted)
                            LeaveWorldRequested?.Invoke();
                    });

                var quitBtn = gameplayPage.FindById(OptionsQuitBtnId);
                if (quitBtn != null)
                    quitBtn.Clicked = _ => ShowLocalConfirmation("Exit Asheron's Call?", accepted =>
                    {
                        if (accepted)
                            QuitGameRequested?.Invoke();
                    });

                var kbBtn = gameplayPage.FindById(OptionsKeyboardBtnId);
                if (kbBtn != null)
                    kbBtn.Clicked = _ => SetKeyboardModalOpen(true);

                var mouseTurnBtn = gameplayPage.FindById(OptionsMouseTurningBtnId);
                if (mouseTurnBtn != null)
                    mouseTurnBtn.Clicked = _ =>
                    {
                        Options.PendingPreferences.ApplyMouseTurningDefaults();
                        Options.ApplyConfigToPreferences();
                        ConfigOptionsApplied?.Invoke();
                        AddChatMessage("Mouse turning settings applied.", type: ChatMessageType.Broadcast);
                    };

                var helpBtn = gameplayPage.FindById(OptionsHelpBtnId);
                if (helpBtn != null)
                    helpBtn.Clicked = _ => AddChatMessage("Type /help in chat for available commands.", type: ChatMessageType.Help);

                var urgentBtn = gameplayPage.FindById(OptionsUrgentBtnId);
                if (urgentBtn != null)
                    urgentBtn.Clicked = _ => AddChatMessage("Urgent assistance is not available on this server.", type: ChatMessageType.Broadcast);

                var abuseBtn = gameplayPage.FindById(OptionsAbuseBtnId);
                if (abuseBtn != null)
                    abuseBtn.Clicked = _ => AddChatMessage("Report abuse is not available on this server.", type: ChatMessageType.Broadcast);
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
                    optionsCharListEl.Scrolled = (_, delta) => optionsCharScrollOffset = Math.Max(0, optionsCharScrollOffset - delta);
                }
                BindScrollbarArrows(optionsCharScrollEl, () => optionsCharScrollOffset = Math.Max(0, optionsCharScrollOffset - 1), () => optionsCharScrollOffset++);
                if (optionsCharApplyBtn != null)
                    optionsCharApplyBtn.Clicked = _ =>
                    {
                        if (!Options.CharacterDirty)
                            return;
                        Options.SavedOptions1 = Options.PendingOptions1;
                        Options.SavedOptions2 = Options.PendingOptions2;
                        CharacterOptionsApplied?.Invoke(Options.PendingOptions1, Options.PendingOptions2);
                    };
                if (optionsCharResetBtn != null)
                    optionsCharResetBtn.Clicked = _ => Options.ResetCharacterOptions();
                if (defBtn != null)
                    defBtn.Clicked = _ => Options.RestoreCharacterDefaults();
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
                    optionsChatListEl.Scrolled = (_, delta) => optionsChatScrollOffset = Math.Max(0, optionsChatScrollOffset - delta);
                }
                BindScrollbarArrows(optionsChatScrollEl, () => optionsChatScrollOffset = Math.Max(0, optionsChatScrollOffset - 1), () => optionsChatScrollOffset++);
                if (optionsChatApplyBtn != null)
                    optionsChatApplyBtn.Clicked = _ =>
                    {
                        if (!Options.ChatDirty)
                            return;
                        Options.ApplyChatToPreferences();
                        SyncChatOptionsToManager();
                        ChatOptionsApplied?.Invoke();
                    };
                if (optionsChatResetBtn != null)
                    optionsChatResetBtn.Clicked = _ => Options.ResetChatOptions();
                if (defBtn != null)
                    defBtn.Clicked = _ => Options.RestoreChatDefaults();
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
                    optionsConfigListEl.Scrolled = (_, delta) => optionsConfigScrollOffset = Math.Max(0, optionsConfigScrollOffset - delta);
                }
                BindScrollbarArrows(optionsConfigScrollEl, () => optionsConfigScrollOffset = Math.Max(0, optionsConfigScrollOffset - 1), () => optionsConfigScrollOffset++);
                if (optionsConfigApplyBtn != null)
                    optionsConfigApplyBtn.Clicked = _ =>
                    {
                        if (!Options.ConfigDirty)
                            return;
                        Options.ApplyConfigToPreferences();
                        ChatFontSize = Options.SavedPreferences.ChatFontSize;
                        ConfigOptionsApplied?.Invoke();
                    };
                if (optionsConfigResetBtn != null)
                    optionsConfigResetBtn.Clicked = _ => Options.ResetConfigOptions();
                if (defBtn != null)
                    defBtn.Clicked = _ => Options.RestoreConfigDefaults();
            }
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
                    tabEl.Clicked = _ => SelectKeyboardCategory(catIdx);
                if (pageEl != null)
                {
                    var listEl = pageEl.FindById(KeyboardListId);
                    var scrollEl = pageEl.FindById(KeyboardScrollId);
                    keyboardListScrolls[i] = scrollEl;
                    if (listEl != null)
                    {
                        listEl.ClipChildren = true;
                        listEl.CustomDraw = (el, list, clip) => DrawKeyboardCategoryList(catIdx, el, list, clip);
                        listEl.Scrolled = (_, delta) => keyboardScrollOffsets[catIdx] = Math.Max(0, keyboardScrollOffsets[catIdx] - delta);
                    }
                    BindScrollbarArrows(scrollEl, () => keyboardScrollOffsets[catIdx] = Math.Max(0, keyboardScrollOffsets[catIdx] - 1), () => keyboardScrollOffsets[catIdx]++);
                }
            }
            SelectKeyboardCategory(0);

            var loadBtn = kb.FindById(KeyboardLoadBtnId);
            if (loadBtn != null)
                loadBtn.Clicked = _ => Keyboard.LoadFromPreferences(Options.SavedPreferences);

            var saveBtn = kb.FindById(KeyboardSaveAsBtnId);
            if (saveBtn != null)
                saveBtn.Clicked = _ =>
                {
                    Keyboard.SaveToPreferences(Options.SavedPreferences);
                    KeyboardBindingsSaved?.Invoke();
                };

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
                    Keyboard.SaveToPreferences(Options.SavedPreferences);
                    KeyboardBindingsSaved?.Invoke();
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

        private void SelectKeyboardCategory(int catIndex)
        {
            Keyboard.ActiveCategory = Math.Clamp(catIndex, 0, KeyboardCategoryTabs.Length - 1);
            Keyboard.AwaitingEntry = null;
            Keyboard.AwaitingSlot = -1;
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
                        Options.SetPendingCharacterOption(opt, !Options.GetPendingCharacterOption(opt));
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
                    SetConfigBool(p, row.Key, !GetConfigBool(p, row.Key));
                    Options.ConfigDirty = true;
                    break;
                case HudConfigOptionKind.FloatSlider:
                    if (sliderRect.Width > 0)
                    {
                        var frac = Math.Clamp((x - sliderRect.X) / (float)sliderRect.Width, 0f, 1f);
                        SetConfigFloat(p, row.Key, row.Min + frac * (row.Max - row.Min));
                        Options.ConfigDirty = true;
                    }
                    break;
                case HudConfigOptionKind.BoolSlider:
                    if (sliderRect.Width > 0 && sliderRect.Contains(x, y))
                    {
                        var frac = Math.Clamp((x - sliderRect.X) / (float)sliderRect.Width, 0f, 1f);
                        SetConfigFloat(p, row.Key, row.Min + frac * (row.Max - row.Min));
                        Options.ConfigDirty = true;
                    }
                    else if (toggleRect.Contains(x, y) || !sliderRect.Contains(x, y))
                    {
                        SetConfigBool(p, row.Key, !GetConfigBool(p, row.Key));
                        Options.ConfigDirty = true;
                    }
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
                            Entries = entries,
                            OnSelected = idx =>
                            {
                                if (idx >= 0 && idx < row.Choices.Length)
                                {
                                    SetConfigChoice(Options.PendingPreferences, row.Key, row.Choices[idx]);
                                    Options.ConfigDirty = true;
                                }
                            },
                            RowHeight = 18,
                            MaxVisibleRows = 8,
                            BgColor = new UiColor(26, 22, 18, 245),
                            HoverBgColor = new UiColor(72, 58, 36, 245),
                            BorderColor = new UiColor(132, 106, 62, 255),
                            TextColor = UiColor.White,
                            OutlineColor = UiColor.Black,
                            FontId = SmallFontId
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
            "LandscapeTextureDetail" => p.LandscapeTextureDetail,
            "EnvironmentTextureDetail" => p.EnvironmentTextureDetail,
            "TextureFiltering" => p.TextureFiltering,
            "LandscapeDrawDistance" => p.LandscapeDrawDistanceLabel,
            "ChatFontFace" => p.ChatFontFace,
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
            if (drawDividerAbove)
                list.AddImage(OptionsDividerTexId, new UiRect(rowRect.X, rowRect.Y - 1, rowRect.Width, 6), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
            font.EmitText(list, label, rowRect.X + 2, rowRect.Y + (drawDividerAbove ? 4 : 2), rowRect.Width - 4, new UiColor(255, 239, 0, 255), UiColor.Black, clip, oneLine: true);
        }

        private void DrawCharOptionsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(0x40000008u) ?? currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var rows = HudOptionsState.CharacterOptionRows;
            const int RowH = 20;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, rows.Length - visibleRows);
            optionsCharScrollOffset = Math.Clamp(optionsCharScrollOffset, 0, maxScroll);
            if (optionsCharScrollEl != null)
            {
                optionsCharScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(optionsCharScrollEl, optionsCharScrollOffset, maxScroll, visibleRows);
            }

            var y = el.Bounds.Y + 2;
            var rowW = Math.Max(0, el.Bounds.Width - 6);
            for (var i = optionsCharScrollOffset; i < rows.Length && y + RowH <= el.Bounds.Bottom; i++)
            {
                var row = rows[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, rowW, RowH);
                if (row.IsHeader)
                    DrawOptionsHeader(list, font, rowRect, row.Label, i > optionsCharScrollOffset, clip);
                else
                {
                    var checkedVal = Options.GetPendingCharacterOption(row.Option);
                    DrawCheckboxGlyph(list, new UiRect(rowRect.X + 3, y + 3, 13, 13), checkedVal, clip);
                    font.EmitText(list, row.Label, rowRect.X + 20, y + 2, Math.Max(0, rowRect.Width - 24), UiColor.White, UiColor.Black, clip, oneLine: true);
                    var clipped = rowRect.Intersect(clip);
                    if (!clipped.IsEmpty)
                        visibleCharOptionRows.Add((clipped, row.Option));
                }
                y += RowH;
            }
        }

        private void DrawChatOptionsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(0x40000008u) ?? currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var rows = HudOptionsState.ChatOptionRows;
            const int RowH = 20;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, rows.Length - visibleRows);
            optionsChatScrollOffset = Math.Clamp(optionsChatScrollOffset, 0, maxScroll);
            if (optionsChatScrollEl != null)
            {
                optionsChatScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(optionsChatScrollEl, optionsChatScrollOffset, maxScroll, visibleRows);
            }

            var y = el.Bounds.Y + 2;
            var rowW = Math.Max(0, el.Bounds.Width - 6);
            for (var i = optionsChatScrollOffset; i < rows.Length && y + RowH <= el.Bounds.Bottom; i++)
            {
                var row = rows[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, rowW, RowH);
                if (row.IsHeader)
                    DrawOptionsHeader(list, font, rowRect, row.Label, i > optionsChatScrollOffset, clip);
                else if (row.IsSlider)
                {
                    var val = row.ChannelBit == 0 ? Options.PendingChatInactiveOpacity : Options.PendingChatActiveOpacity;
                    var sliderW = Math.Clamp(rowW - 140, 60, 120);
                    var sliderRect = new UiRect(rowRect.Right - sliderW - 4, y + 4, sliderW, 12);
                    font.EmitText(list, row.Label, rowRect.X + 4, y + 2, Math.Max(20, sliderRect.X - rowRect.X - 10), UiColor.White, UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);
                    DrawSliderBar(list, sliderRect, val, enabled: true, clip);
                    var clipped = rowRect.Intersect(clip);
                    if (!clipped.IsEmpty)
                        visibleChatOptionRows.Add((clipped, sliderRect, i));
                }
                else
                {
                    var checkedVal = row.ChannelMask != 0 && (Options.PendingChatFilters[row.WindowIndex] & row.ChannelMask) == row.ChannelMask;
                    DrawCheckboxGlyph(list, new UiRect(rowRect.X + 3, y + 3, 13, 13), checkedVal, clip);
                    font.EmitText(list, row.Label, rowRect.X + 20, y + 2, Math.Max(0, rowRect.Width - 24), UiColor.White, UiColor.Black, clip, oneLine: true);
                    var clipped = rowRect.Intersect(clip);
                    if (!clipped.IsEmpty)
                        visibleChatOptionRows.Add((clipped, default, i));
                }
                y += RowH;
            }
        }

        private void DrawConfigOptionsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(0x40000008u) ?? currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var rows = HudOptionsState.ConfigOptionRows;
            const int RowH = 22;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, rows.Length - visibleRows);
            optionsConfigScrollOffset = Math.Clamp(optionsConfigScrollOffset, 0, maxScroll);
            if (optionsConfigScrollEl != null)
            {
                optionsConfigScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(optionsConfigScrollEl, optionsConfigScrollOffset, maxScroll, visibleRows);
            }

            var p = Options.PendingPreferences;
            var y = el.Bounds.Y + 2;
            var rowW = Math.Max(0, el.Bounds.Width - 6);
            for (var i = optionsConfigScrollOffset; i < rows.Length && y + RowH <= el.Bounds.Bottom; i++)
            {
                var row = rows[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, rowW, RowH);
                if (row.Kind == HudConfigOptionKind.Header)
                    DrawOptionsHeader(list, font, rowRect, row.Label, i > optionsConfigScrollOffset, clip);
                else if (row.Kind == HudConfigOptionKind.Bool)
                {
                    var box = new UiRect(rowRect.X + 3, y + 4, 13, 13);
                    DrawCheckboxGlyph(list, box, GetConfigBool(p, row.Key), clip);
                    font.EmitText(list, row.Label, rowRect.X + 20, y + 3, Math.Max(0, rowRect.Width - 24), UiColor.White, UiColor.Black, clip, oneLine: true);
                    var clipped = rowRect.Intersect(clip);
                    if (!clipped.IsEmpty)
                        visibleConfigOptionRows.Add((clipped, box, default, i));
                }
                else if (row.Kind == HudConfigOptionKind.FloatSlider)
                {
                    var val = GetConfigFloat(p, row.Key);
                    var frac = row.Max > row.Min ? (val - row.Min) / (row.Max - row.Min) : 0f;
                    var sliderW = Math.Clamp(rowW / 3, 72, 110);
                    var sliderRect = new UiRect(rowRect.Right - sliderW - 4, y + 5, sliderW, 12);
                    var display = row.Max > 2f
                        ? string.Create(CultureInfo.InvariantCulture, $"{row.Label}: {val:0.#}")
                        : string.Create(CultureInfo.InvariantCulture, $"{row.Label}: {(int)MathF.Round(frac * 100f)}%");
                    font.EmitText(list, display, rowRect.X + 4, y + 3, Math.Max(20, sliderRect.X - rowRect.X - 8), UiColor.White, UiColor.Black, clip, oneLine: true);
                    DrawSliderBar(list, sliderRect, frac, enabled: true, clip);
                    var clipped = rowRect.Intersect(clip);
                    if (!clipped.IsEmpty)
                        visibleConfigOptionRows.Add((clipped, default, sliderRect, i));
                }
                else if (row.Kind == HudConfigOptionKind.BoolSlider)
                {
                    var enabled = GetConfigBool(p, row.Key);
                    var val = GetConfigFloat(p, row.Key);
                    var frac = row.Max > row.Min ? (val - row.Min) / (row.Max - row.Min) : 0f;
                    var box = new UiRect(rowRect.X + 3, y + 4, 13, 13);
                    var sliderW = Math.Clamp(rowW / 3, 72, 110);
                    var sliderRect = new UiRect(rowRect.Right - sliderW - 4, y + 5, sliderW, 12);
                    DrawCheckboxGlyph(list, box, enabled, clip);
                    font.EmitText(list, row.Label, rowRect.X + 20, y + 3, Math.Max(20, sliderRect.X - rowRect.X - 24), enabled ? UiColor.White : new UiColor(150, 150, 155, 255), UiColor.Black, clip, oneLine: true);
                    DrawSliderBar(list, sliderRect, frac, enabled, clip);
                    var clipped = rowRect.Intersect(clip);
                    if (!clipped.IsEmpty)
                        visibleConfigOptionRows.Add((clipped, box, sliderRect, i));
                }
                else if (row.Kind == HudConfigOptionKind.Choice)
                {
                    var cur = GetConfigChoice(p, row.Key);
                    var pillW = 104;
                    var pillRect = new UiRect(rowRect.Right - pillW - 4, y + 2, pillW, RowH - 4);
                    list.AddSolid(pillRect, new UiColor(36, 44, 34, 230), clip);
                    font.EmitText(list, row.Label, rowRect.X + 4, y + 3, Math.Max(20, pillRect.X - rowRect.X - 8), UiColor.White, UiColor.Black, clip, oneLine: true);
                    font.EmitText(list, cur, pillRect.X + 4, y + 3, pillRect.Width - 8, new UiColor(245, 228, 165, 255), UiColor.Black, clip, horizontalJustification: 1u, oneLine: true);
                    var clipped = rowRect.Intersect(clip);
                    if (!clipped.IsEmpty)
                        visibleConfigOptionRows.Add((clipped, pillRect, default, i));
                }
                y += RowH;
            }
        }

        private void DrawKeyboardCategoryList(int catIndex, UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var titleFont = currentFontResolver?.Invoke(0x4000000Cu) ?? font;
            var entries = Keyboard.GetCategoryEntries(catIndex);
            // Retail Keyboard Config uses 40px rows: one gold category header row followed by command rows with three 100x32 3-slice red keycap buttons.
            const int RowH = 40;
            var totalRows = entries.Count + 1;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, totalRows - visibleRows);
            keyboardScrollOffsets[catIndex] = Math.Clamp(keyboardScrollOffsets[catIndex], 0, maxScroll);
            var scrollEl = keyboardListScrolls[catIndex];
            if (scrollEl != null)
            {
                scrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(scrollEl, keyboardScrollOffsets[catIndex], maxScroll, visibleRows);
            }

            var y = el.Bounds.Y;
            var bindColW = 100;
            var labelW = Math.Max(80, Math.Min(266, el.Bounds.Width - bindColW * 3 - 4));
            var startX = el.Bounds.X + el.Bounds.Width - bindColW * 3;
            var fullUv = new System.Numerics.Vector4(0f, 0f, 1f, 1f);
            for (var r = keyboardScrollOffsets[catIndex]; r < totalRows && y < el.Bounds.Bottom; r++)
            {
                if (r == 0)
                {
                    var catTitle = catIndex >= 0 && catIndex < KeyboardCategoryTitles.Length ? KeyboardCategoryTitles[catIndex] : string.Empty;
                    var titleY = y + Math.Max(0, (RowH - titleFont.LineHeight) / 2);
                    titleFont.EmitText(list, catTitle, el.Bounds.X + 4, titleY, Math.Max(60, el.Bounds.Width - 8), new UiColor(218, 167, 85, 255), UiColor.Black, clip, oneLine: true);
                    y += RowH;
                    continue;
                }

                var entry = entries[r - 1];
                var labelY = y + Math.Max(0, (RowH - font.LineHeight) / 2);
                font.EmitText(list, entry.Label, el.Bounds.X + 4, labelY, labelW, UiColor.White, UiColor.Black, clip, oneLine: true);
                for (var s = 0; s < 3; s++)
                {
                    var cellRect = new UiRect(startX + s * bindColW, y + 4, bindColW, 32);
                    var awaiting = ReferenceEquals(Keyboard.AwaitingEntry, entry) && Keyboard.AwaitingSlot == s;
                    var hasBind = !string.IsNullOrEmpty(entry.Binds[s]);
                    if (awaiting || hasBind)
                    {
                        var capW = Math.Min(32, cellRect.Width / 2);
                        var midW = Math.Max(0, cellRect.Width - capW * 2);
                        var tint = awaiting ? new UiColor(255, 225, 130, 255) : UiColor.White;
                        list.AddImage(0x06004C96u, new UiRect(cellRect.X, cellRect.Y, capW, 32), fullUv, tint, clip);
                        if (midW > 0)
                            list.AddImage(0x06004C99u, new UiRect(cellRect.X + capW, cellRect.Y, midW, 32), fullUv, tint, clip);
                        list.AddImage(0x06004C9Cu, new UiRect(cellRect.Right - capW, cellRect.Y, capW, 32), fullUv, tint, clip);
                        var text = awaiting ? "[Press Key]" : entry.Binds[s];
                        var textY = cellRect.Y + Math.Max(0, (32 - font.LineHeight) / 2);
                        font.EmitText(list, text, cellRect.X + 4, textY, cellRect.Width - 8, UiColor.White, UiColor.Black, clip, horizontalJustification: 1u, oneLine: true);
                    }
                    var clipped = cellRect.Intersect(clip);
                    if (!clipped.IsEmpty)
                        visibleKeybindCells.Add((clipped, entry, s));
                }
                y += RowH;
            }
        }
    }
}
