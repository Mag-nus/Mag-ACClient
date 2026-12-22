using System;
using System.Collections.Generic;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        public void SetTalkFocus(HudChatTalkFocus focus)
        {
            if (focus == HudChatTalkFocus.TellSelected && (string.IsNullOrEmpty(TargetName) || !Social.IsWorldTargetPlayer))
                focus = HudChatTalkFocus.Say;

            ActiveTalkFocus = focus;
            if (chatTargetMenuBtn != null)
            {
                var label = focus switch
                {
                    HudChatTalkFocus.TellSelected => "Tell",
                    HudChatTalkFocus.Fellowship => "Fellow",
                    HudChatTalkFocus.Patron => "Patron",
                    HudChatTalkFocus.Monarch => "Monarch",
                    HudChatTalkFocus.Vassals => "Vassals",
                    HudChatTalkFocus.Allegiance => "Alleg",
                    HudChatTalkFocus.General => "General",
                    HudChatTalkFocus.Trade => "Trade",
                    HudChatTalkFocus.Lfg => "LFG",
                    HudChatTalkFocus.Roleplay => "RP",
                    HudChatTalkFocus.Society => "Society",
                    HudChatTalkFocus.Olthoi => "Olthoi",
                    _ => "Chat"
                };
                var updatedChild = false;
                foreach (var child in chatTargetMenuBtn.Children)
                    if (child.Type == 12u || !string.IsNullOrEmpty(child.Text))
                    {
                        child.Text = label;
                        updatedChild = true;
                        break;
                    }
                chatTargetMenuBtn.Text = updatedChild ? string.Empty : label;
            }
        }

        public void ToggleTalkFocusDropdown()
        {
            if (chatTargetMenuBtn == null)
                return;

            if (activeDropdown != null && ReferenceEquals(activeDropdown.Anchor, chatTargetMenuBtn))
            {
                CloseDropdown();
                return;
            }

            var hasPlayerTarget = !string.IsNullOrEmpty(TargetName) && Social.IsWorldTargetPlayer;
            var entries = new List<DropdownEntry>(14)
            {
                new("Chat (Say)", string.Empty, (int)HudChatTalkFocus.Say, ActiveTalkFocus == HudChatTalkFocus.Say)
            };
            if (hasPlayerTarget)
                entries.Add(new DropdownEntry($"Tell {TargetName}", string.Empty, (int)HudChatTalkFocus.TellSelected, ActiveTalkFocus == HudChatTalkFocus.TellSelected));
            if (Social.InFellowship)
                entries.Add(new DropdownEntry("Fellowship", string.Empty, (int)HudChatTalkFocus.Fellowship, ActiveTalkFocus == HudChatTalkFocus.Fellowship));
            if (Social.Patron.HasValue)
                entries.Add(new DropdownEntry("Patron", string.Empty, (int)HudChatTalkFocus.Patron, ActiveTalkFocus == HudChatTalkFocus.Patron));
            if (Social.Monarch.HasValue)
                entries.Add(new DropdownEntry("Monarch", string.Empty, (int)HudChatTalkFocus.Monarch, ActiveTalkFocus == HudChatTalkFocus.Monarch));
            if (Social.Vassals.Count > 0)
                entries.Add(new DropdownEntry("Vassals", string.Empty, (int)HudChatTalkFocus.Vassals, ActiveTalkFocus == HudChatTalkFocus.Vassals));
            if (Social.HasAllegiance)
                entries.Add(new DropdownEntry("Allegiance", string.Empty, (int)HudChatTalkFocus.Allegiance, ActiveTalkFocus == HudChatTalkFocus.Allegiance));

            entries.Add(new DropdownEntry("General", string.Empty, (int)HudChatTalkFocus.General, ActiveTalkFocus == HudChatTalkFocus.General));
            entries.Add(new DropdownEntry("Trade", string.Empty, (int)HudChatTalkFocus.Trade, ActiveTalkFocus == HudChatTalkFocus.Trade));
            entries.Add(new DropdownEntry("LFG", string.Empty, (int)HudChatTalkFocus.Lfg, ActiveTalkFocus == HudChatTalkFocus.Lfg));
            entries.Add(new DropdownEntry("Roleplay", string.Empty, (int)HudChatTalkFocus.Roleplay, ActiveTalkFocus == HudChatTalkFocus.Roleplay));
            entries.Add(new DropdownEntry("Society", string.Empty, (int)HudChatTalkFocus.Society, ActiveTalkFocus == HudChatTalkFocus.Society));
            if (IsPlayerOlthoi)
                entries.Add(new DropdownEntry("Olthoi", string.Empty, (int)HudChatTalkFocus.Olthoi, ActiveTalkFocus == HudChatTalkFocus.Olthoi));
            if (hasPlayerTarget)
                entries.Add(new DropdownEntry($"Squelch {TargetName}", string.Empty, 100, false));

            OpenDropdown(new ActiveDropdownState
            {
                Anchor = chatTargetMenuBtn,
                Entries = entries,
                OnSelected = tag =>
                {
                    if (tag == 100 && !string.IsNullOrEmpty(TargetName))
                        TalkFocusSquelchToggled?.Invoke(TargetName);
                    else if (tag >= 1 && tag <= 13)
                        SetTalkFocus((HudChatTalkFocus)tag);
                },
                RowHeight = 18,
                MaxVisibleRows = 10,
                BgColor = new UiColor(26, 22, 18, 245),
                HoverBgColor = new UiColor(72, 58, 36, 245),
                BorderColor = new UiColor(132, 106, 62, 255),
                TextColor = UiColor.White,
                OutlineColor = UiColor.Black,
                FontId = DefaultFontId
            });
        }

        public void SyncChatOptionsToManager()
        {
            for (var i = 0; i < ChatManager.TabCount && i < Options.SavedChatFilters.Length; i++)
                Chat.Tabs[i].ChannelMask = HudOptionsState.ExpandChatOptionMaskToLogTextType(Options.SavedChatFilters[i]);
        }

        public void AddChatMessage(string text, UiColor? color = null, ChatMessageType type = ChatMessageType.Broadcast, string senderName = null)
        {
            if (string.IsNullOrEmpty(text))
                return;

            if ((int)type == ChatManager.TransientNoticeChannel)
            {
                var (clean, _) = ChatManager.ParseMarkup(text);
                // Retail EoR 11.6096 gmSpewBoxUI::Update forces spew-box text to opaque yellow (255, 255, 0, 255).
                AddScreenNotice(clean, new UiColor(255, 255, 0, 255));
                return;
            }

            Chat.AddMessage(text, type, color, senderName);
            chatLinesCompat.Clear();
            foreach (var entry in Chat.Tabs[0].Lines)
                chatLinesCompat.Add((entry.Text, entry.Color));
        }

        public void ClearChat(bool allTabs)
        {
            Chat.Clear(allTabs);
            chatLinesCompat.Clear();
            foreach (var entry in Chat.Tabs[0].Lines)
                chatLinesCompat.Add((entry.Text, entry.Color));
        }

        public void ToggleChatMaximize()
        {
            if (chatPanel == null)
                return;

            const int ExpandedHeight = 260;
            if (!chatMaximized)
            {
                chatSavedY = chatPanel.AuthoredY;
                chatSavedHeight = chatPanel.AuthoredHeight;
                chatMaximized = true;
                var newH = Math.Max(ExpandedHeight, chatSavedHeight);
                var deltaH = newH - chatSavedHeight;
                chatPanel.ResizeAuthored(chatPanel.AuthoredWidth, newH);

                // Retail gmMainChatUI::OnMaximizeButton grows down only when in upper half with room; otherwise shifts up clamped to viewport.
                var growDown = chatPanel.Bounds.Y + newH < viewportHeight && chatPanel.Bounds.Y < viewportHeight / 2;
                if (!growDown)
                    chatPanel.AuthoredY = Math.Max(0, chatSavedY - deltaH);
            }
            else
            {
                chatMaximized = false;
                var restoreH = chatSavedHeight > 0 ? chatSavedHeight : 100;
                chatPanel.ResizeAuthored(chatPanel.AuthoredWidth, restoreH);
                chatPanel.AuthoredY = chatSavedY;
            }

            if (chatMaximizeBtn != null)
            {
                var state = chatMaximized ? ChatMaximizeStateExpanded : ChatMaximizeStateRestored;
                if (chatMaximizeBtn.HasState(state))
                    chatMaximizeBtn.SetState(state);
            }
            Layout(viewportWidth, viewportHeight);
        }

        public bool HandleChatKey(ChatEditKey key)
        {
            if (HasActiveConfirmation)
            {
                if (key == ChatEditKey.Enter)
                    RespondToConfirmation(true);
                else if (key == ChatEditKey.Escape)
                    RespondToConfirmation(false);
                return true;
            }

            if (HasOpenDropdown)
            {
                if (key == ChatEditKey.Escape)
                {
                    CloseDropdown();
                    return true;
                }
                if (key == ChatEditKey.Up || key == ChatEditKey.Down)
                {
                    var count = activeDropdown.Entries.Count;
                    if (count > 0)
                    {
                        var cur = activeDropdown.HoveredIndex >= 0
                            ? activeDropdown.HoveredIndex
                            : activeDropdown.Entries.FindIndex(e => e.Selected);
                        var delta = key == ChatEditKey.Up ? -1 : 1;
                        var next = cur < 0 ? (delta > 0 ? 0 : count - 1) : ((cur + delta) % count + count) % count;
                        activeDropdown.HoveredIndex = next;
                        if (next < activeDropdown.ScrollOffset)
                            activeDropdown.ScrollOffset = next;
                        else if (next >= activeDropdown.ScrollOffset + activeDropdown.MaxVisibleRows)
                            activeDropdown.ScrollOffset = next - activeDropdown.MaxVisibleRows + 1;
                    }
                    return true;
                }
                if (key == ChatEditKey.Enter)
                {
                    var idx = activeDropdown.HoveredIndex >= 0
                        ? activeDropdown.HoveredIndex
                        : activeDropdown.Entries.FindIndex(e => e.Selected);
                    if (idx >= 0 && idx < activeDropdown.Entries.Count)
                    {
                        var value = activeDropdown.Entries[idx].Tag;
                        var cb = activeDropdown.OnSelected;
                        CloseDropdown();
                        cb?.Invoke(value);
                    }
                    else
                        CloseDropdown();
                    return true;
                }
            }

            if (Barber.IsOpen && key == ChatEditKey.Escape)
            {
                CloseBarberModal(notifyCancelled: true);
                return true;
            }

            if (socialFocusedInput != 0)
            {
                if (key == ChatEditKey.Enter)
                    HandleSocialInputChar('\r');
                else if (key == ChatEditKey.Escape)
                    HandleSocialInputChar('\x1B');
                else if (key == ChatEditKey.Backspace)
                    HandleSocialInputChar('\b');
                return true;
            }

            if (journalFocusedInput != 0)
            {
                if (key == ChatEditKey.Enter)
                    HandleJournalInputChar('\r');
                else if (key == ChatEditKey.Escape)
                    HandleJournalInputChar('\x1B');
                else if (key == ChatEditKey.Backspace)
                    HandleJournalInputChar('\b');
                return true;
            }

            if (ComponentKeepFocused)
            {
                if (key == ChatEditKey.Enter)
                    CommitComponentKeepIfEditing();
                else if (key == ChatEditKey.Escape)
                {
                    componentKeepFocusedWcid = 0;
                    componentKeepReplaceOnType = false;
                }
                else if (key == ChatEditKey.Backspace)
                {
                    if (componentKeepReplaceOnType)
                    {
                        componentKeepEditText = string.Empty;
                        componentKeepReplaceOnType = false;
                    }
                    else if (componentKeepEditText.Length > 0)
                        componentKeepEditText = componentKeepEditText.Substring(0, componentKeepEditText.Length - 1);
                }
                return true;
            }

            if (StackSplitFocused)
            {
                if (key == ChatEditKey.Enter)
                    CommitStackSplitIfEditing();
                else if (key == ChatEditKey.Escape)
                {
                    StackSplitFocused = false;
                    stackSplitReplaceOnType = false;
                }
                else if (key == ChatEditKey.Backspace)
                {
                    if (stackSplitReplaceOnType)
                    {
                        stackSplitEditText = string.Empty;
                        stackSplitReplaceOnType = false;
                    }
                    else if (stackSplitEditText.Length > 0)
                        stackSplitEditText = stackSplitEditText.Substring(0, stackSplitEditText.Length - 1);
                }
                return true;
            }

            if (InscriptionFocused)
            {
                if (key == ChatEditKey.Enter)
                {
                    CommitInscriptionIfChanged();
                    InscriptionFocused = false;
                }
                else if (key == ChatEditKey.Escape)
                {
                    inscriptionEditText = CurrentExamine?.Inscription ?? string.Empty;
                    InscriptionFocused = false;
                }
                else if (key == ChatEditKey.Backspace && inscriptionEditText.Length > 0)
                    inscriptionEditText = inscriptionEditText.Substring(0, inscriptionEditText.Length - 1);
                return true;
            }

            if (BookEditFocused && Book.IsOpen && Book.CanEditCurrentPage)
            {
                if (key == ChatEditKey.Escape)
                {
                    CommitBookPageIfDirty();
                    BookEditFocused = false;
                }
                else if (key == ChatEditKey.Enter && Book.EditText.Length < Book.MaxCharactersPerPage)
                {
                    Book.EditText += '\n';
                    Book.Dirty = true;
                }
                else if (key == ChatEditKey.Backspace && Book.EditText.Length > 0)
                {
                    Book.EditText = Book.EditText.Substring(0, Book.EditText.Length - 1);
                    Book.Dirty = true;
                }
                return true;
            }

            if (!ChatFocused)
                return false;

            switch (key)
            {
                case ChatEditKey.Enter:
                    SubmitCurrentChatInput();
                    return true;
                case ChatEditKey.Escape:
                    ChatFocused = false;
                    return true;
                case ChatEditKey.Backspace:
                    Chat.Backspace();
                    return true;
                case ChatEditKey.Delete:
                    Chat.Delete();
                    return true;
                case ChatEditKey.Left:
                    Chat.MoveLeft(extendSelection: false);
                    return true;
                case ChatEditKey.Right:
                    Chat.MoveRight(extendSelection: false);
                    return true;
                case ChatEditKey.Home:
                    Chat.MoveHome(extendSelection: false);
                    return true;
                case ChatEditKey.End:
                    Chat.MoveEnd(extendSelection: false);
                    return true;
                case ChatEditKey.SelectLeft:
                    Chat.MoveLeft(extendSelection: true);
                    return true;
                case ChatEditKey.SelectRight:
                    Chat.MoveRight(extendSelection: true);
                    return true;
                case ChatEditKey.SelectHome:
                    Chat.MoveHome(extendSelection: true);
                    return true;
                case ChatEditKey.SelectEnd:
                    Chat.MoveEnd(extendSelection: true);
                    return true;
                case ChatEditKey.SelectAll:
                    Chat.SelectAll();
                    return true;
                case ChatEditKey.Up:
                    Chat.HistoryUp();
                    return true;
                case ChatEditKey.Down:
                    Chat.HistoryDown();
                    return true;
                default:
                    return false;
            }
        }

        private void SubmitCurrentChatInput()
        {
            var submitted = Chat.Submit();
            ChatFocused = StayInChatMode;
            if (!string.IsNullOrWhiteSpace(submitted))
            {
                if (LocalEchoSubmittedChat)
                    AddChatMessage("> " + submitted, ChatManager.GetChannelColor(ChatMessageType.OutgoingTell), ChatMessageType.OutgoingTell);
                ChatSubmitted?.Invoke(submitted);
            }
        }

        public void ToggleFloatingChatWindow(int tabIndex)
        {
            if (tabIndex < 1 || tabIndex > floatingChatPanels.Length)
                return;

            var panel = floatingChatPanels[tabIndex - 1];
            if (panel == null)
                return;

            panel.Visible = !panel.Visible;
            if (panel.Visible)
                Chat.Tabs[tabIndex].HasUnread = false;
            Layout(viewportWidth, viewportHeight);
            LayoutChanged?.Invoke();
        }

        public bool IsFloatingChatWindowOpen(int tabIndex) =>
            tabIndex >= 1 && tabIndex <= floatingChatPanels.Length && floatingChatPanels[tabIndex - 1]?.Visible == true;

        private void MountFloatingChatWindows(bool loadRetailLayouts)
        {
            for (var i = 0; i < floatingChatPanels.Length; i++)
            {
                var idx = i;
                var tabIdx = i + 1;
                UiElement panel = null;
                if (loadRetailLayouts)
                    panel = UiElement.FromLayoutChild(LayoutMainHud, FloatingChatRootIds[i]);

                if (panel == null)
                {
                    panel = new UiElement
                    {
                        ElementId = FloatingChatRootIds[i],
                        AuthoredX = 12 + i * 24,
                        AuthoredY = 260 - i * 20,
                        AuthoredWidth = 340,
                        AuthoredHeight = 110,
                        ZLevel = 9,
                        ClipChildren = true,
                        Draggable = true,
                        MinWidth = 180,
                        MinHeight = 70,
                        BackgroundColor = new UiColor(12, 14, 18, 195),
                        BorderColor = new UiColor(120, 105, 72, 230)
                    };
                }

                panel.Visible = false;
                panel.ZLevel = 9;
                panel.ClipChildren = true;
                panel.ApplyFloatyLockState(LockUi);
                panel.Scrolled = (_, delta) => Chat.ScrollTab(tabIdx, delta);

                var titleEl = panel.FindById(FloatingChatTitleId);
                if (titleEl != null)
                    titleEl.Text = Chat.Tabs[tabIdx].Name;

                var closeBtn = panel.FindById(FloatingChatCloseBtnId);
                if (closeBtn != null)
                    closeBtn.Clicked = _ =>
                    {
                        panel.Visible = false;
                        LayoutChanged?.Invoke();
                    };

                var scrollEl = panel.FindById(ChatScrollbarId);
                floatingChatScrollEls[i] = scrollEl;
                if (scrollEl != null)
                {
                    ShowScrollbar(panel, ChatScrollbarId);
                    BindScrollbarArrows(scrollEl, () => Chat.ScrollTab(tabIdx, 1), () => Chat.ScrollTab(tabIdx, -1));
                }

                var logEl = panel.FindById(ChatLogTextId) ?? panel;
                logEl.ClipChildren = true;
                logEl.CustomDraw = (el, list, clip) => DrawChatLogForTab(tabIdx, floatingChatScrollEls[idx], el, list, clip, recordTellLinks: true);
                floatingChatLogEls[i] = logEl;
                floatingChatPanels[i] = panel;
                root.AddChild(panel);
            }
        }

        private static string GetDefaultFloatingChatTitle(int windowNumber) => windowNumber switch
        {
            1 => "Chat Window 1: Speech",
            2 => "Chat Window 2: Allegiance",
            3 => "Chat Window 3: Fellowship",
            4 => "Chat Window 4: Channels",
            _ => $"Chat Window {windowNumber}"
        };

        public bool SetFloatingChatWindowTitle(int windowNumber, string title)
        {
            if (windowNumber < 1 || windowNumber > floatingChatPanels.Length)
                return false;
            var clean = string.IsNullOrWhiteSpace(title) ? GetDefaultFloatingChatTitle(windowNumber) : title.Trim();
            if (windowNumber < Chat.Tabs.Count)
                Chat.Tabs[windowNumber].Name = clean;
            var panel = floatingChatPanels[windowNumber - 1];
            var titleEl = panel?.FindById(FloatingChatTitleId);
            if (titleEl != null)
                titleEl.Text = clean;
            return true;
        }

        private void UpdateChatWindowOpacities(double dt)
        {
            var inactive = Options.SavedChatInactiveOpacity;
            var active = Math.Max(inactive, Options.SavedChatActiveOpacity);
            var step = Math.Max(0.05f, (float)(dt * 1.0));

            void StepWindow(int idx, UiElement panel, bool isActive)
            {
                if (panel == null)
                    return;
                var target = isActive ? active : inactive;
                var cur = chatWindowOpacities[idx];
                if (cur < target)
                    cur = Math.Min(target, cur + step);
                else if (cur > target)
                    cur = Math.Max(target, cur - step);
                chatWindowOpacities[idx] = cur;
                ApplyChatPanelAlpha(panel, cur);
            }

            // Retail gmMainChatUI keeps default opacity 1.0f; only secondary floating chat windows fade when inactive.
            chatWindowOpacities[0] = 1f;
            ApplyChatPanelAlpha(chatPanel, 1f);
            for (var i = 0; i < floatingChatPanels.Length; i++)
            {
                var p = floatingChatPanels[i];
                StepWindow(i + 1, p, p != null && p.Visible && p.Bounds.Contains(lastMouseX, lastMouseY));
            }
        }

        private void ApplyChatPanelAlpha(UiElement el, float alpha)
        {
            if (el == null)
                return;
            el.Alpha = alpha;
            if (alpha < 0.999f && el.ImageTextureId != 0 && el.ImageDrawMode == 1u)
                el.ImageDrawMode = 3u;
            for (var i = 0; i < el.Children.Count; i++)
            {
                var child = el.Children[i];
                // Modulate translucent backdrop containers and scrollbars without fading text entry widgets.
                if (ReferenceEquals(child, chatInputBox))
                    continue;
                ApplyChatPanelAlpha(child, alpha);
            }
        }

        private static volatile Tuple<object, Dictionary<string, uint>> cachedChatFontMap;

        /// <summary>
        /// Resolves a chat font DID via retail ChatInterface::RecvNotice_FontSettingsChanged (DBObj::GetByEnum(0x10000001, 2, 0x26) -> "Chat_{Face}_{Size}").
        /// </summary>
        public static uint ResolveChatFontDid(string faceToken, int sizeIndex)
        {
            var portal = ACE.DatLoader.DatManager.PortalDat;
            if (portal == null)
                return 0u;

            var cached = cachedChatFontMap;
            if (cached == null || !ReferenceEquals(cached.Item1, portal))
            {
                var map = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
                if (portal.AllFiles.ContainsKey(0x25000000u))
                {
                    var master = portal.ReadFromDat<ACE.DatLoader.FileTypes.DidMapper>(0x25000000u);
                    if (master != null
                        && master.ClientEnumToID.TryGetValue(2u, out var uniqueDbId)
                        && portal.AllFiles.ContainsKey(uniqueDbId))
                    {
                        var uniqueDb = portal.ReadFromDat<ACE.DatLoader.FileTypes.DidMapper>(uniqueDbId);
                        if (uniqueDb != null
                            && uniqueDb.ClientEnumToID.TryGetValue(0x10000001u, out var fontMapId)
                            && portal.AllFiles.ContainsKey(fontMapId))
                        {
                            var fontMap = portal.ReadFromDat<ACE.DatLoader.FileTypes.DidMapper>(fontMapId);
                            if (fontMap != null)
                                foreach (var kvp in fontMap.ClientEnumToName)
                                    if (!string.IsNullOrEmpty(kvp.Value) && fontMap.ClientEnumToID.TryGetValue(kvp.Key, out var fontDid))
                                        map[kvp.Value] = fontDid;
                        }
                    }
                }
                cached = Tuple.Create<object, Dictionary<string, uint>>(portal, map);
                cachedChatFontMap = cached;
            }

            if (cached.Item2.Count > 0)
            {
                var face = string.IsNullOrWhiteSpace(faceToken) ? "PalatinoLinotype" : faceToken.Replace(" ", string.Empty);
                var key = $"Chat_{face}_{ClientPreferencesStore.ChatFontSizeToToken(sizeIndex)}";
                if (cached.Item2.TryGetValue(key, out var did) && did != 0u)
                    return did;
            }
            return 0u;
        }

        private uint ResolveChatFontId(uint elementFontId)
        {
            var datDid = ResolveChatFontDid(ChatFontFace, ChatFontSize);
            if (datDid != 0u)
                return datDid;

            return ChatFontSize switch
            {
                0 => SmallFontId,
                >= 3 => LargeFontId,
                _ => elementFontId != 0 ? elementFontId : DefaultFontId
            };
        }

        private void DrawChatLog(UiElement el, UiDrawList list, UiRect clip)
        {
            DrawChatLogForTab(Chat.ActiveTabIndex, chatScrollEl, el, list, clip, recordTellLinks: true);
        }

        private readonly UiElement[] floatingChatLogEls = new UiElement[4];
        private readonly List<(int TabIndex, int LineIndex, UiRect Rect, string Text, int TextX, int MaxWidth, UiFont Font, UiRect Clip)> visibleChatLogLines =
            new List<(int, int, UiRect, string, int, int, UiFont, UiRect)>();
        private bool selectingChatLog;
        private bool chatLogClickAllowTell;
        private int chatLogSelTab = -1;
        private int chatLogSelAnchorLine = -1;
        private int chatLogSelAnchorChar;
        private int chatLogSelFocusLine = -1;
        private int chatLogSelFocusChar;

        public bool HasChatLogSelection =>
            chatLogSelTab >= 0
            && chatLogSelAnchorLine >= 0
            && chatLogSelFocusLine >= 0
            && (chatLogSelAnchorLine != chatLogSelFocusLine || chatLogSelAnchorChar != chatLogSelFocusChar);

        public void ClearChatLogSelection()
        {
            selectingChatLog = false;
            chatLogSelTab = -1;
            chatLogSelAnchorLine = -1;
            chatLogSelAnchorChar = 0;
            chatLogSelFocusLine = -1;
            chatLogSelFocusChar = 0;
        }

        public string CopyChatLogSelection()
        {
            if (!HasChatLogSelection || chatLogSelTab < 0 || chatLogSelTab >= Chat.Tabs.Count)
                return string.Empty;

            var lines = Chat.Tabs[chatLogSelTab].Lines;
            if (lines.Count == 0)
                return string.Empty;

            GetOrderedChatLogSelection(out var startLine, out var startChar, out var endLine, out var endChar);
            startLine = Math.Clamp(startLine, 0, lines.Count - 1);
            endLine = Math.Clamp(endLine, startLine, lines.Count - 1);

            if (startLine == endLine)
            {
                var text = lines[startLine].Text ?? string.Empty;
                var a = Math.Clamp(startChar, 0, text.Length);
                var b = Math.Clamp(endChar, a, text.Length);
                return text.Substring(a, b - a);
            }

            var sb = new System.Text.StringBuilder();
            for (var i = startLine; i <= endLine; i++)
            {
                var text = lines[i].Text ?? string.Empty;
                var a = i == startLine ? Math.Clamp(startChar, 0, text.Length) : 0;
                var b = i == endLine ? Math.Clamp(endChar, 0, text.Length) : text.Length;
                if (b >= a)
                    sb.Append(text, a, b - a);
                if (i < endLine)
                    sb.Append(Environment.NewLine);
            }
            return sb.ToString();
        }

        private void GetOrderedChatLogSelection(out int startLine, out int startChar, out int endLine, out int endChar)
        {
            if (chatLogSelAnchorLine < chatLogSelFocusLine
                || (chatLogSelAnchorLine == chatLogSelFocusLine && chatLogSelAnchorChar <= chatLogSelFocusChar))
            {
                startLine = chatLogSelAnchorLine;
                startChar = chatLogSelAnchorChar;
                endLine = chatLogSelFocusLine;
                endChar = chatLogSelFocusChar;
            }
            else
            {
                startLine = chatLogSelFocusLine;
                startChar = chatLogSelFocusChar;
                endLine = chatLogSelAnchorLine;
                endChar = chatLogSelAnchorChar;
            }
        }

        private bool IsChatLogElement(UiElement el)
        {
            if (el == null)
                return false;
            if (ReferenceEquals(el, chatLogEl))
                return true;
            for (var i = 0; i < floatingChatLogEls.Length; i++)
                if (ReferenceEquals(el, floatingChatLogEls[i]))
                    return true;
            return false;
        }

        private double caretBlinkElapsed;
        private string lastCaretText;
        private int lastCaretIndex = -1;
        private int lastCaretAnchor = -1;
        private bool lastCaretFocused;

        private bool IsChatCaretVisible()
        {
            if (!ChatFocused)
            {
                lastCaretFocused = false;
                caretBlinkElapsed = 0.0;
                return false;
            }

            var text = Chat.InputText;
            if (!lastCaretFocused
                || lastCaretIndex != Chat.CaretIndex
                || lastCaretAnchor != Chat.SelectionAnchor
                || !string.Equals(lastCaretText, text, StringComparison.Ordinal))
            {
                lastCaretFocused = true;
                lastCaretIndex = Chat.CaretIndex;
                lastCaretAnchor = Chat.SelectionAnchor;
                lastCaretText = text;
                caretBlinkElapsed = 0.0;
            }

            // Retail UIElement_Text blinks at Windows GetCaretBlinkTime() (530 ms default) and resets visible on edit/move.
            return ((int)(caretBlinkElapsed / 0.53) & 1) == 0;
        }

        private bool TryHitChatLogChar(int x, int y, out int tabIndex, out int lineIndex, out int charIndex, int? tabFilter = null)
        {
            tabIndex = -1;
            lineIndex = -1;
            charIndex = 0;

            var bestIdx = -1;
            var bestDistY = int.MaxValue;
            for (var i = 0; i < visibleChatLogLines.Count; i++)
            {
                var row = visibleChatLogLines[i];
                if (tabFilter.HasValue && row.TabIndex != tabFilter.Value)
                    continue;
                if (!tabFilter.HasValue && !row.Clip.Contains(x, y))
                    continue;

                var distY = y < row.Rect.Y ? row.Rect.Y - y : y >= row.Rect.Bottom ? y - row.Rect.Bottom + 1 : 0;
                if (distY < bestDistY)
                {
                    bestDistY = distY;
                    bestIdx = i;
                    if (distY == 0)
                        break;
                }
            }

            if (bestIdx < 0)
                return false;

            var hit = visibleChatLogLines[bestIdx];
            tabIndex = hit.TabIndex;
            lineIndex = hit.LineIndex;
            charIndex = FindCharIndexAtPoint(hit.Font, hit.Text, hit.TextX, hit.Rect.Y, hit.MaxWidth, x, y);
            return true;
        }

        private static int FindCharIndexAtPoint(UiFont font, string text, int textX, int textY, int maxWidth, int mouseX, int mouseY)
        {
            if (string.IsNullOrEmpty(text) || font == null)
                return 0;

            var wrapped = font.WrapLinesIntoScratch(text, maxWidth, oneLine: false);
            if (wrapped.Count == 0)
                return 0;

            var lineH = Math.Max(1, font.LineHeight);
            var subRow = Math.Clamp((mouseY - textY) / lineH, 0, wrapped.Count - 1);
            var span = wrapped[subRow];
            if (mouseX <= textX || span.Length == 0)
                return span.StartIndex;

            var relX = mouseX - textX;
            var prevW = 0;
            for (var i = 1; i <= span.Length; i++)
            {
                var w = font.Measure(text.Substring(span.StartIndex, i), maxWidth, oneLine: true).Width;
                if (relX < (prevW + w) / 2)
                    return span.StartIndex + i - 1;
                prevW = w;
            }
            return span.StartIndex + span.Length;
        }

        private void DrawChatLogForTab(int tabIndex, UiElement scrollEl, UiElement el, UiDrawList list, UiRect clip, bool recordTellLinks)
        {
            var font = currentFontResolver?.Invoke(ResolveChatFontId(el.FontId)) ?? currentFontResolver?.Invoke(DefaultFontId);
            if (font == null || tabIndex < 0 || tabIndex >= Chat.Tabs.Count)
                return;

            var activeTab = Chat.Tabs[tabIndex];
            var lineH = Math.Max(12, font.LineHeight);
            var logTop = el.Bounds.Y + 2;
            var availableH = Math.Max(0, el.Bounds.Bottom - logTop - 2);
            if (scrollEl != null)
            {
                var visibleLines = Math.Max(1, availableH / lineH);
                var maxScroll = Math.Max(0, activeTab.Lines.Count - visibleLines);
                var thumbPos = Math.Clamp(maxScroll - activeTab.ScrollOffset, 0, maxScroll);
                UiElement.SyncVerticalScrollbarThumb(scrollEl, thumbPos, maxScroll, visibleLines);
            }
            if (activeTab.Lines.Count == 0)
                return;

            var maxW = Math.Max(0, el.Bounds.Width - 8);
            var end = Math.Max(0, activeTab.Lines.Count - activeTab.ScrollOffset);

            // Walk backward from the bottom-most visible message so wrapped multi-line messages never overlap or push off-screen.
            visibleChatScratch.Clear();
            var usedH = 0;
            var firstLineIdx = end;
            for (var i = end - 1; i >= 0; i--)
            {
                var entry = activeTab.Lines[i];
                var h = Math.Max(lineH, font.Measure(entry.Text, maxW).Height);
                if (visibleChatScratch.Count > 0 && usedH + h > availableH)
                    break;
                visibleChatScratch.Add((entry, h));
                firstLineIdx = i;
                usedH += h;
            }

            var hasSel = HasChatLogSelection && chatLogSelTab == tabIndex;
            var selStartLine = 0;
            var selStartChar = 0;
            var selEndLine = -1;
            var selEndChar = 0;
            if (hasSel)
                GetOrderedChatLogSelection(out selStartLine, out selStartChar, out selEndLine, out selEndChar);

            var y = logTop;
            var logClip = clip.Intersect(new UiRect(el.Bounds.X, logTop, el.Bounds.Width, Math.Max(0, el.Bounds.Bottom - logTop)));
            for (var i = visibleChatScratch.Count - 1; i >= 0; i--)
            {
                var (entry, h) = visibleChatScratch[i];
                var lineIndex = firstLineIdx + (visibleChatScratch.Count - 1 - i);
                var lineRect = new UiRect(el.Bounds.X + 4, y, maxW, h);
                visibleChatLogLines.Add((tabIndex, lineIndex, lineRect, entry.Text ?? string.Empty, el.Bounds.X + 4, maxW, font, logClip));

                var selA = -1;
                var selB = -1;
                if (hasSel && lineIndex >= selStartLine && lineIndex <= selEndLine)
                {
                    var text = entry.Text ?? string.Empty;
                    var a = lineIndex == selStartLine ? Math.Clamp(selStartChar, 0, text.Length) : 0;
                    var b = lineIndex == selEndLine ? Math.Clamp(selEndChar, a, text.Length) : text.Length;
                    if (b > a)
                    {
                        selA = a;
                        selB = b;
                    }
                }

                (int Start, int Length, UiColor Color)[] tellColorRuns = null;
                if (entry.TellSpans != null && entry.TellSpans.Count > 0)
                {
                    tellColorRuns = new (int, int, UiColor)[entry.TellSpans.Count];
                    for (var s = 0; s < entry.TellSpans.Count; s++)
                        tellColorRuns[s] = (entry.TellSpans[s].Start, entry.TellSpans[s].Length, UiColor.White);
                }
                else if (entry.TellStart >= 0 && entry.TellLength > 0)
                    tellColorRuns = new[] { (entry.TellStart, entry.TellLength, UiColor.White) };

                font.EmitText(list, entry.Text, el.Bounds.X + 4, y, maxW, entry.Color, null, logClip, colorRuns: tellColorRuns, selectionStart: selA, selectionEnd: selB);
                if (recordTellLinks)
                {
                    if (entry.TellSpans != null && entry.TellSpans.Count > 0)
                    {
                        for (var s = 0; s < entry.TellSpans.Count; s++)
                        {
                            var sp = entry.TellSpans[s];
                            RecordTellLinkRects(font, entry.Text, el.Bounds.X + 4, y, maxW, lineH, logClip, sp.Start, sp.Length, sp.LinkId, sp.Target);
                        }
                    }
                    else if (!string.IsNullOrEmpty(entry.TellTarget) && entry.TellStart >= 0 && entry.TellLength > 0)
                        RecordTellLinkRects(font, entry.Text, el.Bounds.X + 4, y, maxW, lineH, logClip, entry.TellStart, entry.TellLength, 0u, entry.TellTarget);
                }
                y += h;
            }
        }

        private void RecordTellLinkRects(UiFont font, string text, int textX, int textY, int maxWidth, int lineH, UiRect logClip, int tellStart, int tellLength, uint linkId, string tellTarget)
        {
            if (string.IsNullOrEmpty(text) || tellStart < 0 || tellLength <= 0 || tellStart >= text.Length)
                return;

            var tellEnd = Math.Min(text.Length, tellStart + tellLength);
            var wrapped = font.WrapLinesIntoScratch(text, maxWidth, oneLine: false);
            for (var r = 0; r < wrapped.Count; r++)
            {
                var span = wrapped[r];
                var segStart = Math.Max(span.StartIndex, tellStart);
                var segEnd = Math.Min(span.StartIndex + span.Length, tellEnd);
                if (segEnd <= segStart)
                    continue;

                var preW = segStart > span.StartIndex
                    ? font.Measure(text.Substring(span.StartIndex, segStart - span.StartIndex), maxWidth, oneLine: true).Width
                    : 0;
                var segW = font.Measure(text.Substring(segStart, segEnd - segStart), maxWidth, oneLine: true).Width;
                if (segW <= 0)
                    continue;

                var linkRect = new UiRect(textX + preW, textY + r * lineH, segW, lineH).Intersect(logClip);
                if (!linkRect.IsEmpty)
                    visibleTellLinks.Add((linkRect, linkId, tellTarget));
            }
        }
    }
}
