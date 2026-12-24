using System;
using System.Collections.Generic;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;

namespace Mag_ACClient.Mods
{
    /// <summary>
    /// Isolates mod callback exceptions so a failing mod logs diagnostics and auto-suspends after repeated hot-loop faults
    /// rather than crashing the client.
    /// </summary>
    internal sealed class ModFaultGuard
    {
        public const int MaxStoredFaults = 32;
        public const int AutoSuspendConsecutiveFaults = 5;

        private static readonly ILogger Log = LogManager.GetLogger(typeof(ModFaultGuard));

        private readonly object syncLock = new object();
        private readonly Queue<ModFaultRecord> records = new Queue<ModFaultRecord>(MaxStoredFaults);
        private int totalFaults;
        // counted per source: a callback that works must not forgive one that fails every frame
        private readonly Dictionary<string, int> consecutiveHotFaults = new Dictionary<string, int>();

        public int TotalFaultCount
        {
            get
            {
                lock (syncLock)
                    return totalFaults;
            }
        }

        public IReadOnlyList<ModFaultRecord> SnapshotFaults()
        {
            lock (syncLock)
                return records.ToArray();
        }

        public void Clear()
        {
            lock (syncLock)
            {
                records.Clear();
                totalFaults = 0;
                consecutiveHotFaults.Clear();
            }
        }

        public void ResetConsecutiveHotFaults()
        {
            lock (syncLock)
                consecutiveHotFaults.Clear();
        }

        /// <summary>
        /// The callback named by <paramref name="source"/> has succeeded.
        /// </summary>
        public void ResetConsecutiveHotFaults(string source)
        {
            // checked without the lock: this runs for every callback of every frame, and only the main thread records and resets
            if (consecutiveHotFaults.Count == 0)
                return;

            lock (syncLock)
                consecutiveHotFaults.Remove(source);
        }

        public bool RecordFault(ModContainer owner, string source, Exception ex, bool isHotCallback)
        {
            var modName = owner?.Manifest?.DisplayName ?? owner?.FolderName ?? "UnknownMod";
            Log.LogError(ex, "Mod '{ModName}' faulted in {Source}.", modName, source);

            var shouldSuspend = false;
            lock (syncLock)
            {
                totalFaults++;
                if (records.Count >= MaxStoredFaults)
                    records.Dequeue();
                records.Enqueue(new ModFaultRecord
                {
                    TimestampUtc = DateTime.UtcNow,
                    Source = source ?? string.Empty,
                    Message = ex?.Message ?? "Unknown error",
                    StackTrace = ex?.ToString() ?? string.Empty
                });

                if (isHotCallback)
                {
                    var count = consecutiveHotFaults.GetValueOrDefault(source ?? string.Empty) + 1;
                    consecutiveHotFaults[source ?? string.Empty] = count;
                    shouldSuspend = count == AutoSuspendConsecutiveFaults;
                }
            }

            if (shouldSuspend && owner != null)
            {
                Log.LogError("Suspending mod '{ModName}' after {Count} consecutive faults in {Source}.", modName, AutoSuspendConsecutiveFaults, source);
                ModManager.QueueMainThreadAction(() => owner.SuspendFaulted($"{source}: {ex?.Message}"));
            }

            return shouldSuspend;
        }
    }
}
