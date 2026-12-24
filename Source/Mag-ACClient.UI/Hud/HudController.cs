using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using Mag_ACClient.Assets;
using Mag_ACClient.Mods;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Mounts the retail End-of-Retail floaty HUD LayoutDescs (Vitals 0x2100006C, Radar 0x21000074, Chat 0x2100006F, Toolbar 0x21000070, Panels 0x2100006E)
    /// and binds live game state and input to their child elements.
    /// </summary>
    public sealed partial class HudController : IUiScreen
    {
        public const uint LayoutMainHud = 0x21000005u;
        public const uint LayoutVitals = 0x2100006Cu;
        public const uint LayoutSideBySideVitals = 0x21000075u;
        public const uint LayoutEnvironment = 0x2100006Du;
        public const uint LayoutChat = 0x2100006Fu;
        public const uint LayoutFloatyChat = 0x2100005Bu;
        public const uint LayoutRadar = 0x21000074u;
        public const uint LayoutToolbar = 0x21000070u;
        public const uint LayoutExamine = 0x2100006Bu;
        public const uint LayoutPanels = 0x2100006Eu;
        public const uint LayoutSecureTrade = 0x2100000Du;
        public const uint LayoutVendor = 0x21000012u;
        public const uint LayoutInventory = 0x21000022u;
        public const uint LayoutPaperdoll = 0x21000024u;
        public const uint LayoutMapWindow = 0x21000027u;
        public const uint LayoutSpellbook = 0x21000032u;
        public const uint LayoutKeyboard = 0x21000009u;
        public const uint LayoutSalvage = 0x2100000Cu;
        public const uint LayoutSlumlord = 0x2100000Eu;
        public const uint LayoutHouse = 0x21000025u;
        public const uint LayoutBarber = 0x21000068u;
        public const uint LayoutMiniGame = 0x2100001Fu;
        public const uint DefaultFontId = 0x40000001u;

        private const uint SelectionBorderTextureId = 0x06000F7Eu;

        public const uint SmallFontId = 0x40000008u;

        private readonly Dictionary<uint, UiFont> fonts = new Dictionary<uint, UiFont>();
        private readonly Dictionary<uint, List<HudItemEntry>> sidePackContents = new Dictionary<uint, List<HudItemEntry>>();

        private readonly UiElement root;

        private bool draggingPowerSlider;
        private int portraitDragLastX;

        private int lastPageListClickNum;
        private double lastPageListClickTime = -10.0;
        private UiElement houseTextListEl;
        private readonly ScrollState houseScroll = new ScrollState();

        private UiElement hoveredElement;
        private uint hoveredSavedState;
        private bool hasHoveredSavedState;
        private UiElement pressedElement;
        private uint pressedSavedState;
        private readonly ScrollbarDrag hudScrollbarDrag = new ScrollbarDrag();
        private UiElement hudRepeatElement;
        private Action hudRepeatAction;
        private double hudRepeatElapsed;
        private double hudRepeatNextFire;
        private double hudRepeatInterval = 0.125;
        private int lastMouseX;
        private int lastMouseY;
        private double hoverIdleSeconds;
        private UiElement mouseOverElement;
        private double hudElapsedSeconds;
        private int sliderGrabOffset;
        private float sliderStartFraction = -1f;
        private HudItemDragPayload? activeItemDrag;
        private uint selectedItemObjectId;

        private readonly record struct PendingItemDrag(
            HudItemDragPayload Payload,
            int StartX,
            int StartY);

        private readonly HudWindowManager windows;
        private int viewportWidth = 1280;
        private int viewportHeight = 720;
        private Func<uint, UiFont> currentFontResolver;
        private Func<ItemIconSpec, uint> currentIconResolver;
        private Func<uint, (int Width, int Height)> activeGetTextureSize;
        private Func<uint, UiFont> activeFontResolver;
        private readonly Func<uint, UiFont> cachedResolveFontDelegate;

        public int ViewportWidth => viewportWidth;
        public int ViewportHeight => viewportHeight;

        public bool RetailLayoutsLoaded { get; }
        public bool LockUi { get; set; } = true;
        public bool ShiftHeld { get; set; }
        public ModKeyModifiers CurrentKeyModifiers { get; set; }
        public string ActiveTooltipText { get; private set; }
        public Action LockUiChanged { get; set; }
        public Action LayoutChanged { get; set; }
        public int BurdenPercent { get; set; }
        public string CoordinatesText { get; set; } = "42.1N,33.6E";
        // retail: the display modes from 800x600 up; the fixed list stands in without a monitor
        public string[] DisplayResolutions { get; set; }
        public bool ShowFramerateDisplay { get; set; }
        public float CurrentFps { get; private set; }
        public float DegradeBias { get; set; }
        // behind every window: what retail hangs on the world view itself
        private const int WorldViewZLevel = 100;
        private UiElement framerateEl;
        private double fpsAccumSeconds;
        private int fpsAccumFrames;
        public double ServerClockSeconds { get; set; }
        public Action<uint> SelectWorldObjectRequested { get; set; }
        // The address, and what the page is for.
        public Action<string, string> WebPageRequested { get; set; }

        public Action<uint, uint> UiSoundTriggered { get; set; }

        public HudController(bool loadRetailLayouts = true)
        {
            cachedResolveFontDelegate = ResolveFontCached;
            dialogs = CreateDialogManager(loadRetailLayouts);
            root = new UiElement
            {
                ElementId = LayoutMainHud,
                AuthoredWidth = 800,
                AuthoredHeight = 600,
                RightEdge = 1,
                BottomEdge = 1,
                MouseVisible = false
            };
            windows = new HudWindowManager(root);

            if (loadRetailLayouts && TryMountRetailHud())
                RetailLayoutsLoaded = true;
            else
                BuildFallbackHud();
        }

        private bool TryMountRetailHud()
        {
            var vitals = UiElement.FromLayoutElement(LayoutVitals, VitalsRootId);
            var radar = UiElement.FromLayoutElement(LayoutRadar, RadarRootId);
            var chat = UiElement.FromLayoutElement(LayoutChat, ChatRootId);
            var toolbar = UiElement.FromLayoutElement(LayoutToolbar, ToolbarRootId);
            if (vitals == null && radar == null && chat == null && toolbar == null)
                return false;

            MountVitals(vitals);
            MountRadar(radar);
            MountChat(chat);
            MountFloatingChatWindows(loadRetailLayouts: true);
            MountToolbar(toolbar);
            MountPanelsDock();
            MountEnvironmentPanel();
            MountCombatBar();
            MountPowerBar();
            MountFramerateDisplay();
            MountScreenNotices();
            MountIndicators();
            MountExaminePanel();
            MountStandaloneTrade();
            MountKeyboardModal();
            MountServiceWindows();
            MountStandaloneMap();

            return true;
        }

        private void BuildFallbackHud()
        {
            vitalsPanel = new UiElement
            {
                ElementId = LayoutVitals,
                AuthoredX = 12,
                AuthoredY = 12,
                AuthoredWidth = 210,
                AuthoredHeight = 68,
                ZLevel = 10,
                Draggable = true,
                BackgroundColor = new UiColor(16, 18, 24, 200),
                BorderColor = new UiColor(120, 105, 72, 230),
                CustomDraw = DrawFallbackVitals
            };
            root.AddChild(vitalsPanel);

            chatPanel = new UiElement
            {
                ElementId = LayoutChat,
                AuthoredX = 12,
                AuthoredY = 432,
                AuthoredWidth = 420,
                AuthoredHeight = 156,
                ZLevel = 10,
                TopEdge = 2,
                BottomEdge = 1,
                ClipChildren = true,
                Draggable = true,
                BackgroundColor = new UiColor(12, 14, 18, 195),
                BorderColor = new UiColor(120, 105, 72, 230),
                CustomDraw = DrawChatLog,
                Scrolled = (_, delta) => Chat.ActiveTab.Scroll.StepBy(-delta)
            };
            chatInputBox = new UiElement
            {
                ElementId = LayoutChat + 1,
                AuthoredX = 4,
                AuthoredY = 130,
                AuthoredWidth = 412,
                AuthoredHeight = 22,
                ZLevel = 5,
                TopEdge = 2,
                RightEdge = 1,
                BottomEdge = 1,
                BackgroundColor = new UiColor(24, 28, 36, 230),
                BorderColor = new UiColor(95, 85, 62, 230)
            };
            chatPanel.AddChild(chatInputBox);
            root.AddChild(chatPanel);
            MountFloatingChatWindows(loadRetailLayouts: false);

            dockPanel = new UiElement
            {
                ElementId = LayoutPanels,
                AuthoredX = 538,
                AuthoredY = 340,
                AuthoredWidth = 250,
                AuthoredHeight = 248,
                ZLevel = 10,
                LeftEdge = 2,
                TopEdge = 2,
                RightEdge = 1,
                BottomEdge = 1,
                ClipChildren = true,
                Draggable = true,
                BackgroundColor = new UiColor(16, 18, 24, 205),
                BorderColor = new UiColor(120, 105, 72, 230)
            };

            string[] tabLabels = { "Inv", "Gear", "Spell", "Vend", "Trade" };
            fallbackTabs = new UiElement[tabLabels.Length];
            for (var i = 0; i < tabLabels.Length; i++)
            {
                var tab = (HudPanelTab)i;
                var btn = new UiElement
                {
                    ElementId = LayoutPanels + 10u + (uint)i,
                    AuthoredX = 4 + i * 48,
                    AuthoredY = 4,
                    AuthoredWidth = 46,
                    AuthoredHeight = 20,
                    ZLevel = 5,
                    Text = tabLabels[i],
                    TextColor = UiColor.White,
                    BackgroundColor = i == 0 ? new UiColor(72, 62, 42, 235) : new UiColor(30, 32, 40, 220),
                    BorderColor = new UiColor(120, 105, 72, 230),
                    Clicked = _ => SelectTab(tab)
                };
                fallbackTabs[i] = btn;
                dockPanel.AddChild(btn);
            }
            root.AddChild(dockPanel);
        }

        private static UiElement BindMeter(UiElement rootEl, uint meterId) =>
            rootEl.FindById(meterId);

        private void BindTabClick(UiElement toolbar, uint buttonId, HudPanelTab tab)
        {
            var btn = toolbar.FindById(buttonId);
            if (btn != null)
            {
                toolbarTabButtons[tab] = btn;
                btn.Clicked = _ =>
                {
                    if (ShowPanelsDock && ActiveTab == tab)
                        ShowPanelsDock = false;
                    else
                    {
                        SelectTab(tab);
                        ShowPanelsDock = true;
                    }
                };
            }
        }

        private static void HideById(UiElement parent, uint elementId)
        {
            var el = parent.FindById(elementId);
            if (el != null)
                el.Visible = false;
        }

        private static UiElement BindClick(UiElement parent, uint elementId, Action action)
        {
            var el = parent.FindById(elementId);
            if (el != null)
                el.Clicked = _ => action();
            return el;
        }

        public void SetLockUi(bool locked, bool notify = true)
        {
            RestoreHoverState();
            LockUi = locked;
            if (radarLockBtn != null)
                radarLockBtn.SetState(LockUi ? RadarLockStateLocked : RadarLockStateUnlocked);
            root.ApplyFloatyLockState(LockUi);
            var drag = radarPanel?.FindById(RadarDragId);
            if (drag != null)
                drag.Visible = !LockUi;
            if (notify)
                LockUiChanged?.Invoke();
        }

        /// <summary>
        /// Advances tooltip hover delay/expiry (delay..delay+10s) and screen-notice fade timers.
        /// </summary>
        public void Update(double dt)
        {
            if (dt <= 0.0)
                return;

            hudElapsedSeconds += dt;
            dialogs.Update(dt);
            caretBlinkElapsed += dt;
            fpsAccumSeconds += dt;
            fpsAccumFrames++;
            if (fpsAccumSeconds >= 0.25 - 1e-6)
            {
                CurrentFps = (float)(fpsAccumFrames / fpsAccumSeconds);
                fpsAccumSeconds = 0.0;
                fpsAccumFrames = 0;
            }
            else if (CurrentFps <= 0f && dt > 1e-6)
                CurrentFps = (float)(1.0 / dt);
            if (statRaiseAnswered != null)
            {
                awaitingStatRaiseElapsed += dt;
                // The time limit is only against a raise the server never answers.
                if (statRaiseAnswered() || awaitingStatRaiseElapsed >= 2.5)
                    ClearAwaitingStatRaise();
            }
            // Retail UIElementManager::UseTime ticks Global_Loop (3) every frame for MediaType.Animation, Fade, and UIElement_Meter.
            root?.UpdateAnimations(dt);

            if (activeDropdown != null && !IsElementHierarchyVisible(activeDropdown.Anchor))
                CloseDropdown();

            // Retail UIElement_Button / UIElement_Scrollbar HotClick hold-repeat (0.5s initial, 0.125s repeat while cursor stays over target).
            if (hudRepeatAction != null && hudRepeatElement != null)
            {
                // retail: no click while the mouse is off the button, and one at once when it comes back
                hudRepeatElapsed += dt;
                if (hudRepeatElapsed >= hudRepeatNextFire)
                {
                    if (hudRepeatElement.Visible && hudRepeatElement.Bounds.Contains(lastMouseX, lastMouseY))
                    {
                        hudRepeatNextFire += hudRepeatInterval;
                        hudRepeatAction();
                    }
                    else
                        hudRepeatNextFire = hudRepeatElapsed;
                }
            }

            if (Barber.IsOpen && barberRotateDir != 0)
                Barber.HeadingDegrees = (Barber.HeadingDegrees + barberRotateDir * 120f * (float)dt + 360f) % 360f;
            UpdateChatWindowOpacities();
            for (var i = screenNotices.Count - 1; i >= 0; i--)
            {
                screenNotices[i].RemainingSeconds -= dt;
                if (screenNotices[i].RemainingSeconds <= 0.0)
                    screenNotices.RemoveAt(i);
            }

            if (windows.IsMovingOrSizing || hudScrollbarDrag.IsActive || pressedElement != null || activeSpellDrag.HasValue || HasActiveConfirmation || !ShowTooltips)
            {
                hoverIdleSeconds = 0.0;
                ActiveTooltipText = null;
                return;
            }

            // Retail UIElement_SmartBoxWrapper::RecvNotice_SmartBoxObjectFound shows 3D world tooltips immediately while dragging an item.
            if (activeItemDrag.HasValue)
            {
                hoverIdleSeconds = 0.0;
                ActiveTooltipText = hoveredElement == null && !string.IsNullOrEmpty(WorldHoverTooltip) ? WorldHoverTooltip : null;
                return;
            }

            hoverIdleSeconds += dt;
            // retail: only the element right under the mouse is asked for a tooltip
            var over = ItemSlotOf(mouseOverElement);
            var tipElement = over != null && over.TooltipEnabled && !string.IsNullOrEmpty(over.EffectiveTooltipText) ? over : null;
            var tipText = ResolveDynamicTooltip(lastMouseX, lastMouseY)
                ?? (tipElement != null ? tipElement.EffectiveTooltipText : hoveredElement == null ? WorldHoverTooltip : null);
            var delay = tipElement?.TooltipDelay ?? DefaultTooltipDelay;
            if (!string.IsNullOrEmpty(tipText) && hoverIdleSeconds >= delay && hoverIdleSeconds <= delay + 10.0)
                ActiveTooltipText = tipText;
            else
                ActiveTooltipText = null;
        }

        // An item slot's icon and overlays lie over it, and the slot has the tooltip.
        private static UiElement ItemSlotOf(UiElement element)
        {
            for (var slot = element; slot != null; slot = slot.Parent)
                if (slot.Parent?.Type == UiElement.ItemListElementType)
                    return slot;
            return element;
        }

        public void ApplyPreferences(ClientPreferencesStore prefs)
        {
            if (prefs == null)
                return;

            ApplyDisplayPreferences(prefs);
            Options.LoadPreferences(prefs);
            LoadKeyboardBindings(prefs);
            SyncChatOptionsToManager();
        }

        /// <summary>
        /// Resolves a retail gmGamePlayUI::CreateScreenLayoutPath path: "#auto" -> UI-{world}-{char}-{w}-{h}.txt,
        /// empty -> UI-Default.txt, otherwise {name}.txt in the preferences directory.
        /// </summary>
        public static string ResolveScreenLayoutPath(string preferencesPath, string name, string worldName, string characterName, int width, int height)
        {
            var dir = !string.IsNullOrWhiteSpace(preferencesPath) ? Path.GetDirectoryName(preferencesPath) : null;
            if (string.IsNullOrWhiteSpace(dir))
                dir = Environment.CurrentDirectory;

            if (string.Equals(name, "#auto", StringComparison.OrdinalIgnoreCase))
            {
                var safeWorld = SanitizeLayoutToken(string.IsNullOrWhiteSpace(worldName) ? "Dereth" : worldName);
                var safeChar = SanitizeLayoutToken(string.IsNullOrWhiteSpace(characterName) ? "Character" : characterName);
                return Path.Combine(dir, string.Create(CultureInfo.InvariantCulture, $"UI-{safeWorld}-{safeChar}-{width}-{height}.txt"));
            }

            if (string.IsNullOrWhiteSpace(name))
                return Path.Combine(dir, "UI-Default.txt");

            var safeName = SanitizeLayoutToken(name.Trim());
            if (!safeName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                safeName += ".txt";
            return Path.Combine(dir, safeName);
        }

        private static string SanitizeLayoutToken(string value)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var chars = value.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
                if (Array.IndexOf(invalid, chars[i]) >= 0 || chars[i] == '/' || chars[i] == '\\')
                    chars[i] = '_';
            return new string(chars);
        }

        /// <summary>
        /// Formats panel positions and sizes in retail gmGamePlayUI::SaveScreenLayout format.
        /// </summary>
        public string FormatScreenLayout()
        {
            var sb = new StringBuilder();
            void AppendTag(string tag, UiElement panel)
            {
                if (panel == null)
                    return;

                int x, y, w, h;
                if (panel.Bounds.Width > 0 && panel.Bounds.Height > 0)
                {
                    x = panel.Bounds.X;
                    y = panel.Bounds.Y;
                    w = panel.Bounds.Width;
                    h = panel.Bounds.Height;
                }
                else
                {
                    // Resolve hidden panels against the current viewport so edge-anchored docks do not export raw 800x600 coordinates.
                    var resolved = UiAnchor.Resolve(
                        panel.AuthoredX, panel.AuthoredY, panel.AuthoredWidth, panel.AuthoredHeight,
                        panel.LeftEdge, panel.TopEdge, panel.RightEdge, panel.BottomEdge,
                        800, 600, viewportWidth, viewportHeight);
                    x = resolved.X;
                    y = resolved.Y;
                    w = resolved.Width;
                    h = resolved.Height;
                }
                if (ReferenceEquals(panel, chatPanel) && chatMaximized)
                {
                    y = chatSavedY;
                    if (chatSavedHeight > 0)
                        h = chatSavedHeight;
                }
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{tag} X:{x} Y: {y} W: {w} H: {h}"));
            }

            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"<SBOX> X:0 Y: 0 W: {viewportWidth} H: {viewportHeight}"));
            AppendTag("<CHAT>", chatPanel);
            AppendTag("<FCH1>", floatingChatPanels[0]);
            AppendTag("<FCH2>", floatingChatPanels[1]);
            AppendTag("<FCH3>", floatingChatPanels[2]);
            AppendTag("<FCH4>", floatingChatPanels[3]);
            AppendTag("<EXAM>", examinePanel);
            AppendTag("<VITS>", vitalsPanel);
            AppendTag("<SVIT>", sideVitalsPanel);
            AppendTag("<ENVP>", envPanel);
            AppendTag("<PANS>", dockPanel);
            AppendTag("<TBAR>", toolbarPanel);
            AppendTag("<INDI>", indicatorsPanel);
            AppendTag("<PBAR>", powerBarPanel);
            AppendTag("<COMB>", combPanel);
            AppendTag("<RADA>", radarPanel);
            return sb.ToString();
        }

        /// <summary>
        /// Applies panel rects from retail gmGamePlayUI::LoadScreenLayout text, returning how many known panels were updated.
        /// </summary>
        public int ApplyScreenLayout(string content)
        {
            if (string.IsNullOrWhiteSpace(content))
                return 0;

            var applied = 0;
            using var reader = new StringReader(content);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (!TryParseScreenLayoutLine(line, out var tag, out var x, out var y, out var w, out var h))
                    continue;

                if (tag == "<SBOX>")
                {
                    applied++;
                    continue;
                }

                var panel = tag switch
                {
                    "<CHAT>" => chatPanel,
                    "<FCH1>" => floatingChatPanels[0],
                    "<FCH2>" => floatingChatPanels[1],
                    "<FCH3>" => floatingChatPanels[2],
                    "<FCH4>" => floatingChatPanels[3],
                    "<EXAM>" => examinePanel,
                    "<VITS>" => vitalsPanel,
                    "<SVIT>" => sideVitalsPanel,
                    "<ENVP>" => envPanel,
                    "<PANS>" => dockPanel,
                    "<TBAR>" => toolbarPanel,
                    "<INDI>" => indicatorsPanel,
                    "<PBAR>" => powerBarPanel,
                    "<COMB>" => combPanel,
                    "<RADA>" => radarPanel,
                    _ => null
                };
                if (panel == null)
                    continue;

                if (ReferenceEquals(panel, chatPanel))
                    chatMaximized = false;
                windows.Place(panel, x, y, w, h, viewportWidth, viewportHeight);
                applied++;
            }

            if (applied > 0)
            {
                Layout(viewportWidth, viewportHeight);
                LayoutChanged?.Invoke();
            }
            return applied;
        }

        private static bool TryParseScreenLayoutLine(string line, out string tag, out int x, out int y, out int w, out int h)
        {
            tag = null;
            x = y = w = h = 0;
            if (string.IsNullOrWhiteSpace(line))
                return false;

            var trimmed = line.Trim();
            var spaceIdx = trimmed.IndexOf(' ');
            if (spaceIdx <= 0)
                return false;

            tag = trimmed.Substring(0, spaceIdx);
            var rest = trimmed.AsSpan(spaceIdx + 1);
            return TryParseTaggedInt(rest, "X:", out x)
                && TryParseTaggedInt(rest, "Y:", out y)
                && TryParseTaggedInt(rest, "W:", out w)
                && TryParseTaggedInt(rest, "H:", out h);
        }

        private static bool TryParseTaggedInt(ReadOnlySpan<char> span, string label, out int value)
        {
            value = 0;
            var idx = span.IndexOf(label, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
                return false;

            var num = span.Slice(idx + label.Length).TrimStart();
            var end = 0;
            if (end < num.Length && (num[end] == '-' || num[end] == '+'))
                end++;
            while (end < num.Length && char.IsDigit(num[end]))
                end++;
            return end > 0 && int.TryParse(num.Slice(0, end), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        public Action<HudController> CustomSync { get; set; }
        public Action<UiDrawList, UiFont, UiRect> CustomOverlayDraw { get; set; }

        /// <summary>
        /// The screen changed size, and every window is back where the dats put it for the new one.
        /// </summary>
        public Action ViewportResized { get; set; }

        public void Layout(int width, int height)
        {
            // retail: gmGamePlayUI::ListenToGlobalMessage, on a new resolution the windows go to its saved layout or their defaults
            var resized = Math.Max(1, width) != viewportWidth || Math.Max(1, height) != viewportHeight;
            viewportWidth = Math.Max(1, width);
            viewportHeight = Math.Max(1, height);
            if (resized)
            {
                windows.RestoreDatPlacements();
                chatMaximized = false;
            }

            root.Layout(new UiRect(0, 0, viewportWidth, viewportHeight), 800, 600);
            if (resized)
                ViewportResized?.Invoke();
        }

        public void BuildDrawList(
            UiDrawList list,
            Func<uint, (int Width, int Height)> getTextureSize,
            Func<uint, UiFont> fontResolver = null,
            Func<ItemIconSpec, uint> iconResolver = null)
        {
            list.Clear();
            visibleTellLinks.Clear();
            visibleSpellbarSlots.Clear();
            visibleRadarBlips.Clear();
            visibleKeybindCells.Clear();
            visibleVendorStockSlots.Clear();
            visibleVendorBuySlots.Clear();
            visibleVendorSellSlots.Clear();
            visibleChatLogLines.Clear();
            visibleTellLinks.Clear();
            currentIconResolver = iconResolver;
            activeGetTextureSize = getTextureSize;
            activeFontResolver = fontResolver;
            SyncLiveElements();
            SyncDropdown();
            Layout(viewportWidth, viewportHeight);

            currentFontResolver = cachedResolveFontDelegate;
            var fullClip = new UiRect(0, 0, viewportWidth, viewportHeight);
            var overlayFont = ResolveFontCached(DefaultFontId);
            UI.TargetIndicator.Emit(list, TargetIndicator, viewportWidth, viewportHeight);
            root.EmitDraws(list, getTextureSize, cachedResolveFontDelegate, fullClip);

            CustomOverlayDraw?.Invoke(list, overlayFont, fullClip);
            if (activeSpellDrag.HasValue)
                DrawDraggedSpellOverlay(list, fullClip);
            else if (activeItemDrag.HasValue)
                DrawDraggedItemOverlay(list, fullClip);

            foreach (var dialog in dialogs.Open)
                dialog.Host.Draw(list, viewportWidth, viewportHeight, getTextureSize, cachedResolveFontDelegate, fullClip);
            if (activeDropdown?.AboveDialogs == true)
                activeDropdown.Popup.EmitDraws(list, getTextureSize, cachedResolveFontDelegate, fullClip);
            tooltip.Draw(list, mouseOverElement, activeDropdown == null ? ActiveTooltipText : null, lastMouseX, lastMouseY, viewportWidth, viewportHeight, getTextureSize, cachedResolveFontDelegate, fullClip);
        }

        private void DrawDraggedSpellOverlay(UiDrawList list, UiRect fullClip)
        {
            if (!activeSpellDrag.HasValue)
                return;

            var drag = activeSpellDrag.Value;
            var size = ItemIconComposite.IconSize;
            var dest = new UiRect(lastMouseX - size / 2, lastMouseY - size / 2, size, size);
            var iconId = ResolveSpellIcon(drag.SpellId, drag.IconId);
            if (iconId != 0)
                list.AddImage(iconId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White.WithAlpha(0.92f), fullClip);
            else
                list.AddSolid(dest, new UiColor(58, 48, 96, 225), fullClip);
        }

        private void DrawDraggedItemOverlay(UiDrawList list, UiRect fullClip)
        {
            if (!activeItemDrag.HasValue)
                return;

            var drag = activeItemDrag.Value;
            var iconId = ResolveIcon(drag.Item.Icon with { ForDrag = true });
            var size = ItemIconComposite.IconSize;
            var dest = new UiRect(lastMouseX - size / 2, lastMouseY - size / 2, size, size);
            if (iconId != 0)
                list.AddImage(iconId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White.WithAlpha(0.92f), fullClip);
            else
                list.AddSolid(dest, new UiColor(64, 72, 92, 220), fullClip);
        }

        // retail: gmSmartBoxUI::UpdateFPSMeter
        private void SyncFramerateDisplay()
        {
            if (framerateEl == null)
                return;

            framerateEl.Visible = ShowFramerateDisplay;
            if (ShowFramerateDisplay)
                framerateEl.Text = UiElement.FormatStringTableText(0x23000001u, 0x0DCFFF73u, new[] { CurrentFps.ToString("F2", CultureInfo.InvariantCulture), DegradeBias.ToString("F2", CultureInfo.InvariantCulture) }, string.Empty);
        }

        private void MountFramerateDisplay()
        {
            framerateEl = UiElement.FromLayoutChild(0x2100000Fu, 0x10000047u);
            if (framerateEl == null)
                return;

            framerateEl.ZLevel = WorldViewZLevel;
            framerateEl.Visible = false;
            root.AddChild(framerateEl);
        }

        public UiElement RootElement => root;

        public UiElement FindElement(uint elementId) => root.FindById(elementId);

        private void SyncLiveElements()
        {
            SyncVitalsElements();
            SyncScreenNotices();
            SyncFramerateDisplay();
            if (radarCoords != null)
                radarCoords.Text = CoordinatesText;
            SyncChatElements();
            SyncToolbarElements();
            SyncCombatAndIndicatorElements();
            SyncGroundContainerElements();
            SyncDockElements();
            SyncExamineElements();
            SyncTradeElements();
            CustomSync?.Invoke(this);
        }

        private uint ResolveIcon(ItemIconSpec spec) =>
            currentIconResolver != null ? currentIconResolver(spec) : spec.IconId;

        private void SyncButtonSelected(UiElement el, bool selected)
        {
            if (el == null || ReferenceEquals(pressedElement, el))
                return;

            if (el.HasState(UiElement.StateTabSelected) || el.HasState(UiElement.StateTabUnselected))
            {
                var tabState = selected ? UiElement.StateTabSelected : UiElement.StateTabUnselected;
                if (el.HasState(tabState))
                    el.SetState(tabState);
                return;
            }

            var state = selected ? UiElement.StateSelected : UiElement.StateNormal;
            if (el.HasState(state))
                el.SetState(state);
        }

        private static void BindScroll(UiElement listEl, UiElement scrollEl, ScrollState scroll)
        {
            // retail: UIElement_Scrollable::ListenToElementMessage, the wheel needs a vertical scrollbar
            if (listEl != null && scrollEl?.ScrollbarIsHorizontal != true)
                listEl.Scrolled = (_, delta) => scroll.StepBy(-delta);
            scrollEl?.BindScrollbar(scroll);
        }

        private static void SyncScroll(ScrollState scroll, UiElement scrollEl, int contentSize, int step, int viewSize)
        {
            scroll.Measure(contentSize, step, viewSize);
            scrollEl?.SyncScrollbar(scroll);
        }

        // retail: UIElement_ListBox, a copy of the list's row template per entry and the selected one in state 6
        internal static void SyncListRows<T>(UiElement listEl, UiElement scrollEl, ScrollState scroll, IReadOnlyList<T> entries,
            Predicate<T> isSelected, Action<UiElement, T> fill)
        {
            SyncListRows(listEl, scrollEl, scroll, entries, _ => 0, isSelected, fill);
        }

        // For a list whose entries take different templates, all of one height.
        internal static void SyncListRows<T>(UiElement listEl, UiElement scrollEl, ScrollState scroll, IReadOnlyList<T> entries,
            Func<T, int> templateOf, Predicate<T> isSelected, Action<UiElement, T> fill)
        {
            if (listEl == null)
                return;

            if (listEl.Children.Count > entries.Count)
                listEl.Children.RemoveRange(entries.Count, listEl.Children.Count - entries.Count);
            for (var i = 0; i < entries.Count; i++)
            {
                var template = templateOf(entries[i]);
                if (i < listEl.Children.Count && listEl.Children[i].ElementId == listEl.RowTemplate(template).ElementId)
                    continue;
                var row = CreateListRow(listEl, template);
                if (row == null)
                    return;
                if (i < listEl.Children.Count)
                    listEl.ReplaceChild(i, row);
                else
                    listEl.AddChild(row);
            }

            var rowHeight = entries.Count > 0 ? listEl.Children[0].AuthoredHeight : 0;
            SyncScroll(scroll, scrollEl, entries.Count * rowHeight, rowHeight, listEl.AuthoredHeight);
            for (var i = 0; i < entries.Count; i++)
            {
                var row = listEl.Children[i];
                row.AuthoredY = i * rowHeight - scroll.Offset;
                // rows out of view are filled when they scroll into it, and cost nothing while hidden
                row.Visible = row.AuthoredY + rowHeight > 0 && row.AuthoredY < listEl.AuthoredHeight;
                if (!row.Visible)
                    continue;
                row.SetState(isSelected(entries[i]) ? UiElement.StateSelected : row.HasState(UiElement.StateNormal) ? UiElement.StateNormal : 0u);
                fill(row, entries[i]);
            }
        }

        // A copy of one of the list's row templates, placed by the list's owner rather than by anchors.
        private static UiElement CreateListRow(UiElement listEl, int template)
        {
            var (layoutId, rowId) = listEl.RowTemplate(template);
            var row = UiElement.FromLayoutElement(layoutId, rowId);
            if (row != null)
                row.LeftEdge = row.TopEdge = row.RightEdge = row.BottomEdge = 0;
            return row;
        }

        internal static int ListRowAt(UiElement listEl, int x, int y)
            => listEl != null && listEl.Bounds.Contains(x, y) ? listEl.Children.FindIndex(r => r.Visible && r.Bounds.Contains(x, y)) : -1;

        // The row under a point of a list on one of the dock's pages, or -1.
        private int DockRowAt(HudPanelTab tab, UiElement pageEl, UiElement listEl, int x, int y)
        {
            return ShowPanelsDock && ActiveTab == tab && pageEl?.Visible == true ? ListRowAt(listEl, x, y) : -1;
        }

        internal static void SetChildText(UiElement row, uint elementId, string text)
        {
            if (row.FindById(elementId) is { } child)
                child.Text = text;
        }

        private void SyncButtonEnabled(UiElement btn, bool enabled)
        {
            if (btn == null || ReferenceEquals(pressedElement, btn))
                return;

            var state = enabled ? UiElement.StateNormal : UiElement.StateDisabled;
            if (btn.HasState(state))
                btn.SetState(state);
        }
    }
}
