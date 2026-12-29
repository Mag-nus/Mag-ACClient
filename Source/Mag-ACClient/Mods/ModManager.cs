using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;

using Mag_ACClient.Core;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient.Mods
{
    /// <summary>
    /// Discovers, resolves, isolates, and manages client mods (<c>&lt;ModsDir&gt;/&lt;Folder&gt;/Meta.json</c> with explicit <c>Assembly</c>)
    /// with Global/Server/Character profiles, fault auto-suspension, startup Safe Mode, and extension hook dispatch.
    /// </summary>
    public static class ModManager
    {
        private static readonly ILogger Log = LogManager.GetLogger(typeof(ModManager));
        private static readonly JsonSerializerOptions MetaJsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        private static readonly object HookLock = new object();
        private static readonly List<(ModContainer Owner, string Command, Func<string[], HudController, GameClient, bool> Handler)> CommandHooks = new List<(ModContainer, string, Func<string[], HudController, GameClient, bool>)>();
        private static readonly List<(ModContainer Owner, uint EventId, Action<ReadOnlySpan<byte>, HudController, GameClient> Handler)> GameEventHooks = new List<(ModContainer, uint, Action<ReadOnlySpan<byte>, HudController, GameClient>)>();
        private static readonly List<(ModContainer Owner, Action<double, ClientPhase, GameWindowContext, HudController, GameClient> Handler)> FrameUpdateHooks = new List<(ModContainer, Action<double, ClientPhase, GameWindowContext, HudController, GameClient>)>();
        private static readonly List<(ModContainer Owner, Action<HudController> Handler)> HudSyncHooks = new List<(ModContainer, Action<HudController>)>();
        private static readonly List<(ModContainer Owner, Action<UiDrawList, UiFont, UiRect> Handler)> HudOverlayHooks = new List<(ModContainer, Action<UiDrawList, UiFont, UiRect>)>();

        private static volatile (ModContainer Owner, Action<double, ClientPhase, GameWindowContext, HudController, GameClient> Handler)[] frameUpdateSnapshot = Array.Empty<(ModContainer, Action<double, ClientPhase, GameWindowContext, HudController, GameClient>)>();
        private static volatile (ModContainer Owner, Action<HudController> Handler)[] hudSyncSnapshot = Array.Empty<(ModContainer, Action<HudController>)>();
        private static volatile (ModContainer Owner, Action<UiDrawList, UiFont, UiRect> Handler)[] hudOverlaySnapshot = Array.Empty<(ModContainer, Action<UiDrawList, UiFont, UiRect>)>();

        private static readonly ConcurrentQueue<Action> MainThreadQueue = new ConcurrentQueue<Action>();
        private static readonly ModServiceRegistry ServiceRegistry = new ModServiceRegistry();
        private static readonly HostApiAdapter HostAdapter = new HostApiAdapter();
        private static ModUiHost uiHost;

        private static List<ModContainer> mods = new List<ModContainer>();
        private static ModStateStore stateStore;
        private static HashSet<string> enableOverrides = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static HashSet<string> disableOverrides = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static string statePathOverride;
        private static string modDataRootOverride;
        private static string sentinelPathOverride;
        private static bool sentinelActive;

        public static string ModPath { get; private set; } = DefaultModPath();
        public static bool ModsDisabled { get; private set; }
        public static bool SafeModeActive { get; private set; }
        public static ClientPhase CurrentPhase { get; private set; } = ClientPhase.Pregame;
        public static string ActiveServerKey { get; private set; } = string.Empty;
        public static string ActiveAccountKey { get; private set; } = string.Empty;
        public static string ActiveCharacterKey { get; private set; } = string.Empty;
        public static IReadOnlyList<ModContainer> Mods => mods;
        public static IModHostApi Host => HostAdapter;
        public static ModUiHost UiHost => uiHost ??= new ModUiHost(enablePersistence: string.IsNullOrEmpty(statePathOverride));

        public static string DefaultModPath() => ClientPaths.ModsDirectory;

        public static void Initialize(
            string modsDirectory = null,
            bool disabled = false,
            IEnumerable<string> enableMods = null,
            IEnumerable<string> disableMods = null,
            bool useStartupSentinel = false,
            string statePath = null,
            string modDataRoot = null,
            string sentinelPath = null)
        {
            Shutdown();
            ModPath = string.IsNullOrWhiteSpace(modsDirectory) ? DefaultModPath() : Path.GetFullPath(modsDirectory);
            ModsDisabled = disabled;
            enableOverrides = new HashSet<string>(enableMods ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            disableOverrides = new HashSet<string>(disableMods ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            statePathOverride = statePath;
            modDataRootOverride = modDataRoot;
            sentinelPathOverride = sentinelPath;
            stateStore = new ModStateStore(statePath ?? ClientPaths.ModsStatePath);
            CurrentPhase = ClientPhase.Pregame;
            SafeModeActive = false;

            if (ModsDisabled)
            {
                Log.LogInformation("Client mods disabled by CLI option.");
                return;
            }

            if (useStartupSentinel)
                BeginStartupSentinel();

            FindMods();
        }

        public static void Shutdown()
        {
            for (var i = mods.Count - 1; i >= 0; i--)
                mods[i].Dispose();
            mods.Clear();

            ServiceRegistry.Clear();
            ModRuntimeBridge.ResetAll();
            uiHost = null;

            while (MainThreadQueue.TryDequeue(out _))
            {
            }

            lock (HookLock)
            {
                CommandHooks.Clear();
                GameEventHooks.Clear();
                FrameUpdateHooks.Clear();
                HudSyncHooks.Clear();
                HudOverlayHooks.Clear();
                RebuildHotHookSnapshotsLocked();
            }

            ClearStartupSentinel();
            SafeModeActive = false;
            ActiveServerKey = string.Empty;
            ActiveAccountKey = string.Empty;
            ActiveCharacterKey = string.Empty;
            CurrentPhase = ClientPhase.Pregame;
        }

        public static void MarkFirstFrameRendered()
        {
            ClearStartupSentinel();
        }

        public static void SetSessionIdentity(string serverKey, string accountKey = null, string characterKey = null)
        {
            var nextServer = serverKey ?? string.Empty;
            var nextAccount = accountKey ?? string.Empty;
            var nextChar = characterKey ?? string.Empty;
            var profileChanged = !string.Equals(ActiveServerKey, nextServer, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(ActiveCharacterKey, nextChar, StringComparison.OrdinalIgnoreCase);

            ActiveServerKey = nextServer;
            ActiveAccountKey = nextAccount;
            ActiveCharacterKey = nextChar;

            if (profileChanged && !ModsDisabled && mods.Count > 0)
                ApplyProfileChangesLive();
        }

        public static void ReloadAll()
        {
            if (ModsDisabled)
                return;

            stateStore?.Load();
            FindMods();
        }

        public static void FindMods()
        {
            for (var i = mods.Count - 1; i >= 0; i--)
                mods[i].Dispose();
            mods.Clear();
            ServiceRegistry.Clear();
            ModRuntimeBridge.ResetAll();
            uiHost = null;

            if (!Directory.Exists(ModPath))
                return;

            var discovered = new List<ModContainer>();
            foreach (var dir in Directory.GetDirectories(ModPath))
            {
                var metaPath = Path.Combine(dir, ModManifest.FileName);
                if (!File.Exists(metaPath))
                    continue;

                try
                {
                    var manifest = JsonSerializer.Deserialize<ModManifest>(File.ReadAllText(metaPath), MetaJsonOptions);
                    if (manifest == null)
                        continue;

                    var container = new ModContainer
                    {
                        Manifest = manifest,
                        FolderPath = dir
                    };
                    container.InitializeWatcher();
                    discovered.Add(container);
                }
                catch (Exception ex)
                {
                    Log.LogError(ex, "Failed to read mod metadata from {MetaPath}.", metaPath);
                }
            }

            var ordered = ModDependencyResolver.Resolve(
                discovered,
                c => stateStore?.GetEffectivePriority(c.Manifest) ?? c.Manifest.Priority,
                ShouldEnableMod);

            mods = ordered;

            for (var i = 0; i < mods.Count; i++)
            {
                var container = mods[i];
                if (container.Status != ModStatus.Unloaded)
                    continue;

                if (ShouldEnableMod(container))
                    container.Enable(CreateContext(container));
            }
        }

        public static ModContainer GetMod(string idOrName)
        {
            if (string.IsNullOrWhiteSpace(idOrName))
                return null;

            for (var i = 0; i < mods.Count; i++)
            {
                var m = mods[i];
                if (string.Equals(m.Manifest?.EffectiveId, idOrName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(m.Manifest?.DisplayName, idOrName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(m.FolderName, idOrName, StringComparison.OrdinalIgnoreCase))
                    return m;
            }
            return null;
        }

        public static bool EnableMod(string idOrName, ModProfileScope scope = ModProfileScope.Global, bool persist = true)
        {
            var mod = GetMod(idOrName);
            if (mod == null)
                return false;

            if (persist)
                stateStore?.SetEnabled(mod.Manifest.EffectiveId, true, scope, ActiveServerKey, ActiveCharacterKey);

            if (mod.Status == ModStatus.Active)
                return true;

            if (mod.Manifest.RequiresRestart)
            {
                mod.MarkRestartRequired("Enabled in profile; restart client to load.");
                return true;
            }

            ApplyModChange(mod, enable: true);
            return mod.Status == ModStatus.Active;
        }

        public static bool DisableMod(string idOrName, ModProfileScope scope = ModProfileScope.Global, bool persist = true, bool allowProtected = false)
        {
            var mod = GetMod(idOrName);
            if (mod == null)
                return false;

            if (mod.IsProtected && !allowProtected)
                return false;

            if (persist)
                stateStore?.SetEnabled(mod.Manifest.EffectiveId, false, scope, ActiveServerKey, ActiveCharacterKey);

            if (mod.Manifest.RequiresRestart && mod.Status == ModStatus.Active)
            {
                mod.MarkRestartRequired("Disabled in profile; restart client to unload.");
                return true;
            }

            ApplyModChange(mod, enable: false);
            return true;
        }

        public static bool ClearProfileOverride(string idOrName, ModProfileScope scope)
        {
            var mod = GetMod(idOrName);
            if (mod == null || stateStore == null)
                return false;

            var removed = stateStore.ClearOverride(mod.Manifest.EffectiveId, scope, ActiveServerKey, ActiveCharacterKey);
            if (removed)
                ApplyProfileChangesLive();
            return removed;
        }

        public static bool ReloadMod(string idOrName)
        {
            var mod = GetMod(idOrName);
            if (mod == null || mod.Manifest.RequiresRestart)
                return false;

            mod.Disable();
            return mod.Enable(CreateContext(mod));
        }

        // A rebuilt assembly must not start a mod that the profile has off or that a dependency holds back.
        internal static void HotReload(string idOrName)
        {
            var mod = GetMod(idOrName);
            if (mod == null)
                return;

            if (mod.IsRunning)
                ReloadMod(idOrName);
            else if (!mod.Manifest.RequiresRestart && ShouldEnableMod(mod))
                ApplyModChange(mod, enable: true);
        }

        internal static void QueueMainThreadAction(Action action)
        {
            if (action != null)
                MainThreadQueue.Enqueue(action);
        }

        public static void DrainMainThreadActions()
        {
            // only what waits now: an action that queues another one does so for the next frame
            for (var left = MainThreadQueue.Count; left > 0 && MainThreadQueue.TryDequeue(out var action); left--)
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    Log.LogError(ex, "Error running queued mod action.");
                }
            }
        }

        internal static IDisposable RegisterCommand(ModContext ctx, string command, Func<string[], bool> handler)
        {
            if (ctx == null || string.IsNullOrWhiteSpace(command) || handler == null)
                return new ActionDisposable(null);

            return RegisterEngineCommand(ctx, command, (parts, _, _) => handler(parts));
        }

        internal static IDisposable RegisterEngineCommand(IModContext ctx, string command, Func<string[], HudController, GameClient, bool> handler)
        {
            if (ctx is not ModContext mc || string.IsNullOrWhiteSpace(command) || handler == null)
                return new ActionDisposable(null);

            var entry = (mc.Container, command.TrimStart('/', '@').ToLowerInvariant(), handler);
            lock (HookLock)
                CommandHooks.Add(entry);

            return new ActionDisposable(() =>
            {
                lock (HookLock)
                    CommandHooks.Remove(entry);
            });
        }

        internal static IDisposable RegisterCustomGameEvent(ModContext ctx, uint eventId, CustomGameEventHandler handler)
        {
            if (ctx == null || handler == null)
                return new ActionDisposable(null);

            return RegisterEngineCustomGameEvent(ctx, eventId, (payload, _, _) => handler(payload));
        }

        internal static IDisposable RegisterEngineCustomGameEvent(IModContext ctx, uint eventId, Action<ReadOnlySpan<byte>, HudController, GameClient> handler)
        {
            if (ctx is not ModContext mc || handler == null)
                return new ActionDisposable(null);

            var entry = (mc.Container, eventId, handler);
            lock (HookLock)
                GameEventHooks.Add(entry);

            return new ActionDisposable(() =>
            {
                lock (HookLock)
                    GameEventHooks.Remove(entry);
            });
        }

        internal static IDisposable RegisterFrameUpdate(ModContext ctx, Action<double, ClientPhase> handler)
        {
            if (ctx == null || handler == null)
                return new ActionDisposable(null);

            return RegisterEngineFrameUpdate(ctx, (dt, phase, _, _, _) => handler(dt, phase));
        }

        internal static IDisposable RegisterEngineFrameUpdate(IModContext ctx, Action<double, ClientPhase, GameWindowContext, HudController, GameClient> handler)
        {
            if (ctx is not ModContext mc || handler == null)
                return new ActionDisposable(null);

            var entry = (mc.Container, handler);
            lock (HookLock)
            {
                FrameUpdateHooks.Add(entry);
                RebuildHotHookSnapshotsLocked();
            }

            return new ActionDisposable(() =>
            {
                lock (HookLock)
                {
                    if (FrameUpdateHooks.Remove(entry))
                        RebuildHotHookSnapshotsLocked();
                }
            });
        }

        internal static IDisposable RegisterHudSync(IModContext ctx, Action<HudController> handler)
        {
            if (ctx is not ModContext mc || handler == null)
                return new ActionDisposable(null);

            var entry = (mc.Container, handler);
            lock (HookLock)
            {
                HudSyncHooks.Add(entry);
                RebuildHotHookSnapshotsLocked();
            }

            return new ActionDisposable(() =>
            {
                lock (HookLock)
                {
                    if (HudSyncHooks.Remove(entry))
                        RebuildHotHookSnapshotsLocked();
                }
            });
        }

        internal static IDisposable RegisterHudOverlay(IModContext ctx, Action<UiDrawList, UiFont, UiRect> handler)
        {
            if (ctx is not ModContext mc || handler == null)
                return new ActionDisposable(null);

            var entry = (mc.Container, handler);
            lock (HookLock)
            {
                HudOverlayHooks.Add(entry);
                RebuildHotHookSnapshotsLocked();
            }

            return new ActionDisposable(() =>
            {
                lock (HookLock)
                {
                    if (HudOverlayHooks.Remove(entry))
                        RebuildHotHookSnapshotsLocked();
                }
            });
        }

        internal static void UnregisterAll(ModContainer owner)
        {
            if (owner == null)
                return;

            ServiceRegistry.RevokeAll(owner);
            ModRuntimeBridge.UnregisterAll(owner);
            uiHost?.UnregisterAllForMod(owner.Manifest?.EffectiveId);

            lock (HookLock)
            {
                CommandHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                GameEventHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                FrameUpdateHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                HudSyncHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                HudOverlayHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                RebuildHotHookSnapshotsLocked();
            }
        }

        public static bool TryDispatchCommand(string command, string[] parts, HudController hud, GameClient client)
        {
            List<(ModContainer Owner, Func<string[], HudController, GameClient, bool> Handler)> snapshot = null;
            lock (HookLock)
            {
                if (CommandHooks.Count == 0)
                    return false;

                for (var i = 0; i < CommandHooks.Count; i++)
                    if (string.Equals(CommandHooks[i].Command, command, StringComparison.OrdinalIgnoreCase))
                        (snapshot ??= new List<(ModContainer, Func<string[], HudController, GameClient, bool>)>()).Add((CommandHooks[i].Owner, CommandHooks[i].Handler));
            }

            if (snapshot == null)
                return false;

            for (var i = 0; i < snapshot.Count; i++)
            {
                var (owner, handler) = snapshot[i];
                try
                {
                    if (handler(parts, hud, client))
                        return true;
                }
                catch (Exception ex)
                {
                    owner.FaultGuard.RecordFault(owner, $"Command:/{command}", ex, isHotCallback: false);
                }
            }
            return false;
        }

        public static bool DispatchCustomGameEvent(uint eventId, ReadOnlySpan<byte> payload, HudController hud, GameClient client)
        {
            List<(ModContainer Owner, Action<ReadOnlySpan<byte>, HudController, GameClient> Handler)> snapshot = null;
            lock (HookLock)
            {
                if (GameEventHooks.Count == 0)
                    return false;

                for (var i = 0; i < GameEventHooks.Count; i++)
                    if (GameEventHooks[i].EventId == eventId)
                        (snapshot ??= new List<(ModContainer, Action<ReadOnlySpan<byte>, HudController, GameClient>)>()).Add((GameEventHooks[i].Owner, GameEventHooks[i].Handler));
            }

            if (snapshot == null)
                return false;

            for (var i = 0; i < snapshot.Count; i++)
            {
                var (owner, handler) = snapshot[i];
                try
                {
                    handler(payload, hud, client);
                }
                catch (Exception ex)
                {
                    owner.FaultGuard.RecordFault(owner, $"CustomGameEvent:0x{eventId:X4}", ex, isHotCallback: false);
                }
            }
            return true;
        }

        public static void AttachWindowHooks(GameWindowOptions viewerOptions)
        {
            if (viewerOptions == null || ModsDisabled)
                return;

            viewerOptions.OnModMouseDown = (x, y, btn, mods) => GuardUiInput(() => UiHost.HandleMouseDown(x, y, btn, mods));
            viewerOptions.OnModMouseUp = (x, y, btn, mods) => GuardUiInput(() => UiHost.HandleMouseUp(x, y, btn, mods));
            viewerOptions.OnModMouseMove = (x, y, mods) => !UiHost.IsDormant && GuardUiInput(() => UiHost.HandleMouseMove(x, y, mods));
            viewerOptions.OnModScroll = (x, y, delta, mods) => !UiHost.IsDormant && GuardUiInput(() => UiHost.HandleScroll(x, y, delta, mods));
            viewerOptions.IsOverModUi = (x, y) => !UiHost.IsDormant && UiHost.Covers(x, y);
            viewerOptions.OnModChar = c => !UiHost.IsDormant && GuardUiInput(() => UiHost.HandleChar(c));
            viewerOptions.IsModTextInputFocused = () => !UiHost.IsDormant && UiHost.HasTextInputFocus;
            viewerOptions.OnTogglePluginManager = () => UiHost.ClickBarEntry("magac.modmanager", "modmanager");
            viewerOptions.OnModKeyDown = (key, mods) =>
                (!UiHost.IsDormant && GuardUiInput(() => UiHost.HandleKeyDown(key, mods)))
                || ModRuntimeBridge.TryDispatchHotkey(key, mods, CurrentPhase);
            viewerOptions.OnWorldOverlayRender = (layer, origin) =>
            {
                if (ModRuntimeBridge.HasWorldOverlayHooks)
                    ModRuntimeBridge.RenderWorldOverlays(layer, origin);
            };
            viewerOptions.OnModUiBuild = (list, getTexSize, fontResolver, vw, vh) =>
            {
                ModRuntimeBridge.EmitWorldOverlayBillboards(list, getTexSize);
                if (!UiHost.IsDormant)
                {
                    UiHost.ClipboardGetter ??= () => ModRuntimeBridge.WindowContext?.GetClipboardText() ?? string.Empty;
                    UiHost.ClipboardSetter ??= txt => ModRuntimeBridge.WindowContext?.SetClipboardText(txt);
                    UiHost.HandlerFaulted ??= ReportUiFault;
                    UiHost.UiSoundTriggered ??= (tableOrWave, soundType) => ModRuntimeBridge.WindowContext?.PlayUiSound(tableOrWave, soundType);
                    try
                    {
                        UiHost.BuildDrawList(list, getTexSize, fontResolver, vw, vh, CurrentPhase);
                        drawRecovered?.Invoke();
                        drawRecovered = null;
                    }
                    catch (Exception ex)
                    {
                        drawRecovered = ReportUiFault("Draw", ex, true);
                    }
                }
            };
        }

        private static Action drawRecovered;

        // the input is taken as handled: whatever it was meant for has failed
        private static bool GuardUiInput(Func<bool> handle)
        {
            try
            {
                return handle();
            }
            catch (Exception ex)
            {
                ReportUiFault("Input", ex, false);
                return true;
            }
        }

        /// <summary>
        /// Records what a mod's handler threw against the mod whose code it came through; the returned action clears the count once it works again.
        /// </summary>
        private static Action ReportUiFault(string source, Exception ex, bool isHotCallback)
        {
            var owner = FindFaultingMod(ex);
            if (owner == null)
            {
                Log.LogError(ex, "A mod interface callback failed in {Source}.", source);
                return null;
            }

            owner.FaultGuard.RecordFault(owner, source, ex, isHotCallback);
            return () => owner.FaultGuard.ResetConsecutiveHotFaults(source);
        }

        private static ModContainer FindFaultingMod(Exception ex)
        {
            foreach (var frame in new StackTrace(ex).GetFrames())
            {
                var assembly = frame.GetMethod()?.Module.Assembly;
                for (var i = 0; i < mods.Count; i++)
                    if (assembly != null && mods[i].ModAssembly == assembly)
                        return mods[i];
            }
            return null;
        }

        public static void DispatchFrameUpdate(double dt, ClientPhase phase, GameWindowContext ctx, HudController hud, GameClient client)
        {
            // a question asked of one character is not the next one's to answer
            if (CurrentPhase == ClientPhase.InWorld && phase != ClientPhase.InWorld)
                uiHost?.DropConfirms();
            CurrentPhase = phase;
            if (ctx != null)
                ModRuntimeBridge.BindWindowContext(ctx);
            if (hud != null)
                ModRuntimeBridge.SetHud(hud);
            ModRuntimeBridge.CheckViewportAndSelectionChanges();
            DrainMainThreadActions();

            var snapshot = frameUpdateSnapshot;
            for (var i = 0; i < snapshot.Length; i++)
            {
                var (owner, handler) = snapshot[i];
                try
                {
                    handler(dt, phase, ctx, hud, client);
                    owner.FaultGuard.ResetConsecutiveHotFaults("FrameUpdate");
                }
                catch (Exception ex)
                {
                    owner.FaultGuard.RecordFault(owner, "FrameUpdate", ex, isHotCallback: true);
                }
            }
        }

        public static void DispatchHudSync(HudController hud)
        {
            var snapshot = hudSyncSnapshot;
            for (var i = 0; i < snapshot.Length; i++)
            {
                var (owner, handler) = snapshot[i];
                try
                {
                    handler(hud);
                    owner.FaultGuard.ResetConsecutiveHotFaults("HudSync");
                }
                catch (Exception ex)
                {
                    owner.FaultGuard.RecordFault(owner, "HudSync", ex, isHotCallback: true);
                }
            }
        }

        public static void DispatchHudOverlay(UiDrawList list, UiFont font, UiRect clip)
        {
            var snapshot = hudOverlaySnapshot;
            for (var i = 0; i < snapshot.Length; i++)
            {
                var (owner, handler) = snapshot[i];
                try
                {
                    handler(list, font, clip);
                    owner.FaultGuard.ResetConsecutiveHotFaults("HudOverlay");
                }
                catch (Exception ex)
                {
                    owner.FaultGuard.RecordFault(owner, "HudOverlay", ex, isHotCallback: true);
                }
            }
        }

        private static void RebuildHotHookSnapshotsLocked()
        {
            frameUpdateSnapshot = FrameUpdateHooks.Count == 0
                ? Array.Empty<(ModContainer, Action<double, ClientPhase, GameWindowContext, HudController, GameClient>)>()
                : FrameUpdateHooks.ToArray();
            hudSyncSnapshot = HudSyncHooks.Count == 0
                ? Array.Empty<(ModContainer, Action<HudController>)>()
                : HudSyncHooks.ToArray();
            hudOverlaySnapshot = HudOverlayHooks.Count == 0
                ? Array.Empty<(ModContainer, Action<UiDrawList, UiFont, UiRect>)>()
                : HudOverlayHooks.ToArray();
        }

        private static bool ShouldEnableMod(ModContainer container)
        {
            if (stateStore == null)
                return container.Manifest.DefaultEnabled;

            return stateStore.ResolveEnabled(
                container.Manifest,
                container.FolderName,
                ActiveServerKey,
                ActiveCharacterKey,
                SafeModeActive,
                enableOverrides,
                disableOverrides);
        }

        private static void ApplyProfileChangesLive()
        {
            ApplyWantedMods(ShouldEnableMod, _ => true, null);
        }

        // Other mods keep running or not as they do now, except those a dependency or conflict held back.
        private static void ApplyModChange(ModContainer target, bool enable)
        {
            var held = mods.Where(IsBlocked).ToHashSet();
            ApplyWantedMods(
                mod => mod == target ? enable : mod.IsRunning || held.Contains(mod) && ShouldEnableMod(mod),
                mod => mod == target || held.Contains(mod),
                target);
        }

        private static bool IsBlocked(ModContainer mod)
        {
            return mod.Status is ModStatus.NameConflict or ModStatus.MissingDependency or ModStatus.VersionMismatch or ModStatus.Conflict;
        }

        // What is blocked depends on what else is wanted, so dependencies and conflicts are resolved again whenever that changes.
        private static void ApplyWantedMods(Func<ModContainer, bool> wanted, Func<ModContainer, bool> mayStart, ModContainer target)
        {
            foreach (var mod in mods)
                if (IsBlocked(mod))
                    mod.MarkDiagnostic(ModStatus.Inactive, string.Empty);

            // the order they were loaded in, dependencies first; the new order puts what is no longer wanted by priority alone
            var loaded = mods.ToArray();
            mods = ModDependencyResolver.Resolve(
                new List<ModContainer>(mods),
                c => stateStore?.GetEffectivePriority(c.Manifest) ?? c.Manifest.Priority,
                wanted);

            // dependents go before what they depend on
            for (var i = loaded.Length - 1; i >= 0; i--)
            {
                var mod = loaded[i];
                var blocked = IsBlocked(mod);
                if (!mod.IsRunning || wanted(mod) && !blocked)
                    continue;

                if (mod.IsProtected && mod != target)
                {
                    // it stays running whatever holds it back, and says so
                    if (blocked)
                        mod.MarkDiagnostic(ModStatus.Active, string.Empty);
                    continue;
                }

                if (mod.Manifest.RequiresRestart)
                    mod.MarkRestartRequired("Disabled in profile; restart client to unload.");
                else
                    mod.Unload(blocked ? mod.Status : ModStatus.Inactive, blocked ? mod.StatusDetail : string.Empty);
            }

            foreach (var mod in mods.ToArray())
            {
                if (mod.IsRunning || IsBlocked(mod) || !wanted(mod) || !mayStart(mod))
                    continue;

                if (mod.Manifest.RequiresRestart)
                    mod.MarkRestartRequired("Enabled in profile; restart client to load.");
                else
                    mod.Enable(CreateContext(mod));
            }
        }

        private static ModContext CreateContext(ModContainer container)
        {
            var dataRoot = modDataRootOverride ?? ClientPaths.ModDataDirectory;
            var storage = new ModStorage(
                container.Manifest.EffectiveId,
                container.FolderPath,
                dataRoot,
                () => ActiveServerKey,
                () => ActiveAccountKey,
                () => ActiveCharacterKey);
            return new ModContext(container, storage, ServiceRegistry, HostAdapter);
        }

        private static string GetSentinelPath() => sentinelPathOverride ?? ClientPaths.SafeModeSentinelPath;

        private static string SentinelOwner => $"pid={Environment.ProcessId}";

        private static bool IsStartingClient(string sentinelPath)
        {
            try
            {
                var owner = File.ReadAllText(sentinelPath).Split(' ')[0];
                if (!owner.StartsWith("pid=", StringComparison.Ordinal) || !int.TryParse(owner.AsSpan(4), out var pid) || pid == Environment.ProcessId)
                    return false;

                using var process = Process.GetProcessById(pid);
                using var current = Process.GetCurrentProcess();
                return process.ProcessName == current.ProcessName;
            }
            catch (Exception)
            {
                // no such process, or the file cannot be read
                return false;
            }
        }

        private static void BeginStartupSentinel()
        {
            var path = GetSentinelPath();
            // another client starting up right now holds the file too, which says nothing about a crash
            if (File.Exists(path) && !IsStartingClient(path))
            {
                SafeModeActive = true;
                Log.LogWarning("Previous startup did not reach first rendered frame ({Sentinel}); booting mods in Safe Mode (CoreUI only).", path);
            }

            try
            {
                ClientPaths.WriteAllTextAtomic(path, $"{SentinelOwner} utc={DateTime.UtcNow:O}");
                sentinelActive = true;
            }
            catch (Exception ex)
            {
                Log.LogWarning(ex, "Failed to write mod startup sentinel at {Sentinel}.", path);
            }
        }

        private static void ClearStartupSentinel()
        {
            if (!sentinelActive)
                return;

            sentinelActive = false;
            var path = GetSentinelPath();
            try
            {
                // not another client's, which is still on its way to its first frame
                if (File.Exists(path) && File.ReadAllText(path).StartsWith(SentinelOwner + " ", StringComparison.Ordinal))
                    File.Delete(path);
            }
            catch
            {
            }
        }

        private sealed class HostApiAdapter : IModHostApi
        {
            public string ModsDirectory => ModPath;
            public bool ModsDisabled => ModManager.ModsDisabled;
            public bool SafeModeActive => ModManager.SafeModeActive;
            public string ActiveServerKey => ModManager.ActiveServerKey;
            public string ActiveCharacterKey => ModManager.ActiveCharacterKey;

            public IReadOnlyList<ModInfo> GetMods()
            {
                var result = new List<ModInfo>(mods.Count);
                for (var i = 0; i < mods.Count; i++)
                    result.Add(mods[i].ToModInfo(ShouldEnableMod(mods[i])));
                return result;
            }

            public ModInfo GetMod(string idOrName)
            {
                var m = ModManager.GetMod(idOrName);
                return m?.ToModInfo(ShouldEnableMod(m));
            }

            public bool EnableMod(string idOrName, ModProfileScope scope = ModProfileScope.Global) =>
                ModManager.EnableMod(idOrName, scope, persist: true);

            public bool DisableMod(string idOrName, ModProfileScope scope = ModProfileScope.Global) =>
                ModManager.DisableMod(idOrName, scope, persist: true, allowProtected: false);

            public bool ClearProfileOverride(string idOrName, ModProfileScope scope) =>
                ModManager.ClearProfileOverride(idOrName, scope);

            public bool ReloadMod(string idOrName) => ModManager.ReloadMod(idOrName);
            public void ReloadAll() => ModManager.ReloadAll();

            public IReadOnlyList<ModFaultRecord> GetFaults(string idOrName)
            {
                var m = ModManager.GetMod(idOrName);
                return m != null ? m.FaultGuard.SnapshotFaults() : Array.Empty<ModFaultRecord>();
            }

            public void ClearFaults(string idOrName) => ModManager.GetMod(idOrName)?.FaultGuard.Clear();
        }
    }
}
