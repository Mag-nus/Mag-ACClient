using System;
using System.IO;
using System.Reflection;
using System.Threading;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;

namespace Mag_ACClient.Mods
{
    public sealed class ModContainer : IDisposable
    {
        private static readonly ILogger Log = LogManager.GetLogger(typeof(ModContainer));
        private const int ReloadDelayMs = 400;

        private readonly object syncLock = new object();
        private FileSystemWatcher watcher;
        private Timer reloadTimer;
        private bool disposed;

        public ModManifest Manifest { get; init; }
        public string FolderPath { get; init; }
        public ModStatus Status { get; private set; } = ModStatus.Unloaded;
        public string StatusDetail { get; private set; } = string.Empty;
        public Assembly ModAssembly { get; private set; }
        public Type ModType { get; private set; }
        public IMod Instance { get; private set; }
        internal ModContext Context { get; private set; }
        internal ModLoadContext LoadContext { get; private set; }
        internal ModFaultGuard FaultGuard { get; } = new ModFaultGuard();
        internal bool IsRunning => Instance != null;

        public string FolderName => new DirectoryInfo(FolderPath).Name;
        public string AssemblyPath => string.IsNullOrWhiteSpace(Manifest?.Assembly) ? string.Empty : Path.Combine(FolderPath, Manifest.Assembly.Trim());
        public string MetadataPath => Path.Combine(FolderPath, ModManifest.FileName);
        public bool IsProtected => Manifest != null && Manifest.Protected && Manifest.Category == ModCategory.CoreUI;

        public void InitializeWatcher()
        {
            if (Manifest == null || !Manifest.HotReload || Manifest.RequiresRestart || string.IsNullOrWhiteSpace(Manifest.Assembly) || !Directory.Exists(FolderPath))
                return;

            var asmFile = Path.GetFileName(Manifest.Assembly.Trim());
            var asmDir = Path.GetDirectoryName(AssemblyPath);
            if (string.IsNullOrWhiteSpace(asmFile) || string.IsNullOrWhiteSpace(asmDir) || !Directory.Exists(asmDir))
                return;

            watcher?.Dispose();
            watcher = new FileSystemWatcher(asmDir, asmFile)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                EnableRaisingEvents = true
            };
            watcher.Changed += OnDllChanged;
            watcher.Created += OnDllChanged;
            watcher.Renamed += OnDllChanged;
        }

        internal bool Enable(ModContext context)
        {
            lock (syncLock)
            {
                if (Status == ModStatus.Active)
                    return true;
                if (Status == ModStatus.NameConflict || Status == ModStatus.MissingDependency || Status == ModStatus.VersionMismatch || Status == ModStatus.Conflict)
                    return false;

                FaultGuard.ResetConsecutiveHotFaults();

                if (!TryLoadAssemblyAndCreateInstance())
                    return false;

                try
                {
                    Context = context;
                    Instance.Initialize(context);
                    Status = ModStatus.Active;
                    StatusDetail = string.Empty;
                    Log.LogInformation("Enabled mod '{Name}' ({Id}) v{Version}.", Manifest.DisplayName, Manifest.EffectiveId, Manifest.Version);
                    return true;
                }
                catch (Exception ex)
                {
                    FaultGuard.RecordFault(this, "Initialize", ex, isHotCallback: false);
                    CleanupInstanceAndContext();
                    Status = ModStatus.LoadFailure;
                    StatusDetail = ex.Message;
                    return false;
                }
            }
        }

        public void Disable()
        {
            lock (syncLock)
            {
                if (Status != ModStatus.Active && Instance == null && LoadContext == null && Context == null)
                    return;

                CleanupInstanceAndContext();
                Status = ModStatus.Inactive;
                StatusDetail = string.Empty;
                Log.LogInformation("Disabled mod '{Name}'.", Manifest?.DisplayName ?? FolderName);
            }
        }

        internal void SuspendFaulted(string reason)
        {
            Unload(ModStatus.Faulted, reason ?? "Repeated runtime faults.");
        }

        /// <summary>
        /// Unloads a running mod and leaves it with the status that says why.
        /// </summary>
        internal void Unload(ModStatus status, string detail)
        {
            lock (syncLock)
            {
                if (Instance == null && LoadContext == null && Context == null)
                    return;

                CleanupInstanceAndContext();
                Status = status;
                StatusDetail = detail ?? string.Empty;
                Log.LogInformation("Unloaded mod '{Name}': {Status} {Detail}", Manifest?.DisplayName ?? FolderName, status, StatusDetail);
            }
        }

        internal void MarkDiagnostic(ModStatus status, string detail)
        {
            lock (syncLock)
            {
                Status = status;
                StatusDetail = detail ?? string.Empty;
            }
        }

        internal void MarkRestartRequired(string detail)
        {
            lock (syncLock)
            {
                Status = ModStatus.RestartRequired;
                StatusDetail = detail ?? "Restart client to apply change.";
            }
        }

