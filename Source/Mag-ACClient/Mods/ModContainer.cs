using System;
using System.IO;
using System.Reflection;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;

namespace Mag_ACClient.Mods
{
    public sealed class ModContainer : IDisposable
    {
        private static readonly ILogger log = LogManager.GetLogger(typeof(ModContainer));
        private static readonly TimeSpan ReloadDebounce = TimeSpan.FromSeconds(2);

        private readonly object syncLock = new object();
        private FileSystemWatcher watcher;
        private DateTime lastReloadUtc = DateTime.MinValue;
        private bool disposed;

        public ModMetadata Meta { get; init; }
        public string FolderPath { get; init; }
        public ModStatus Status { get; private set; } = ModStatus.Unloaded;
        public Assembly ModAssembly { get; private set; }
        public Type ModType { get; private set; }
        public IHarmonyMod Instance { get; private set; }
        internal ModLoadContext LoadContext { get; private set; }

        public string FolderName => new DirectoryInfo(FolderPath).Name;
        public string DllPath => Path.Combine(FolderPath, FolderName + ".dll");
        public string MetadataPath => Path.Combine(FolderPath, ModMetadata.FileName);

        public void Initialize()
        {
            if (Meta == null || !Meta.HotReload || !Directory.Exists(FolderPath))
                return;

            watcher?.Dispose();
            watcher = new FileSystemWatcher(FolderPath, FolderName + ".dll")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                EnableRaisingEvents = true
            };
            watcher.Changed += OnDllChanged;
            watcher.Created += OnDllChanged;
            watcher.Renamed += OnDllChanged;
        }

        public bool Enable()
        {
            lock (syncLock)
            {
                if (Status == ModStatus.Active)
                    return true;
                if (Status == ModStatus.NameConflict)
                    return false;

                if (!TryLoadAssemblyAndCreateInstance())
                    return false;

                try
                {
                    Instance.Initialize();
                    Status = ModStatus.Active;
                    log.LogInformation("Enabled mod '{Name}' v{Version}.", Meta.Name, Meta.Version);
                    return true;
                }
                catch (Exception ex)
                {
                    log.LogError(ex, "Error initializing mod '{Name}'.", Meta.Name);
                    CleanupInstanceAndContext();
                    Status = ModStatus.LoadFailure;
                    return false;
                }
            }
        }

        public void Disable()
        {
            lock (syncLock)
            {
                if (Status != ModStatus.Active && Instance == null && LoadContext == null)
                    return;

                CleanupInstanceAndContext();
                Status = ModStatus.Inactive;
                log.LogInformation("Disabled mod '{Name}'.", Meta?.Name ?? FolderName);
            }
        }

        public void Restart()
        {
            Disable();
            Enable();
        }

        internal void MarkNameConflict()
        {
            lock (syncLock)
                Status = ModStatus.NameConflict;
        }

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            watcher?.Dispose();
            watcher = null;
            Disable();
        }

        private bool TryLoadAssemblyAndCreateInstance()
        {
            if (!File.Exists(DllPath))
            {
                log.LogError("Mod assembly not found: {DllPath}", DllPath);
                Status = ModStatus.LoadFailure;
                return false;
            }

            try
            {
                LoadContext = new ModLoadContext(FolderName, DllPath);
                ModAssembly = LoadContext.LoadAssemblyFromMemory(DllPath);

                var preferredTypeName = $"{ModAssembly.GetName().Name}.{ModMetadata.TypeName}";
                ModType = ModAssembly.GetType(preferredTypeName, throwOnError: false, ignoreCase: false);
                if (ModType == null || !typeof(IHarmonyMod).IsAssignableFrom(ModType) || ModType.IsAbstract)
                {
                    ModType = null;
                    foreach (var t in ModAssembly.GetTypes())
                        if (!t.IsAbstract && !t.IsInterface && typeof(IHarmonyMod).IsAssignableFrom(t))
                        {
                            ModType = t;
                            break;
                        }
                }

                if (ModType == null)
                {
                    log.LogError("No IHarmonyMod implementation found in {DllPath}.", DllPath);
                    CleanupInstanceAndContext();
                    Status = ModStatus.LoadFailure;
                    return false;
                }

                Instance = (IHarmonyMod)Activator.CreateInstance(ModType);
                if (Instance is BasicMod basic)
                    basic.ModFolder = FolderPath;

                Status = ModStatus.Inactive;
                return true;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Failed to load mod assembly {DllPath}.", DllPath);
                CleanupInstanceAndContext();
                Status = ModStatus.LoadFailure;
                return false;
            }
        }

        private void CleanupInstanceAndContext()
        {
            var inst = Instance;
            Instance = null;
            if (inst != null)
            {
                try
                {
                    inst.Dispose();
                }
                catch (Exception ex)
                {
                    log.LogError(ex, "Error disposing mod '{Name}'.", Meta?.Name ?? FolderName);
                }
                finally
                {
                    ModManager.UnregisterAll(inst);
                }
            }

            ModType = null;
            ModAssembly = null;

            var ctx = LoadContext;
            LoadContext = null;
            if (ctx != null)
            {
                try
                {
                    ctx.Unload();
                }
                catch (Exception ex)
                {
                    log.LogWarning(ex, "Error unloading load context for '{Name}'.", Meta?.Name ?? FolderName);
                }
            }
        }

        private void OnDllChanged(object sender, FileSystemEventArgs e)
        {
            var now = DateTime.UtcNow;
            if (now - lastReloadUtc < ReloadDebounce)
                return;

            lastReloadUtc = now;
            if (Status != ModStatus.Active)
                return;

            log.LogInformation("Hot-reloading mod '{Name}' after assembly update.", Meta?.Name ?? FolderName);
            ModManager.QueueMainThreadAction(Restart);
        }
    }
}
