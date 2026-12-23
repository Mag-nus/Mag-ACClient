using System;
using System.IO;
using System.Text;
using System.Threading;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Resolves portable-by-default client storage paths (<c>&lt;AppDir&gt;/UserData/</c> when writable,
    /// falling back to <c>%LOCALAPPDATA%/Mag-ACClient/</c> on read-only install directories, or an explicit <c>--data-dir</c> override)
    /// and provides atomic text writes for multi-boxed sessions sharing one folder.
    /// </summary>
    public static class ClientPaths
    {
        public const string UserDataFolderName = "UserData";
        public const string ModsFolderName = "Mods";
        public const string ScreenshotsFolderName = "Screenshots";
        public const string ModDataFolderName = "ModData";
        public const string CrashLogFileName = "crash.log";
        public const string LogFileName = "client.log";
        public const string ModsStateFileName = "mods-state.json";
        public const string SafeModeSentinelFileName = ".mod-startup.lock";
        public const string AppDataFolderName = "Mag-ACClient";

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        private static readonly object SyncLock = new object();

        private static volatile bool initialized;
        private static string appDirectory;
        private static string userDataDirectory;
        private static bool isPortable;
        private static bool usedReadOnlyFallback;

        public static string AppDirectory
        {
            get
            {
                EnsureInitialized();
                return appDirectory;
            }
        }

        public static string UserDataDirectory
        {
            get
            {
                EnsureInitialized();
                return userDataDirectory;
            }
        }

        public static bool IsPortable
        {
            get
            {
                EnsureInitialized();
                return isPortable;
            }
        }

        public static bool UsedReadOnlyFallback
        {
            get
            {
                EnsureInitialized();
                return usedReadOnlyFallback;
            }
        }

        public static string PreferencesPath => Path.Combine(UserDataDirectory, ClientPreferencesStore.FileName);
        public static string CrashLogPath => Path.Combine(UserDataDirectory, CrashLogFileName);
        public static string LogPath => Path.Combine(UserDataDirectory, LogFileName);
        public static string ScreenshotsDirectory => Path.Combine(UserDataDirectory, ScreenshotsFolderName);
        public static string ModsDirectory => Path.Combine(AppDirectory, ModsFolderName);
        public static string ModsStatePath => Path.Combine(UserDataDirectory, ModsStateFileName);
        public static string ModDataDirectory => Path.Combine(UserDataDirectory, ModDataFolderName);
        public static string SafeModeSentinelPath => Path.Combine(UserDataDirectory, SafeModeSentinelFileName);

        public static void Initialize(string dataDirectoryOverride = null, string appDirectoryOverride = null, Func<string, bool> writabilityProbe = null, string fallbackDirectoryOverride = null)
        {
            lock (SyncLock)
            {
                var baseDir = string.IsNullOrWhiteSpace(appDirectoryOverride)
                    ? AppContext.BaseDirectory
                    : appDirectoryOverride;
                appDirectory = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

                if (!string.IsNullOrWhiteSpace(dataDirectoryOverride))
                {
                    userDataDirectory = Path.GetFullPath(dataDirectoryOverride).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    isPortable = false;
                    usedReadOnlyFallback = false;
                    initialized = true;
                    return;
                }

                var portableDir = Path.Combine(appDirectory, UserDataFolderName);
                var probe = writabilityProbe ?? TryProbeDirectoryWritable;
                var probeTarget = Directory.Exists(portableDir) ? portableDir : appDirectory;

                if (probe(probeTarget))
                {
                    userDataDirectory = portableDir;
                    isPortable = true;
                    usedReadOnlyFallback = false;
                }
                else
                {
                    var fallback = !string.IsNullOrWhiteSpace(fallbackDirectoryOverride)
                        ? fallbackDirectoryOverride
                        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppDataFolderName);
                    userDataDirectory = Path.GetFullPath(fallback).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    isPortable = false;
                    usedReadOnlyFallback = true;
                }

                initialized = true;
            }
        }

        public static void Reset()
        {
            lock (SyncLock)
            {
                initialized = false;
                appDirectory = null;
                userDataDirectory = null;
                isPortable = false;
                usedReadOnlyFallback = false;
            }
        }

        /// <summary>
        /// Writes text to a unique sibling temp file and replaces the target path atomically, retrying briefly on sharing conflicts
        /// so multi-boxed client instances sharing one folder do not observe truncated files.
        /// </summary>
        public static void WriteAllTextAtomic(string path, string content, Encoding encoding = null)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var tempPath = $"{path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            var enc = encoding ?? Utf8NoBom;
            try
            {
                File.WriteAllText(tempPath, content ?? string.Empty, enc);

                const int MaxAttempts = 4;
                for (var attempt = 1; attempt <= MaxAttempts; attempt++)
                {
                    try
                    {
                        File.Move(tempPath, path, overwrite: true);
                        return;
                    }
                    catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && attempt < MaxAttempts)
                    {
                        Thread.Sleep(15 * attempt);
                    }
                }
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
                catch
                {
                }
            }
        }

        private static void EnsureInitialized()
        {
            if (initialized)
                return;

            Initialize();
        }

        private static bool TryProbeDirectoryWritable(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
                return false;

            var probeFile = Path.Combine(directory, $".write-probe-{Environment.ProcessId}-{Guid.NewGuid():N}.tmp");
            try
            {
                using (File.Create(probeFile, 1, FileOptions.DeleteOnClose))
                {
                }
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
