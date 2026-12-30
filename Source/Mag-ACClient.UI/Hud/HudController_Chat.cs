using System;
using System.Collections.Generic;

using System.Linq;

using ACE.DatLoader;
using ACE.Entity.Enum;

using TabooTable = ACE.DatLoader.FileTypes.TabooTable;
using Mag_ACClient.Core;
using Mag_ACClient.Mods;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        private const uint ChatStringTableId = 0x23000001u;
        private const int SquelchSpeakTargetTag = 100;
        // The talk focus rows' highlighted state (talkfocus_highlight).
        private const uint TalkFocusHighlightState = 0x10000001u;

        // The creature "Tell to Selected" reaches: the last one selected, kept while it stays in radar range.
        // retail: gmCCommunicationSystem::SetLastSpeakableTarget
        public uint SpeakTargetId { get; private set; }
        public string SpeakTargetName { get; private set; }

        public void SetSpeakTarget(uint id, string name)
        {
            SpeakTargetId = id;
            SpeakTargetName = name;
            if (id == 0 && ActiveTalkFocus == HudChatTalkFocus.TellSelected)
                SetTalkFocus(HudChatTalkFocus.Say);
        }

        // retail: gmMainChatUI::EnableSelection and the SetTalkFocusEnabled callers
        public bool IsTalkFocusAvailable(HudChatTalkFocus focus)
        {
            if (focus == HudChatTalkFocus.Say)
                return true;
            if (focus == HudChatTalkFocus.TellSelected)
                return SpeakTargetId != 0;
            if (IsPlayerOlthoi)
                return focus == HudChatTalkFocus.Olthoi && Social.UseTurbineChat;

            var options = Options.PendingOptions2;
            return focus switch
            {
                HudChatTalkFocus.Fellowship => Social.InFellowship,
                HudChatTalkFocus.Patron => Social.Patron is { IsOnline: true },
                HudChatTalkFocus.Monarch => Social.Monarch is { IsOnline: true } monarch && monarch.CharacterId != Social.SelfId,
                HudChatTalkFocus.Vassals => Social.Vassals.Any(vassal => vassal.IsOnline),
                HudChatTalkFocus.Allegiance => Social.HasAllegiance,
                HudChatTalkFocus.General => Social.UseTurbineChat && options.HasFlag(CharacterOptions2.HearGeneralChat),
                HudChatTalkFocus.Trade => Social.UseTurbineChat && options.HasFlag(CharacterOptions2.HearTradeChat),
                HudChatTalkFocus.Lfg => Social.UseTurbineChat && options.HasFlag(CharacterOptions2.HearLFGChat),
                HudChatTalkFocus.Roleplay => Social.UseTurbineChat && options.HasFlag(CharacterOptions2.HearRoleplayChat),
                HudChatTalkFocus.Society => Social.UseTurbineChat && options.HasFlag(CharacterOptions2.HearSocietyChat),
                _ => false
            };
        }

        public void RevertUnavailableTalkFocus()
        {
            if (!IsTalkFocusAvailable(ActiveTalkFocus))
                SetTalkFocus(HudChatTalkFocus.Say);
        }

        public void SetTalkFocus(HudChatTalkFocus focus)
        {
            if (focus == HudChatTalkFocus.TellSelected && SpeakTargetId == 0)
                focus = HudChatTalkFocus.Say;

            ActiveTalkFocus = focus;
            if (chatTargetMenuBtn != null)
            {
                var (name, fallback) = focus switch
                {
                    HudChatTalkFocus.TellSelected => ("Selected", "Tell"),
                    HudChatTalkFocus.Fellowship => ("Fellows", "Fell"),
                    HudChatTalkFocus.Patron => ("Patron", "Pat"),
                    HudChatTalkFocus.Monarch => ("Monarch", "Mon"),
                    HudChatTalkFocus.Vassals => ("Vassals", "Vas"),
                    HudChatTalkFocus.Allegiance => ("Allegiance", "Alg"),
                    HudChatTalkFocus.General => ("General", "Gen"),
                    HudChatTalkFocus.Trade => ("Trade", "Trade"),
                    HudChatTalkFocus.Lfg => ("LFG", "LFG"),
                    HudChatTalkFocus.Roleplay => ("Roleplay", "RP"),
                    HudChatTalkFocus.Society => ("Society", "Soc"),
                    HudChatTalkFocus.Olthoi => ("Olthoi", "Olt"),
                    _ => (string.Empty, "Chat")
                };
                var label = ChatString("ID_Chat_ChatTargetMenu" + name, fallback);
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

        private static string ChatString(string id, string fallback) =>
            UiElement.ResolveStringTableText(ChatStringTableId, CharGenController.ComputeRetailStringHash(id), fallback);

        // retail: gmMainChatUI::InitTalkFocusMenu lists every entry, in this order, and ghosts those that can't be picked.
        public void ToggleTalkFocusDropdown()
        {
            if (chatTargetMenuBtn == null)
                return;

            if (activeDropdown != null && ReferenceEquals(activeDropdown.Anchor, chatTargetMenuBtn))
            {
                CloseDropdown();
                return;
            }

            var hasTarget = SpeakTargetId != 0;
            var squelch = UiElement.FormatStringTableText(ChatStringTableId,
                CharGenController.ComputeRetailStringHash(hasTarget ? "ID_Chat_SquelchSelected" : "ID_Chat_SquelchSelectedNoSelection"),
                SpeakTargetName, hasTarget ? $"Squelch (ignore) {SpeakTargetName}" : "Squelch (ignore) Selected");
            // retail: gmMainChatUI::HandleSelection and SetSelected highlight the focus and a squelched target
            var squelched = hasTarget && IsSpeakTargetSquelched?.Invoke(SpeakTargetId) == true;
            var entries = new List<DropdownEntry>(14)
            {
                new(squelch, string.Empty, SquelchSpeakTargetTag, false, !hasTarget, State: squelched ? TalkFocusHighlightState : 0u)
            };

            void Add(HudChatTalkFocus focus, string label)
            {
                var available = IsTalkFocusAvailable(focus);
                var chosen = ActiveTalkFocus == focus;
                entries.Add(new DropdownEntry(label, string.Empty, (int)focus, chosen, !available,
                    State: chosen && available ? TalkFocusHighlightState : 0u));
            }

            Add(HudChatTalkFocus.Monarch, ChatString("ID_Chat_TellToMonarch", "Tell to Monarch"));
            Add(HudChatTalkFocus.TellSelected, hasTarget
                ? UiElement.FormatStringTableText(ChatStringTableId, CharGenController.ComputeRetailStringHash("ID_Chat_TellToSelected"), SpeakTargetName, $"Tell to {SpeakTargetName}")
                : ChatString("ID_Chat_TellToSelectedNoSelection", "Tell to Selected"));
            Add(HudChatTalkFocus.Patron, ChatString("ID_Chat_TellToPatron", "Tell to Patron"));
            Add(HudChatTalkFocus.Say, ChatString("ID_Chat_TellToAll", "Chat to All"));
            Add(HudChatTalkFocus.Vassals, ChatString("ID_Chat_TellToVassals", "Tell to Vassals"));
            Add(HudChatTalkFocus.Fellowship, ChatString("ID_Chat_TellToFellows", "Tell to Fellows"));
            Add(HudChatTalkFocus.Allegiance, ChatString("ID_Chat_TellToAllegiance", "Tell to Allegiance"));
            Add(HudChatTalkFocus.General, ChatString("ID_Chat_TellToGeneral", "Tell to General Chat"));
            Add(HudChatTalkFocus.Trade, ChatString("ID_Chat_TellToTrade", "Tell to Trade Chat"));
            Add(HudChatTalkFocus.Lfg, ChatString("ID_Chat_TellToLFG", "Tell to LFG Chat"));
            Add(HudChatTalkFocus.Roleplay, ChatString("ID_Chat_TellToRoleplay", "Tell to Roleplay Chat"));
            Add(HudChatTalkFocus.Society, ChatString("ID_Chat_TellToSociety", "Tell to Society Chat"));
            Add(HudChatTalkFocus.Olthoi, ChatString("ID_Chat_TellToOlthoi", "Tell to Olthoi Chat"));

            OpenDropdown(new ActiveDropdownState
            {
                Anchor = chatTargetMenuBtn,
                Entries = entries,
                OnSelected = tag =>
                {
                    if (tag == SquelchSpeakTargetTag)
                        TalkFocusSquelchToggled?.Invoke(SpeakTargetName);
                    else
                        SetTalkFocus((HudChatTalkFocus)tag);
                }
            });
        }

        public void SyncChatOptionsToManager()
        {
            for (var i = 0; i < ChatManager.TabCount && i < Options.PendingChatFilters.Length; i++)
                Chat.Tabs[i].ChannelMask = Options.PendingChatFilters[i];
        }

        /// <summary>
        /// Takes the chat filters, opacities and window titles that the character's gameplay options store.
        /// retail: ChatInterface::RecvNotice_PlayerDescReceived
        /// </summary>
        public void LoadStoredChatOptions(CharacterState character)
        {
            Options.LoadStoredChatOptions(character);
            SyncChatOptionsToManager();
            // retail: UpdateFromPlayerModule leaves the windows as they are where nothing is stored
            SetChatWindowOpacities(character.InactiveChatOpacity, character.ActiveChatOpacity);

            for (var window = 1; window <= floatingChatPanels.Length; window++)
                SetFloatingChatWindowTitle(window, character.GetGameplayWindow(HudOptionsState.ChatWindowNumbers[window]).Title);
        }

        public void AddChatMessage(string text, UiColor? color = null, ChatMessageType type = ChatMessageType.Broadcast)
        {
            if (string.IsNullOrEmpty(text))
                return;

            if (Options.PendingOptions2.HasFlag(CharacterOptions2.FilterLanguage))
                text = CensorWords(text, DatManager.PortalDat?.TabooTable);

            if ((int)type == ChatManager.TransientNoticeChannel)
            {
                var (clean, _) = ChatManager.ParseMarkup(text);
                // Retail EoR 11.6096 gmSpewBoxUI::Update forces spew-box text to opaque yellow (255, 255, 0, 255).
                AddScreenNotice(clean, new UiColor(255, 255, 0, 255));
            }

            Chat.AddMessage(text, type, color);
        }

        // retail: ClientSystem::AddTextToScroll with "Filter Language" on
        public static string CensorWords(string text, TabooTable taboo)
        {
            if (taboo == null)
                return text;

            // quotes stay outside the word, unlike retail, which censors them with it
            foreach (var token in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var word = token.Trim('"');
                if (word.Length > 0 && taboo.ContainsBadWord(word))
                    text = text.Replace(word, "****", StringComparison.Ordinal);
            }
            return text;
        }

        public void ClearChat(bool allTabs)
        {
            Chat.Clear(allTabs);
        }

        public void ToggleChatMaximize()
        {
            if (chatPanel == null)
                return;

            if (!chatMaximized)
            {
                chatSavedY = chatPanel.AuthoredY;
                chatSavedHeight = chatPanel.AuthoredHeight;
                chatMaximized = true;

                // retail: gmMainChatUI::HandleMaximizeButton grows by half the screen, down only from the upper half.
                var growth = viewportHeight / 2;
                var top = chatPanel.Bounds.Y;
                var growDown = top < growth && top + chatSavedHeight < viewportHeight;
                var newTop = growDown ? top : Math.Max(0, top - growth);
                chatPanel.ResizeAuthored(chatPanel.AuthoredWidth, Math.Min(chatSavedHeight + growth, viewportHeight - newTop));
                chatPanel.AuthoredY = chatSavedY + newTop - top;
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

        /// <summary>Set while a line from a floating window is submitted.</summary>
        public bool SubmittingPlainSpeech { get; private set; }

        // Each window's entry shows its own text, the focused one with its caret.
        private void SyncChatEntries()
        {
            SyncTextField(HudTextField.Chat, Chat.InputText);
            for (var window = 0; window <= floatingChatEntries.Length; window++)
            {
                var el = ChatEntryElement(window);
                if (el == null || window == Chat.InputWindow)
                    continue;

                el.Text = Chat.InputTextOf(window);
                el.HideEditor();
                if (el.StateId == UiElement.StateFocused)
                    el.SetState(UiElement.StateNormal);
            }
        }

        private void SubmitCurrentChatInput()
        {
            var window = Chat.InputWindow;
            var submitted = Chat.Submit();
            // Keeps the focus on the window it was sent from, or gives it up.
            SetFieldFocus(HudTextField.Chat, StayInChatMode);
            if (!string.IsNullOrWhiteSpace(submitted))
            {
                if (LocalEchoSubmittedChat)
                    AddChatMessage("> " + submitted, ChatManager.GetChannelColor(ChatMessageType.OutgoingTell), ChatMessageType.OutgoingTell);

                // What a command answers belongs in the window it was typed in.
                Chat.CommandSourceTab = window;
                // retail: only the main window speaks to the talk focus, what another window says is spoken aloud.
                SubmittingPlainSpeech = window != 0;
                try
                {
                    ChatSubmitted?.Invoke(submitted);
                }
                finally
                {
                    Chat.CommandSourceTab = -1;
                    SubmittingPlainSpeech = false;
                }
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
            Layout(viewportWidth, viewportHeight);
            ReportVisibility(panel);
        }

        public bool IsFloatingChatWindowOpen(int tabIndex) =>
            tabIndex >= 1 && tabIndex <= floatingChatPanels.Length && floatingChatPanels[tabIndex - 1]?.Visible == true;

        private void MountFloatingChatWindows()
        {
            for (var i = 0; i < floatingChatPanels.Length; i++)
            {
                var idx = i;
                var tabIdx = i + 1;
                var panel = UiElement.FromLayoutChild(LayoutMainHud, FloatingChatRootIds[i]);
                if (panel == null)
                    continue;

                panel.Visible = false;
                panel.ClipChildren = true;
                panel.IgnoresUiLock = true;
                panel.ApplyFloatyLockState(LockUi);

                var titleEl = panel.FindById(FloatingChatTitleId);
                if (titleEl != null)
                    titleEl.Text = Chat.Tabs[tabIdx].Name;

                var closeBtn = panel.FindById(FloatingChatCloseBtnId);
                if (closeBtn != null)
                    closeBtn.Clicked = _ =>
                    {
                        panel.Visible = false;
                        ReportVisibility(panel);
                    };

                var logEl = panel.FindById(ChatLogTextId) ?? panel;
                var scrollEl = panel.ScrollbarOf(logEl);
                floatingChatScrollEls[i] = scrollEl;
                BindScroll(panel, scrollEl, Chat.Tabs[tabIdx].Scroll);
                ShowScrollbar(scrollEl);

                logEl.ClipChildren = true;
                logEl.CustomDraw = (el, list, clip) => DrawChatLogForTab(tabIdx, floatingChatScrollEls[idx], el, list, clip, recordTellLinks: true);
                floatingChatLogEls[i] = logEl;
                floatingChatEntries[i] = panel.FindById(ChatEntryId);
                BindUnreadArrow(panel, tabIdx);
                var sendBtn = panel.FindById(ChatSendBtnId);
                if (sendBtn != null)
                    sendBtn.Clicked = _ =>
                    {
                        Chat.InputWindow = tabIdx;
                        SubmitCurrentChatInput();
                    };
                floatingChatPanels[i] = panel;
                root.AddChild(panel);
            }
        }

        private static string GetDefaultFloatingChatTitle(int windowNumber)
        {
            var (stringId, fallback) = windowNumber switch
            {
                1 => (0x0997AF25u, "Chat Window 1: Speech"),
                2 => (0x0997AAB5u, "Chat Window 2: Allegiance"),
                3 => (0x0997AA45u, "Chat Window 3: Fellowship"),
                4 => (0x0997AA55u, "Chat Window 4: Channels"),
                _ => (0u, $"Chat Window {windowNumber}")
            };
            return UiElement.ResolveStringTableText(ChatStringTableId, stringId, fallback);
        }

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

        private UiElement ChatWindowPanel(int window) => window == 0 ? chatPanel : floatingChatPanels[window - 1];

        private bool IsChatWindowInUse(int window)
        {
            var panel = ChatWindowPanel(window);
            return panel != null && panel.Visible
                && ((ChatFocused && Chat.InputWindow == window) || panel.Bounds.Contains(lastMouseX, lastMouseY));
        }

        /// <summary>
        /// Sets the opacities given for every chat window, each takes the other along where they would cross.
        /// retail: ChatInterface::SetDefaultOpacity, then SetActiveOpacity
        /// </summary>
        public void SetChatWindowOpacities(float? inactive, float? active)
        {
            for (var i = 0; i < chatWindowOpacities.Length; i++)
            {
                ref var opacity = ref chatWindowOpacities[i];
                if (inactive != null)
                {
                    opacity.Inactive = inactive.Value;
                    opacity.Active = Math.Max(opacity.Active, opacity.Inactive);
                }
                if (active != null)
                {
                    opacity.Active = active.Value;
                    opacity.Inactive = Math.Min(opacity.Inactive, opacity.Active);
                }
                opacity.Current = IsChatWindowInUse(i) ? opacity.Active : opacity.Inactive;
            }
        }

        // retail: ChatInterface::ListenToGlobalMessage moves a twentieth of the way each frame.
        private void UpdateChatWindowOpacities()
        {
            for (var i = 0; i < chatWindowOpacities.Length; i++)
            {
                var panel = ChatWindowPanel(i);
                if (panel == null)
                    continue;

                ref var opacity = ref chatWindowOpacities[i];
                var step = (opacity.Active - opacity.Inactive) * 0.05f;
                opacity.Current = IsChatWindowInUse(i)
                    ? Math.Min(opacity.Active, opacity.Current + step)
                    : Math.Max(opacity.Inactive, opacity.Current - step);
                // retail: ChatInterface::SetOpacity fades the window's surface, not the log and entry, which have their own
                panel.SurfaceOpacity = opacity.Current;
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
            return font.GetCharIndexInLine(text, wrapped[subRow], mouseX - textX);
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
            var maxW = Math.Max(0, el.Bounds.Width - 8);
            var lineHeights = activeTab.MeasureLines(font, maxW, lineH, availableH);
            scrollEl?.SyncScrollbar(activeTab.Scroll);

            var hasSel = HasChatLogSelection && chatLogSelTab == tabIndex;
            var selStartLine = 0;
            var selStartChar = 0;
            var selEndLine = -1;
            var selEndChar = 0;
            if (hasSel)
                GetOrderedChatLogSelection(out selStartLine, out selStartChar, out selEndLine, out selEndChar);

            var y = logTop - activeTab.Scroll.Offset;
            var logClip = clip.Intersect(new UiRect(el.Bounds.X, logTop, el.Bounds.Width, availableH));
            for (var lineIndex = 0; lineIndex < lineHeights.Count && y < logClip.Bottom; lineIndex++)
            {
                var entry = activeTab.Lines[lineIndex];
                var h = lineHeights[lineIndex];
                if (y + h <= logTop)
                {
                    y += h;
                    continue;
                }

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

                List<(int Start, int Length, UiColor Color)> colorRuns = null;
                // retail: ChatInterface draws the timestamp in the emote colour.
                if (entry.StampLength > 0)
                    (colorRuns ??= new()).Add((0, entry.StampLength, ChatManager.GetChannelColor(ChatMessageType.Emote)));
                if (entry.TellSpans != null)
                    foreach (var span in entry.TellSpans)
                        (colorRuns ??= new()).Add((span.Start, span.Length, UiColor.White));
                else if (entry.TellStart >= 0 && entry.TellLength > 0)
                    (colorRuns ??= new()).Add((entry.TellStart, entry.TellLength, UiColor.White));

                font.EmitText(list, entry.Text, el.Bounds.X + 4, y, maxW, entry.Color, null, logClip, colorRuns: colorRuns?.ToArray(), selectionStart: selA, selectionEnd: selB);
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

        private const uint ChatRootId = 0x10000601u;
        private const uint ChatLogTextId = 0x10000011u;
        private const uint ChatEntryId = 0x10000016u;
        private const uint ChatTargetMenuBtnId = 0x10000014u;
        private const uint ChatSendBtnId = 0x10000019u;
        private const uint ChatMaximizeBtnId = 0x1000046Fu;
        private const uint ChatMaximizeStateExpanded = 0x10000047u;
        private const uint ChatMaximizeStateRestored = 0x10000048u;
        private const uint ChatUnreadArrowId = 0x1000048Cu;
        private static readonly uint[] ChatLampButtonIds = { 0x10000522u, 0x10000523u, 0x10000524u, 0x10000525u };
        private static readonly uint[] FloatingChatRootIds = { 0x10000505u, 0x1000050Eu, 0x1000050Fu, 0x10000510u };
        private const uint FloatingChatCloseBtnId = 0x1000052Au;
        private const uint FloatingChatTitleId = 0x100004D9u;

        public const uint LargeFontId = 0x4000000Cu;

        private readonly List<(UiRect Rect, uint LinkId, string TellTarget)> visibleTellLinks = new List<(UiRect, uint, string)>();

        private UiElement chatPanel;
        private UiElement chatLogEl;
        private UiElement chatInputBox;
        private readonly UiElement[] floatingChatEntries = new UiElement[4];
        private UiElement chatTargetMenuBtn;
        // by chat window, the main one first
        private readonly UiElement[] chatUnreadArrows = new UiElement[5];
        private readonly UiElement[] chatLampButtons = new UiElement[4];
        private readonly UiElement[] floatingChatPanels = new UiElement[4];
        private readonly UiElement[] floatingChatScrollEls = new UiElement[4];
        // retail: ChatInterface::ChatInterface, and gmMainChatUI::gmMainChatUI for the main window, which stays opaque until an opacity is set
        private readonly (float Inactive, float Active, float Current)[] chatWindowOpacities =
        {
            (1f, 1f, 1f), (0.5f, 1f, 0.5f), (0.5f, 1f, 0.5f), (0.5f, 1f, 0.5f), (0.5f, 1f, 0.5f)
        };
        private UiElement chatMaximizeBtn;
        private bool chatMaximized;
        private int chatSavedY;
        private int chatSavedHeight;

        private UiElement chatScrollEl;

        public Func<uint, string, ModKeyModifiers, bool> ChatLinkClicked { get; set; }

        public bool LocalEchoSubmittedChat { get; set; } = true;

        public string ChatFontFace { get; set; } = "PalatinoLinotype";
        public int ChatFontSize { get; set; } = 1;

        public Action<string> ChatSubmitted { get; set; }
        public Action<string> TalkFocusSquelchToggled { get; set; }
        public Func<uint, bool> IsSpeakTargetSquelched { get; set; }
        public HudChatTalkFocus ActiveTalkFocus { get; private set; } = HudChatTalkFocus.Say;
        public bool IsPlayerOlthoi { get; set; }

        public ChatManager Chat { get; } = new ChatManager();
        public IReadOnlyList<(string Text, UiColor Color)> ChatLines => Chat.Tabs[0].Lines.ConvertAll(entry => (entry.Text, entry.Color));
        public string ChatInputText => Chat.InputText;
        public bool ChatMaximized => chatMaximized;

        public bool StayInChatMode { get; set; }

        private static void ShowScrollbar(UiElement sb)
        {
            if (sb == null)
                return;

            sb.Visible = true;
            var thumb = sb.FindById(1u);
            if (thumb != null)
            {
                var trackH = Math.Max(16, sb.AuthoredHeight - 32);
                thumb.AuthoredY = 16;
                thumb.ResizeAuthored(thumb.AuthoredWidth, Math.Min(trackH, Math.Max(16, trackH / 2)));
            }
        }

        private void MountChat(UiElement chat)
        {
            if (chat != null)
            {
                chatPanel = chat;
                chat.ClipChildren = true;
                chat.Draggable = true;
                chat.ApplyFloatyLockState(LockUi);
                chat.Scrolled = (_, delta) => Chat.ActiveTab.Scroll.StepBy(-delta);

                BindUnreadArrow(chat, 0);
                chatMaximizeBtn = chat.FindById(ChatMaximizeBtnId);
                if (chatMaximizeBtn != null)
                    chatMaximizeBtn.Clicked = _ => ToggleChatMaximize();
                var sendBtn = chat.FindById(ChatSendBtnId);
                if (sendBtn != null)
                    sendBtn.Clicked = _ =>
                    {
                        Chat.InputWindow = 0;
                        SubmitCurrentChatInput();
                    };
                chatTargetMenuBtn = chat.FindById(ChatTargetMenuBtnId);
                if (chatTargetMenuBtn != null)
                    chatTargetMenuBtn.Clicked = _ => ToggleTalkFocusDropdown();
                for (var i = 0; i < ChatLampButtonIds.Length; i++)
                {
                    var tabIdx = i + 1;
                    var lamp = chat.FindById(ChatLampButtonIds[i]);
                    chatLampButtons[i] = lamp;
                    if (lamp != null)
                        lamp.Clicked = _ => ToggleFloatingChatWindow(tabIdx);
                }
                chatLogEl = chat.FindById(ChatLogTextId);
                chatScrollEl = chat.ScrollbarOf(chatLogEl);
                ShowScrollbar(chatScrollEl);
                if (chatLogEl != null)
                {
                    chatLogEl.ClipChildren = true;
                    chatLogEl.CustomDraw = DrawChatLog;
                }

                chatInputBox = chat.FindById(ChatEntryId);
                if (chatInputBox?.MaxTextLength > 0)
                    Chat.Input.MaxLength = chatInputBox.MaxTextLength;
                root.AddChild(chat);
            }
        }

        // retail: ChatInterface::PostInit, every chat window has its own arrow to the new text
        private void BindUnreadArrow(UiElement window, int tab)
        {
            chatUnreadArrows[tab] = window.FindById(ChatUnreadArrowId);
            if (chatUnreadArrows[tab] is { } unread)
                unread.Clicked = arrow =>
                {
                    Chat.Tabs[tab].Scroll.MoveTo(Chat.Tabs[tab].Scroll.MaxOffset);
                    arrow.SetState(UiElement.StateDisabled);
                };
        }

        private void SyncChatElements()
        {
            SyncChatEntries();
            for (var i = 0; i < chatUnreadArrows.Length && i < Chat.Tabs.Count; i++)
                if (chatUnreadArrows[i] is { } arrow && Chat.Tabs[i].HasNewTextBelow)
                {
                    Chat.Tabs[i].HasNewTextBelow = false;
                    arrow.SetState(UiElement.StateNormal);
                }
            for (var i = 0; i < chatLampButtons.Length; i++)
            {
                var lamp = chatLampButtons[i];
                if (lamp == null || i + 1 >= Chat.Tabs.Count)
                    continue;
                // Retail gmChatUI: lamp lights (StateSelected = 6) when its corresponding floating chat window is visible.
                var lit = floatingChatPanels[i]?.Visible == true;
                var desiredState = lit && lamp.HasState(UiElement.StateSelected) ? UiElement.StateSelected : UiElement.StateNormal;
                SyncButtonState(lamp, desiredState);
            }
        }

        private bool HandleChatLogMouseDown(UiElement hit, int x, int y)
        {
            if (IsChatLogElement(hit) && TryHitChatLogChar(x, y, out var selTab, out var selLine, out var selChar))
            {
                var wasChatFocused = ChatFocused;
                BlurTextInputs();
                selectingChatLog = true;
                chatLogClickAllowTell = !wasChatFocused;
                chatLogSelTab = selTab;
                chatLogSelAnchorLine = selLine;
                chatLogSelAnchorChar = selChar;
                chatLogSelFocusLine = selLine;
                chatLogSelFocusChar = selChar;
                return true;
            }
            if (HasChatLogSelection)
                ClearChatLogSelection();
            return false;
        }
    }
}
