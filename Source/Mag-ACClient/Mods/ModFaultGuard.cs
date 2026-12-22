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
        private int consecutiveHotFaults;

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
                consecutiveHotFaults = 0;
            }
        }

        public void ResetConsecutiveHotFaults()
        {
            lock (syncLock)
                consecutiveHotFaults = 0;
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
                    consecutiveHotFaults++;
                    if (consecutiveHotFaults >= AutoSuspendConsecutiveFaults)
                        shouldSuspend = true;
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