        public ModInfo ToModInfo(bool isEnabledInProfile)
        {
            lock (syncLock)
            {
                var patchCount = 0;
                if (Status == ModStatus.Active && Instance is HarmonyClientMod harmonyMod)
                    patchCount = harmonyMod.CountAppliedPatches();

                return new ModInfo
                {
                    Manifest = Manifest,
                    FolderPath = FolderPath,
                    FolderName = FolderName,
                    AssemblyPath = AssemblyPath,
                    Status = Status,
                    StatusDetail = StatusDetail,
                    IsEnabledInProfile = isEnabledInProfile,
                    IsProtected = IsProtected,
                    FaultCount = FaultGuard.TotalFaultCount,
                    HarmonyPatchCount = patchCount,
                    RecentFaults = FaultGuard.SnapshotFaults()
                };
            }
        }

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            watcher?.Dispose();
            watcher = null;
            lock (syncLock)
            {
                reloadTimer?.Dispose();
                reloadTimer = null;
            }
            Disable();
        }

        private void QueueReload()
        {
            Log.LogInformation("Hot-reloading mod '{Name}' after assembly update.", Manifest?.DisplayName ?? FolderName);
            ModManager.QueueMainThreadAction(() => ModManager.HotReload(Manifest.EffectiveId));
        }

        private bool TryLoadAssemblyAndCreateInstance()
        {
            if (string.IsNullOrWhiteSpace(AssemblyPath) || !File.Exists(AssemblyPath))
            {
                var msg = string.IsNullOrWhiteSpace(AssemblyPath)
                    ? "Meta.json must specify \"Assembly\"."
                    : $"Mod assembly not found: {AssemblyPath}";
                Log.LogError("{Message}", msg);
                Status = ModStatus.LoadFailure;
                StatusDetail = msg;
                return false;
            }

            try
            {
                LoadContext = new ModLoadContext(Manifest.EffectiveId, AssemblyPath);
                ModAssembly = LoadContext.LoadAssemblyFromMemory(AssemblyPath);

                ModType = ResolveEntryType(ModAssembly);
                if (ModType == null)
                {
                    var msg = $"No IMod implementation found in {AssemblyPath}.";
                    Log.LogError("{Message}", msg);
                    CleanupInstanceAndContext();
                    Status = ModStatus.LoadFailure;
                    StatusDetail = msg;
                    return false;
                }

                Instance = (IMod)Activator.CreateInstance(ModType);
                Status = ModStatus.Inactive;
                return true;
            }
            catch (Exception ex)
            {
                FaultGuard.RecordFault(this, "LoadAssembly", ex, isHotCallback: false);
                CleanupInstanceAndContext();
                Status = ModStatus.LoadFailure;
                StatusDetail = ex.Message;
                return false;
            }
        }

        private Type ResolveEntryType(Assembly asm)
        {
            if (!string.IsNullOrWhiteSpace(Manifest.EntryType))
            {
                var explicitType = asm.GetType(Manifest.EntryType.Trim(), throwOnError: false, ignoreCase: false);
                if (explicitType != null && !explicitType.IsAbstract && !explicitType.IsInterface && typeof(IMod).IsAssignableFrom(explicitType))
                    return explicitType;
            }

            var preferredTypeName = $"{asm.GetName().Name}.Mod";
            var preferred = asm.GetType(preferredTypeName, throwOnError: false, ignoreCase: false);
            if (preferred != null && !preferred.IsAbstract && !preferred.IsInterface && typeof(IMod).IsAssignableFrom(preferred))
                return preferred;

            foreach (var t in asm.GetTypes())
                if (!t.IsAbstract && !t.IsInterface && typeof(IMod).IsAssignableFrom(t))
                    return t;

            return null;
        }

        private void CleanupInstanceAndContext()
        {
            var inst = Instance;
            var ctx = Context;
            Instance = null;
            Context = null;

            if (inst != null)
            {
                try
                {
                    inst.Dispose();
                }
                catch (Exception ex)
                {
                    FaultGuard.RecordFault(this, "Dispose", ex, isHotCallback: false);
                }
            }

            ctx?.DisposeAllTracked();
            ModManager.UnregisterAll(this);

            ModType = null;
            ModAssembly = null;

            var alc = LoadContext;
            LoadContext = null;
            if (alc != null)
            {
                try
                {
                    alc.Unload();
                }
                catch (Exception ex)
                {
                    Log.LogWarning(ex, "Error unloading load context for '{Name}'.", Manifest?.DisplayName ?? FolderName);
                }
            }
        }

        private void OnDllChanged(object sender, FileSystemEventArgs e)
        {
            // a reload that failed on a half-written assembly is tried again by the next write
            if (Status != ModStatus.Active && Status != ModStatus.LoadFailure || Manifest.RequiresRestart)
                return;

            // a build writes the file in several steps, so the reload waits until they stop
            lock (syncLock)
            {
                if (disposed)
                    return;

                reloadTimer ??= new Timer(_ => QueueReload());
                reloadTimer.Change(ReloadDelayMs, Timeout.Infinite);
            }
        }
    }
}
