using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using Mag_ACClient.Assets;
using Mag_ACClient.Core;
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
        public const uint LayoutEnvironment = 0x2100006Du;
        public const uint LayoutFloatyChat = 0x2100005Bu;
        public const uint LayoutVendor = 0x21000012u;
        public const uint LayoutInventory = 0x21000022u;
        public const uint LayoutPaperdoll = 0x21000024u;
        public const uint LayoutSpellbook = 0x21000032u;
        public const uint LayoutKeyboard = 0x21000009u;
        public const uint LayoutHouse = 0x21000025u;
        public const uint LayoutMiniGame = 0x2100001Fu;
        public const uint DefaultFontId = 0x40000001u;

        internal const uint WorldViewId = 0x1000049Au;

        // the radar's number in the retail layout
        private const int RadarWindowNumber = 14;
        private const uint FramerateDisplayId = 0x10000047u;
        private const uint ScreenNoticeBoxId = 0x10000046u;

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
        // a button shown pressed by a press that doesn't click on release
        private UiElement heldElement;
        private uint heldSavedState;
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
        private UiElement tooltipOwner;
        // The dat's 3D view element, which shows the world's tooltips.
        private UiElement worldViewEl;
        private double hudElapsedSeconds;
        private readonly SliderDrag sliderDrag = new SliderDrag();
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
        /// <summary>A window of the retail layout was moved, sized, shown or hidden: its number there and what changed.</summary>
        public Action<int, GameplayWindow> WindowChanged { get; set; }
        public int BurdenPercent { get; set; }
        public string CoordinatesText { get; set; } = "42.1N,33.6E";
        // retail: the display modes from 800x600 up; the fixed list stands in without a monitor
        public string[] DisplayResolutions { get; set; }
        public bool ShowFramerateDisplay { get; set; }
        public float CurrentFps { get; private set; }
        public float DegradeBias { get; set; }
        private UiElement framerateEl;
        private readonly float[] lastFrameTimes = new float[20];
        private int nextFrameTime;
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
                MouseVisible = false,
                MediaSound = (tableOrWaveId, soundType) => UiSoundTriggered?.Invoke(tableOrWaveId, soundType)
            };
            windows = new HudWindowManager(root);

            if (loadRetailLayouts)
                RetailLayoutsLoaded = TryMountRetailHud();
        }

        private bool TryMountRetailHud()
        {
            var vitals = UiElement.FromLayoutChild(LayoutMainHud, VitalsRootId);
            var radar = UiElement.FromLayoutChild(LayoutMainHud, RadarRootId);
            var chat = UiElement.FromLayoutChild(LayoutMainHud, ChatRootId);
            var toolbar = UiElement.FromLayoutChild(LayoutMainHud, ToolbarRootId);
            if (vitals == null && radar == null && chat == null && toolbar == null)
                return false;

            MountWorldView();
            MountVitals(vitals);
            MountRadar(radar);
            MountChat(chat);
            MountFloatingChatWindows();
            MountToolbar(toolbar);
            MountPanelsDock();
            MountEnvironmentPanel();
            MountCombatBar();
            MountPowerBar();
            MountFramerateDisplay();
            MountScreenNotices();
            MountIndicators();
            MountExaminePanel();
            MountKeyboardModal();
            MountBarberPage();

            return true;
        }

        // retail: the view's frame, the framerate display, the screen notices and the barber page are parts of the 3D view, under every window
        private void MountWorldView()
        {
            worldViewEl = UiElement.FromLayoutChild(LayoutMainHud, WorldViewId);
            if (worldViewEl == null)
                return;

            // The view's other parts are unused here, and one repeats the power bar's element ids.
            worldViewEl.Children.RemoveAll(child => child.Type != UiElement.ResizeBarElementType
                && child.ElementId is not (FramerateDisplayId or ScreenNoticeBoxId or BarberRootId));
            // the view itself takes no mouse, so a click inside its frame reaches the world
            worldViewEl.MouseVisible = false;
            foreach (var child in worldViewEl.Children)
                if (child.ElementId != BarberRootId && child.Type != UiElement.ResizeBarElementType)
                    PassMouseThrough(child);
            worldViewEl.ApplyFloatyLockState(LockUi);
            root.AddChild(worldViewEl);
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
            // retail: SceneTool::UpdateFPSCounter, the 20 frames before this one
            var frameSeconds = 0.0;
            foreach (var frameTime in lastFrameTimes)
                frameSeconds += frameTime;
            CurrentFps = frameSeconds > 0.0002 ? (float)(20.0 / frameSeconds) : 0f;
            lastFrameTimes[nextFrameTime] = (float)dt;
            nextFrameTime = (nextFrameTime + 1) % lastFrameTimes.Length;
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
                    if (hudRepeatElement.Visible && hudRepeatElement.Enabled
                        && (hudRepeatElement.StateId != UiElement.StateDisabled || hudRepeatElement.ButtonClickWhenDisabled)
                        && hudRepeatElement.Bounds.Contains(lastMouseX, lastMouseY))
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
                // a line from the layout is ended by its media instead
                if (screenNotices[i].Row == null)
                    screenNotices[i].RemainingSeconds -= dt;
                if (screenNotices[i].RemainingSeconds <= 0.0)
                    RemoveScreenNotice(screenNotices[i]);
            }

            if (windows.IsMovingOrSizing || hudScrollbarDrag.IsActive || pressedElement != null || activeSpellDrag.HasValue || dialogs.FindAt(lastMouseX, lastMouseY) != null || Help.Contains(lastMouseX, lastMouseY) || !ShowTooltips)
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
                tooltipOwner = worldViewEl;
                return;
            }

            hoverIdleSeconds += dt;
            // retail: only the element right under the mouse is asked for a tooltip
            var over = ItemSlotOf(mouseOverElement);
            var tipElement = over != null && over.TooltipEnabled && !string.IsNullOrEmpty(over.EffectiveTooltipText) ? over : null;
            var dynamicText = ResolveDynamicTooltip(lastMouseX, lastMouseY, out var dynamicOwner);
            var tipText = dynamicText ?? (tipElement != null ? tipElement.EffectiveTooltipText : hoveredElement == null ? WorldHoverTooltip : null);
            tooltipOwner = dynamicText != null ? dynamicOwner : tipElement ?? worldViewEl;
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

        // retail: the windows that the screen layout file names, with their numbers in the dat's layout (attribute 0x1000007E).
        // Only some of them store whether they show.
        private (string Tag, int Number, UiElement Panel, bool StoresVisibility)[] LayoutWindows() =>
        [
            ("<SBOX>", 16, worldViewEl, false),
            ("<CHAT>", HudOptionsState.ChatWindowNumbers[0], chatPanel, true),
            ("<FCH1>", HudOptionsState.ChatWindowNumbers[1], floatingChatPanels[0], true),
            ("<FCH2>", HudOptionsState.ChatWindowNumbers[2], floatingChatPanels[1], true),
            ("<FCH3>", HudOptionsState.ChatWindowNumbers[3], floatingChatPanels[2], true),
            ("<FCH4>", HudOptionsState.ChatWindowNumbers[4], floatingChatPanels[3], true),
            ("<EXAM>", 7, examinePanel, false),
            ("<VITS>", 11, vitalsPanel, false),
            ("<SVIT>", 17, sideVitalsPanel, false),
            ("<ENVP>", 6, envPanel, false),
            ("<PANS>", 9, dockPanel, false),
            ("<TBAR>", 10, toolbarPanel, true),
            ("<INDI>", 12, indicatorsPanel, true),
            ("<PBAR>", 13, powerBarPanel, true),
            ("<COMB>", 15, combPanel, false),
            ("<RADA>", RadarWindowNumber, radarPanel, false)
        ];

        private UiRect WindowRect(UiElement panel)
        {
            // Resolve hidden panels against the current viewport so edge-anchored docks do not give raw 800x600 coordinates.
            var rect = panel.Visible && panel.Bounds.Width > 0 && panel.Bounds.Height > 0
                ? panel.Bounds
                : UiAnchor.Resolve(
                    panel.AuthoredX, panel.AuthoredY, panel.AuthoredWidth, panel.AuthoredHeight,
                    panel.LeftEdge, panel.TopEdge, panel.RightEdge, panel.BottomEdge,
                    800, 600, viewportWidth, viewportHeight);
            var (width, height) = panel.ClampSize(rect.Width, rect.Height);
            rect = new UiRect(rect.X, rect.Y, width, height);
            if (ReferenceEquals(panel, chatPanel) && chatMaximized)
                rect = new UiRect(rect.X, chatSavedY, rect.Width, chatSavedHeight > 0 ? chatSavedHeight : rect.Height);
            return rect;
        }

        public void ReportPlaces()
        {
            foreach (var (_, _, panel, _) in LayoutWindows())
                if (panel != null)
                    ReportPlace(panel);
        }

        private void ReportPlace(UiElement panel)
        {
            // retail: gmFloatyMainChatUI::MoveTo and ResizeTo store nothing while the window is maximized
            if (ReferenceEquals(panel, chatPanel) && chatMaximized)
                return;

            if (FindLayoutWindow(panel) is not { } window)
                return;

            var rect = WindowRect(panel);
            // retail: the radar has a place only
            WindowChanged?.Invoke(window.Number, window.Number == RadarWindowNumber
                ? new GameplayWindow(rect.X, rect.Y)
                : new GameplayWindow(rect.X, rect.Y, rect.Width, rect.Height));
        }

        private void ReportVisibility(UiElement panel)
        {
            if (FindLayoutWindow(panel) is { StoresVisibility: true } window)
                WindowChanged?.Invoke(window.Number, new GameplayWindow(Visible: panel.Visible));
        }

        private (int Number, bool StoresVisibility)? FindLayoutWindow(UiElement panel)
        {
            foreach (var window in LayoutWindows())
                if (ReferenceEquals(window.Panel, panel))
                    return (window.Number, window.StoresVisibility);

            return null;
        }

        /// <summary>
        /// Shows, hides and places the windows as the character's gameplay options store them, by window number.
        /// retail: gmFloatyChatUI::UpdateFromPlayerModule, and its like in the other windows
        /// </summary>
        /// <param name="places">Whether places and sizes are taken too, which they aren't when the screen layout file set them or the resolution changed.</param>
        public bool ApplyStoredWindows(Func<int, GameplayWindow> storedWindow, bool places)
        {
            var anyStored = false;
            foreach (var (_, number, panel, storesVisibility) in LayoutWindows())
            {
                if (panel == null)
                    continue;

                var stored = storedWindow(number);
                anyStored |= stored is { X: not null, Y: not null } or { Width: not null, Height: not null };
                if (places)
                {
                    var hasPlace = stored is { X: not null, Y: not null };
                    var hasSize = stored is { Width: not null, Height: not null };
                    if (hasPlace || hasSize)
                    {
                        var rect = WindowRect(panel);
                        if (ReferenceEquals(panel, chatPanel))
                            chatMaximized = false;
                        windows.Place(panel, hasPlace ? stored.X.Value : rect.X, hasPlace ? stored.Y.Value : rect.Y,
                            hasSize ? stored.Width.Value : 0, hasSize ? stored.Height.Value : 0, viewportWidth, viewportHeight);
                    }
                }

                if (stored.Visible is { } visible && storesVisibility)
                    panel.Visible = visible;
            }

            Layout(viewportWidth, viewportHeight);
            return anyStored;
        }

        /// <summary>
        /// Formats panel positions and sizes in retail gmGamePlayUI::SaveScreenLayout format.
        /// </summary>
        public string FormatScreenLayout()
        {
            var sb = new StringBuilder();
            foreach (var (tag, _, panel, _) in LayoutWindows())
            {
                if (panel == null)
                    continue;

                var rect = WindowRect(panel);
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{tag} X:{rect.X} Y: {rect.Y} W: {rect.Width} H: {rect.Height}"));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Applies panel rects from retail gmGamePlayUI::LoadScreenLayout text, returning how many known panels were updated.
        /// </summary>
        public int ApplyScreenLayout(string content)
        {
            if (string.IsNullOrWhiteSpace(content))
                return 0;

            var applied = new List<UiElement>();
            var byTag = LayoutWindows().ToDictionary(window => window.Tag, window => window.Panel);
            using var reader = new StringReader(content);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (!TryParseScreenLayoutLine(line, out var tag, out var x, out var y, out var w, out var h)
                    || !byTag.TryGetValue(tag, out var panel) || panel == null)
                    continue;

                if (ReferenceEquals(panel, chatPanel))
                    chatMaximized = false;
                windows.Place(panel, x, y, w, h, viewportWidth, viewportHeight);
                applied.Add(panel);
            }

            if (applied.Count > 0)
            {
                Layout(viewportWidth, viewportHeight);
                applied.ForEach(ReportPlace);
            }
            return applied.Count;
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

        public UiRect WorldView => worldViewEl?.Bounds ?? default;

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
            UI.TargetIndicator.Emit(list, TargetIndicator, worldViewEl?.Bounds ?? fullClip);
            root.EmitDraws(list, getTextureSize, cachedResolveFontDelegate, fullClip);

            CustomOverlayDraw?.Invoke(list, overlayFont, fullClip);
            if (activeSpellDrag.HasValue)
                DrawDraggedSpellOverlay(list, fullClip);
            else if (activeItemDrag.HasValue)
                DrawDraggedItemOverlay(list, fullClip);

            foreach (var dialog in dialogs.Open)
                dialog.Host.Draw(list, viewportWidth, viewportHeight, getTextureSize, cachedResolveFontDelegate, fullClip);
            Help.Draw(list, viewportWidth, viewportHeight, getTextureSize, cachedResolveFontDelegate, fullClip);
            if (activeDropdown?.AboveDialogs == true)
                activeDropdown.Popup.EmitDraws(list, getTextureSize, cachedResolveFontDelegate, fullClip);
            tooltip.Draw(list, tooltipOwner, activeDropdown == null ? ActiveTooltipText : null, lastMouseX, lastMouseY, viewportWidth, viewportHeight, getTextureSize, cachedResolveFontDelegate, fullClip);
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
            framerateEl = worldViewEl?.FindById(FramerateDisplayId);
            if (framerateEl == null)
                return;

            framerateEl.Visible = false;
        }

        private static void PassMouseThrough(UiElement element)
        {
            element.MouseVisible = false;
            foreach (var child in element.Children)
                PassMouseThrough(child);
        }

        public UiElement RootElement => root;
        public IEnumerable<UiElement> PopupRoots => dialogs.Open.Select(dialog => dialog.Host.RootElement).Append(Help.RootElement);

        public UiElement FindElement(uint elementId) => root.FindById(elementId);

        private void SyncLiveElements()
        {
            SyncVitalsElements();
            SyncScreenNotices();
            SyncFramerateDisplay();
            if (radarCoords != null)
                radarCoords.Text = CoordinatesText;
            // retail: a layout may have the two halves in fields of their own
            if (radarCoordsX != null || radarCoordsY != null)
            {
                var halves = CoordinatesText.Split(',', 2);
                if (radarCoordsY != null)
                    radarCoordsY.Text = halves[0];
                if (radarCoordsX != null)
                    radarCoordsX.Text = halves.Length > 1 ? halves[1] : string.Empty;
            }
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
            if (el == null || ReferenceEquals(pressedElement, el) || ReferenceEquals(heldElement, el) || ReferenceEquals(pressedAttackButton, el))
                return;

            if (el.HasState(UiElement.StateTabSelected) || el.HasState(UiElement.StateTabUnselected))
            {
                var tabState = selected ? UiElement.StateTabSelected : UiElement.StateTabUnselected;
                if (el.HasState(tabState))
                    el.SetState(tabState);
                return;
            }

            SyncButtonState(el, selected ? UiElement.StateSelected : UiElement.StateNormal);
        }

        // retail: UIElement_Button::UpdateState_ works the state out from its disabled, selected, pressed and hover flags, so a sync keeps the last two
        private void SyncButtonState(UiElement el, uint state)
        {
            // disabled shows even on a held button
            if (el == null || ((ReferenceEquals(pressedElement, el) || ReferenceEquals(heldElement, el)) && state != UiElement.StateDisabled) || ReferenceEquals(pressedAttackButton, el) || !el.HasState(state))
                return;

            if (ReferenceEquals(hoveredElement, el))
            {
                var hover = HoverStateOf(state);
                hasHoveredSavedState = hover != state && el.HasState(hover);
                if (hasHoveredSavedState)
                {
                    hoveredSavedState = state;
                    state = hover;
                }
            }
            el.SetState(state);
        }

        private static uint HoverStateOf(uint state) => state switch
        {
            0u or UiElement.StateNormal => UiElement.StateHover,
            UiElement.StateSelected => UiElement.StateSelectedHover,
            _ => state,
        };

        private static void BindScroll(UiElement listEl, UiElement scrollEl, ScrollState scroll)
        {
            // unlike retail, which wheels only a list with a vertical scrollbar (UIElement_Scrollable::ListenToElementMessage)
            if (listEl != null)
            {
                listEl.Scrolled = (_, delta) => scroll.StepBy(-delta);
                // the bar of a sideways list is beside it, not inside it
                if (scrollEl?.ScrollbarIsHorizontal == true)
                    scrollEl.Scrolled = listEl.Scrolled;
            }
            scrollEl?.BindScrollbar(scroll);
            // a text measures itself as it is drawn, and hands the result to its bar there
            if (listEl != null && scroll == listEl.TextScroll)
                listEl.TextScrollbar = scrollEl;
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
                var state = isSelected(entries[i]) ? UiElement.StateSelected : row.HasState(UiElement.StateNormal) ? UiElement.StateNormal : 0u;
                if (row.StateId != HoverStateOf(state))
                    row.SetState(state);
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
            SyncButtonState(btn, enabled ? UiElement.StateNormal : UiElement.StateDisabled);
        }
    }
}
