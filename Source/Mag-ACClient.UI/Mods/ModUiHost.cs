using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.IO;
using System.Text.Json;

using Mag_ACClient.Assets;
using Mag_ACClient.Mods;
using Mag_ACClient.Mods.UI;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Native AC-styled Mod UI &amp; VVS-style <c>ModBar</c> host living in <c>Mag-ACClient.UI</c>.
    /// Strictly dormant (zero quads, zero input interception) whenever no mod registers windows, overlays, or bar entries.
    /// </summary>
    public sealed partial class ModUiHost
    {
        public const string LayoutFileName = "mod-ui-layout.json";
        private const uint DefaultFontId = 0x40000001u;

        private static readonly JsonSerializerOptions LayoutJsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true
        };

        private sealed class SavedWindowBounds
        {
            public int X { get; set; }
            public int Y { get; set; }
            public int Width { get; set; }
            public int Height { get; set; }
        }

        private sealed class SavedUiLayout
        {
            // null until the bar is moved: it then sits at its default place
            public int? BarX { get; set; }
            public int? BarY { get; set; }
            public ModBarOrientation BarOrientation { get; set; } = ModBarOrientation.Horizontal;
            public float BarOpacity { get; set; } = 0.94f;
            public Dictionary<string, bool> PinnedEntries { get; set; } = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, SavedWindowBounds> Windows { get; set; } = new Dictionary<string, SavedWindowBounds>(StringComparer.OrdinalIgnoreCase);
        }

        internal sealed class ManagedWindow : IModWindow
        {
            private readonly ModUiHost host;
            private readonly int defaultX;
            private readonly int defaultY;
            private readonly int defaultW;
            private readonly int defaultH;
            private bool visible;
            private bool disposed;

            public ManagedWindow(ModUiHost host, string modId, ModWindowOptions opts)
            {
                this.host = host;
                ModId = modId;
                WindowId = string.IsNullOrWhiteSpace(opts.WindowId) ? "main" : opts.WindowId.Trim();
                Title = opts.Title ?? WindowId;
                defaultX = opts.X;
                defaultY = opts.Y;
                defaultW = Math.Max(opts.MinWidth, opts.Width);
                defaultH = Math.Max(opts.MinHeight, opts.Height);
                X = defaultX;
                Y = defaultY;
                Width = defaultW;
                Height = defaultH;
                MinWidth = Math.Max(120, opts.MinWidth);
                MinHeight = Math.Max(80, opts.MinHeight);
                Resizable = opts.Resizable;
                Draggable = opts.Draggable;
                Closable = opts.Closable;
                ShowInPregame = opts.ShowInPregame;
                ActiveOpacity = Math.Clamp(opts.ActiveOpacity, 0.2f, 1f);
                InactiveOpacity = Math.Clamp(opts.InactiveOpacity, 0.2f, 1f);
                visible = opts.Visible;
            }

            public string ModId { get; }
            public string WindowId { get; }
            public string LayoutKey => $"{ModId}:{WindowId}";
            public string Title { get; set; }
            public int X { get; set; }
            public int Y { get; set; }
            public int Width { get; set; }
            public int Height { get; set; }
            public int MinWidth { get; }
            public int MinHeight { get; }
            public bool Resizable { get; }
            public bool Draggable { get; }
            public bool Closable { get; }
            public bool ShowInPregame { get; set; }
            public float ActiveOpacity { get; set; }
            public float InactiveOpacity { get; set; }
            public ModControl Content { get; set; }
            public IModBarEntry BarEntry { get; internal set; }

            // the game elements it is drawn with, made when first shown
            internal UiElement Element { get; set; }
            internal UiElement TitleElement { get; set; }
            internal UiElement CloseElement { get; set; }
            internal UiElement ContentElement { get; set; }

            public bool Visible
            {
                get => visible;
                set
                {
                    if (visible == value)
                        return;
                    visible = value;
                    if (visible)
                        host.BringWindowToFront(this);
                    SyncBarState();
                    VisibleChanged?.Invoke(visible);
                }
            }

            public event Action<bool> VisibleChanged;
            public event Action<ModRect> BoundsChanged;

            public void BringToFront() => host.BringWindowToFront(this);

            public void ResetPosition()
            {
                X = defaultX;
                Y = defaultY;
                Width = defaultW;
                Height = defaultH;
                RaiseBoundsChanged();
                host.SaveLayout();
            }

            internal void RaiseBoundsChanged() => BoundsChanged?.Invoke(new ModRect(X, Y, Width, Height));

            internal void SyncBarState()
            {
                if (BarEntry != null)
                    BarEntry.IsActive = visible;
            }

            public void Dispose()
            {
                if (disposed)
                    return;
                disposed = true;
                BarEntry?.Dispose();
                BarEntry = null;
                host.RemoveWindow(this);
            }
        }

        internal sealed class ManagedHudOverlay : IModHudOverlay
        {
            private readonly ModUiHost host;
            private bool visible;
            private bool disposed;

            public ManagedHudOverlay(ModUiHost host, string modId, ModHudOverlayOptions opts)
            {
                this.host = host;
                ModId = modId;
                OverlayId = string.IsNullOrWhiteSpace(opts.OverlayId) ? "hud" : opts.OverlayId.Trim();
                X = opts.X;
                Y = opts.Y;
                Width = Math.Max(16, opts.Width);
                Height = Math.Max(16, opts.Height);
                visible = opts.Visible;
                ClickThrough = opts.ClickThrough;
                AllowCtrlDrag = opts.AllowCtrlDrag;
                ShowInPregame = opts.ShowInPregame;
                Opacity = Math.Clamp(opts.Opacity, 0.1f, 1f);
            }

            public string ModId { get; }
            public string OverlayId { get; }
            public string LayoutKey => $"{ModId}:hud:{OverlayId}";
            public int X { get; set; }
            public int Y { get; set; }
            public int Width { get; set; }
            public int Height { get; set; }
            public bool ClickThrough { get; set; }
            public bool AllowCtrlDrag { get; set; }
            public bool ShowInPregame { get; set; }
            public float Opacity { get; set; }
            public ModControl Content { get; set; }
            internal UiElement Element { get; set; }

            public bool Visible
            {
                get => visible;
                set
                {
                    if (visible == value)
                        return;
                    visible = value;
                    VisibleChanged?.Invoke(visible);
                }
            }

            public event Action<bool> VisibleChanged;
            public event Action<ModRect> BoundsChanged;

            internal void RaiseBoundsChanged() => BoundsChanged?.Invoke(new ModRect(X, Y, Width, Height));

            public void Dispose()
            {
                if (disposed)
                    return;
                disposed = true;
                host.RemoveOverlay(this);
            }
        }

        internal sealed class ManagedBarEntry : IModBarEntry
        {
            private readonly ModUiHost host;
            private bool disposed;

            public ManagedBarEntry(ModUiHost host, string modId, ModBarEntryOptions opts)
            {
                this.host = host;
                ModId = modId;
                GroupId = string.IsNullOrWhiteSpace(opts.GroupId) ? modId : opts.GroupId.Trim();
                EntryId = string.IsNullOrWhiteSpace(opts.EntryId) ? "main" : opts.EntryId.Trim();
                Title = opts.Title ?? EntryId;
                Tooltip = string.IsNullOrWhiteSpace(opts.Tooltip) ? Title : opts.Tooltip;
                IconTextureId = opts.IconTextureId;
                IconTexture = opts.IconTexture;
                IsActive = opts.IsActive;
                Order = opts.Order;
                ShowInPregame = opts.ShowInPregame;
                PinnedToBar = true;
                OnClick = opts.OnClick;
            }

            public string ModId { get; }
            public string GroupId { get; }
            public string EntryId { get; }
            public string FullKey => $"{ModId}:{EntryId}";
            public string Title { get; set; }
            public string Tooltip { get; set; }
            public uint IconTextureId { get; set; }
            public ModTextureHandle IconTexture { get; set; }
            internal uint EffectiveIconTextureId => IconTexture is { IsValid: true } ? IconTexture.TextureId : IconTextureId;
            public bool IsActive { get; set; }
            public int Order { get; }
            public bool PinnedToBar { get; set; }
            public bool ShowInPregame { get; set; }
            public Action OnClick { get; }

            public void Dispose()
            {
                if (disposed)
                    return;
                disposed = true;
                host.RemoveBarEntry(this);
            }
        }

        private readonly List<ManagedWindow> windows = new List<ManagedWindow>();
        private readonly List<ManagedHudOverlay> overlays = new List<ManagedHudOverlay>();
        private readonly List<ManagedBarEntry> barEntries = new List<ManagedBarEntry>();
        private readonly List<ModSettingsHostInfo> settingsHosts = new List<ModSettingsHostInfo>();
        private readonly Dictionary<uint, UiFont> fontCache = new Dictionary<uint, UiFont>();

        private readonly string layoutPath;
        private readonly bool persistLayout;
        private SavedUiLayout savedLayout = new SavedUiLayout();

        private ManagedWindow activeWindow;

        private ModTextBox focusedTextBox;
        private string activeTooltip;

        private const long TooltipLifetimeMs = 10000;
        private readonly RetailTooltip tooltip = new RetailTooltip();
        // the box the game's buttons use
        private readonly UiElement tooltipOwner = new UiElement { TooltipLayoutId = RetailTooltip.LayoutTooltips, TooltipRootId = 0x10000487u };
        private string pendingTooltip;
        private long? tooltipShownAt;
        private long mouseRestingSince;
        private bool mouseHeld;
        private long lastDrawTicks;

        /// <summary>
        /// The player's tooltip options.
        /// </summary>
        public double TooltipDelay { get; set; } = 0.25;
        public bool ShowTooltips { get; set; } = true;

        private int lastMouseX;
        private int lastMouseY;
        private int viewportWidth = 1280;
        private int viewportHeight = 720;
        private ClientPhase currentPhase = ClientPhase.Pregame;
        private Func<uint, UiFont> activeFontResolver;
        private Func<uint, (int Width, int Height)> activeTextureSize;

        /// <summary>
        /// Bound to retail <see cref="HudController.LockUi"/> in-world so the single Radar UI Lock button locks/unlocks
        /// game panels, the ModBar, and all mod windows together (pregame screens remain unlocked).
        /// </summary>
        public bool UiLocked { get; set; } = true;

        private bool IsLayoutLocked => currentPhase == ClientPhase.InWorld && UiLocked;

        /// <summary>
        /// Receives what a canvas's draw handler threw, so that it costs that canvas a frame and not the client.
        /// The returned action is called once the canvas draws again.
        /// </summary>
        public Func<string, Exception, bool, Action> HandlerFaulted { get; set; }

        // weak: a canvas's handlers point into its mod, which must stay collectible once unloaded
        private readonly ConditionalWeakTable<ModCanvas, Action> faultedCanvases = new ConditionalWeakTable<ModCanvas, Action>();

        private void DrawModCanvas(ModCanvas canvas, ModCanvas2DAdapter adapter)
        {
            try
            {
                canvas.RaiseDraw(adapter);
                if (faultedCanvases.TryGetValue(canvas, out var recovered))
                {
                    faultedCanvases.Remove(canvas);
                    recovered?.Invoke();
                }
            }
            catch (Exception ex) when (HandlerFaulted != null)
            {
                faultedCanvases.AddOrUpdate(canvas, HandlerFaulted("CanvasDraw", ex, true));
            }
        }

        public ModUiHost(string layoutFilePath = null, bool enablePersistence = true)
        {
            confirm.UiSoundTriggered = (tableOrWaveId, soundType) => UiSoundTriggered?.Invoke(tableOrWaveId, soundType);
            root.MediaSound = (tableOrWaveId, soundType) => UiSoundTriggered?.Invoke(tableOrWaveId, soundType);
            windowManager = new HudWindowManager(root);
            persistLayout = enablePersistence;
            layoutPath = layoutFilePath ?? Path.Combine(ClientPaths.UserDataDirectory, LayoutFileName);
            LoadLayout();
        }

        /// <summary>
        /// True when no mod has registered any window, overlay, bar entry, or popup — guarantees zero overhead for pure EoR.
        /// </summary>
        public bool IsDormant => windows.Count == 0 && overlays.Count == 0 && barEntries.Count == 0 && popup == null && confirms.Count == 0;

        public bool HasTextInputFocus => !IsDormant && focusedTextBox != null && focusedTextBox.Visible && focusedTextBox.Enabled;

        public Func<string> ClipboardGetter { get; set; }
        public Action<string> ClipboardSetter { get; set; }
        public bool ShowPregameModsButton { get; set; } = true;
        public bool PregameModsButtonInteractive { get; set; } = true;
        public UiRect? PregameModsButtonRect { get; set; }

        public IModWindow CreateWindow(string modId, ModWindowOptions options)
        {
            options ??= new ModWindowOptions();
            var win = new ManagedWindow(this, modId, options);
            if (savedLayout.Windows.TryGetValue(win.LayoutKey, out var saved))
            {
                win.X = saved.X;
                win.Y = saved.Y;
                if (win.Resizable)
                {
                    win.Width = Math.Max(win.MinWidth, saved.Width);
                    win.Height = Math.Max(win.MinHeight, saved.Height);
                }
            }

            windows.Add(win);
            if (win.Visible)
                activeWindow = win;

            if (options.AutoBindBarEntry)
            {
                win.BarEntry = RegisterBarEntry(modId, new ModBarEntryOptions
                {
                    EntryId = win.WindowId,
                    GroupId = modId,
                    Title = win.Title,
                    Tooltip = options.BarTooltip ?? win.Title,
                    IconTextureId = options.BarIconTextureId,
                    IconTexture = options.BarIconTexture,
                    IsActive = win.Visible,
                    ShowInPregame = win.ShowInPregame,
                    OnClick = () => win.Visible = !win.Visible
                });
            }

            return win;
        }

        public IModHudOverlay CreateHudOverlay(string modId, ModHudOverlayOptions options)
        {
            options ??= new ModHudOverlayOptions();
            var ov = new ManagedHudOverlay(this, modId, options);
            if (savedLayout.Windows.TryGetValue(ov.LayoutKey, out var saved))
            {
                ov.X = saved.X;
                ov.Y = saved.Y;
            }
            overlays.Add(ov);
            return ov;
        }

        public IDisposable RegisterSettingsHost(string modId, string displayName, Func<ModControl> factory)
        {
            if (string.IsNullOrWhiteSpace(modId) || factory == null)
                return new CallbackDisposable(null);

            var info = new ModSettingsHostInfo
            {
                ModId = modId,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? modId : displayName,
                CreateSettingsView = factory
            };
            settingsHosts.Add(info);
            return new CallbackDisposable(() => settingsHosts.Remove(info));
        }

        public IReadOnlyList<ModSettingsHostInfo> GetRegisteredSettingsHosts() => settingsHosts.ToArray();

        public void ResetAllWindowPositions()
        {
            for (var i = 0; i < windows.Count; i++)
                windows[i].ResetPosition();
            ResetBarPosition();
        }

        public void UnregisterAllForMod(string modId)
        {
            if (string.IsNullOrWhiteSpace(modId))
                return;

            for (var i = windows.Count - 1; i >= 0; i--)
                if (string.Equals(windows[i].ModId, modId, StringComparison.OrdinalIgnoreCase))
                    windows[i].Dispose();

            for (var i = overlays.Count - 1; i >= 0; i--)
                if (string.Equals(overlays[i].ModId, modId, StringComparison.OrdinalIgnoreCase))
                    overlays[i].Dispose();

            for (var i = barEntries.Count - 1; i >= 0; i--)
                if (string.Equals(barEntries[i].ModId, modId, StringComparison.OrdinalIgnoreCase))
                    barEntries[i].Dispose();

            settingsHosts.RemoveAll(s => string.Equals(s.ModId, modId, StringComparison.OrdinalIgnoreCase));
            // a context menu's entries can be the mod's, and nothing lays the screen out again once no mod UI is left
            this.root.Children.Remove(popup?.Dropdown.Popup);
            popup = null;
            DropConfirms(modId);
        }

        public void BuildDrawList(
            UiDrawList list,
            Func<uint, (int Width, int Height)> getTextureSize,
            Func<uint, UiFont> fontResolver,
            int vpWidth,
            int vpHeight,
            ClientPhase phase)
        {
            viewportWidth = vpWidth;
            viewportHeight = vpHeight;
            // The login portal space shows the mod interface, as the portal space of a later teleport does.
            if (phase == ClientPhase.EnteringWorld)
                phase = ClientPhase.InWorld;
            currentPhase = phase;
            if (IsDormant || list == null || vpWidth <= 0 || vpHeight <= 0)
                return;

            // Hide all mod chrome during logoff.
            if (phase == ClientPhase.LoggingOut)
                return;

            UiFont ResolveFont(uint id)
            {
                var actualId = id != 0 ? id : DefaultFontId;
                if (fontResolver != null)
                {
                    var f = fontResolver(actualId);
                    if (f != null)
                        return f;
                }
                if (fontCache.TryGetValue(actualId, out var cached))
                    return cached;
                if (getTextureSize == null)
                    return null;
                try
                {
                    var loaded = UiFont.LoadFromDat(actualId, getTextureSize);
                    if (loaded != null)
                        fontCache[actualId] = loaded;
                    return loaded;
                }
                catch
                {
                    return null;
                }
            }

            activeFontResolver = ResolveFont;
            activeTextureSize = getTextureSize;
            UpdateRepeat();
            var screenClip = new UiRect(0, 0, vpWidth, vpHeight);

            ArrangeViews();
            var now = Environment.TickCount64;
            if (lastDrawTicks != 0)
            {
                root.UpdateAnimations((now - lastDrawTicks) / 1000.0);
                confirm.UpdateAnimations((now - lastDrawTicks) / 1000.0);
            }
            lastDrawTicks = now;
            var hovered = confirm.IsOpen ? null : HitTestViews(lastMouseX, lastMouseY);
            SyncLooks(hovered);
            root.EmitDraws(list, getTextureSize ?? (_ => (0, 0)), ResolveFont, screenClip);
            activeTooltip = null;
            for (var cur = hovered; cur != null && activeTooltip == null; cur = cur.Parent)
                if (cur.TooltipEnabled && !string.IsNullOrEmpty(cur.EffectiveTooltipText))
                    activeTooltip = cur.EffectiveTooltipText;

            confirm.Draw(list, vpWidth, vpHeight, getTextureSize ?? (_ => (0, 0)), ResolveFont, screenClip);
            DrawTooltip(list, getTextureSize, ResolveFont, screenClip);
        }

        private void BringWindowToFront(ManagedWindow win)
        {
            if (win == null)
                return;
            var idx = windows.IndexOf(win);
            if (idx >= 0 && idx < windows.Count - 1)
            {
                windows.RemoveAt(idx);
                windows.Add(win);
            }
            activeWindow = win;
        }

        private static bool IsControlWithin(ModControl candidate, ModControl root)
        {
            if (candidate == null || root == null)
                return false;
            for (var cur = candidate; cur != null; cur = cur.Parent)
                if (ReferenceEquals(cur, root))
                    return true;
            return false;
        }

        private void ClearInteractionStateForRoot(ModControl root)
        {
            if (root == null)
                return;
            if (IsControlWithin(focusedTextBox, root))
                focusedTextBox = null;
            if (IsControlWithin(editedBox, root))
                editedBox = null;
            if (IsControlWithin(draggingSlider, root))
                draggingSlider = null;
            if (IsControlWithin(capturedCanvas, root))
                capturedCanvas = null;
            if (IsControlWithin(selectingTextBox, root))
                selectingTextBox = null;
            if (IsControlWithin(popup?.Combo, root))
                popup = null;
            if (IsControlWithin(pressedScrollView?.Control, root))
                EndScrollbarPress();
        }

        // Lets go of the elements drawing a window or overlay, whose handlers point into its mod.
        private void DropElements(UiElement element)
        {
            // rebuilt by the next arrange
            arranged.Clear();
            if (element == null)
                return;
            if (UiAutomation.IsDescendantOrSelf(pressedElement, element))
                pressedElement = null;
            if (UiAutomation.IsDescendantOrSelf(repeatElement, element))
                EndScrollbarPress();
            element.Parent?.Children.Remove(element);
            element.Clicked = null;
            element.Children.Clear();
        }

        private void RemoveWindow(ManagedWindow win)
        {
            windows.Remove(win);
            if (ReferenceEquals(activeWindow, win))
                activeWindow = windows.Count > 0 ? windows[windows.Count - 1] : null;
            if (ReferenceEquals(movingWindow, win))
            {
                windowManager.EndDrag();
                windowManager.TryEndResize(out _);
                movingWindow = null;
            }
            ClearInteractionStateForRoot(win.Content);
            DropElements(win.Element);
        }

        private void RemoveOverlay(ManagedHudOverlay ov)
        {
            overlays.Remove(ov);
            if (ReferenceEquals(draggingOverlay, ov))
                draggingOverlay = null;
            ClearInteractionStateForRoot(ov.Content);
            DropElements(ov.Element);
        }

        // Where a window shows: kept on screen without moving it for the mod or the saved layout, as a smaller screen is left again.
        private UiRect ShownRect(ManagedWindow win)
        {
            if (viewportWidth <= 0 || viewportHeight <= 0)
                return new UiRect(win.X, win.Y, win.Width, win.Height);

            var width = Math.Clamp(win.Width, win.MinWidth, Math.Max(win.MinWidth, viewportWidth - 8));
            var height = Math.Clamp(win.Height, win.MinHeight, Math.Max(win.MinHeight, viewportHeight - 8));
            return new UiRect(Math.Clamp(win.X, 0, Math.Max(0, viewportWidth - width)), Math.Clamp(win.Y, 0, Math.Max(0, viewportHeight - height)), width, height);
        }

        private void ClampOverlayToViewport(ManagedHudOverlay ov)
        {
            if (viewportWidth <= 0 || viewportHeight <= 0)
                return;
            ov.X = Math.Clamp(ov.X, 0, Math.Max(0, viewportWidth - ov.Width));
            ov.Y = Math.Clamp(ov.Y, 0, Math.Max(0, viewportHeight - ov.Height));
        }

        private void LoadLayout()
        {
            if (!persistLayout || string.IsNullOrWhiteSpace(layoutPath) || !File.Exists(layoutPath))
                return;

            try
            {
                var loaded = JsonSerializer.Deserialize<SavedUiLayout>(File.ReadAllText(layoutPath), LayoutJsonOptions);
                if (loaded != null)
                {
                    savedLayout = loaded;
                    savedLayout.PinnedEntries = new Dictionary<string, bool>(loaded.PinnedEntries ?? new Dictionary<string, bool>(), StringComparer.OrdinalIgnoreCase);
                    savedLayout.Windows = new Dictionary<string, SavedWindowBounds>(loaded.Windows ?? new Dictionary<string, SavedWindowBounds>(), StringComparer.OrdinalIgnoreCase);
                }
            }
            catch
            {
                savedLayout = new SavedUiLayout();
            }
        }

        private void SaveLayout()
        {
            if (!persistLayout || string.IsNullOrWhiteSpace(layoutPath))
                return;

            for (var i = 0; i < windows.Count; i++)
            {
                var w = windows[i];
                savedLayout.Windows[w.LayoutKey] = new SavedWindowBounds { X = w.X, Y = w.Y, Width = w.Width, Height = w.Height };
            }
            for (var i = 0; i < overlays.Count; i++)
            {
                var o = overlays[i];
                savedLayout.Windows[o.LayoutKey] = new SavedWindowBounds { X = o.X, Y = o.Y, Width = o.Width, Height = o.Height };
            }

            try
            {
                ClientPaths.WriteAllTextAtomic(layoutPath, JsonSerializer.Serialize(savedLayout, LayoutJsonOptions));
            }
            catch
            {
            }
        }

        private sealed class CallbackDisposable : IDisposable
        {
            private Action action;
            public CallbackDisposable(Action action) => this.action = action;
            public void Dispose() => System.Threading.Interlocked.Exchange(ref action, null)?.Invoke();
        }
    }
}
