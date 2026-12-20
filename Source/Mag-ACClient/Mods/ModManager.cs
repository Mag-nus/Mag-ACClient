using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;

using Mag_ACClient.Core;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient.Mods
{
    /// <summary>
    /// Discovers, loads, hot-reloads, and manages client Harmony mods (<c>&lt;ModsDir&gt;/&lt;ModName&gt;/Meta.json</c> + <c>&lt;ModName&gt;.dll</c>)
    /// and hosts generic extension hook registries (slash commands, custom GameEvents, frame updates, HUD sync/overlays).
    /// </summary>
    public static class ModManager
    {
        private static readonly ILogger log = LogManager.GetLogger(typeof(ModManager));
        private static readonly JsonSerializerOptions MetaJsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        private static readonly object hookLock = new object();
        private static readonly List<(object Owner, string Command, Func<string[], HudController, GameClient, bool> Handler)> commandHooks = new List<(object, string, Func<string[], HudController, GameClient, bool>)>();
        private static readonly List<(object Owner, uint EventId, Action<ReadOnlySpan<byte>, HudController, GameClient> Handler)> gameEventHooks = new List<(object, uint, Action<ReadOnlySpan<byte>, HudController, GameClient>)>();
        private static readonly List<(object Owner, Action<double, GameWindowContext, HudController, GameClient> Handler)> frameUpdateHooks = new List<(object, Action<double, GameWindowContext, HudController, GameClient>)>();
        private static readonly List<(object Owner, Action<HudController> Handler)> hudSyncHooks = new List<(object, Action<HudController>)>();
        private static readonly List<(object Owner, Action<UiDrawList, UiFont, UiRect> Handler)> hudOverlayHooks = new List<(object, Action<UiDrawList, UiFont, UiRect>)>();
        private static volatile Action<double, GameWindowContext, HudController, GameClient>[] frameUpdateSnapshot = Array.Empty<Action<double, GameWindowContext, HudController, GameClient>>();
        private static volatile Action<HudController>[] hudSyncSnapshot = Array.Empty<Action<HudController>>();
        private static volatile Action<UiDrawList, UiFont, UiRect>[] hudOverlaySnapshot = Array.Empty<Action<UiDrawList, UiFont, UiRect>>();
        private static readonly ConcurrentQueue<Action> mainThreadQueue = new ConcurrentQueue<Action>();

        private static List<ModContainer> mods = new List<ModContainer>();
        private static HashSet<string> enableOverrides = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static HashSet<string> disableOverrides = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static string ModPath { get; private set; } = DefaultModPath();
        public static bool ModsDisabled { get; private set; }
        public static IReadOnlyList<ModContainer> Mods => mods;

        public static string DefaultModPath()
        {
            var exeDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppContext.BaseDirectory;
            return Path.Combine(exeDir, "Mods");
        }

        public static void Initialize(
            string modsDirectory = null,
            bool disabled = false,
            IEnumerable<string> enableMods = null,
            IEnumerable<string> disableMods = null)
        {
            Shutdown();
            ModPath = string.IsNullOrWhiteSpace(modsDirectory) ? DefaultModPath() : Path.GetFullPath(modsDirectory);
            ModsDisabled = disabled;
            enableOverrides = new HashSet<string>(enableMods ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            disableOverrides = new HashSet<string>(disableMods ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

            if (ModsDisabled)
            {
                log.LogInformation("Client mods disabled by CLI option.");
                return;
            }

            FindMods();
        }

        public static void Shutdown()
        {
            for (var i = 0; i < mods.Count; i++)
                mods[i].Dispose();
            mods.Clear();

            while (mainThreadQueue.TryDequeue(out _))
            {
            }

            lock (hookLock)
            {
                commandHooks.Clear();
                gameEventHooks.Clear();
                frameUpdateHooks.Clear();
                hudSyncHooks.Clear();
                hudOverlayHooks.Clear();
                RebuildHotHookSnapshotsLocked();
            }
        }

        public static void ReloadAll()
        {
            if (ModsDisabled)
                return;

            FindMods();
        }

        public static void FindMods()
        {
            for (var i = 0; i < mods.Count; i++)
                mods[i].Dispose();
            mods.Clear();

            if (!Directory.Exists(ModPath))
                return;

            var discovered = new List<ModContainer>();
            foreach (var dir in Directory.GetDirectories(ModPath))
            {
                var metaPath = Path.Combine(dir, ModMetadata.FileName);
                if (!File.Exists(metaPath))
                    continue;

                try
                {
                    var meta = JsonSerializer.Deserialize<ModMetadata>(File.ReadAllText(metaPath), MetaJsonOptions);
                    if (meta == null)
                        continue;

                    var container = new ModContainer
                    {
                        Meta = meta,
                        FolderPath = dir
                    };
                    container.Initialize();
                    discovered.Add(container);
                }
                catch (Exception ex)
                {
                    log.LogError(ex, "Failed to read mod metadata from {MetaPath}.", metaPath);
                }
            }

            discovered.Sort((a, b) =>
            {
                var p = b.Meta.Priority.CompareTo(a.Meta.Priority);
                return p != 0 ? p : string.Compare(a.Meta.Name, b.Meta.Name, StringComparison.OrdinalIgnoreCase);
            });

            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var container in discovered)
                if (!seenNames.Add(container.Meta.Name))
                {
                    log.LogError("Duplicate mod name '{Name}' at {FolderPath}; skipping.", container.Meta.Name, container.FolderPath);
                    container.MarkNameConflict();
                }

            mods = discovered;

            foreach (var container in mods)
            {
                if (container.Status == ModStatus.NameConflict)
                    continue;

                if (ShouldEnableMod(container))
                    container.Enable();
            }
        }

        public static ModContainer GetModByName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return null;

            for (var i = 0; i < mods.Count; i++)
            {
                var m = mods[i];
                if (string.Equals(m.Meta?.Name, name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(m.FolderName, name, StringComparison.OrdinalIgnoreCase))
                    return m;
            }
            return null;
        }

        public static bool EnableMod(string name)
        {
            var mod = GetModByName(name);
            return mod != null && mod.Enable();
        }

        public static bool DisableMod(string name)
        {
            var mod = GetModByName(name);
            if (mod == null)
                return false;

            mod.Disable();
            return true;
        }

        internal static void QueueMainThreadAction(Action action)
        {
            if (action != null)
                mainThreadQueue.Enqueue(action);
        }

        public static void DrainMainThreadActions()
        {
            while (mainThreadQueue.TryDequeue(out var action))
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    log.LogError(ex, "Error running queued mod action.");
                }
            }
        }

        public static void RegisterCommand(object owner, string command, Func<string[], HudController, GameClient, bool> handler)
        {
            if (owner == null || string.IsNullOrWhiteSpace(command) || handler == null)
                return;

            var normalized = command.TrimStart('/', '@').ToLowerInvariant();
            lock (hookLock)
                commandHooks.Add((owner, normalized, handler));
        }

        public static void RegisterCustomGameEvent(object owner, uint eventId, Action<ReadOnlySpan<byte>, HudController, GameClient> handler)
        {
            if (owner == null || handler == null)
                return;

            lock (hookLock)
                gameEventHooks.Add((owner, eventId, handler));
        }

        public static void RegisterFrameUpdate(object owner, Action<double, GameWindowContext, HudController, GameClient> handler)
        {
            if (owner == null || handler == null)
                return;

            lock (hookLock)
            {
                frameUpdateHooks.Add((owner, handler));
                RebuildHotHookSnapshotsLocked();
            }
        }

        public static void RegisterHudSync(object owner, Action<HudController> handler)
        {
            if (owner == null || handler == null)
                return;

            lock (hookLock)
            {
                hudSyncHooks.Add((owner, handler));
                RebuildHotHookSnapshotsLocked();
            }
        }

        public static void RegisterHudOverlay(object owner, Action<UiDrawList, UiFont, UiRect> handler)
        {
            if (owner == null || handler == null)
                return;

            lock (hookLock)
            {
                hudOverlayHooks.Add((owner, handler));
                RebuildHotHookSnapshotsLocked();
            }
        }

        public static void UnregisterAll(object owner)
        {
            if (owner == null)
                return;

            lock (hookLock)
            {
                commandHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                gameEventHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                frameUpdateHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                hudSyncHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                hudOverlayHooks.RemoveAll(h => ReferenceEquals(h.Owner, owner));
                RebuildHotHookSnapshotsLocked();
            }
        }

        private static void RebuildHotHookSnapshotsLocked()
        {
            frameUpdateSnapshot = frameUpdateHooks.Count == 0
                ? Array.Empty<Action<double, GameWindowContext, HudController, GameClient>>()
                : frameUpdateHooks.Select(h => h.Handler).ToArray();
            hudSyncSnapshot = hudSyncHooks.Count == 0
                ? Array.Empty<Action<HudController>>()
                : hudSyncHooks.Select(h => h.Handler).ToArray();
            hudOverlaySnapshot = hudOverlayHooks.Count == 0
                ? Array.Empty<Action<UiDrawList, UiFont, UiRect>>()
                : hudOverlayHooks.Select(h => h.Handler).ToArray();
        }

        public static bool TryDispatchCommand(string command, string[] parts, HudController hud, GameClient client)
        {
            List<Func<string[], HudController, GameClient, bool>> snapshot = null;
            lock (hookLock)
            {
                if (commandHooks.Count == 0)
                    return false;

                for (var i = 0; i < commandHooks.Count; i++)
                    if (string.Equals(commandHooks[i].Command, command, StringComparison.OrdinalIgnoreCase))
                        (snapshot ??= new List<Func<string[], HudController, GameClient, bool>>()).Add(commandHooks[i].Handler);
            }

            if (snapshot == null)
                return false;

            for (var i = 0; i < snapshot.Count; i++)
                if (snapshot[i](parts, hud, client))
                    return true;
            return false;
        }

        public static bool DispatchCustomGameEvent(uint eventId, ReadOnlySpan<byte> payload, HudController hud, GameClient client)
        {
            List<Action<ReadOnlySpan<byte>, HudController, GameClient>> snapshot = null;
            lock (hookLock)
            {
                if (gameEventHooks.Count == 0)
                    return false;

                for (var i = 0; i < gameEventHooks.Count; i++)
                    if (gameEventHooks[i].EventId == eventId)
                        (snapshot ??= new List<Action<ReadOnlySpan<byte>, HudController, GameClient>>()).Add(gameEventHooks[i].Handler);
            }

            if (snapshot == null)
                return false;

            for (var i = 0; i < snapshot.Count; i++)
                snapshot[i](payload, hud, client);
            return true;
        }

        public static void DispatchFrameUpdate(double dt, GameWindowContext ctx, HudController hud, GameClient client)
        {
            DrainMainThreadActions();

            var snapshot = frameUpdateSnapshot;
            for (var i = 0; i < snapshot.Length; i++)
                snapshot[i](dt, ctx, hud, client);
        }

        public static void DispatchHudSync(HudController hud)
        {
            var snapshot = hudSyncSnapshot;
            for (var i = 0; i < snapshot.Length; i++)
                snapshot[i](hud);
        }

        public static void DispatchHudOverlay(UiDrawList list, UiFont font, UiRect clip)
        {
            var snapshot = hudOverlaySnapshot;
            for (var i = 0; i < snapshot.Length; i++)
                snapshot[i](list, font, clip);
        }

        private static bool ShouldEnableMod(ModContainer container)
        {
            var name = container.Meta.Name;
            var folder = container.FolderName;
            if (disableOverrides.Contains(name) || disableOverrides.Contains(folder))
                return false;
            if (enableOverrides.Contains(name) || enableOverrides.Contains(folder))
                return true;
            return container.Meta.Enabled;
        }
    }
}
